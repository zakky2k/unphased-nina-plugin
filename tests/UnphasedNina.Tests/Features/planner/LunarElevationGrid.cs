// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.planner {
    public class LunarElevationGrid {
        [Test]
        public void ReadsStoredGridAndSamplesItWithWrapping() {
            // A 8x4 equirectangular grid in half-metre little-endian values, matching the
            // cache layout: heights rise by one cell per row and hold a ramp across columns.
            int width = 8, height = 4;
            var raw = new byte[width * height * 2];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) {
                    ushort halfMetres = (ushort)(20_000 + 1_000 * y + 100 * x);
                    raw[2 * (y * width + x)] = (byte)halfMetres;
                    raw[2 * (y * width + x) + 1] = (byte)(halfMetres >> 8);
                }
            var path = Path.Combine(Path.GetTempPath(), $"unphased-grid-{Guid.NewGuid():N}.zlib");
            try {
                using (var file = File.Create(path))
                using (var zlib = new ZLibStream(file, CompressionMode.Compress, true))
                    zlib.Write(raw);
                var grid = LunarElevation.ReadZlibGrid(path);
                Assert.That(grid.Width, Is.EqualTo(width));
                Assert.That(grid.Height, Is.EqualTo(height));
                Assert.That(grid.CellKm, Is.EqualTo(LunarAtlasGeometry.RadiusKm * MathF.Tau / width).Within(1e-3f));
                // Bilinear at (u=0, v=.5) blends the wrap seam (column 7 with column 0) and rows 1-2:
                // ((21700+21000)/2 + (22700+22000)/2)/2 half-metres = 21850 -> 10.925 km.
                float atZero = grid.SampleKm(0, .5f);
                Assert.That(atZero, Is.EqualTo(10.925f).Within(.01f));
                float atEnd = grid.SampleKm(.999f, .5f);
                Assert.That(atEnd, Is.GreaterThan(atZero), "the ramp runs up to the wrap seam");
                // Slopes point along the stored ramp and clamp to the shading model's limits.
                var slopes = grid.Slopes(.5f, .5f, 0);
                Assert.That(slopes.X, Is.GreaterThan(0f));
                Assert.That(Math.Abs(slopes.X), Is.AtMost(.75f));
                Assert.That(Math.Abs(slopes.Y), Is.AtMost(.75f));
            } finally {
                File.Delete(path);
            }
        }

        [Test]
        public void CurrentGridAlwaysResolves() {
            var grid = LunarElevation.Current;
            Assert.That(grid.Width, Is.AtLeast(1024));
            Assert.That(grid.Height, Is.EqualTo(grid.Width / 2));
            var height = grid.SampleKm(.31f, .47f);
            Assert.That(height, Is.InRange(-9f, 11f), "sampled heights sit inside lunar relief bounds");
        }

        [Test]
        public void ShadowReliefRendersFromCurrentGrid() {
            var geometry = LunarAtlasGeometry.Calculate(
                new DateTimeOffset(2026, 1, 26, 3, 0, 0, TimeSpan.Zero),
                new Site(50.09, 14.42, 300));
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var bitmap = LunarShadowRelief.Render(new LunarProjection(geometry, true), 256, cts.Token);
            Assert.That(bitmap.PixelWidth, Is.EqualTo(256));
            var pixels = new byte[256 * 256 * 4];
            bitmap.CopyPixels(pixels, 256 * 4, 0);
            int lit = 0;
            for (int i = 3; i < pixels.Length; i += 4)
                if (pixels[i] > 0) lit++;
            Assert.That(lit, Is.GreaterThan(1_000), "low winter sun produces shadow pixels");
        }

        [TestCase(257)]
        [TestCase(769)]
        public void StandardShadowsFeatherAcrossAFewDaySidePixelsOnAFlatQuarterMoon(int size) {
            var black = Mask(size, Vector3.UnitY, new float[8], 4);
            int center = size / 2;
            Assert.Multiple(() => {
                Assert.That(Alpha(black, center - 8, center), Is.EqualTo(255));
                Assert.That(Alpha(black, center - 1, center), Is.EqualTo(255));
                Assert.That(Alpha(black, center, center), Is.EqualTo(255));
                Assert.That(Alpha(black, center + 1, center), Is.InRange(180, 195));
                Assert.That(Alpha(black, center + 2, center), Is.InRange(60, 75));
                Assert.That(Alpha(black, center + 3, center), Is.Zero);
                Assert.That(Alpha(black, center + 8, center), Is.Zero);
            });
        }

        [TestCase(257)]
        [TestCase(513)]
        public void StandardFeatherWalksDownToDaylightWithoutBrighteningAgain(int size) {
            // The pixel readings above pin where the ramp lands; this one pins its shape. A
            // feather that oversamples could still step back up between pixels, which reads as a
            // bright hairline along the terminator, and a ramp that wanders over a dozen pixels is
            // indistinguishable from a missing edge. Both are checked at two resolutions, because
            // the blend is meant to cost a fixed number of pixels however large the disc is drawn.
            var black = Mask(size, Vector3.UnitY, new float[8], 4);
            int center = size / 2, lastSolid = -1, firstClear = -1, partial = 0, previous = 255;
            for (int x = center - 6; x <= center + 10; x++) {
                int alpha = Alpha(black, x, center);
                Assert.That(alpha, Is.AtMost(previous), $"sample {x - center} brightens again past the edge");
                if (alpha == 255) lastSolid = x;
                if (alpha == 0 && firstClear < 0) firstClear = x;
                if (alpha > 0 && alpha < 255) partial++;
                previous = alpha;
            }
            Assert.Multiple(() => {
                Assert.That(partial, Is.InRange(1, 4), "only a couple of samples sit between fully lit and fully dark");
                Assert.That(firstClear - lastSolid, Is.InRange(2, 5), "the ramp finishes within a few pixels of the solid edge");
                Assert.That(previous, Is.Zero, "daylight is reached inside the sampled span");
            });
        }

        [Test]
        public void OnlySunwardTerrainCastsAShadowOntoAnOtherwiseLitPixel() {
            const int size = 257, width = 1024;
            var sun = Vector3.Normalize(new Vector3(.035f, 1, 0));
            var elevations = new float[width * (width / 2)];
            var flat = Mask(size, sun, elevations, width);
            var east = Mask(size, sun, Ridge(width, 517), width);
            var west = Mask(size, sun, Ridge(width, 506), width);
            int center = size / 2;
            Assert.Multiple(() => {
                Assert.That(Alpha(flat, center, center), Is.Zero);
                Assert.That(Alpha(east, center, center), Is.GreaterThan(230));
                Assert.That(Alpha(west, center, center), Is.Zero);
            });
        }

        [Test]
        public void DeepShadowCropResolvesAPartialObstructionBetweenMarchSamples() {
            const int width = 1024, size = 21, peak = 517;
            var elevations = new float[width * (width / 2)];
            for (int row = 0; row < width / 2; row++) {
                elevations[row * width + peak - 1] = 1.8f;
                elevations[row * width + peak] = 3.16f;
                elevations[row * width + peak + 1] = 1.8f;
            }
            var grid = new LunarElevation.HeightGrid(elevations, width, width / 2);
            var sun = Vector3.Normalize(new Vector3(.035f, 1, 0));
            var frame = new LunarProjection(new LunarAtlasGeometry(Vector3.UnitX, sun, Vector3.UnitZ,
                Vector3.UnitZ, Vector3.UnitZ, 380_000), false);
            double x = LunarShadowRelief.RayStep(grid, false) / 2;
            var bounds = new Rect(x - .0002, -.0002, .0004, .0004);

            BitmapSource Render(bool refine) => LunarShadowRelief.Render(frame, bounds, size, size,
                CancellationToken.None, refineEdges: refine, grid: grid, includeSlope: false);

            var coarse = Render(false);
            var detailed = Render(true);
            int coarseCenter = Alpha(coarse, size / 2, size / 2);
            // The neighboring mask pixels are similar, so screen-space edge sampling
            // alone will not change the center pixel.
            Assert.That(coarseCenter, Is.InRange(20, 220));
            Assert.That(Alpha(detailed, size / 2, size / 2), Is.GreaterThan(coarseCenter + 30));
        }

        [Test]
        public void RefinedCropKeepsTheGeometricTerminatorAtTheSameSurfaceLocation() {
            var geometry = new LunarAtlasGeometry(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
                Vector3.UnitZ, Vector3.UnitZ, 380_000);
            var crop = LunarShadowRelief.Render(new LunarProjection(geometry, false),
                new Rect(-.251, -.15, .502, .3), 251, 150, CancellationToken.None,
                refineEdges: true, grid: new LunarElevation.HeightGrid(new float[8], 4, 2));
            Assert.Multiple(() => {
                Assert.That(crop.PixelWidth, Is.EqualTo(251));
                Assert.That(crop.PixelHeight, Is.EqualTo(150));
                Assert.That(Alpha(crop, 124, 75), Is.EqualTo(255));
                Assert.That(Alpha(crop, 125, 75), Is.InRange(250, 255));
                Assert.That(Alpha(crop, 126, 75), Is.InRange(180, 195));
                Assert.That(Alpha(crop, 127, 75), Is.InRange(60, 75));
                Assert.That(Alpha(crop, 129, 75), Is.Zero);
            });
        }

        [Test]
        public void DetailedShadowsRevealASunFacingRimOnlyWhenItsSunwardHorizonIsClear() {
            const int width = 1024, size = 41;
            var clearRim = Ridge(width, 510);
            var blockedRim = Ridge(width, 510);
            for (int row = 0; row < width / 2; row++)
                for (int col = 515; col <= 517; col++)
                    blockedRim[row * width + col] = 6;

            int CenterAlpha(float[] elevations, float sunX, bool grazingSunlight = true) {
                var geometry = new LunarAtlasGeometry(Vector3.UnitX, Vector3.Normalize(new Vector3(sunX, 1, 0)),
                    Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, 380_000);
                var mask = LunarShadowRelief.Render(new LunarProjection(geometry, false),
                    new Rect(-.025, -.025, .05, .05), size, size, CancellationToken.None, refineEdges: true,
                    grid: new LunarElevation.HeightGrid(elevations, width, width / 2), includeSlope: false,
                    grazingSunlight: grazingSunlight);
                return Alpha(mask, size / 2, size / 2);
            }

            Assert.Multiple(() => {
                Assert.That(CenterAlpha(clearRim, -.018f, false), Is.EqualTo(255));
                Assert.That(CenterAlpha(clearRim, -.018f), Is.LessThan(100), "an exposed night-side rim catches sunlight");
                Assert.That(CenterAlpha(blockedRim, -.018f), Is.EqualTo(255), "a sunward ridge blocks the light");
                Assert.That(CenterAlpha(new float[clearRim.Length], -.018f), Is.EqualTo(255), "flat night-side terrain stays dark");
                Assert.That(CenterAlpha(clearRim, -.06f), Is.EqualTo(255), "terrain farther into the night stays dark");
            });
        }

        [Test]
        public void DetailedShadowsBlendAcrossTheGeometricTerminator() {
            const int size = 101, center = size / 2;
            var geometry = new LunarAtlasGeometry(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
                Vector3.UnitZ, Vector3.UnitZ, 380_000);
            var mask = LunarShadowRelief.Render(new LunarProjection(geometry, false),
                new Rect(-.012, -.012, .024, .024), size, size, CancellationToken.None, refineEdges: true,
                grid: new LunarElevation.HeightGrid(new float[8], 4, 2), includeSlope: false, grazingSunlight: true);

            Assert.Multiple(() => {
                Assert.That(Alpha(mask, center - 1, center), Is.EqualTo(Alpha(mask, center + 1, center)).Within(3),
                    "the night-side and day-side samples use the same lighting at the geometric edge");
                Assert.That(Alpha(mask, center + 16, center), Is.InRange(10, 245), "the edge fades across multiple pixels");
                Assert.That(Alpha(mask, center + 45, center), Is.Zero, "regular day lighting resumes outside the transition");
            });
        }

        [Test]
        public void PhotoSlopeLightingChangesTerrainContrastWithoutDarkeningAFlatDisc() {
            Assert.Multiple(() => {
                Assert.That(LunarAtlasRenderer.SlopeLightingGain(.01f, .01f, .5f), Is.EqualTo(1));
                Assert.That(LunarAtlasRenderer.SlopeLightingGain(.8f, .8f, .5f), Is.EqualTo(1));
                Assert.That(LunarAtlasRenderer.SlopeLightingGain(.3f, .45f, .5f), Is.GreaterThan(1));
                Assert.That(LunarAtlasRenderer.SlopeLightingGain(.3f, .15f, .5f), Is.LessThan(1));
            });
        }

        [Test]
        public void SmoothReliefFollowsACurvedSurfaceWhereBilinearCutsChords() {
            // A smooth, seam-safe swell stored on a coarse grid, with each value at the centre
            // of its cell. Bilinear joins neighbouring centres with straight lines, so halfway
            // between two of them it reads off the true curve; the Catmull-Rom kernel is exact
            // to fourth order there. Deep shadow marching samples between centres at every
            // step, and that chord error is what prints the grid's own pitch into a long shadow.
            const int width = 16;
            static float True(float x) => 1.2f + .9f * (float)Math.Cos(Math.PI * 2 * x);
            var heights = new float[width * (width / 2)];
            for (int row = 0; row < width / 2; row++)
                for (int col = 0; col < width; col++)
                    heights[row * width + col] = True((col + .5f) / width);
            var grid = new LunarElevation.HeightGrid(heights, width, width / 2);

            float WorstMidpointError(ReliefKernel kernel) {
                float worst = 0;
                for (int col = 0; col < width; col++) {
                    float u = (col + 1f) / width;
                    worst = Math.Max(worst, Math.Abs(grid.SampleKm(u, .5f, kernel) - True(u)));
                }
                return worst;
            }

            float linear = WorstMidpointError(ReliefKernel.Legacy);
            Assert.That(linear, Is.GreaterThan(.005f), "the probe lands where straight-line sampling is wrong");
            Assert.That(WorstMidpointError(ReliefKernel.Cubic), Is.LessThan(linear / 10),
                "the smooth kernel tracks curvature instead of the chord between cell centres");
        }

        [Test]
        public void SmoothReliefAndDephasedMarchBothReachTheCastShadow() {
            const int size = 121, width = 1024;
            var sun = Vector3.Normalize(new Vector3(.035f, 1, 0));
            var ridge = Ridge(width, 517);

            int DifferingPixels(ReliefKernel kernel, bool dephase) {
                var plain = AlphaMap(Mask(size, sun, ridge, width));
                var smooth = AlphaMap(LunarShadowRelief.Render(new LunarProjection(
                    new LunarAtlasGeometry(Vector3.UnitX, sun, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, 380_000),
                    false), new Rect(-1, -1, 2, 2), size, size, CancellationToken.None,
                    grid: new LunarElevation.HeightGrid(ridge, width, width / 2), includeSlope: false,
                    relief: kernel, dephaseRelief: dephase));
                int differing = 0;
                for (int i = 0; i < plain.Length; i++)
                    if (plain[i] != smooth[i]) differing++;
                return differing;
            }

            Assert.Multiple(() => {
                Assert.That(DifferingPixels(ReliefKernel.Cubic, false), Is.GreaterThan(0),
                    "the kernel has to change which heights the march sees");
                Assert.That(DifferingPixels(ReliefKernel.Legacy, true), Is.GreaterThan(0),
                    "the de-phased step has to land on different grid nodes");
            });
        }

        [Test]
        public void ShadowSmoothingEasesTheStreaksWithoutMovingTheShadow() {
            const int size = 121, width = 1024;
            var sun = Vector3.Normalize(new Vector3(.035f, 1, 0));
            var ridge = Ridge(width, 517);
            var frame = new LunarProjection(new LunarAtlasGeometry(Vector3.UnitX, sun, Vector3.UnitZ,
                Vector3.UnitZ, Vector3.UnitZ, 380_000), false);

            byte[] MaskWith(int radius) => AlphaMap(LunarShadowRelief.Render(frame,
                new Rect(-1, -1, 2, 2), size, size, CancellationToken.None,
                grid: new LunarElevation.HeightGrid(ridge, width, width / 2), includeSlope: false,
                smoothShadows: radius));

            var plain = MaskWith(0);
            var smoothed = MaskWith(2);
            int differing = 0;
            for (int i = 0; i < plain.Length; i++) if (plain[i] != smoothed[i]) differing++;

            Assert.Multiple(() => {
                Assert.That(differing, Is.GreaterThan(0), "the pass has to reach the mask");
                Assert.That(Texture(smoothed, size), Is.LessThan(Texture(plain, size)),
                    "averaging across the streaks takes their spacing out of the mask");
                Assert.That(Math.Abs(Mean(plain) - Mean(smoothed)), Is.LessThan(3),
                    "it eases the inside of a shadow, it does not move the shadow");
            });
        }

        private static double Mean(byte[] alpha) {
            double sum = 0;
            for (int i = 0; i < alpha.Length; i++) sum += alpha[i];
            return sum / alpha.Length;
        }

        private static double Texture(byte[] alpha, int size) {
            double sum = 0;
            int count = 0;
            for (int y = 1; y < size - 1; y++)
                for (int x = 1; x < size - 1; x++) {
                    int i = y * size + x;
                    sum += Math.Abs(alpha[i] * 4 - alpha[i - 1] - alpha[i + 1] - alpha[i - size] - alpha[i + size]);
                    count++;
                }
            return sum / count;
        }

        private static float[] Ridge(int width, int column) {
            var elevations = new float[width * (width / 2)];
            for (int row = 0; row < width / 2; row++)
                for (int x = column - 1; x <= column + 1; x++)
                    elevations[row * width + x] = 6;
            return elevations;
        }

        private static BitmapSource Mask(int size, Vector3 sun, float[] heights, int width) {
            var geometry = new LunarAtlasGeometry(Vector3.UnitX, sun, Vector3.UnitZ,
                Vector3.UnitZ, Vector3.UnitZ, 380_000);
            return LunarShadowRelief.Render(new LunarProjection(geometry, false), size, CancellationToken.None,
                new LunarElevation.HeightGrid(heights, width, width / 2));
        }

        private static int Alpha(BitmapSource bitmap, int x, int y) {
            var pixel = new byte[4];
            bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return pixel[3];
        }

        private static byte[] AlphaMap(BitmapSource bitmap) {
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            var alpha = new byte[bitmap.PixelWidth * bitmap.PixelHeight];
            for (int i = 0; i < alpha.Length; i++) alpha[i] = pixels[i * 4 + 3];
            return alpha;
        }
    }
}
