// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

#if VULKAN_TERRAIN
using System.IO;
using System.Windows;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

[NonParallelizable, Apartment(ApartmentState.STA)]
public sealed class LunarOverviewPrecisionTests {
    [TestCase(MathF.PI)]
    [TestCase(-MathF.PI)]
    public void RaySamplesWrapTheSeamAndClampPolarRows(float longitude) {
        var grid = new LunarElevation.HeightGrid([1, 2, 4, 6, 8, 10, 12, 14], 4, 2);
        Assert.That(grid.RaySampleKm(longitude, MathF.PI / 2, ReliefKernel.Legacy), Is.EqualTo(3.5));
        Assert.That(grid.RaySampleKm(longitude, -MathF.PI / 2, ReliefKernel.Legacy), Is.EqualTo(11));
    }

    [Test]
    public void OverviewAndRepairKeepHalfShadowOnCorrectSide() {
        string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "lunar-elevation-1024.zlib");
        var grid = LunarElevation.ReadZlibGrid(path, 1024);
        var geo = LunarAtlasGeometry.Calculate(new DateTimeOffset(2027, 3, 18, 19, 0, 0, TimeSpan.Zero),
            new Site(50.0755, 14.4378, 250));
        var frame = new LunarProjection(geo with { Sun = LunarProjection.Direction(0, 92) }, false, new LunarGlobeView(0, 3));
        const int width = 512, height = 384;
        const double pitch = Math.PI / (180 * 4096);
        var crop = new Rect(-width * pitch / 2, -height * pitch / 2, width * pitch, height * pitch);
        byte[] Render(byte[] supplied = null, int[] repair = null) {
            var mask = LunarShadowRelief.Render(frame, crop, width, height, CancellationToken.None,
                refineEdges: true, grid: grid, includeSlope: false, grazingSunlight: true, daySideDetail: true,
                suppliedAlpha: supplied, repair: repair, parallelOverview: true);
            var pixels = new byte[width * height * 4];
            mask.CopyPixels(pixels, width * 4, 0);
            return pixels;
        }
        byte[] original = Render();
        // Independent double precision solar rays on a 256x denser march produce
        // alpha 127.4389, 127.5018 and 127.4972 before round-to-nearest.
        int[] points = [176 * width + 97, 284 * width + 357, 292 * width + 416];
        Assert.That(points.Select(i => original[4 * i + 3]), Is.EqualTo(new byte[] { 127, 128, 127 }));

        var plane = Enumerable.Range(0, width * height).Select(i => original[4 * i + 3]).ToArray();
        var uncertain = Enumerable.Range(0, plane.Length).Where(i => plane[i] is 127 or 128).ToArray();
        Assert.That(uncertain.Length, Is.GreaterThanOrEqualTo(128));
        Assert.That(LunarTerrainPolicy.AcceptCorrections(uncertain.Length, plane.Length), Is.True);
        foreach (int i in uncertain) plane[i] = (byte)(255 - plane[i]);
        var repaired = Render(plane, uncertain);
        Assert.That(repaired.AsSpan().SequenceEqual(original), Is.True);
    }
}
#endif
