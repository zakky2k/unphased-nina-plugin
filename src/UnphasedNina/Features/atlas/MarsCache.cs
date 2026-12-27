// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Buffers;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

internal sealed record AtlasBody(string Id, double RadiusMetres, string LongitudeConvention, string HeightUnits);
internal sealed record AtlasTransition(double Start, double End);
internal sealed record MarsSource(string Filename, string Sha256, string Publisher, string Url, double? NativeMetresPerPixel);
internal sealed record AtlasLevel(string File, int[] Samples);
internal sealed record AtlasLayer(string File, int[] Samples, string Key, string Catalogue, string Kind,
    double[] Bounds, string HeightDatum, LunarArchiveRaster.EncodingOptions Encoding, AtlasLevel[] Overviews, MarsSource Source = null) {
    internal string Codec => Encoding?.Format ?? (Kind == "height" ? "float32" : "png");
    internal IEnumerable<AtlasLevel> Levels => new[] { new AtlasLevel(File, Samples) }.Concat(Overviews ?? []);
    internal AtlasFootprint Footprint => new(Bounds[0], Bounds[1], Bounds[2], Bounds[3]);
    internal AtlasLevel SelectLevel(double pitch) {
        var footprint = Footprint;
        AtlasLevel level = pitch <= 0 || Overviews == null ? new(File, Samples) :
            Levels.MinBy(candidate => AtlasTileSelection.ScaleDistance(
                footprint.DegreesPerPixel(candidate.Samples[0], candidate.Samples[1]), pitch));
        AtlasRasterTrace.Selected(Key, level.File);
        return level;
    }
}

internal sealed class MarsCache : IDisposable {
    internal static readonly AtlasBody Body = new("mars", 3396190, "east-positive degrees", "metres");
    internal const string ManifestName = "mars-cache-set.json";
    private const int ManifestLimit = 32 << 20;
    private const string Prefix = "mars-atlas/";
    internal static string InstalledFolder => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Unphased", "mars-atlas");
    private static readonly string PackagedFolder = Path.GetDirectoryName(typeof(MarsCache).Assembly.Location) is { } folder
        ? Path.Combine(folder, "mars-atlas") : null;

    internal static string ResolveActiveFolder(string installed) => ResolveCacheFolder(installed, PackagedFolder);

