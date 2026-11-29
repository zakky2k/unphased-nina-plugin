// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Numerics;
using NINA.Core.Utility;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// The shared shadow pass reads this elevation grid for slopes and cast shadows.
    /// The bundled grid or the selected NASA map provides the overview. The 64 ppd
    /// cache also supplies native elevation tiles for close-up renders.
    /// </summary>
    internal static class LunarElevation {
        private static readonly object Gate = new();
        private static HeightGrid? current;

        internal static HeightGrid Current {
            get {
                lock (Gate) return current ??= Load();
            }
        }

        internal static void Invalidate() {
            lock (Gate) current = null;
        }

        internal sealed class HeightGrid {
            private readonly float[] heights;
            private readonly LunarRasterCache.Reader? tiles;
            internal int Width { get; }
            internal int Height { get; }
            internal float HighestKm { get; }
            internal float CellKm => (float)LunarAtlasGeometry.RadiusKm * MathF.Tau / Width;

            internal HeightGrid(float[] heights, int width, int height) {
                this.heights = heights;
                Width = width;
                Height = height;
                HighestKm = heights.Max();
            }

            internal HeightGrid(LunarRasterCache.Reader tiles) {
                this.tiles = tiles;
                heights = Array.Empty<float>();
                Width = tiles.Width;
                Height = tiles.Height;
                HighestKm = tiles.HighestKm;
            }

            /// <summary>Bilinear sample in kilometres; longitude wraps, latitude clamps.</summary>
            internal float SampleKm(float u, float v) {
                float col = u * Width - .5f;
                float row = Math.Clamp(v * Height - .5f, 0, Height - 1);
                int left = (int)MathF.Floor(col);
                int top = (int)row;
                float x = col - left, y = row - top;
                int right = (left + 1) % Width;
                left = (left + Width) % Width;
                int bottom = Math.Min(top + 1, Height - 1);
                if (tiles != null) {
                    float a = tiles.HeightAt(left, top) * (1 - x) + tiles.HeightAt(right, top) * x;
                    float b = tiles.HeightAt(left, bottom) * (1 - x) + tiles.HeightAt(right, bottom) * x;
                    return a * (1 - y) + b * y;
                }
                float above = heights[top * Width + left] * (1 - x) + heights[top * Width + right] * x;
                float below = heights[bottom * Width + left] * (1 - x) + heights[bottom * Width + right] * x;
                return above * (1 - y) + below * y;
            }

            /// <summary>Central-difference east and north slopes, clamped for the shading model.</summary>
            internal Vector2 Slopes(float u, float v, float latitude) {
                float half = .5f / Width;
                float parallel = MathF.Max(.05f, MathF.Cos(latitude));
                float east = (SampleKm(u + half, v) - SampleKm(u - half, v)) / (CellKm * parallel);
                float northHalf = .5f / Height;
                float north = (SampleKm(u, v - northHalf) - SampleKm(u, v + northHalf)) / CellKm;
                return new(Math.Clamp(east, -.75f, .75f), Math.Clamp(north, -.75f, .75f));
            }
        }

        private static HeightGrid Load() {
            try {
                if (LunarAtlasAssets.Selected(true) is { } asset)
                    return asset.Tiled
                        ? LunarRasterCache.ReadPreview(asset.Path, stream => ReadZlib(stream, asset.Cache))
                        : ReadZlibGrid(asset.Path);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) {
                Logger.Error("Unphased could not load the selected lunar elevation cache.", ex);
            }
            using var embedded = typeof(LunarElevation).Assembly
                .GetManifestResourceStream("LunarAtlas.Elevation.zlib")
                ?? throw new InvalidDataException("Missing embedded lunar atlas asset LunarAtlas.Elevation.zlib.");
            return ReadZlib(embedded, "embedded elevation grid");
        }

        internal static LunarRasterCache.Reader? OpenDetail(double projectedPixelSize) {
            if (projectedPixelSize >= Math.Tau / LunarAtlasAssets.ElevationWidth) return null;
            try {
                return LunarAtlasAssets.Selected(true) is { Tiled: true } asset
                    ? new LunarRasterCache.Reader(asset.Path, asset.Width, asset.Height, true)
                    : null;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) {
                Logger.Error("Unphased could not open the selected lunar elevation tiles.", ex);
                return null;
            }
        }

        internal static HeightGrid ReadZlibGrid(string path) {
            using var file = File.OpenRead(path);
            return ReadZlib(file, path);
        }

        private static HeightGrid ReadZlib(Stream stream, string name) {
            using var compressed = new ZLibStream(stream, CompressionMode.Decompress);
            var lengths = new MemoryStream();
            compressed.CopyTo(lengths);
            var raw = lengths.ToArray();
            if (raw.Length % 4 != 0)
                throw new InvalidDataException($"Lunar elevation grid {name} has a bad length.");
            int count = raw.Length / 2;
            // The stored rows are equirectangular with twice the width as the height.
            int width = (int)Math.Round(Math.Sqrt(2 * count));
            if (width * (width / 2) * 2 != raw.Length)
                throw new InvalidDataException($"Lunar elevation grid {name} has an unexpected shape.");
            var heights = new float[count];
            // NASA stores heights in half-metres against a fixed datum; see THIRD-PARTY-NOTICES.txt.
            for (int i = 0; i < count; i++)
                heights[i] = (raw[2 * i] | raw[2 * i + 1] << 8) * .0005f;
            // The high-resolution grid resolves single-kilometre bumps that would alias into
            // speckle at disk scales, so pre-filter it to several kilometres of detail.
            if (width >= 2048) {
                Smooth(heights, width, width / 2);
                Smooth(heights, width, width / 2);
            }
            return new HeightGrid(heights, width, width / 2);
        }

        private static void Smooth(float[] heights, int width, int height) {
            var work = new float[heights.Length];
            for (int y = 0; y < height; y++) {
                int row = y * width;
                for (int x = 0; x < width; x++) {
                    int left = (x + width - 1) % width, right = (x + 1) % width;
                    work[row + x] = (heights[row + left] + 2 * heights[row + x] + heights[row + right]) / 4;
                }
            }
            for (int y = 0; y < height; y++) {
                int row = y * width;
                int above = Math.Max(y - 1, 0) * width, below = Math.Min(y + 1, height - 1) * width;
                for (int x = 0; x < width; x++)
                    heights[row + x] = (work[above + x] + 2 * work[row + x] + work[below + x]) / 4;
            }
        }
    }
}
