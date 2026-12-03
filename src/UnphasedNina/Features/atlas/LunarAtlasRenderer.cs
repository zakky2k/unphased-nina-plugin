// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    internal static class LunarAtlasRenderer {
        internal const int FrameSize = 1536;
        // The photo texture every install carries offline. The panel never samples more than FrameSize
        // across the disc and a whole-disc print needs about 2.2k, so this map already holds more than
        // those paths use; the 8K and 16K mosaics are opt-in downloads in the atlas options.
        internal const int BundledColorWidth = 4096;
        private const float Tau = 2 * MathF.PI;
        private const float RadiansToDegrees = 180f / MathF.PI;
        private static readonly object ColorGate = new();
        private static PhotoTexture? color;
        private static readonly byte[] IdentityLut = BuildLut(1, 0);

        // Measured on the installed caches, the raw high byte of the 2025 16-bit samples sits far
        // above the 2019 mosaic: luminance median 190 against 158, darkest 1% 122 against 70 and
        // brightest 1% 233 against 205. This affine maps the 2025 percentiles back onto the 2019
        // reference so both installed photos match in brightness without re-downloading anything.
        internal static readonly byte[] Bright16BitTone = BuildLut(1.216f, -78.4f);

        private static byte[] ContrastLut(double amount) => amount == 1 ? IdentityLut : BuildLut((float)Math.Clamp(amount, .5, 1.5),
                127.5f * (1 - (float)Math.Clamp(amount, .5, 1.5)));

        private static byte[] BuildLut(float scale, float offset) {
            var lut = new byte[256];
            for (int value = 0; value < 256; value++)
                lut[value] = (byte)Math.Clamp(MathF.Round(value * scale + offset), 0, 255);
            return lut;
        }

        private static byte[] Combine(byte[] outer, byte[]? inner) {
            if (inner == null) return outer;
            var combined = new byte[256];
            for (int value = 0; value < 256; value++) combined[value] = outer[inner[value]];
            return combined;
        }

        internal static void InvalidateColor() {
            lock (ColorGate) color = null;
            LunarGpuPhoto.InvalidateSourceFiles();
        }

        private static PhotoTexture Color() {
            lock (ColorGate) {
                if (color != null) return color;
                var detailed = LunarAtlasAssets.HighColor();
                if (detailed != null) return color = detailed;
                using var embedded = Open("LunarAtlas.Color.jpg");
                return color = LoadColor(embedded, BundledColorWidth);
            }
        }

        internal static BitmapSource Render(LunarAtlasGeometry geometry, bool horizonUp, CancellationToken token,
            bool nightVision = false, PhotoTexture source = null) =>
            Render(new LunarProjection(geometry, horizonUp), new Rect(-1, -1, 2, 2), FrameSize, FrameSize,
                token, nightVision, source);

        internal static BitmapSource Render(LunarProjection projection, Rect bounds, int width, int height,
            CancellationToken token, bool nightVision = false, PhotoTexture source = null, double contrast = 1,
            bool detail = false, LunarPolarPhoto polarPhoto = null, ILunarRegionalPhoto regionalPhoto = null,
            LunarWacPhoto wacPhoto = null, bool daySideDetail = false, bool gpuPhoto = false) =>
            RenderPhoto(projection, bounds, width, height, token, nightVision, source, null, detail, contrast,
                polarPhoto: polarPhoto, regionalPhoto: regionalPhoto, wacPhoto: wacPhoto, daySideDetail: daySideDetail,
                gpuPhoto: gpuPhoto).Unlit;

        internal static PhotoFrame RenderWithSlopeLighting(LunarProjection projection, Rect bounds, int width,
            int height, CancellationToken token, bool nightVision, bool detail = false, double contrast = 1,
            ReliefKernel relief = ReliefKernel.Legacy, LunarPolarPhoto polarPhoto = null,
            byte[] polarContribution = null, ILunarRegionalPhoto regionalPhoto = null, LunarWacPhoto wacPhoto = null,
            bool daySideDetail = false, bool gpuRelief = false, bool gpuPhoto = false) {
            if (daySideDetail && !projection.MayContainDaylight(bounds))
                return RenderPhoto(projection, bounds, width, height, token, nightVision, null, null, contrast: contrast);
            var lightingGains = gpuRelief && detail && daySideDetail && !projection.IsGlobe && relief == ReliefKernel.Legacy
                ? LunarGpuRelief.TryRenderSlopes(projection, bounds, width, height, token) : null;
            if (lightingGains != null)
                return RenderPhoto(projection, bounds, width, height, token, nightVision, null, null,
                    detail, contrast, relief, polarPhoto, polarContribution, regionalPhoto, wacPhoto, daySideDetail, lightingGains, gpuPhoto);
            using var terrain = detail
                ? LunarElevation.OpenDetail(Math.Min(bounds.Width / width, bounds.Height / height))
                : null;
            using var caps = terrain == null ? null : LunarPolarTerrain.TryOpen(LunarAtlasAssets.SelectedPolar());
            return RenderPhoto(projection, bounds, width, height, token, nightVision, null,
                terrain == null ? LunarElevation.Current : LunarElevation.DetailGrid(terrain, caps),
                detail, contrast, relief, polarPhoto, polarContribution, regionalPhoto, wacPhoto, daySideDetail, gpuPhoto: gpuPhoto);
        }

        internal static PhotoFrame RenderPhoto(LunarProjection projection, Rect bounds, int width, int height,
            CancellationToken token, bool nightVision, PhotoTexture source, LunarElevation.HeightGrid grid,
            bool detail = false, double contrast = 1, ReliefKernel relief = ReliefKernel.Legacy,
            LunarPolarPhoto polarPhoto = null, byte[] polarContribution = null, ILunarRegionalPhoto regionalPhoto = null,
            LunarWacPhoto wacPhoto = null, bool daySideDetail = false, uint[] lightingGains = null, bool gpuPhoto = false) {
            token.ThrowIfCancellationRequested();
            daySideDetail &= !projection.IsGlobe;
            if (daySideDetail && !projection.MayContainDaylight(bounds)) {
                detail = false;
                polarPhoto = null;
                regionalPhoto = null;
                wacPhoto = null;
                daySideDetail = false;
            }
            var texture = source ?? Color();
            var tone = Combine(ContrastLut(contrast), texture.Tone);
            // The overview already contains enough samples until the projection can show
            // more detail than its equatorial texel spacing.
            var asset = detail && Math.Min(bounds.Width / width, bounds.Height / height) < Tau / texture.Width
                ? texture.DetailAsset : null;
            var sun = projection.Geometry.Sun;
            float dx = (float)(bounds.Width / width), dy = (float)(bounds.Height / height);
            int regionalReduction = regionalPhoto?.RegionalReduction(Math.Max(dx, dy)) ?? 1;
            // Use the base mosaic for overview renders, where reading fine tiles would dominate the frame.
            if (!detail || Math.Max(dx, dy) * RadiansToDegrees > 2.0 / 152) wacPhoto = null;
            var projected = detail && gpuPhoto && polarContribution == null
                ? LunarGpuPhoto.TryRender(projection, bounds, width, height, texture, asset, tone, wacPhoto,
                    polarPhoto, regionalPhoto, regionalReduction, daySideDetail, nightVision, token)
                : null;
            if (projected != null && grid == null)
                return new(Freeze(projected), lightingGains == null ? null : Freeze(ApplyLighting(projected, lightingGains, width, token)));

            using var tiles = projected != null || asset == null ? null : new LunarRasterCache.Reader(asset.Path, asset.Width, asset.Height, false);
            var pixels = new byte[width * height * 4];
            if (projected != null) Buffer.BlockCopy(projected, 0, pixels, 0, pixels.Length);
            var lit = grid == null && lightingGains == null ? null : new byte[pixels.Length];
            float left = (float)bounds.Left, top = (float)bounds.Top;
            float pixelRadius = 1 / Math.Max(dx, dy);
            for (int y = 0; y < height; y++) {
                token.ThrowIfCancellationRequested();
                float sy = top + (y + .5f) * dy;
                if (Math.Abs(sy) >= 1) continue;
                float half = MathF.Sqrt(1 - sy * sy);
                int start = Math.Max(0, (int)((-half - left) / dx));
                int end = Math.Min(width, (int)((half - left) / dx) + 1);
                for (int x = start; x < end; x++) {
                    float sx = left + (x + .5f) * dx;
                    if (!projection.TryNormalAt(sx, sy, out var normal, out float emission)) continue;
                    int index = (y * width + x) * 4;
                    float longitude = MathF.Atan2(normal.Y, normal.X);
                    float latitude = MathF.Asin(Math.Clamp(normal.Z, -1, 1));
                    float u = .5f + longitude / Tau;
                    float v = .5f - latitude / MathF.PI;
                    float incidence = daySideDetail || lit != null ? Vector3.Dot(normal, sun) : 0;
                    float dayWeight = !daySideDetail || incidence >= LunarShadowRelief.TerminatorBlendLimit ? 1
                        : incidence <= 0 ? 0 : LunarShadowRelief.SmoothStep(incidence / LunarShadowRelief.TerminatorBlendLimit);
                    if (projected == null) {
                        pixels[index + 3] = (byte)Math.Clamp((1 - MathF.Sqrt(sx * sx + sy * sy)) * pixelRadius * 255 + 128, 0, 255);
                        float alphaFactor = pixels[index + 3] / 255f;
                        if (dayWeight <= 0) {
                            SampleColor(texture, u, v, alphaFactor, pixels, index, tone);
                        } else if (polarPhoto == null && regionalPhoto == null && wacPhoto == null) {
                            if (tiles == null) SampleColor(texture, u, v, alphaFactor, pixels, index, tone);
                            else SampleColor(tiles, u, v, alphaFactor, pixels, index, tone);
                        } else {
                            double latitudeDegrees = latitude * RadiansToDegrees, longitudeDegrees = longitude * RadiansToDegrees;
                            float red = 0, green = 0, blue = 0, weight = 0;
                            bool useRegion = regionalPhoto != null && regionalPhoto.TrySample(latitudeDegrees,
                                longitudeDegrees, out red, out green, out blue, out weight, regionalReduction);
                            if (!useRegion && wacPhoto != null)
                                useRegion = wacPhoto.TrySample(latitudeDegrees, longitudeDegrees, out red, out green, out blue, out weight);
                            if (!useRegion && polarPhoto != null)
                                polarPhoto.TrySample(latitudeDegrees, longitudeDegrees, out red, out green, out blue, out weight);
                            if (weight >= 1) {
                                pixels[index] = (byte)(tone[(byte)blue] * alphaFactor);
                                pixels[index + 1] = (byte)(tone[(byte)green] * alphaFactor);
                                pixels[index + 2] = (byte)(tone[(byte)red] * alphaFactor);
                            } else {
                                var sample = (Red: red, Green: green, Blue: blue, Weight: weight);
                                if (tiles == null) SampleOverlayColor(texture, u, v, sample, alphaFactor, pixels, index, tone);
                                else SampleOverlayColor(tiles, u, v, sample, alphaFactor, pixels, index, tone);
                            }
                            if (polarContribution != null) {
                                byte mark = (byte)Math.Clamp((int)MathF.Ceiling(weight * dayWeight * 255), 0, 255);
                                polarContribution[index] = polarContribution[index + 1] = polarContribution[index + 2] = mark;
                                polarContribution[index + 3] = 255;
                            }
                        }
                        if (dayWeight > 0 && dayWeight < 1 && (tiles != null || polarPhoto != null || regionalPhoto != null || wacPhoto != null)) {
                            byte b = pixels[index], g = pixels[index + 1], r = pixels[index + 2];
                            SampleColor(texture, u, v, alphaFactor, pixels, index, tone);
                            pixels[index] = Blend(pixels[index], b, dayWeight);
                            pixels[index + 1] = Blend(pixels[index + 1], g, dayWeight);
                            pixels[index + 2] = Blend(pixels[index + 2], r, dayWeight);
                        }
                        if (nightVision) {
                            float luma = .0722f * pixels[index] + .7152f * pixels[index + 1] + .2126f * pixels[index + 2];
                            pixels[index] = pixels[index + 1] = 0;
                            pixels[index + 2] = (byte)(.7f * luma);
                        }
                    }
                    if (lit != null) {
                        if (dayWeight <= 0) {
                            pixels.AsSpan(index, 4).CopyTo(lit.AsSpan(index, 4));
                            continue;
                        }
                        float gain = 1;
                        if (lightingGains != null) {
                            gain = BitConverter.UInt32BitsToSingle(lightingGains[y * width + x]);
                        } else if (incidence > -LunarShadowRelief.TerminatorBlendLimit && emission > .06f) {
                            var east = new Vector3(-MathF.Sin(longitude), MathF.Cos(longitude), 0);
                            var north = Vector3.Cross(normal, east);
                            var slope = grid.Slopes(u, v, latitude, relief);
                            var terrain = Vector3.Normalize(normal - east * slope.X - north * slope.Y);
                            gain = SlopeLightingGain(incidence, Vector3.Dot(terrain, sun), emission);
                            if (incidence < 0)
                                gain = 1 + (gain - 1) * LunarShadowRelief.SmoothStep(1 + incidence / LunarShadowRelief.TerminatorBlendLimit);
                            if (daySideDetail) gain = 1 + (gain - 1) * dayWeight;
                        }
                        byte alpha = pixels[index + 3];
                        lit[index + 3] = alpha;
                        for (int channel = 0; channel < 3; channel++)
                            lit[index + channel] = (byte)Math.Clamp(MathF.Round(pixels[index + channel] * gain), 0, alpha);
                    }
                }
            }

            BitmapSource Freeze(Array data) {
                var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, data, width * 4);
                bitmap.Freeze();
                return bitmap;
            }
            return new(Freeze(pixels), lit == null ? null : Freeze(lit));

            static byte Blend(byte overview, byte detail, float weight) =>
                (byte)MathF.Round(overview + (detail - overview) * weight);
        }

        private static uint[] ApplyLighting(uint[] photo, uint[] gains, int width, CancellationToken token) {
            var lit = new uint[photo.Length];
            for (int row = 0; row < photo.Length; row += width) {
                token.ThrowIfCancellationRequested();
                for (int i = row; i < row + width; i++) {
                    uint pixel = photo[i], alpha = pixel >> 24;
                    float gain = BitConverter.UInt32BitsToSingle(gains[i]);
                    uint blue = (uint)Math.Clamp(MathF.Round((pixel & 255) * gain), 0, alpha);
                    uint green = (uint)Math.Clamp(MathF.Round((pixel >> 8 & 255) * gain), 0, alpha);
                    uint red = (uint)Math.Clamp(MathF.Round((pixel >> 16 & 255) * gain), 0, alpha);
                    lit[i] = alpha << 24 | red << 16 | green << 8 | blue;
                }
            }
            return lit;
        }

        internal static float SlopeLightingGain(float sphereIncidence, float terrainIncidence, float emission) {
            // Compare local reflectance with perfectly flat terrain at the same point.
            // Flat terrain has unit gain at every Sun angle, including near the terminator.
            float Reflectance(float incidence) {
                float sun = Math.Max(0, incidence);
                return 1.55f * sun / (sun + Math.Max(.025f, emission)) + .225f * sun;
            }
            const float floor = .12f;
            float gain = MathF.Sqrt((floor + Reflectance(terrainIncidence)) / (floor + Reflectance(sphereIncidence)));
            return 1 + (Math.Clamp(gain, .45f, 1.40f) - 1) * Math.Clamp((emission - .06f) * 5, 0, 1);
        }

        /// <summary>
        /// The mosaic sample and the polar map sample, mixed before the display transform so one
        /// contrast curve still applies to both. A zero weight leaves the mosaic-only arithmetic
        /// untouched, byte for byte, which is what lets an equatorial control render prove that an
        /// installed polar overlay costs nothing where it does not apply.
        /// </summary>
        private static void SampleOverlayColor(PhotoTexture texture, float u, float v,
            (float Red, float Green, float Blue, float Weight) overlay, float light, byte[] pixels, int index,
            byte[] tone) {
            GetSample(u, v, texture.Width, texture.Height, out int a, out int b, out int c, out int d, out float x, out float y);
            var values = texture.Color;
            for (int channel = 0; channel < 3; channel++) {
                float top = values[3 * a + channel] * (1 - x) + values[3 * b + channel] * x;
                float bottom = values[3 * c + channel] * (1 - x) + values[3 * d + channel] * x;
                float mosaic = top * (1 - y) + bottom * y;
                float detail = channel == 0 ? overlay.Blue : channel == 1 ? overlay.Green : overlay.Red;
                pixels[index + channel] = (byte)(tone[MixPolarColor(mosaic, detail, overlay.Weight)] * light);
            }
        }

        private static void SampleOverlayColor(LunarRasterCache.Reader tiles, float u, float v,
            (float Red, float Green, float Blue, float Weight) overlay, float light, byte[] pixels, int index,
            byte[] tone) {
            int width = tiles.Width;
            GetSample(u, v, width, tiles.Height, out int a, out int b, out int c, out int d, out float x, out float y);
            a = tiles.ColorAt(a % width, a / width);
            b = tiles.ColorAt(b % width, b / width);
            c = tiles.ColorAt(c % width, c / width);
            d = tiles.ColorAt(d % width, d / width);
            for (int channel = 0; channel < 3; channel++) {
                int shift = channel * 8;
                float top = (a >> shift & 255) * (1 - x) + (b >> shift & 255) * x;
                float bottom = (c >> shift & 255) * (1 - x) + (d >> shift & 255) * x;
                float mosaic = top * (1 - y) + bottom * y;
                float detail = channel == 0 ? overlay.Blue : channel == 1 ? overlay.Green : overlay.Red;
                pixels[index + channel] = (byte)(tone[MixPolarColor(mosaic, detail, overlay.Weight)] * light);
            }
        }

        private static byte MixPolarColor(float mosaic, float polar, float weight) {
            if (weight <= 0) return (byte)mosaic;
            if (weight >= 1) return (byte)polar;
            static float Linear(float sample) {
                float s = sample / 255;
                return s <= .04045f ? s / 12.92f : MathF.Pow((s + .055f) / 1.055f, 2.4f);
            }
            float value = Linear(mosaic) * (1 - weight) + Linear(polar) * weight;
            float srgb = value <= .0031308f ? 12.92f * value : 1.055f * MathF.Pow(value, 1 / 2.4f) - .055f;
            return (byte)Math.Clamp(srgb * 255, 0, 255);
        }

        private static void SampleColor(PhotoTexture texture, float u, float v, float light, byte[] pixels, int index,
            byte[] tone) {
            GetSample(u, v, texture.Width, texture.Height, out int a, out int b, out int c, out int d, out float x, out float y);
            for (int channel = 0; channel < 3; channel++) {
                var values = texture.Color;
                float top = values[3 * a + channel] * (1 - x) + values[3 * b + channel] * x;
                float bottom = values[3 * c + channel] * (1 - x) + values[3 * d + channel] * x;
                pixels[index + channel] = (byte)(tone[(byte)(top * (1 - y) + bottom * y)] * light);
            }
        }

        private static void GetSample(float u, float v, int width, int height,
            out int a, out int b, out int c, out int d, out float x, out float y) {
            float col = u * width - .5f;
            float row = Math.Clamp(v * height - .5f, 0, height - 1);
            int left = (int)MathF.Floor(col);
            int top = (int)row;
            x = col - left;
            y = row - top;
            int right = (left + 1) % width;
            left = (left + width) % width;
            int next = Math.Min(top + 1, height - 1) * width;
            a = top * width + left;
            b = top * width + right;
            c = next + left;
            d = next + right;
        }

        private static void SampleColor(LunarRasterCache.Reader tiles, float u, float v, float light, byte[] pixels,
            int index, byte[] tone) {
            int width = tiles.Width;
            GetSample(u, v, width, tiles.Height, out int a, out int b, out int c, out int d, out float x, out float y);
            a = tiles.ColorAt(a % width, a / width);
            b = tiles.ColorAt(b % width, b / width);
            c = tiles.ColorAt(c % width, c / width);
            d = tiles.ColorAt(d % width, d / width);
            for (int channel = 0; channel < 3; channel++) {
                int shift = channel * 8;
                float top = (a >> shift & 255) * (1 - x) + (b >> shift & 255) * x;
                float bottom = (c >> shift & 255) * (1 - x) + (d >> shift & 255) * x;
                pixels[index + channel] = (byte)(tone[(byte)(top * (1 - y) + bottom * y)] * light);
            }
        }

        internal static PhotoTexture LoadColor(Stream stream, int expectedWidth = 8192) {
            var source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (source.PixelWidth != expectedWidth || source.PixelHeight != expectedWidth / 2)
                throw new InvalidDataException("Unexpected lunar texture size.");
            var color = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
            int stride = color.PixelWidth * 3;
            var pixels = new byte[stride * color.PixelHeight];
            color.CopyPixels(pixels, stride, 0);
            return new(pixels, color.PixelWidth, color.PixelHeight);
        }

        private static Stream Open(string name) => typeof(LunarAtlasRenderer).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"Missing embedded lunar atlas asset {name}.");

        internal sealed record PhotoTexture(byte[] Color, int Width, int Height) {
            private static long nextGpuId;
            internal long GpuId { get; } = Interlocked.Increment(ref nextGpuId);
            internal LunarAtlasAssets.NasaAsset? DetailAsset { get; init; }
            internal byte[]? Tone { get; init; }
        }
        internal readonly record struct PhotoFrame(BitmapSource Unlit, BitmapSource Lit);
    }
}
