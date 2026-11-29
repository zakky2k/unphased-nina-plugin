// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// Ray-marched shadow relief for the vector atlas. For every disk pixel the bundled
    /// 1024x512 elevation grid is marched sunward along the surface; a pixel is shadowed when
    /// terrain between it and the Sun rises above the sight line. The result is one translucent
    /// darkening bitmap (premultipled Pbgra32 over the unit disk) drawn beneath the vector
    /// overlays, so it adapts to any Sun angle and horizon orientation instead of only marking
    /// the terminator band. The grid datum offset cancels because heights compare to the local
    /// pixel, so no vertical bias correction is needed.
    /// </summary>
    internal static class LunarShadowRelief {
        private const int ElevationWidth = 1024, ElevationHeight = 512;
        // One DEM cell per ray step (about 17 km); shadows are sought up to the reach of the
        // tallest relief, and no further than 210 km where the march stops paying off.
        private const float Step = MathF.PI / 720, MaxReach = .12f, TallestReliefKm = 9.5f;
        private const float ToleranceKm = .08f;

        private static readonly Lazy<float[]> Heights = new(LoadHeights);

        internal static BitmapSource Render(LunarProjection frame, int size, CancellationToken token) {
            var sun = frame.Geometry.Sun;
            var heights = Heights.Value;
            var sampleKm = (float)LunarAtlasGeometry.RadiusKm * MathF.Tau / ElevationWidth;
            var pixels = new byte[size * size * 4];
            for (int y = 0; y < size; y++) {
                token.ThrowIfCancellationRequested();
                float sy = (y + .5f) * 2 / size - 1;
                if (Math.Abs(sy) >= 1) continue;
                float half = MathF.Sqrt(1 - sy * sy);
                int start = Math.Max(0, (int)((1 - half) * size / 2));
                int end = Math.Min(size, (int)((1 + half) * size / 2) + 1);
                for (int x = start; x < end; x++) {
                    float sx = (x + .5f) * 2 / size - 1;
                    if (!frame.TryNormalAt(sx, sy, out var normal, out float emission)) continue;
                    float sinElev = Vector3.Dot(normal, sun);
                    if (sinElev <= 0) continue;
                    int index = (y * size + x) * 4;

                    float longitude = MathF.Atan2(normal.Y, normal.X);
                    float latitude = MathF.Asin(Math.Clamp(normal.Z, -1, 1));
                    float u = .5f + longitude / MathF.Tau, v = .5f - latitude / MathF.PI;
                    float h0 = HeightAt(heights, u, v);

                    // Local slope shading: how much the patch tilts away from the Sun.
                    var east = new Vector3(-MathF.Sin(longitude), MathF.Cos(longitude), 0);
                    var north = Vector3.Cross(normal, east);
                    float parallel = MathF.Max(.05f, MathF.Cos(latitude));
                    float eastSlope = (HeightAt(heights, u + 1f / ElevationWidth, v)
                        - HeightAt(heights, u - 1f / ElevationWidth, v)) / (2 * sampleKm * parallel);
                    float northSlope = (HeightAt(heights, u, v - 1f / ElevationHeight)
                        - HeightAt(heights, u, v + 1f / ElevationHeight)) / (2 * sampleKm);
                    var terrain = Vector3.Normalize(normal - east * Math.Clamp(eastSlope, -.75f, .75f)
                        - north * Math.Clamp(northSlope, -.75f, .75f));
                    float shade = (sinElev - Vector3.Dot(terrain, sun)) * 110;
                    float alpha = Math.Clamp(shade, 0, 80);

                    if (sinElev < MathF.Sin(20 * MathF.PI / 180) && sinElev > .004f) {
                        var towards = sun - normal * sinElev;
                        if (towards.LengthSquared() > 1e-8f) {
                            towards = Vector3.Normalize(towards);
                            float tanElev = sinElev / MathF.Sqrt(MathF.Max(1e-6f, 1 - sinElev * sinElev));
                            float reach = MathF.Min(MaxReach, TallestReliefKm / ((float)LunarAtlasGeometry.RadiusKm * tanElev));
                            bool occluded = false;
                            for (float t = Step; t <= reach + 1e-6f; t += Step) {
                                var sample = normal * MathF.Cos(t) + towards * MathF.Sin(t);
                                float uSample = .5f + MathF.Atan2(sample.Y, sample.X) / MathF.Tau;
                                float vSample = .5f - MathF.Asin(Math.Clamp(sample.Z, -1, 1)) / MathF.PI;
                                if (HeightAt(heights, uSample, vSample) - h0
                                    > tanElev * (float)LunarAtlasGeometry.RadiusKm * MathF.Sin(t) + ToleranceKm) {
                                    occluded = true;
                                    break;
                                }
                            }
                            if (occluded) {
                                float degrees = MathF.Asin(sinElev) * 180 / MathF.PI;
                                alpha = MathF.Max(alpha, Math.Clamp(165 - 3.2f * degrees, 55f, 165f));
                            }
                        }
                    }

                    // Slope and occlusion detail is unreliable in the extreme limb foreshortening,
                    // and the terminator polygon already handles lunar night.
                    alpha *= Math.Clamp((emission - .06f) * 5, 0f, 1f) * Math.Clamp(sinElev * 80, 0f, 1f);
                    float edge = Math.Clamp((1 - MathF.Sqrt(sx * sx + sy * sy)) * size / 2 * 255 + 128, 0, 255);
                    float coverage = alpha * edge / 255;
                    if (coverage < .5f) continue;
                    byte a = (byte)coverage;
                    pixels[index] = (byte)(0x1a * a / 255);
                    pixels[index + 1] = (byte)(0x11 * a / 255);
                    pixels[index + 2] = (byte)(0x0b * a / 255);
                    pixels[index + 3] = a;
                }
            }
            var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
            bitmap.Freeze();
            return bitmap;
        }

        private static float HeightAt(float[] heights, float u, float v) {
            float col = u * ElevationWidth - .5f;
            float row = Math.Clamp(v * ElevationHeight - .5f, 0, ElevationHeight - 1);
            int left = (int)MathF.Floor(col);
            int top = (int)row;
            float x = col - left, y = row - top;
            int right = (left + 1) % ElevationWidth;
            left = (left + ElevationWidth) % ElevationWidth;
            int bottom = Math.Min(top + 1, ElevationHeight - 1);
            float above = heights[top * ElevationWidth + left] * (1 - x) + heights[top * ElevationWidth + right] * x;
            float below = heights[bottom * ElevationWidth + left] * (1 - x) + heights[bottom * ElevationWidth + right] * x;
            return above * (1 - y) + below * y;
        }

        private static float[] LoadHeights() {
            using var stream = typeof(LunarShadowRelief).Assembly
                .GetManifestResourceStream("LunarAtlas.Elevation.zlib")
                ?? throw new InvalidDataException("Missing embedded lunar atlas asset LunarAtlas.Elevation.zlib.");
            using var compressed = new ZLibStream(stream, CompressionMode.Decompress);
            var raw = new byte[ElevationWidth * ElevationHeight * 2];
            compressed.ReadExactly(raw);
            var heights = new float[ElevationWidth * ElevationHeight];
            // NASA stores heights in half-metres against a fixed datum; see THIRD-PARTY-NOTICES.txt.
            for (int i = 0; i < heights.Length; i++)
                heights[i] = (raw[2 * i] | raw[2 * i + 1] << 8) * .0005f;
            return heights;
        }
    }
}
