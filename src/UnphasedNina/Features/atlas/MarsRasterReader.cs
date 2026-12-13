// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace Zakfo.Unphased.Features.atlas;

// A small working set for interactive sampling, independent of the standalone server.
internal sealed class MarsRasterReader(string folder) : IDisposable {
    private const int Side = 512;
    private readonly Dictionary<string, ZipArchive> archives = new();
    private readonly Dictionary<(string File, int X, int Y), Tile> tiles = new();
    private readonly Queue<string> archiveOrder = new();
    private readonly Queue<(string File, int X, int Y)> tileOrder = new();
    private bool disposed;
    private sealed record Header(string Format, string Body, string Catalogue, string Key, int Width, int Height,
        int TileSize, int Tiles, string Kind, LunarArchiveRaster.Grid Geometry, double[] Bounds,
        string HeightDatum, LunarArchiveRaster.EncodingOptions Encoding);
    private sealed record Tile(int Width, byte[] Pixels, float[] Heights);
    internal readonly record struct Sample(byte Red, byte Green, byte Blue, byte Alpha, float Metres) {
        internal static Sample Missing => new(0, 0, 0, 0, float.NaN);
    }

    private static string Extension(AtlasLayer layer) => layer.Codec switch {
        "jpeg" => ".jpg", "png" => ".png", "float32" => ".f32", "height-delta" => ".dem", _ => ".tif"
    };

    internal static void Verify(string folder, AtlasLayer layer, AtlasLevel level) {
        using var archive = Open(folder, layer, level, out int expected);
        var seen = new HashSet<string>();
        string extension = Extension(layer);
        int count = 0;
        foreach (var entry in archive.Entries) {
            string name = entry.FullName;
            if (!seen.Add(name)) throw Invalid(level, name);
            if (name == "manifest.json") continue;
            bool mask = layer.Kind == "photo" && name.EndsWith(".mask.png", StringComparison.Ordinal);
            string suffix = mask ? ".mask.png" : extension;
            if (!name.EndsWith(suffix, StringComparison.Ordinal)) throw Invalid(level, name);
            var pair = name[..^suffix.Length].Split('-');
            if (pair.Length != 2 || !int.TryParse(pair[0], out int x) || !int.TryParse(pair[1], out int y) ||
                x < 0 || y < 0 || x > (level.Samples[0] - 1) / Side || y > (level.Samples[1] - 1) / Side ||
                name != $"{x}-{y}{suffix}") throw Invalid(level, name);
            int area = Math.Min(Side, level.Samples[0] - x * Side) * Math.Min(Side, level.Samples[1] - y * Side);
            if (entry.Length <= 0 || entry.Length > area * (mask ? 2 : 5) + 65536 ||
                mask && archive.GetEntry($"{x}-{y}{extension}") == null ||
                extension == ".f32" && entry.Length != area * 4 ||
                extension == ".dem" && entry.Length != 1 + area * 2 && entry.Length != 1 + area * 4)
                throw Invalid(level, name);
            // Probe each level before activation. Remaining tiles are decoded on demand.
            if (!mask && ++count == 1) Decode(archive, layer, level, x, y);
        }
        if (count != expected) throw Invalid(level, "tile count");
    }

    private static Header Metadata(ZipArchive zip) => JsonSerializer.Deserialize<Header>(
        LunarPhotoArchive.ReadEntry(zip, "manifest.json", 65536), MarsCache.Json);

    private static ZipArchive Open(string folder, AtlasLayer layer, AtlasLevel level, out int expected) {
        string path = Path.Combine(folder, level.File);
        LunarCacheStorage.RejectLink(path);
        var zip = ZipFile.OpenRead(path);
        try {
            var h = Metadata(zip);
            string version = layer.Codec is "png" or "float32" ? "v1" : "v2";
            if (h == null || h.Format != "unphased-archive-raster-" + version || h.Body != MarsCache.Body.Id ||
                h.Catalogue != layer.Catalogue || h.Key != layer.Key || h.Kind != layer.Kind ||
                h.Width != level.Samples[0] || h.Height != level.Samples[1] || h.TileSize != Side ||
                h.Tiles <= 0 || h.Tiles > ((h.Width + Side - 1) / Side) * ((h.Height + Side - 1) / Side) ||
                h.HeightDatum != layer.HeightDatum || h.Bounds == null || !h.Bounds.SequenceEqual(layer.Bounds) ||
                (h.Encoding?.Format ?? (h.Kind == "height" ? "float32" : "png")) != layer.Codec)
                throw Invalid(level, "raster metadata");
            var b = layer.Bounds;
            double dx = (b[2] - b[0]) / h.Width, dy = (b[1] - b[3]) / h.Height;
            double radius = layer.Catalogue.StartsWith("mars-hrsc-", StringComparison.Ordinal) ? 3396000 : MarsCache.Body.RadiusMetres;
            if (h.Geometry is not { Valid: true, Projection: "cylindrical", Longitude: 0, Factor: 1 } g ||
                Math.Abs(g.Radius - radius) > 1 || Math.Abs(g.Dx - dx) > 1e-10 || Math.Abs(g.Dy - dy) > 1e-10 ||
                Math.Abs(g.X - b[0] - dx / 2) > 1e-8 || Math.Abs(g.Y - b[3] - dy / 2) > 1e-8)
                throw Invalid(level, "cylindrical grid");
            expected = h.Tiles;
            return zip;
        } catch {
            zip.Dispose();
            throw;
        }
    }

