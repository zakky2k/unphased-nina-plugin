// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>A pinned, little-endian PDS raster with one label record before the image rows.</summary>
    internal sealed class LunarWacBand(LunarWacSource source, FileStream input) : IDisposable {
        internal LunarWacSource Source => source;
        private float[] rows = [];
        private int firstRow;

        internal void ReadRows(int first, int last) {
            firstRow = Math.Clamp(first, 0, source.Height - 1);
            int count = (Math.Clamp(last, 0, source.Height - 1) - firstRow + 1) * source.Width;
            if (rows.Length < count) rows = GC.AllocateUninitializedArray<float>(count);
            input.Position = ((long)firstRow + 1) * source.RowBytes;
            input.ReadExactly(MemoryMarshal.AsBytes(rows.AsSpan(0, count)));
        }

        internal float Sample(int x, int y) {
            float value = rows[(y - firstRow) * source.Width + x];
            return float.IsFinite(value) && BitConverter.SingleToUInt32Bits(value) < 0xff7ffffb ? value : float.NaN;
        }

        internal float Interpolate(double x, double y) {
            if (x < -.5 || x > source.Width - .5 || y < -.5 || y > source.Height - .5) return float.NaN;
            float col = (float)Math.Clamp(x, 0, source.Width - 1), row = (float)Math.Clamp(y, 0, source.Height - 1);
            int left = (int)col, top = (int)row;
            int right = Math.Min(left + 1, source.Width - 1), bottom = Math.Min(top + 1, source.Height - 1);
            float wx = col - left, wy = row - top;
            return (1 - wy) * ((1 - wx) * Sample(left, top) + wx * Sample(right, top))
                + wy * ((1 - wx) * Sample(left, bottom) + wx * Sample(right, bottom));
        }

        public void Dispose() => input.Dispose();
    }

    /// <summary>Replays the held-out registration and 5-pixel red high-pass from the WAC benchmark.</summary>
    internal static class LunarWacConverter {
        private const int Tile = LunarWacProduct.TileSize;
        private const int Halo = 2;
        private static readonly int[] Filter = [1, 4, 6, 4, 1];
        private static readonly double[] White = [.16614079726840397, .15366177844805243, .11936659139747799];
        private static readonly double[] Gain = [1.01291, 1.00442, 1.00949];

        internal static void Build(string output, LunarWacProduct product, IReadOnlyList<LunarWacBand> sources,
            LunarWacRecipe recipe, CancellationToken token, LunarWacBuildProfile profile = null) {
            bool detail = product.Pitch == 304;
            var coarse = product with { Pitch = 152 };
            double scale = product.Polar ? coarse.ScaleKm / product.ScaleKm : product.Pitch / 152d;
            double ToCoarse(double index) => product.Polar
                ? (index + .5 - product.Centre) / scale + coarse.Centre - .5
                : (index + .5) / scale - .5;
            int finePad = detail ? Halo + 1 + (int)Math.Ceiling(scale * MaximumShift(product, recipe)) : 0;
            int columns = (product.Width + Tile - 1) / Tile;
            var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };
            using var archive = new ZipArchive(File.Create(output), ZipArchiveMode.Create);
            for (int top = 0; top < product.Height; top += Tile) {
                token.ThrowIfCancellationRequested();
                long stage = profile == null ? 0 : Stopwatch.GetTimestamp();
                int height = Math.Min(Tile, product.Height - top);
                // Include one spare row at either end for rounding of the float interpolation coordinates.
                int first = (int)Math.Floor(ToCoarse(top)) - 1, last = (int)Math.Floor(ToCoarse(top + height - 1)) + 2;
                for (int i = 0; i < 3; i++) sources[i].ReadRows(first, last);
                if (detail) sources[3].ReadRows(top - finePad, top + height - 1 + finePad);
                if (profile != null) {
                    profile.ReadRowsTicks += Stopwatch.GetTimestamp() - stage;
                    stage = Stopwatch.GetTimestamp();
                }

                var tiles = new byte[columns][];
                Parallel.For(0, columns, options, col => {
                    long worker = profile == null ? 0 : Stopwatch.GetTimestamp();
                    int left = col * Tile, width = Math.Min(Tile, product.Width - left);
                    var modulation = detail ? DetailTile(product, recipe, sources[3], top, left, height, width, scale) : null;
                    byte[] pixels = new byte[height * width * 4];
                    for (int y = 0; y < height; y++) {
                        options.CancellationToken.ThrowIfCancellationRequested();
                        double sourceY = ToCoarse(top + y);
                        for (int x = 0; x < width; x++) {
                            double sourceX = ToCoarse(left + x);
                            float red = detail ? sources[0].Interpolate(sourceX, sourceY) : sources[0].Sample(left + x, top + y);
                            float green = detail ? sources[1].Interpolate(sourceX, sourceY) : sources[1].Sample(left + x, top + y);
                            float blue = detail ? sources[2].Interpolate(sourceX, sourceY) : sources[2].Sample(left + x, top + y);
                            if (!float.IsFinite(red) || !float.IsFinite(green) || !float.IsFinite(blue)) continue;
                            int pixel = y * width + x;
                            double brightness = modulation?[pixel] ?? 1;
                            pixels[4 * pixel] = Encode(blue, 2, brightness);
                            pixels[4 * pixel + 1] = Encode(green, 1, brightness);
                            pixels[4 * pixel + 2] = Encode(red, 0, brightness);
                            pixels[4 * pixel + 3] = 255;
                        }
                    }
                    if (profile != null) {
                        Interlocked.Add(ref profile.PixelWorkerTicks, Stopwatch.GetTimestamp() - worker);
                        worker = Stopwatch.GetTimestamp();
                    }
                    var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var png = new MemoryStream();
                    encoder.Save(png);
                    tiles[col] = png.ToArray();
                    if (profile != null)
                        Interlocked.Add(ref profile.EncodeWorkerTicks, Stopwatch.GetTimestamp() - worker);
                });
                if (profile != null) {
                    profile.TileBandTicks += Stopwatch.GetTimestamp() - stage;
                    stage = Stopwatch.GetTimestamp();
                }
                for (int col = 0; col < columns; col++) {
                    using var entry = archive.CreateEntry($"{col}-{top / Tile}", CompressionLevel.NoCompression).Open();
                    entry.Write(tiles[col]);
                }
                if (profile != null) profile.WriteArchiveTicks += Stopwatch.GetTimestamp() - stage;
            }
            using var manifest = archive.CreateEntry("manifest.json").Open();
            object geometry = product.Polar ? new {
                mapScaleKm = product.ScaleKm, north = product.North, centreColumn = product.Centre, centreRow = product.Centre,
                orientation = "identity", matrix = new { a = 1, b = 0, c = 0, d = 1 }
            } : new {
                westSampleCentre = product.West.Value + .5 / product.Pitch, northSampleCentre = product.NorthEdge - .5 / product.Pitch,
                pixelsPerDegree = product.Pitch
            };
            JsonSerializer.Serialize(manifest, new {
                format = LunarWacProduct.Format, key = product.Key, width = product.Width, height = product.Height, tileSize = Tile,
                geometry, coverageLatitudeDegrees = 60, blendFromDegrees = 60, blendToDegrees = 61,
                colourMatch = new { gains = new[] { 1, 1, 1 } },
                sources = sources.Select(band => new { productId = band.Source.Id, sha256 = band.Source.Hash, url = band.Source.Url }),
                registration = detail ? new { shift152 = recipe.Shift, rings = recipe.Rings } : null
            });
        }

        private static double MaximumShift(LunarWacProduct product, LunarWacRecipe recipe) => product.Polar
            ? recipe.Rings.Max(ring => Math.Max(ring.Coefficients.Sum(c => Math.Abs(c[0])), ring.Coefficients.Sum(c => Math.Abs(c[1]))))
            : recipe.Shift.Max(Math.Abs);

        private static float[] DetailTile(LunarWacProduct product, LunarWacRecipe recipe, LunarWacBand fine,
            int top, int left, int height, int width, double scale) {
            int stride = width + 2 * Halo, haloRows = height + 2 * Halo;
            var red = new float[stride * haloRows];
            var strength = new float[red.Length];
            for (int row = 0; row < haloRows; row++) {
                int y = top + row - Halo;
                for (int col = 0; col < stride; col++) {
                    int x = left + col - Halo;
                    var shift = product.Polar ? PolarShift(product, recipe.Rings, x, y)
                        : (X: recipe.Shift[0], Y: recipe.Shift[1], Weight: EdgeStrength(product, x, y));
                    red[row * stride + col] = fine.Interpolate(x + shift.X * scale, y + shift.Y * scale);
                    strength[row * stride + col] = shift.Weight;
                }
            }
            return HighPass(red, strength, height, width);
        }

        private static float EdgeStrength(LunarWacProduct product, int x, int y) {
            int edge = Math.Min(Math.Min(x, product.Width - 1 - x), Math.Min(y, product.Height - 1 - y));
            return Math.Clamp(edge / 32f, 0, 1);
        }

        private static (double X, double Y, float Weight) PolarShift(LunarWacProduct product, LunarWacRing[] rings, int x, int y) {
            double dx = x + .5 - product.Centre, dy = y + .5 - product.Centre;
            double radius = Math.Sqrt(dx * dx + dy * dy);
            double latitude = 90 - 2 * Math.Atan(radius * product.ScaleKm / (2 * LunarAtlasGeometry.RadiusKm)) * 180 / Math.PI;
            int upper = 1;
            while (upper < rings.Length - 1 && latitude > rings[upper].Latitude) upper++;
            var lower = rings[upper - 1];
            var higher = rings[upper];
            double part = Math.Clamp((latitude - lower.Latitude) / (higher.Latitude - lower.Latitude), 0, 1);
            double distance = Math.Min(Math.Abs(latitude - lower.Latitude), Math.Abs(latitude - higher.Latitude));
            double sine = radius == 0 ? 0 : dx / radius, cosine = radius == 0 ? 0 : (product.North ? dy : -dy) / radius;
            double Axis(int axis) => Coefficient(0, axis) + sine * Coefficient(1, axis) + cosine * Coefficient(2, axis);
            double Coefficient(int index, int axis) => lower.Coefficients[index][axis]
                + (higher.Coefficients[index][axis] - lower.Coefficients[index][axis]) * part;
            return (Axis(0), Axis(1), (float)Math.Clamp((2.5 - distance) / 1.5, 0, 1));
        }

        private static float[] HighPass(float[] red, float[] strength, int height, int width) {
            int stride = width + 2 * Halo, haloRows = height + 2 * Halo;
            var horizontal = new float[haloRows * width];
            var support = new byte[horizontal.Length];
            for (int row = 0; row < haloRows; row++) {
                for (int col = 0; col < width; col++) {
                    int at = row * width + col;
                    for (int i = 0; i < Filter.Length; i++) {
                        float value = red[row * stride + col + i];
                        if (!float.IsFinite(value)) continue;
                        horizontal[at] += value * Filter[i];
                        support[at] += (byte)Filter[i];
                    }
                }
            }
            var result = new float[height * width];
            for (int row = 0; row < height; row++) {
                for (int col = 0; col < width; col++) {
                    int at = row * width + col, centre = (row + Halo) * stride + col + Halo;
                    result[at] = 1;
                    if (strength[centre] == 0 || !float.IsFinite(red[centre])) continue;
                    float total = 0;
                    int valid = 0;
                    for (int i = 0; i < Filter.Length; i++) {
                        total += horizontal[at + i * width] * Filter[i];
                        valid += support[at + i * width] * Filter[i];
                    }
                    if (valid < 224) continue;
                    double ratio = Math.Pow(Math.Max(red[centre], .001f) / Math.Max(total / valid, .001f), 1 / 2.2);
                    result[at] += (float)((Math.Clamp(ratio, .85, 1.15) - 1) * strength[centre]);
                }
            }
            return result;
        }

        private static byte Encode(float value, int channel, double brightness) {
            double linear = Math.Max(0, value) / White[channel];
            double srgb = linear <= .0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - .055;
            return (byte)Math.Clamp(Math.Round(255 * srgb * Gain[channel] * brightness), 0, 255);
        }
    }
}
