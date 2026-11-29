// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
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
    }
}