    private static InvalidDataException Invalid(AtlasLevel level, string reason) =>
        new($"Invalid Mars raster {level.File}: {reason}.");

    internal Sample Read(AtlasLayer layer, double latitude, double longitude, double pitch) {
        return new Sampler(this, layer, pitch).At(latitude, longitude);
    }

    // One sampler per render worker. Resolve the level once and keep the last tile
    // locally so adjacent pixels require neither a dictionary lookup nor a lock.
    internal sealed class Sampler(MarsRasterReader owner, AtlasLayer layer, double pitch) {
        internal readonly AtlasLevel Level = layer.SelectLevel(pitch);
        private readonly double[] b = layer.Bounds;
        private int lastX = -1, lastY = -1;
        private Tile tile;

        internal Sample At(double latitude, double longitude) {
            if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || Math.Abs(latitude) > 90 ||
                latitude < b[1] - 1e-9 || latitude > b[3] + 1e-9) return Sample.Missing;
            // MOLA has a slight overlap at the seam. Prefer the actual grid column
            // inside its published bounds before wrapping an out-of-range longitude.
            double across = longitude - b[0];
            if (across < -1e-9 || across >= b[2] - b[0]) {
                across %= 360;
                if (across < -1e-9) across += 360;
            }
            if (across >= b[2] - b[0] && b[2] - b[0] < 359.925) return Sample.Missing;
            int w = Level.Samples[0], h = Level.Samples[1];
            int x = Math.Clamp((int)(across * (w / (b[2] - b[0]))), 0, w - 1);
            int y = Math.Clamp((int)((b[3] - latitude) * (h / (b[3] - b[1]))), 0, h - 1);
            if (lastX != x / Side || lastY != y / Side) {
                tile = owner.Get(layer, Level, x / Side, y / Side);
                lastX = x / Side;
                lastY = y / Side;
            }
            if (tile == null) return Sample.Missing;
            int index = (y % Side) * tile.Width + x % Side;
            if (tile.Heights != null)
                return float.IsFinite(tile.Heights[index]) ? new(0, 0, 0, 255, tile.Heights[index]) : Sample.Missing;
            index *= 4;
            var p = tile.Pixels;
            return p[index + 3] == 0 ? Sample.Missing : new(p[index + 2], p[index + 1], p[index], p[index + 3], float.NaN);
        }
    }

    private Tile Get(AtlasLayer layer, AtlasLevel level, int x, int y) {
        var key = (level.File, x, y);
        lock (archives) {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!tiles.TryGetValue(key, out var tile)) {
                if (!archives.TryGetValue(level.File, out var archive)) {
                    if (archives.Count >= 8) {
                        archives.Remove(archiveOrder.Dequeue(), out var oldest);
                        oldest.Dispose();
                    }
                    archives[level.File] = archive = Open(folder, layer, level, out _);
                    archiveOrder.Enqueue(level.File);
                }
                tile = Decode(archive, layer, level, x, y);
                if (tiles.Count >= 32) tiles.Remove(tileOrder.Dequeue());
                tileOrder.Enqueue(key);
                tiles[key] = tile;
            }
            return tile;
        }
    }

    private static Tile Decode(ZipArchive archive, AtlasLayer layer, AtlasLevel level, int x, int y) {
        string name = $"{x}-{y}{Extension(layer)}";
        if (archive.GetEntry(name) == null) return null;
        int w = Math.Min(Side, level.Samples[0] - x * Side), h = Math.Min(Side, level.Samples[1] - y * Side);
        if (layer.Kind == "photo") {
            try {
                return new(w, LunarPhotoArchive.ReadEncodedTile(archive, name, w, h, layer.Codec), null);
            } catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) {
                throw new InvalidDataException($"Invalid Mars image {level.File}/{name}.", ex);
            }
        }
        byte[] raw = LunarPhotoArchive.ReadEntry(archive, name, w * h * 4 + 1);
        return new(w, null, DecodeHeights(raw, w, h, layer.Codec == "height-delta"));
    }

    internal static float[] DecodeHeights(byte[] bytes, int width, int height, bool predictive) {
        var result = new float[width * height];
        if (bytes.Length == 0) throw new InvalidDataException("Empty Mars height tile.");
        if (!predictive || bytes[0] == 'F') {
            int offset = predictive ? 1 : 0;
            if (bytes.Length != result.Length * 4 + offset) throw new InvalidDataException("Invalid Mars Float32 tile.");
            Buffer.BlockCopy(bytes, offset, result, 0, bytes.Length - offset);
            return result;
        }
        if (bytes[0] != 'D' || bytes.Length != result.Length * 2 + 1)
            throw new InvalidDataException("Invalid predictive Mars height tile.");
        // Each 128-row block stores low and high byte planes. Prediction resets at each row.
        for (int start = 0; start < result.Length; start += 128 * width) {
            int size = Math.Min(128 * width, result.Length - start);
            short value = 0;
            for (int i = 0; i < size; i++) {
                if (i % width == 0) value = 0;
                int offset = 1 + start * 2 + i;
                value = unchecked((short)(value + bytes[offset] + (bytes[offset + size] << 8)));
                result[start + i] = value == short.MinValue ? float.NaN : value;
            }
        }
        return result;
    }

    public void Dispose() {
        lock (archives) {
            disposed = true;
            foreach (var archive in archives.Values) archive.Dispose();
            archives.Clear();
            tiles.Clear();
            archiveOrder.Clear();
            tileOrder.Clear();
        }
    }
}