    internal static string ResolveCacheFolder(string installed, string packaged) =>
        File.Exists(Path.Combine(installed, ManifestName)) || packaged == null ||
        !File.Exists(Path.Combine(packaged, ManifestName)) ? installed : packaged;

    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 32 };
    private sealed record Member(string Path, long Bytes, string Sha256);
    private sealed record Preview(string Image, string Elevation);
    private sealed record Manifest(string Format, string Body, string Id, string Label, Member[] Files,
        AtlasLayer[] Layers, Preview[] Previews, Settings Draft, JsonElement Overlays, JsonElement Credits = default);
    internal sealed record Settings(AtlasTransition ArchivePhoto, AtlasTransition ArchiveTerrain, double BaseColour);

    internal string Id { get; }
    internal string Label { get; }
    internal Settings Draft { get; }
    internal IReadOnlyDictionary<string, AtlasLayer> Layers { get; }
    internal AtlasOverlaySnapshot.Layer[] Overlays { get; }
    private readonly MarsRasterReader reader;
    private readonly JsonElement credits;

    internal string LayerCredit(string catalogue) {
        string key = catalogue switch {
            "mars-viking" or "mars-mola" => "Viking/MOLA",
            "mars-ctx-jezero" => "CTX",
            _ => "HRSC"
        };
        var primary = CacheSources.MarsCredit(catalogue);
        if (credits.ValueKind != JsonValueKind.Object || !credits.TryGetProperty(key, out var item) ||
            item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString())) return primary;
        return primary + "\nCache credits: " + item.GetString();
    }

    private MarsCache(string folder, Manifest manifest) {
        Id = manifest.Id;
        Label = manifest.Label;
        credits = manifest.Credits;
        Draft = manifest.Draft ?? new(null, null, 0);
        Layers = manifest.Layers.ToDictionary(layer => layer.Key);
        Overlays = manifest.Files.Any(member => member.Path == LunarOverlaySnapshot.FileName)
            ? AtlasOverlaySnapshot.Read(folder, Body.Id) : [];
        reader = new(folder);
    }

    internal MarsRasterReader.Sample Read(string key, double latitude, double longitude, double degreesPerPixel = 0) =>
        reader.Read(Layers[key], latitude, longitude, degreesPerPixel);
    internal MarsRasterReader.Sampler Sampler(AtlasLayer layer, double pitch) => new(reader, layer, pitch);
    public void Dispose() => reader.Dispose();

    // Installation verifies every digest once. Reopening a large installed set reads only
    // its index and vectors, then validates each raster as it is first requested.
    internal static MarsCache Open(string folder) {
        LunarCacheStorage.RejectLink(folder);
        string file = Path.Combine(folder, ManifestName);
        LunarCacheStorage.RejectLink(file);
        using var stream = File.OpenRead(file);
        if (stream.Length is <= 0 or > ManifestLimit) throw Invalid(ManifestName);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return new(folder, Parse(bytes));
    }

    internal static LunarCacheImport.Result Install(ZipArchive archive, string target, IProgress<string> progress,
        Func<string, bool> confirm = null) {
        var index = LunarPhotoArchive.ReadEntry(archive, Prefix + ManifestName, ManifestLimit);
        var manifest = Parse(index);
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (archive.Entries.Count != manifest.Files.Length + 1 || archive.Entries.Any(e => !names.Add(e.FullName)))
            throw Invalid("duplicate or unexpected ZIP entries");
        string parent = Path.GetDirectoryName(target);
        Directory.CreateDirectory(parent);
        LunarCacheStorage.RejectLink(parent);
        long remaining = new DriveInfo(Path.GetPathRoot(parent)).AvailableFreeSpace - index.Length;
        foreach (var member in manifest.Files) {
            if (archive.GetEntry(Prefix + member.Path)?.Length != member.Bytes) throw Invalid(member.Path);
            if ((remaining -= member.Bytes) < 0) throw new IOException("Insufficient space to stage the Mars cache.");
        }
        using var cacheLock = LunarCacheStorage.LockForChange(target);
        if (confirm != null && !confirm(manifest.Label)) return null;
        string staging = Path.Combine(parent, ".mars-atlas-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var buffer = ArrayPool<byte>.Shared.Rent(1024 * 1024);
        try {
            File.WriteAllBytes(Path.Combine(staging, ManifestName), index);
            foreach (var member in manifest.Files) {
                progress?.Report(member.Path);
                AtlasCachePackage.Copy(staging, archive.GetEntry(Prefix + member.Path), member.Path, buffer, member.Sha256);
            }
            using (var cache = new MarsCache(staging, manifest)) {
                foreach (var layer in cache.Layers.Values)
                    foreach (var level in layer.Levels) {
                        progress?.Report(level.File);
                        MarsRasterReader.Verify(staging, layer, level);
                    }
            }
            return new(manifest.Label, AtlasCachePackage.Activate(staging, target, "mars-atlas"));
        } finally {
            ArrayPool<byte>.Shared.Return(buffer);
            AtlasCachePackage.Cleanup(staging);
        }
    }

    private static Manifest Parse(byte[] bytes) {
        var m = JsonSerializer.Deserialize<Manifest>(bytes, Json);
        if (m is not { Body: "mars", Format: "unphased-mars-cache-v1", Layers.Length: > 0 and <= 3964,
                Files.Length: > 0 and <= 20000 } || !Guid.TryParseExact(m.Id, "N", out _) ||
                string.IsNullOrWhiteSpace(m.Label) || m.Label.Length > 512) throw Invalid(ManifestName);
        if (m.Draft != null) {
            if (!(m.Draft.BaseColour is >= 0 and <= 100)) throw Invalid("base colour");
            foreach (var band in new[] { m.Draft.ArchivePhoto, m.Draft.ArchiveTerrain })
                if (band != null && (!double.IsFinite(band.End) || band.Start < 0 || band.End < band.Start))
                    throw Invalid("layer transition");
        }
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var layer in m.Layers) {
            if (layer?.Key == null || layer.Catalogue == null || layer.Bounds is not [var w, var s, var e, var n]
                || !layer.Bounds.All(double.IsFinite) || w < -360 || e > 360 || w >= e || e - w > 360.15 || s < -90.075 || n > 90.075 || s >= n)
                throw Invalid("layer bounds");
            (int limit, string datum, string suffix) = layer.Catalogue switch {
                "mars-viking" => (92160, null, "global"),
                "mars-mola" => (46080, "Mars MOLA areoid", "global"),
                "mars-ctx-jezero" => (51200, null, @"E-?[0-9]{3}_N-?[0-9]{2}"),
                "mars-hrsc-colour" => (17782, null, "13E10"),
                "mars-hrsc-areoid" => (17782, "Mars GMM3 areoid (metres)", "13E10"),
                _ => throw Invalid($"unsupported catalogue {layer.Catalogue}")
            };
            if (layer.Encoding is { Format: null } || !Regex.IsMatch(layer.Key, @"\A" + layer.Catalogue + ":" + suffix + @"\z") ||
                layer.HeightDatum != datum || layer.Kind != (datum == null ? "photo" : "height") ||
                (datum == null ? layer.Codec is not ("png" or "jpeg" or "tiff" or "geotiff")
                               : layer.Codec is not ("float32" or "height-delta" or "height-delta-rounded")))
                throw Invalid($"unsupported grid, height datum or encoding for {layer.Key} ({layer.Codec})");
            CacheSources.CheckMars(layer);
            string stem = layer.Key.Replace(':', '-');
            int i = 0, width = limit, height = limit;
            foreach (var level in layer.Levels) {
                if (level?.Samples is not [var x, var y] || x <= 0 || y <= 0 || x > width || y > height ||
                    i > 4 || i > 0 && x == width && y == height ||
                    level.File != stem + (i == 0 ? "" : "-overview-" + i) + ".tiles" || !expected.Add(level.File))
                    throw Invalid($"duplicate or invalid raster level for {layer.Key}");
                (width, height) = (x, y);
                i++;
            }
        }
        foreach (var preview in m.Previews ?? []) {
            if (preview?.Image == null || !Regex.IsMatch(preview.Image, @"\A[a-z0-9-]{1,48}-image\.png\z") ||
                !expected.Add(preview.Image) || preview.Elevation != null &&
                (preview.Elevation != preview.Image.Replace("-image.png", "-elevation.png") || !expected.Add(preview.Elevation)))
                throw Invalid("preview path");
        }
        foreach (var member in m.Files)
            if (member?.Path is "scene-base.png" or "scene-blend.png" or "scene-elevation.png")
                expected.Add(member.Path);
        if (m.Overlays.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object)) throw Invalid("overlay metadata");
        if (m.Overlays.ValueKind != JsonValueKind.Undefined || m.Files.Any(f => f?.Path == LunarOverlaySnapshot.FileName))
            expected.Add(LunarOverlaySnapshot.FileName);
        foreach (var member in m.Files) {
            if (member?.Path == null || !expected.TryGetValue(member.Path, out string name) || name != member.Path ||
                !expected.Remove(name) || member.Bytes <= 0 || member.Sha256 == null ||
                !Regex.IsMatch(member.Sha256, @"\A[0-9a-fA-F]{64}\z") ||
                name == LunarOverlaySnapshot.FileName && member.Bytes > LunarOverlaySnapshot.Limit)
                throw Invalid($"missing, duplicate or invalid member {member?.Path}");
        }
        if (expected.Count != 0) throw Invalid($"missing {expected.First()}");
        return m;
    }

    private static InvalidDataException Invalid(string reason) => new($"Invalid Mars cache: {reason}.");
}
