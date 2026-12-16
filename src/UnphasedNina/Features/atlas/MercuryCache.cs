// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

internal sealed class MercuryCache : IDisposable {
    internal const string ManifestName = "mercury-cache-set.json";
    private const int ManifestLimit = 1024 * 1024;
    private const int Side = 512;
    private const string Prefix = "mercury-atlas/";
    internal static string InstalledFolder => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Unphased", "mercury-atlas");

    private sealed record Member(string Path, long Bytes, string Sha256);
    private sealed record Level(int Width, int Height, string Photo, string Terrain);
    private sealed record Source(string Id, string Credits, string Sha256);
    private sealed record Manifest(string Format, string Body, string Id, string Label, string Credits,
        Source[] Sources, Level[] Levels, Member[] Files);
    internal readonly record struct Sample(byte Intensity, bool Valid, float Height);

    private readonly Manifest manifest;
    private readonly string folder;
    private readonly Dictionary<string, ZipArchive> archives = new();
    private readonly Dictionary<(string, int, int), byte[]> tiles = new();
    private readonly Queue<(string, int, int)> admissionOrder = new();
    private bool disposed;

    internal string Id => manifest.Id;
    internal string Label => manifest.Label;
    internal string Credits => manifest.Credits;
    internal bool HasTerrain => manifest.Levels[0].Terrain != null;

    private MercuryCache(string folder, Manifest index) {
        this.folder = folder;
        manifest = index;
    }

