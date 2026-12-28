// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Numerics;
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
        internal const int CompactGridVersion = 1;
        private const int CompactBlockRows = 128;
        private static readonly object Gate = new();
        private static HeightGrid? current;
        private static readonly Dictionary<string, HeightGrid> RecipeOverviews = new();

        internal static HeightGrid Current {
            get {
                lock (Gate) return current ??= Load();
            }
        }

        internal static void Invalidate() {
            lock (Gate) {
                var retired = current;
                current = null;
                RecipeOverviews.Clear();
                // The polar caps are two open tile caches, so dropping the grid has to close them;
                // the observer changes the selection or removes the files and the next Load opens
                // whatever is there now.
                retired?.DetachPolar();
            }
        }

        internal sealed class HeightGrid {
            private readonly float[] heights;
            private readonly LunarRasterCache.Reader? tiles;
            private readonly (HeightGrid Grid, float Weight)[] layers;

            // The LOLA polar caps, or null when no tier is selected or its caches would not open.
            // Assigned once, while the grid is still behind LunarElevation's lock, and read by the
            // shading pass on whatever worker thread a render runs on. (Plain rather than annotated:
            // this project builds with nullable disabled.)
            private LunarPolarTerrain polar;
            private float polarWeight = 1;
            private LunarArchiveRasterSet archiveTerrain;
            private float archiveWeight;

            internal int Width { get; }
            internal int Height { get; }
            internal float HighestKm { get; private set; }
            internal float CellKm => (float)LunarAtlasGeometry.RadiusKm * MathF.Tau / Width;
            internal ReadOnlySpan<float> OverviewSamples => heights;

            // Who owns the caps is the caller's business: Load attaches the pair it owns and Invalidate
            // disposes that pair when the grid is retired, while a deep-zoom grid borrows the pair a render
            // is already holding and never disposes it.
            internal void AttachPolar(LunarPolarTerrain terrain, float weight = 1) {
                polar = terrain;
                polarWeight = weight;
                // The ray-reach bound in the shadow pass works from this number, and over the poles the
                // coarse grid's own maximum is several kilometres below what the caps actually hold, so a
                // ray would be cut short before the ridge that shadows it.
                if (terrain != null) HighestKm = Math.Max(HighestKm, terrain.HighestKm);
            }

            internal void AttachArchiveTerrain(LunarArchiveRasterSet terrain, float weight) {
                archiveTerrain = terrain;
                archiveWeight = weight;
                HighestKm = Math.Max(HighestKm, terrain.HighestKm);
            }

            /// <summary>
            /// The ground spacing, in km, of the samples this grid can actually read along a ray heading
            /// `heading` (X east, Y north, unit length) at `latitude` radians. An equirectangular grid is
            /// one cell per degree of latitude but its columns close up by cos(latitude) toward the pole:
            /// on the 64 samples-per-degree map a ray running east at 85 degrees crosses a new column every
            /// 41 m while a ray running north crosses one every 474 m, so a single planet-wide march step
            /// either steps over east-west ridges or wastes samples on north-south ones. The caps hold
            /// their own spacing in polar stereographic, which is roughly uniform in every direction, so
            /// wherever a cap carries the terrain that spacing is what must not be stepped over.
            /// </summary>
            internal float NearStepKm(float latitude, Vector2 heading, float longitude = 0) {
                float parallel = MathF.Cos(latitude);
                if (parallel < 1e-3f) parallel = 1e-3f;
                float alongColumns = CellKm * parallel / MathF.Max(Math.Abs(heading.X), 1e-3f);
                float alongRows = CellKm / MathF.Max(Math.Abs(heading.Y), 1e-3f);
                float baseStep = Math.Min(alongColumns, alongRows);
                if (archiveTerrain != null)
                    baseStep = archiveTerrain.SpacingKm(latitude * 180 / MathF.PI, longitude * 180 / MathF.PI, baseStep);
                if (polar == null) return baseStep;
                float weight = LunarPolarTerrain.BlendWeight(latitude * 180f / MathF.PI) * polarWeight;
                if (weight >= 1f) return archiveTerrain == null ? polar.MapScaleKm : Math.Min(baseStep, polar.MapScaleKm);
                // Across the blend band either field may be holding the ridge, so the finer of the two
                // spacings is the one a march has to respect.
                return weight <= 0f ? baseStep : Math.Min(baseStep, polar.MapScaleKm);
            }

            internal void DetachPolar() {
                var retired = polar;
                polar = null;
                retired?.Dispose();
            }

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

            internal HeightGrid((HeightGrid Grid, float Weight)[] layers) {
                this.layers = layers;
                heights = Array.Empty<float>();
                Width = layers.Length == 0 ? 2 : layers.Max(layer => layer.Grid.Width);
                Height = layers.Length == 0 ? 2 : layers.Max(layer => layer.Grid.Height);
                HighestKm = layers.Length == 0 ? 0 : layers.Max(layer => layer.Grid.HighestKm);
            }

            /// <summary>Bilinear sample in kilometres; longitude wraps, latitude clamps.</summary>
            internal float SampleKm(float u, float v) => Sample(u, v, ReliefKernel.Legacy);

            internal float SampleKm(float u, float v, ReliefKernel kernel) => Sample(u, v, kernel);

            internal double RaySampleKm(float longitude, float latitude, ReliefKernel kernel) {
#if VULKAN_TERRAIN
                // Keep sub-cell offsets until after the grid origin has been subtracted.
                // Rounding absolute texture coordinates to float can flip a half-shadow.
                if (heights.Length > 0 && polar == null && archiveTerrain == null && kernel == ReliefKernel.Legacy) {
                    // Atan2 returns ±MathF.PI on the seam. Both signs denote the
                    // same point midway between the first and last column.
                    double col = Math.Abs(longitude) == MathF.PI ? -.5 : (.5 + longitude / Math.Tau) * Width - .5;
                    double row = Math.Clamp((.5 - latitude / Math.PI) * Height - .5, 0, Height - 1);
                    int left = (int)Math.Floor(col), top = (int)row;
                    double x = col - left;
                    if (left < 0) left += Width;
                    int right = left + 1 == Width ? 0 : left + 1;
                    int above = top * Width, below = Math.Min(top + 1, Height - 1) * Width;
                    return double.Lerp(
                        double.Lerp(heights[above + left], heights[above + right], x),
                        double.Lerp(heights[below + left], heights[below + right], x), row - top);
                }
#endif
                return Sample(.5f + longitude / MathF.Tau, .5f - latitude / MathF.PI, kernel);
            }

            private float Sample(float u, float v, ReliefKernel kernel) {
                float baseKm = BaseSample(u, v, kernel);
                float latitude = (0.5f - v) * 180f;
                if (polar != null) {
                    float weight = LunarPolarTerrain.BlendWeight(latitude) * polarWeight;
                    if (weight > 0f) baseKm = baseKm * (1 - weight) + polar.SampleKm(u, v) * weight;
                }
                return archiveTerrain?.Terrain(latitude, (u - .5f) * 360f, baseKm, archiveWeight) ?? baseKm;
            }

            /// <summary>The coarse equirectangular grid on its own, exactly as before the caps existed.</summary>
            private float BaseSample(float u, float v, ReliefKernel kernel) {
                if (layers != null) {
                    float height = 0;
                    foreach (var layer in layers) height += layer.Grid.BaseSample(u, v, kernel) * layer.Weight;
                    return height;
                }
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
                // The coarse grid's east term divides by a clamped cosine, which is the only way a
                // 12 km cell can speak of longitude at 88 degrees. The cap measures the same slope
                // over a hundred metres of ground instead, so the two vectors are mixed before the
                // shading model's clamp rather than switched, and no circle of hard terrain appears.
                if (polar != null) {
                    float weight = LunarPolarTerrain.BlendWeight((0.5f - v) * 180f) * polarWeight;
                    if (weight > 0f) {
                        var cap = polar.Slopes(u, v);
                        east = east * (1 - weight) + cap.X * weight;
                        north = north * (1 - weight) + cap.Y * weight;
                    }
                }
                return new(Math.Clamp(east, -.75f, .75f), Math.Clamp(north, -.75f, .75f));
            }
        }

        private static HeightGrid Load() {
            var grid = BaseGrid();
            // The caps are chosen independently of the base map, and opening them once here is what
            // keeps the sampling path free of file work: a tier that is not installed, or a cache that
            // will not open, simply leaves the grid with no polar terrain.
            grid.AttachPolar(LunarPolarTerrain.TryOpen(LunarAtlasAssets.SelectedPolar()));
            return grid;
        }

        private static HeightGrid BaseGrid() {
            try {
                if (LunarAtlasAssets.Selected(true) is { } asset)
                    return asset.Tiled
                        ? LunarRasterCache.ReadPreview(asset.Path, stream =>
                            ReadZlib(stream, asset.Cache, asset.Width / 4))
                        : ReadZlibGrid(asset.Path, asset.Width);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) {
                LunarRasterDiagnostics.Error("Unphased could not load the selected lunar elevation cache.", ex);
            }
            // A level sphere keeps the geometric terminator available without terrain data.
            return new HeightGrid(new float[8], 4, 2);
        }

        /// <summary>
        /// A deep-zoom grid over a finer tile cache, reading through caps the caller owns. This is where a
        /// 120 m cap earns its keep: at that zoom the base grid's samples are hundreds of metres apart along
        /// a meridian and a kilometre or more apart in longitude, so a polar view without the caps stays as
        /// soft as the overview. The caps are borrowed, not owned: the render closes them when it returns,
        /// and Invalidate only ever disposes the pair the static grid owns, so a menu change in the middle
        /// of a render cannot pull the pair out from under it.
        /// </summary>
        internal static HeightGrid DetailGrid(LunarRasterCache.Reader tiles, LunarPolarTerrain caps) {
            var grid = new HeightGrid(tiles);
            grid.AttachPolar(caps);
            return grid;
        }

        internal static LunarRasterCache.Reader? OpenDetail(double projectedPixelSize) {
            if (projectedPixelSize >= Math.Tau / LunarAtlasAssets.ElevationWidth) return null;
            try {
                return LunarAtlasAssets.Selected(true) is { Tiled: true } asset
                    ? new LunarRasterCache.Reader(asset.Path, asset.Width, asset.Height, true)
                    : null;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) {
                LunarRasterDiagnostics.Error("Unphased could not open the selected lunar elevation tiles.", ex);
                return null;
            }
        }

        internal sealed class RenderTerrain : IDisposable {
            private readonly List<IDisposable> opened = new();
            internal HeightGrid Grid { get; private set; }

            internal RenderTerrain(double zoom, double pixelSize, bool detail) {
                try {
                    if (LunarLayerRecipe.Active is { } recipe) {
                        var layers = LunarLayerRecipe.Layers(recipe.Terrain, LunarAtlasAssets.ElevationOptions, zoom);
                        Grid = new HeightGrid(layers.Select(layer => (Open(layer.Asset), layer.Weight)).ToArray());
                        if (recipe.UsesSphericalTerrain) return;
                        float capWeight = recipe.Polar.Weight(zoom);
                        if (capWeight > 0) AttachCaps(capWeight);
                        float archiveWeight = recipe.ArchiveTerrain.Weight(zoom);
                        if (archiveWeight > 0 && recipe.ArchiveLayers?.Any(LunarArchiveRasterSet.IsTerrain) == true) {
                            var archive = new LunarArchiveRasterSet(recipe.ArchiveLayers, photo: false);
                            opened.Add(archive);
                            Grid.AttachArchiveTerrain(archive, archiveWeight);
                        }
                    } else if (detail && OpenDetail(pixelSize) is { } reader) {
                        opened.Add(reader);
                        Grid = new HeightGrid(reader);
                        AttachCaps(1);
                    } else Grid = Current;
                } catch {
                    Dispose();
                    throw;
                }

                HeightGrid Open(LunarAtlasAssets.NasaAsset asset) {
                    if (detail && asset.Tiled && pixelSize < Math.Tau / (asset.Width / 4)) {
                        var reader = new LunarRasterCache.Reader(asset.Path, asset.Width, asset.Height, true);
                        opened.Add(reader);
                        return new HeightGrid(reader);
                    }
                    return ReadRecipeOverview(asset);
                }

                void AttachCaps(float weight) {
                    if (LunarPolarTerrain.TryOpen(LunarAtlasAssets.SelectedPolar()) is { } caps) {
                        opened.Add(caps);
                        Grid.AttachPolar(caps, weight);
                    }
                }
            }

            public void Dispose() {
                foreach (var item in opened) item.Dispose();
                opened.Clear();
            }
        }

        internal static HeightGrid ReadRecipeOverview(LunarAtlasAssets.NasaAsset asset) {
            lock (Gate) {
                if (!RecipeOverviews.TryGetValue(asset.Path, out var overview)) {
                    overview = asset.Tiled
                        ? LunarRasterCache.ReadPreview(asset.Path, stream => ReadZlib(stream, asset.Cache, asset.Width / 4))
                        : ReadZlibGrid(asset.Path, asset.Width);
                    RecipeOverviews.Add(asset.Path, overview);
                }
                return overview;
            }
        }

        internal static HeightGrid ReadZlibGrid(string path, int width = 0) {
            using var file = File.OpenRead(path);
            Span<byte> header = stackalloc byte[8];
            file.ReadExactly(header);
            if (header.SequenceEqual("UNPHDEM1"u8)) {
                if (width != 0 && width != LunarAtlasAssets.ElevationWidth)
                    throw new InvalidDataException($"Compact lunar elevation grid {path} requires the 16 ppd grid.");
                return ReadZlib(file, path, LunarAtlasAssets.ElevationWidth, compact: true);
            }
            file.Position = 0;
            return ReadZlib(file, path, width);
        }

        private static HeightGrid ReadZlib(Stream stream, string name, int width, bool compact = false) {
            using var compressed = new ZLibStream(stream, CompressionMode.Decompress);
            float[] heights;
            if (width > 0) {
                heights = new float[width * (width / 2)];
                if (compact) {
                    ReadCompactRows(compressed, heights, width);
                } else {
                    var row = new byte[width * 2];
                    for (int y = 0; y < width / 2; y++) {
                        compressed.ReadExactly(row);
                        Decode(row, heights.AsSpan(y * width, width));
                    }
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

            // Smooth the overview grid to soften blocky transitions between coarse elevation samples.
            if (width >= 2048) {
                var above = new float[width];
                var center = new float[width];
                var below = new float[width];
                Smooth(heights, width, above, center, below);
                Smooth(heights, width, above, center, below);
            }
            return new HeightGrid(heights, width, width / 2);
        }

        private static void ReadCompactRows(Stream stream, float[] heights, int width) {
            var bytes = new byte[width * CompactBlockRows * 2];
            for (int top = 0; top < width / 2; top += CompactBlockRows) {
                int rows = Math.Min(CompactBlockRows, width / 2 - top);
                int samples = rows * width;
                stream.ReadExactly(bytes.AsSpan(0, samples * 2));
                // Each block stores the low bytes first, then the high bytes.
                for (int row = 0; row < rows; row++) {
                    int height = 0, start = row * width;
                    for (int column = 0; column < width; column++) {
                        int index = start + column;
                        int delta = bytes[index] | bytes[samples + index] << 8;
                        height = (height + delta) & ushort.MaxValue;
                        heights[top * width + index] = height * .0005f;
                    }
                }
            }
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
