// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// Ray-marched shadow relief. For every disk pixel the shared elevation grid (the embedded
    /// 1024x512 NASA grid, or the optional downloaded 5760x2880 grid) is marched sunward along
    /// the surface; a pixel is shadowed when terrain between it and the Sun rises above the
    /// sight line. The result is one translucent darkening bitmap (premultipled Pbgra32 over
    /// the unit disk) drawn identically in photo and atlas modes, so both presentations carry
    /// the same cast shadows on top of their own underlying detail. The grid datum offset
    /// cancels because heights compare to the local pixel, so no vertical bias correction is
    /// needed.
    /// </summary>
    internal static class LunarShadowRelief {
        // Ray steps no coarser than half a grid cell; shadows are sought up to the reach of
        // the tallest relief, and no further than 210 km where the march stops paying off.
        // Occlusion is graded, not binary: the deepest amount by which terrain clips the
        // sight line fades in across this penumbra, which keeps kilometre-scale relief from
        // aliasing into speckle at low Sun angles.
        private const float MaxStep = MathF.PI / 720, MaxReach = .12f, TallestReliefKm = 9.5f;
        private const float PenumbraKm = 1.5f;

        internal static BitmapSource Render(LunarProjection frame, int size, CancellationToken token) {
            var sun = frame.Geometry.Sun;
            var grid = LunarElevation.Current;
            float step = Math.Min(MaxStep, .5f * grid.CellKm / (float)LunarAtlasGeometry.RadiusKm);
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
                    int index = (y * size + x) * 4;
                    if (sinElev <= 0) {
                        // Night-side texels carry the ramp's maximum coverage rather than
                        // staying transparent: the polygon beneath the terminator edge has
                        // the same colour anyway, but a transparent overlay lets the
                        // stretched bilinear raster cut a bright hairline exactly there.
                        byte night = (byte)(178 * Math.Clamp((1 - MathF.Sqrt(sx * sx + sy * sy)) * size / 2 * 255 + 128, 0, 255) / 255);
                        pixels[index] = (byte)(0x1a * night / 255);
                        pixels[index + 1] = (byte)(0x11 * night / 255);
                        pixels[index + 2] = (byte)(0x0b * night / 255);
                        pixels[index + 3] = night;
                        continue;
                    }

                    float longitude = MathF.Atan2(normal.Y, normal.X);
                    float latitude = MathF.Asin(Math.Clamp(normal.Z, -1, 1));
                    float u = .5f + longitude / MathF.Tau, v = .5f - latitude / MathF.PI;
                    float h0 = grid.SampleKm(u, v);

                    // Local slope shading: how much the patch tilts away from the Sun.
                    var east = new Vector3(-MathF.Sin(longitude), MathF.Cos(longitude), 0);
                    var north = Vector3.Cross(normal, east);
                    var slope = grid.Slopes(u, v, latitude);
                    var terrain = Vector3.Normalize(normal - east * slope.X - north * slope.Y);
                    float shade = (sinElev - Vector3.Dot(terrain, sun)) * 110;
                    float alpha = Math.Clamp(shade, 0, 80);

                    if (sinElev < MathF.Sin(20 * MathF.PI / 180) && sinElev > .004f) {
                        var towards = sun - normal * sinElev;
                        if (towards.LengthSquared() > 1e-8f) {
                            towards = Vector3.Normalize(towards);
                            float tanElev = sinElev / MathF.Sqrt(MathF.Max(1e-6f, 1 - sinElev * sinElev));
                            float reach = MathF.Min(MaxReach, TallestReliefKm / ((float)LunarAtlasGeometry.RadiusKm * tanElev));
                            float worst = -PenumbraKm;
                            for (float t = step; t <= reach + 1e-6f; t += step) {
                                var sample = normal * MathF.Cos(t) + towards * MathF.Sin(t);
                                float uSample = .5f + MathF.Atan2(sample.Y, sample.X) / MathF.Tau;
                                float vSample = .5f - MathF.Asin(Math.Clamp(sample.Z, -1, 1)) / MathF.PI;
                                float margin = grid.SampleKm(uSample, vSample) - h0
                                    - tanElev * (float)LunarAtlasGeometry.RadiusKm * MathF.Sin(t);
                                if (margin > worst) {
                                    worst = margin;
                                    if (worst >= PenumbraKm) break;
                                }
                            }
                            if (worst > -PenumbraKm) {
                                float degrees = MathF.Asin(sinElev) * 180 / MathF.PI;
                                float soft = (worst + PenumbraKm) / (2 * PenumbraKm);
                                alpha = MathF.Max(alpha, soft * Math.Clamp(165 - 3.2f * degrees, 55f, 165f));
                            }
                        }
                    }

                    // Slope and occlusion detail is unreliable in the extreme limb foreshortening,
                    // and the terminator polygon already handles lunar night.
                    alpha *= Math.Clamp((emission - .06f) * 5, 0f, 1f) * Math.Clamp(sinElev * 80, 0f, 1f);
                    // A dusk gradient hugging the day side of the terminator, keyed to the Sun
                    // angle (emission is limb foreshortening, not sunlight). One tight, near
                    // linear ramp from full daylight down to the night polygon's darkness,
                    // whose alpha it matches at sinElev 0 so there is no seam. Baked into the
                    // same overlay so both views keep sharing one shadow pass.
                    alpha = MathF.Max(alpha, Math.Clamp((.11f - sinElev) / .11f, 0f, 1f) * 178f);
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
    }
}
