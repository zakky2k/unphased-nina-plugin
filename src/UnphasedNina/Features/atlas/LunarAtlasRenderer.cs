// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    internal static class LunarAtlasRenderer {
        internal const int FrameSize = 1536;
        private const int ElevationWidth = 1024;
        private const int ElevationHeight = 512;
        private const float Tau = 2 * MathF.PI;
        private static readonly Lazy<PhotoTexture> Color = new(() => {
            using var stream = Open("LunarAtlas.Color.jpg");
            return LoadColor(stream);
        });
        private static readonly Lazy<Vector2[]> Slopes = new(LoadSlopes);

        internal static BitmapSource Render(LunarAtlasGeometry geometry, bool horizonUp, CancellationToken token,
            bool relief = true, bool nightVision = false, PhotoTexture source = null) =>
            Render(new LunarProjection(geometry, horizonUp), new Rect(-1, -1, 2, 2), FrameSize, FrameSize,
                token, relief, nightVision, source);

        internal static BitmapSource Render(LunarProjection projection, Rect bounds, int width, int height,
            CancellationToken token, bool relief = true, bool nightVision = false, PhotoTexture source = null) {
            token.ThrowIfCancellationRequested();
            var texture = source ?? Color.Value;
            var slopes = relief ? Slopes.Value : null;
            var sun = projection.Geometry.Sun;
            var pixels = new byte[width * height * 4];
            float dx = (float)(bounds.Width / width), dy = (float)(bounds.Height / height);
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
                    pixels[index + 3] = (byte)Math.Clamp((1 - MathF.Sqrt(sx * sx + sy * sy)) * pixelRadius * 255 + 128, 0, 255);

                    float incidence = Vector3.Dot(normal, sun);
                    if (incidence < -.1f) continue;
                    float longitude = MathF.Atan2(normal.Y, normal.X);
                    float latitude = MathF.Asin(Math.Clamp(normal.Z, -1, 1));
                    float u = .5f + longitude / Tau;
                    float v = .5f - latitude / MathF.PI;
                    if (slopes != null) {
                        var gradient = SampleGradient(slopes, u, v);
                        var east = new Vector3(-MathF.Sin(longitude), MathF.Cos(longitude), 0);
                        var north = Vector3.Cross(normal, east);
                        var terrain = Vector3.Normalize(normal - east * gradient.X - north * gradient.Y);
                        float localIncidence = Vector3.Dot(terrain, sun);
                        // Blend slopes out in the outermost limb, where a spherical
                        // silhouette cannot represent terrain occlusion.
                        incidence += (localIncidence - incidence) * Math.Clamp((emission - .06f) * 5, 0, 1);
                    }
                    if (incidence <= 0) continue;
                    // A lunar surface is more backscattering than a Lambert sphere.
                    // Mix Lommel-Seeliger and cosine terms, then apply to sRGB color.
                    float light = MathF.Sqrt(Math.Clamp(
                        1.55f * incidence / (incidence + Math.Max(.025f, emission)) + .225f * incidence, 0, 1));
                    SampleColor(texture, u, v, light * pixels[index + 3] / 255, pixels, index);
                    if (nightVision) {
                        float luma = .0722f * pixels[index] + .7152f * pixels[index + 1] + .2126f * pixels[index + 2];
                        pixels[index] = pixels[index + 1] = 0;
                        pixels[index + 2] = (byte)(.7f * luma);
                    }
                }
            }

            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
            bitmap.Freeze();
            return bitmap;
        }

        private static void SampleColor(PhotoTexture texture, float u, float v, float light, byte[] pixels, int index) {
            GetSample(u, v, texture.Width, texture.Height, out int a, out int b, out int c, out int d, out float x, out float y);
            for (int channel = 0; channel < 3; channel++) {
                var values = texture.Color;
                float top = values[3 * a + channel] * (1 - x) + values[3 * b + channel] * x;
                float bottom = values[3 * c + channel] * (1 - x) + values[3 * d + channel] * x;
                pixels[index + channel] = (byte)((top * (1 - y) + bottom * y) * light);
            }
        }

        private static Vector2 SampleGradient(Vector2[] slopes, float u, float v) {
            GetSample(u, v, ElevationWidth, ElevationHeight, out int a, out int b, out int c, out int d, out float x, out float y);
            return Vector2.Lerp(Vector2.Lerp(slopes[a], slopes[b], x), Vector2.Lerp(slopes[c], slopes[d], x), y);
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

        private static Vector2[] LoadSlopes() {
            using var elevationStream = Open("LunarAtlas.Elevation.zlib");
            using var compressed = new ZLibStream(elevationStream, CompressionMode.Decompress);
            var heights = new byte[ElevationWidth * ElevationHeight * 2];
            compressed.ReadExactly(heights);
            // NASA stores heights in half-metres. The datum offset cancels in a gradient.
            float HeightAt(int x, int y) => BinaryPrimitives.ReadUInt16LittleEndian(
                heights.AsSpan((y * ElevationWidth + (x + ElevationWidth) % ElevationWidth) * 2, 2)) * .0005f;
            var slopes = new Vector2[ElevationWidth * ElevationHeight];
            float sampleKm = (float)LunarAtlasGeometry.RadiusKm * Tau / ElevationWidth;
            for (int y = 0; y < ElevationHeight; y++) {
                int above = Math.Max(0, y - 1), below = Math.Min(ElevationHeight - 1, y + 1);
                float parallel = MathF.Sin(MathF.PI * (y + .5f) / ElevationHeight);
                for (int x = 0; x < ElevationWidth; x++) {
                    float east = (HeightAt(x + 1, y) - HeightAt(x - 1, y)) / (2 * sampleKm * parallel);
                    float north = (HeightAt(x, above) - HeightAt(x, below)) / ((below - above) * sampleKm);
                    slopes[y * ElevationWidth + x] = new(Math.Clamp(east, -.75f, .75f), Math.Clamp(north, -.75f, .75f));
                }
            }
            return slopes;
        }

        private static Stream Open(string name) => typeof(LunarAtlasRenderer).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"Missing embedded lunar atlas asset {name}.");

        internal sealed record PhotoTexture(byte[] Color, int Width, int Height);
    }
}