    private static InvalidDataException Invalid(string name) => new($"Invalid Mercury cache: {name}.");
    private static bool Digest(string value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static Manifest Parse(byte[] bytes) {
        Manifest m;
        try { m = JsonSerializer.Deserialize<Manifest>(bytes, MarsCache.Json); }
        catch (JsonException error) { throw new InvalidDataException("Invalid Mercury manifest.", error); }
        if (m is not { Body: "mercury", Format: "unphased-mercury-cache-v1", Levels.Length: >= 1 and <= 6,
                Files.Length: >= 1 and <= 12, Sources.Length: >= 1 and <= 2 } ||
            !Guid.TryParseExact(m.Id, "N", out _) || string.IsNullOrWhiteSpace(m.Label) || m.Label.Length > 512 ||
            string.IsNullOrWhiteSpace(m.Credits) || m.Levels[0] == null) throw Invalid(ManifestName);

        bool terrain = m.Levels[0].Terrain != null;
        var sourceIds = new HashSet<string> { "photo" };
        if (terrain) sourceIds.Add("terrain");
        foreach (var source in m.Sources)
            if (source == null || !sourceIds.Remove(source.Id) || !Digest(source.Sha256) ||
                string.IsNullOrWhiteSpace(source.Credits)) throw Invalid("source");
        if (sourceIds.Count != 0) throw Invalid("missing source");

        // Derive every permissible filename from its ordinal. Never extract arbitrary paths.
        var expected = new Dictionary<string, long>();
        int width = m.Levels[0].Width;
        for (int i = 0; i < m.Levels.Length; i++, width /= 2) {
            var level = m.Levels[i];
            if (level == null || width is < 2 or > 23040 || level.Width != width ||
                level.Height != width / 2 || width % 2 != 0 || level.Photo != $"photo{i}.zip" ||
                level.Terrain != (terrain ? $"terrain{i}.zip" : null) ||
                (width > 1024) != (i + 1 < m.Levels.Length)) throw Invalid("grid");
            long pixels = (long)width * level.Height;
            expected.Add(level.Photo, pixels * 3 + ManifestLimit);
            if (terrain) expected.Add(level.Terrain, pixels * 5 + ManifestLimit);
        }
        foreach (var file in m.Files) {
            if (file?.Path == null || !expected.Remove(file.Path, out long limit) ||
                file.Bytes <= 0 || file.Bytes > limit || !Digest(file.Sha256)) throw Invalid("file list");
        }
        if (expected.Count != 0) throw Invalid("missing raster");
        return m;
    }

    internal static MercuryCache Open(string folder) {
        LunarCacheStorage.RejectLink(folder);
        string file = Path.Combine(folder, ManifestName);
        LunarCacheStorage.RejectLink(file);
        using var stream = File.OpenRead(file);
        if (stream.Length is <= 0 or > ManifestLimit) throw Invalid(ManifestName);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var index = Parse(bytes);
        foreach (var member in index.Files) {
            string path = Path.Combine(folder, member.Path);
            LunarCacheStorage.RejectLink(path);
            if (new FileInfo(path).Length != member.Bytes) throw Invalid(member.Path);
        }
        return new(folder, index);
    }

    internal static LunarCacheImport.Result Install(ZipArchive zip, string target, IProgress<string> progress,
        Func<string, bool> confirm) {
        var index = LunarPhotoArchive.ReadEntry(zip, Prefix + ManifestName, ManifestLimit);
        var m = Parse(index);
        if (zip.Entries.Count != m.Files.Length + 1 ||
            m.Files.Any(f => zip.GetEntry(Prefix + f.Path)?.Length != f.Bytes)) throw Invalid("ZIP entries");
        string parent = Path.GetDirectoryName(Path.GetFullPath(target));
        Directory.CreateDirectory(parent);
        LunarCacheStorage.RejectLink(parent);
        using var cacheLock = LunarCacheStorage.LockForChange(target);
        if (!confirm(m.Label)) return null;
        if (new DriveInfo(Path.GetPathRoot(parent)).AvailableFreeSpace < index.Length + m.Files.Sum(f => f.Bytes))
            throw new IOException("Insufficient space to stage the Mercury cache.");
        string staging = Path.Combine(parent, ".mercury-atlas-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try {
            File.WriteAllBytes(Path.Combine(staging, ManifestName), index);
            byte[] buffer = new byte[1024 * 1024];
            foreach (var member in m.Files) {
                progress?.Report(member.Path);
                AtlasCachePackage.Copy(staging, zip.GetEntry(Prefix + member.Path), member.Path, buffer, member.Sha256);
            }
            foreach (var level in m.Levels) {
                Verify(staging, level, level.Photo, 2);
                if (level.Terrain != null) Verify(staging, level, level.Terrain, 4);
            }
            return new(m.Label, AtlasCachePackage.Activate(staging, target, "mercury-atlas"));
        } finally { AtlasCachePackage.Cleanup(staging); }
    }

    private static int TileWidth(Level level, int x) => Math.Min(Side, level.Width - x * Side);
    private static int TileLength(Level level, int x, int y, int stride) =>
        TileWidth(level, x) * Math.Min(Side, level.Height - y * Side) * stride;

    private static void Verify(string folder, Level level, string file, int stride) {
        using var archive = ZipFile.OpenRead(Path.Combine(folder, file));
        int cols = (level.Width + Side - 1) / Side, rows = (level.Height + Side - 1) / Side;
        if (archive.Entries.Count != cols * rows) throw Invalid(file);
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++) {
                string name = $"{x}_{y}.bin";
                int length = TileLength(level, x, y, stride);
                if (archive.GetEntry(name)?.Length != length) throw Invalid(name);
                var bytes = LunarPhotoArchive.ReadEntry(archive, name, length);
                if (stride == 4) {
                    for (int i = 0; i < bytes.Length; i += 4)
                        if (float.IsInfinity(BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i))))
                            throw Invalid("infinite elevation");
                } else {
                    for (int i = 1; i < bytes.Length; i += 2)
                        if (bytes[i] is not (0 or 255)) throw Invalid("photo mask");
                }
            }
    }

    private byte[] Tile(Level level, string file, int x, int y, int stride) {
        var key = (file, x, y);
        if (tiles.TryGetValue(key, out var tile)) return tile;
        if (!archives.TryGetValue(file, out var archive)) {
            string path = Path.Combine(folder, file);
            LunarCacheStorage.RejectLink(path);
            archives.Add(file, archive = ZipFile.OpenRead(path));
        }
        int length = TileLength(level, x, y, stride);
        tile = LunarPhotoArchive.ReadEntry(archive, $"{x}_{y}.bin", length);
        if (tile.Length != length) throw Invalid(file);
        if (tiles.Count >= 32) tiles.Remove(admissionOrder.Dequeue());
        admissionOrder.Enqueue(key);
        tiles.Add(key, tile);
        return tile;
    }

    internal Sample Read(double latitude, double longitude, double degreesPerPixel = 0, bool includeTerrain = true) {
        var level = manifest.Levels[0];
        foreach (var next in manifest.Levels) {
            if (360d / next.Width > degreesPerPixel) break;
            level = next;
        }
        var (x, y) = MercuryGrid.Cell(longitude, latitude, level.Width, level.Height);
        int col = x / Side, row = y / Side;
        int offset = y % Side * TileWidth(level, col) + x % Side;
        lock (tiles) {
            ObjectDisposedException.ThrowIf(disposed, this);
            var photo = Tile(level, level.Photo, col, row, 2);
            float height = !includeTerrain || level.Terrain == null ? float.NaN :
                BinaryPrimitives.ReadSingleLittleEndian(Tile(level, level.Terrain, col, row, 4).AsSpan(offset * 4));
            return new(photo[offset * 2], photo[offset * 2 + 1] != 0, height);
        }
    }

    public void Dispose() {
        lock (tiles) {
            disposed = true;
            foreach (var archive in archives.Values) archive.Dispose();
            archives.Clear();
            tiles.Clear();
            admissionOrder.Clear();
        }
    }
}
