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
    /// <summary>
    /// How the shading pass reads the height field. Legacy bilinear has a kink at every cell
    /// boundary, so a ray march whose step is a whole number of cells samples one fixed subset
    /// of nodes and prints the cell pitch into long shadows as a comb of parallel ribs.
    /// </summary>
    internal enum ReliefKernel { Legacy, Cubic, Filtered }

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
            internal float SampleKm(float u, float v) => Sample(u, v, ReliefKernel.Legacy);

            internal float SampleKm(float u, float v, ReliefKernel kernel) => Sample(u, v, kernel);

            private float Sample(float u, float v, ReliefKernel kernel) {
                float col = u * Width - .5f;
                float row = Math.Clamp(v * Height - .5f, 0, Height - 1);
                int left = (int)MathF.Floor(col);
                int top = (int)row;
                float x = col - left, y = row - top;
                if (kernel == ReliefKernel.Legacy) return Blend(left, top, x, y);
                if (kernel == ReliefKernel.Cubic) return Cubic(left, top, x, y);
                // One separable [1 2 1] / 4 pass about the sample point, standing in for a
                // pre-filtered grid without rewriting the installed cache.
                float sum = 0;
                for (int j = -1; j <= 1; j++) {
                    int near = Math.Clamp(top + j, 0, Height - 1);
                    for (int i = -1; i <= 1; i++) {
                        int column = left + i;
                        if (column < 0) column += Width;
                        sum += Weights1D(i) * Weights1D(j) * Blend(column, near, x, y);
                    }
                }
                return sum / 16f;
            }

            private static float Weights1D(int offset) => offset == 0 ? 2 : 1;

            private float Blend(int left, int top, float x, float y) {
                int right = (left + 1) % Width;
                int wrapped = (left + Width) % Width;
                int bottom = Math.Min(top + 1, Height - 1);
                if (tiles != null) {
                    float a = tiles.HeightAt(wrapped, top) * (1 - x) + tiles.HeightAt(right, top) * x;
                    float b = tiles.HeightAt(wrapped, bottom) * (1 - x) + tiles.HeightAt(right, bottom) * x;
                    return a * (1 - y) + b * y;
                }
                float above = heights[top * Width + wrapped] * (1 - x) + heights[top * Width + right] * x;
                float below = heights[bottom * Width + wrapped] * (1 - x) + heights[bottom * Width + right] * x;
                return above * (1 - y) + below * y;
            }

            /// <summary>Catmull-Rom sample: continuous first derivative across every cell edge.</summary>
            private float Cubic(int left, int top, float x, float y) {
                Span<float> wx = stackalloc float[4], wy = stackalloc float[4];
                CubicWeights(x, wx);
                CubicWeights(y, wy);
                float sum = 0;
                for (int j = 0; j < 4; j++)
                    for (int i = 0; i < 4; i++)
                        sum += wx[i] * wy[j] * Node(left - 1 + i, top - 1 + j);
                return sum;
            }

            private static void CubicWeights(float t, Span<float> weights) {
                float t2 = t * t, t3 = t2 * t;
                weights[0] = .5f * (-t + 2 * t2 - t3);
                weights[1] = .5f * (2 - 5 * t2 + 3 * t3);
                weights[2] = .5f * (t + 4 * t2 - 3 * t3);
                weights[3] = .5f * (-t2 + t3);
            }

            private float Node(int column, int row) {
                int wrapped = ((column % Width) + Width) % Width;
                int clamped = Math.Clamp(row, 0, Height - 1);
                return tiles != null ? tiles.HeightAt(wrapped, clamped) : heights[clamped * Width + wrapped];
            }

            /// <summary>Central-difference east and north slopes, clamped for the shading model.</summary>
            internal Vector2 Slopes(float u, float v, float latitude) => Slopes(u, v, latitude, ReliefKernel.Legacy);

            internal Vector2 Slopes(float u, float v, float latitude, ReliefKernel kernel) {
                float half = .5f / Width;
                float parallel = MathF.Max(.05f, MathF.Cos(latitude));
                float east = (SampleKm(u + half, v, kernel) - SampleKm(u - half, v, kernel)) / (CellKm * parallel);
                float northHalf = .5f / Height;
                float north = (SampleKm(u, v - northHalf, kernel) - SampleKm(u, v + northHalf, kernel)) / CellKm;
                return new(Math.Clamp(east, -.75f, .75f), Math.Clamp(north, -.75f, .75f));
            }
        }

        private static HeightGrid Load() {
            try {
                if (LunarAtlasAssets.Selected(true) is { } asset)
                    return asset.Tiled
                        ? LunarRasterCache.ReadPreview(asset.Path, stream =>
                            ReadZlib(stream, asset.Cache, asset.Width / 4, !asset.Derived))
                        : ReadZlibGrid(asset.Path, asset.Width);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) {
                Logger.Error("Unphased could not load the selected lunar elevation cache.", ex);
            }
            using var embedded = typeof(LunarElevation).Assembly
                .GetManifestResourceStream("LunarAtlas.Elevation.zlib")
                ?? throw new InvalidDataException("Missing embedded lunar atlas asset LunarAtlas.Elevation.zlib.");
            return ReadZlib(embedded, "embedded elevation grid", 1024);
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

        internal static HeightGrid ReadZlibGrid(string path, int width = 0) {
            using var file = File.OpenRead(path);
            return ReadZlib(file, path, width);
        }

        private static HeightGrid ReadZlib(Stream stream, string name, int width, bool smoothPreview = true) {
            using var compressed = new ZLibStream(stream, CompressionMode.Decompress);
            float[] heights;
            if (width > 0) {
                heights = new float[width * (width / 2)];
                var row = new byte[width * 2];
                for (int y = 0; y < width / 2; y++) {
                    compressed.ReadExactly(row);
                    Decode(row, heights.AsSpan(y * width, width));
                }
                if (compressed.ReadByte() != -1)
                    throw new InvalidDataException($"Lunar elevation grid {name} has an unexpected length.");
            } else {
                using var data = new MemoryStream();
                compressed.CopyTo(data);
                int length = checked((int)data.Length);
                width = (int)Math.Round(Math.Sqrt(length));
                if (width < 2 || width * (width / 2) * 2 != length)
                    throw new InvalidDataException($"Lunar elevation grid {name} has an unexpected shape.");
                heights = new float[length / 2];
                Decode(data.GetBuffer().AsSpan(0, length), heights);
            }

            // Decimating the overview averages four cells together, which leaves a blocky grid
            // unless the field is eased first. A derived cache is already eased once on purpose,
            // and easing it again would blur the very thing it exists to be compared against.
            if (smoothPreview && width >= 2048) {
                var above = new float[width];
                var center = new float[width];
                var below = new float[width];
                Smooth(heights, width, above, center, below);
                Smooth(heights, width, above, center, below);
            }
            return new HeightGrid(heights, width, width / 2);
        }

        private static void Decode(ReadOnlySpan<byte> source, Span<float> destination) {
            for (int i = 0; i < destination.Length; i++)
                destination[i] = (source[2 * i] | source[2 * i + 1] << 8) * .0005f;
        }

        private static void Smooth(float[] heights, int width, float[] above, float[] center, float[] below) {
            int lastRow = width / 2 - 1;
            void Horizontal(int y, float[] output) {
                int row = y * width;
                for (int x = 0; x < width; x++) {
                    int left = x == 0 ? width - 1 : x - 1;
                    int right = x + 1 == width ? 0 : x + 1;
                    output[x] = (heights[row + left] + 2 * heights[row + x] + heights[row + right]) / 4;
                }
            }
            Horizontal(0, center);
            Array.Copy(center, above, width);
            for (int y = 0; y <= lastRow; y++) {
                if (y < lastRow) Horizontal(y + 1, below);
                else Array.Copy(center, below, width);
                for (int x = 0; x < width; x++)
                    heights[y * width + x] = (above[x] + 2 * center[x] + below[x]) / 4;
                (above, center, below) = (center, below, above);
            }
        }
    }
}
