// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

public sealed class LunarAtlasRetentionTests {
    [Test]
    public void GpuOverscanExtendsCoverageAtTheSamePixelDensity() {
        var visible = new Rect(-.5, -.4, 1, .8);
        var expanded = AtlasRenderCoordinator.GpuCrop(visible, 1600, 960, .24);
        Assert.That(expanded.Bounds.Contains(visible), Is.True);
        Assert.That(expanded.Bounds.Width, Is.GreaterThan(visible.Width));
        Assert.That(expanded.Width / expanded.Bounds.Width, Is.EqualTo(1600).Within(1));
        Assert.That(expanded.Height / expanded.Bounds.Height, Is.EqualTo(1200).Within(1));

        var nearLimb = new Rect(.5, -.75, .5, 1);
        var capped = AtlasRenderCoordinator.GpuCrop(nearLimb, 4000, 4096, .24);
        Assert.That(capped.Bounds.Contains(nearLimb), Is.True);
        Assert.That(capped.Bounds.Right, Is.EqualTo(1));
        Assert.That(capped.Width, Is.InRange(4000, 4096));
        Assert.That(capped.Height, Is.EqualTo(4096));
    }

    [Test]
    public void RevisitingAViewportKeepsItAheadOfOlderCrops() {
        var history = new AtlasViewportHistory<string>();
        history.Save("first zoom", 10, 25, 4);
        history.Save("second zoom", 10, 25, 4);
        Assert.That(history.TryGet(view => view == "first zoom", out var restored), Is.True);
        Assert.That(restored, Is.EqualTo("first zoom"));
        history.Save("new pan", 10, 25, 4);
        Assert.That(history.TryGet(view => view == "second zoom", out _), Is.False);
        Assert.That(history.TryGet(view => view == "first zoom", out _), Is.True);
        history.Trim(0, 0);
        Assert.That(history.TryGet(_ => true, out _), Is.False);
    }

    [Test]
    public void TheFullPhotoIsReadyWhenTheTerrainCanFirstCatchSunlight() {
        float horizon = LunarShadowRelief.TwilightIncidence(8);
        float floor = LunarShadowRelief.PhotoTwilightFloor(horizon);
        Assert.That(horizon, Is.InRange(-MathF.Sin(MathF.PI / 12), 0));
        Assert.That(floor, Is.LessThan(horizon));
        Assert.That(LunarShadowRelief.PhotoDetailWeight(horizon, floor), Is.EqualTo(1).Within(1e-5));
        Assert.That(LunarShadowRelief.PhotoDetailWeight(floor, floor), Is.Zero);
        Assert.That(LunarShadowRelief.PhotoDetailWeight(horizon, 0), Is.Zero);
    }

    [Test]
    public void GlobePreviewMovesTerrainShadowsToTheirProjectedGround() {
        const int size = 128;
        var geometry = new LunarAtlasGeometry { Sun = Vector3.UnitX, ObserverDistanceKm = 384400 };
        var initial = new LunarProjection(geometry, false, new LunarGlobeView(0, 0));
        // A small synthetic cast shadow at the centre of the original camera.
        var pixels = new byte[size * size * 4];
        for (int y = size / 2 - 4; y < size / 2 + 4; y++) {
            for (int x = size / 2 - 4; x < size / 2 + 4; x++)
                pixels[(y * size + x) * 4 + 3] = 220;
        }
        var original = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
        var previous = new LunarShadowRelief.GlobeShadowMask(initial, original);

        var camera = new LunarGlobeView(10, 25);
        var turned = new LunarProjection(geometry, false, camera);
        var preview = Render(turned);
        Assert.That(turned.TryProject(initial.ViewDirection, out var shadowLocation), Is.True);
        Assert.That(Alpha(preview, shadowLocation), Is.GreaterThan(210), "The shadow follows its lunar coordinates.");
        Assert.That(Alpha(preview, new Point()), Is.Zero, "The old screen location is clear.");

        var changedSun = geometry with { Sun = Vector3.Normalize(new Vector3(1, .2f, 0)) };
        Assert.That(Alpha(Render(new LunarProjection(changedSun, false, camera)), shadowLocation), Is.Zero);
        var beyondOldLimb = new LunarProjection(geometry, false, new LunarGlobeView(0, 100));
        Assert.That(Alpha(Render(beyondOldLimb), new Point()), Is.EqualTo(255), "New ground uses the current terminator.");

        BitmapSource Render(LunarProjection view) => LunarShadowRelief.RenderGlobe(view,
            new Rect(-1, -1, 2, 2), size, size, CancellationToken.None, preview: true, previous: previous);

        static byte Alpha(BitmapSource mask, Point point) {
            var pixel = new byte[4];
            int x = (int)((point.X + 1) * size / 2), y = (int)((point.Y + 1) * size / 2);
            mask.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return pixel[3];
        }
    }
}
