// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Windows;
using System.Windows.Media;
using Moq;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner;

public partial class PlannerPanelWiringTests {
    private string resizeSettingsPath;

    private PlannerDockableVM IsolatedAtlasPanel() {
        // Direct measurements can invoke this fixture without NUnit's suite setup.
        // A mocked profile alone still uses the application's global preferences.
        var profiles = ProfilesWithNoSite();
        resizeSettingsPath = Path.Combine(Path.GetTempPath(), $"atlas-{Guid.NewGuid():N}.json");
        var settings = new PluginSettings(profiles, resizeSettingsPath);
        settings.Initialize();
        var panel = new PlannerDockableVM(profiles,
            new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
        panel.AtlasSettings.SiteLatOverride = "50.0755";
        panel.AtlasSettings.SiteLonOverride = "14.4378";
        return panel;
    }

    private LunarAtlasView ResizeFixture(out PlannerDockableVM panel, int firstMaskTimeoutSeconds = 8) {
        panel = IsolatedAtlasPanel();
        var atlas = Only<LunarAtlasView>(Panel(panel));
        atlas.MarsFolder = Environment.GetEnvironmentVariable("UNPHASED_MARS_DOCK_FIXTURE")
            ?? Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        panel.ShowAtlasCommand.Execute(null);
        panel.AtlasInstant = new DateTimeOffset(2026, 1, 28, 8, 0, 20, TimeSpan.Zero);
        ResizeAtlas(atlas, 640, 512);
        WaitForAtlas(() => atlas.Map.ShadowMask != null, atlas, firstMaskTimeoutSeconds);
        return atlas;
    }

    private void ResizeAtlas(LunarAtlasView atlas, double width, double height) {
        atlas.Viewport.Width = width;
        atlas.Viewport.Height = height;
        host.UpdateLayout();
        Assert.That(atlas.Viewport.ActualWidth, Is.EqualTo(width).Within(1));
        Assert.That(atlas.Viewport.ActualHeight, Is.EqualTo(height).Within(1));
    }

    private static Point ViewMiddle(LunarAtlasView atlas) =>
        new(atlas.Viewport.ActualWidth / 2, atlas.Viewport.ActualHeight / 2);

    private static void PanAtlas(LunarAtlasView atlas, Vector delta) {
        var middle = ViewMiddle(atlas);
        atlas.BeginDrag(middle, allowRotation: false);
        atlas.MoveDrag(middle + delta);
        atlas.EndDrag();
    }

    // Measure the actual WPF transform, independently of the camera's stored pan.
    private static void VerifyAtlasAnchor(LunarAtlasView atlas, Vector anchor, double zoom, double scale = 1) {
        var dpi = VisualTreeHelper.GetDpi(atlas.Viewport);
        double radius = atlas.Disk.Width * atlas.DiskScale.ScaleX / 2;
        Assert.That(atlas.DiskScale.ScaleX, Is.EqualTo(zoom));
        Assert.That(radius, Is.Positive);
        var observed = new Point(atlas.DiskPosition.X + (1 + anchor.X) * radius,
                                 atlas.DiskPosition.Y + (1 + anchor.Y) * radius);
        var error = observed - ViewMiddle(atlas);
        TestContext.WriteLine($"{atlas.Viewport.ActualWidth}×{atlas.Viewport.ActualHeight} DIP, " +
            $"DPI {dpi.PixelsPerInchX}, {zoom}×, radius {radius}, pan {error - radius * anchor}, " +
            $"projected point {observed}, error {error}");
        Assert.That(Math.Abs(error.X) * Math.Max(dpi.DpiScaleX, scale), Is.LessThanOrEqualTo(1), "horizontal centre drift");
        Assert.That(Math.Abs(error.Y) * Math.Max(dpi.DpiScaleY, scale), Is.LessThanOrEqualTo(1), "vertical centre drift");
    }

    [Test]
    public void AtlasResizeKeepsPannedFeatureDuringPreviewAndRestore() {
        var atlas = ResizeFixture(out var panel);
        using var settings = panel.AtlasSettings;
        panel.SetAtlasZoom(3);
        var anchor = new Vector(.17, -.23);
        PanAtlas(atlas, -anchor * (atlas.Disk.Width * 3 / 2));
        VerifyAtlasAnchor(atlas, anchor, 3);
        var location = atlas.Map.CoordinatesAt(ViewMiddle(atlas));
        Assert.That(location, Is.Not.Null);
        foreach (var (w, h) in new[] { (480, 384), (460, 384), (350, 384), (350, 410), (640, 512) }) {
            ResizeAtlas(atlas, w, h);
            VerifyAtlasAnchor(atlas, anchor, 3);
            var actual = atlas.Map.CoordinatesAt(ViewMiddle(atlas));
            Assert.That(actual?.Latitude, Is.EqualTo(location.Value.Latitude).Within(.001));
            Assert.That(actual?.Longitude, Is.EqualTo(location.Value.Longitude).Within(.001));
        }
    }

    [Test]
    public void AtlasResizePreservesNearLimbPointThroughFractionalResizeBursts() {
        var atlas = ResizeFixture(out var panel);
        using var settings = panel.AtlasSettings;
        VerifyAtlasAnchor(atlas, default, 1);
        panel.SetAtlasZoom(2);
        var anchor = new Vector(-.96, .14);
        PanAtlas(atlas, -anchor * atlas.Disk.Width);
        // Model the same physical sizes at each scale. Also verify the actual host DPI.
        foreach (double scale in new[] { 1, 1.25, 1.5, 2 }) {
            for (int i = 0; i < 4; i++) {
                foreach (var (w, h) in new[] { (613, 493), (613, 371), (319, 371), (613, 493) }) {
                    ResizeAtlas(atlas, w / scale, h / scale);
                    VerifyAtlasAnchor(atlas, anchor, 2, scale);
                }
            }
        }
        ResizeAtlas(atlas, 640, 512);
        VerifyAtlasAnchor(atlas, anchor, 2);
    }

    [Test]
    public void AtlasResizePreservesCameraAcrossInvalidLayoutsAndHonoursFit() {
        var atlas = ResizeFixture(out var panel);
        using var settings = panel.AtlasSettings;
        var anchor = new Vector(.2, -.15);
        panel.SetAtlasZoom(2);
        PanAtlas(atlas, -anchor * atlas.Disk.Width);
        ResizeAtlas(atlas, 8, 8);
        ResizeAtlas(atlas, 0, 0);
        ResizeAtlas(atlas, 487, 361);
        VerifyAtlasAnchor(atlas, anchor, 2);
        panel.ShowPlannerCommand.Execute(null);
        host.UpdateLayout();
        Assert.That(atlas.IsVisible, Is.False);
        atlas.Viewport.Width = 560;
        atlas.Viewport.Height = 470;
        panel.ShowAtlasCommand.Execute(null);
        host.UpdateLayout();
        VerifyAtlasAnchor(atlas, anchor, 2);
        ResizeAtlas(atlas, 0, 0);
        panel.ResetZoomCommand.Execute(null);
        ResizeAtlas(atlas, 640, 512);
        VerifyAtlasAnchor(atlas, default, 1);
    }

    [Test]
    public void AtlasResizeClampsOnlyTheConstrainedAxisAndAllowsDraggingBack() {
        var atlas = ResizeFixture(out var panel);
        using var settings = panel.AtlasSettings;
        panel.SetAtlasZoom(2);
        PanAtlas(atlas, new Vector(780, -91));
        // Same 496 DIP radius, narrower viewport. Leave 32 DIPs of disk visible.
        ResizeAtlas(atlas, 520, 512);
        VerifyAtlasAnchor(atlas, new Vector(-(496 + 260 - 32), 91) / 496, 2);
        PanAtlas(atlas, new Vector(-600, 0));
        VerifyAtlasAnchor(atlas, new Vector(-124, 91) / 496, 2);
        ResizeAtlas(atlas, 512, 640);
        PanAtlas(atlas, new Vector(0, -689));
        ResizeAtlas(atlas, 512, 520);
        VerifyAtlasAnchor(atlas, new Vector(-124, 496 + 260 - 32) / 496, 2);
    }

    [Test]
    public void AtlasResizeKeepsPointerZoomAndPhotoCropInSync() {
        var atlas = ResizeFixture(out var panel);
        using var settings = panel.AtlasSettings;
        SelectDisplayMode(atlas, "Photo");
        WaitForAtlas(() => atlas.IsPhotoViewportSettled, atlas);
        var offset = new Vector(100, -60);
        var pointer = ViewMiddle(atlas) + offset;
        var before = atlas.Map.CoordinatesAt(pointer);
        Assert.That(before, Is.Not.Null);
        atlas.ZoomAt(pointer, 120);
        Assert.That(atlas.Map.CoordinatesAt(pointer), Is.EqualTo(before));
        var anchor = offset * (.2 / (248 * 1.2));
        ResizeAtlas(atlas, 512, 410);
        VerifyAtlasAnchor(atlas, anchor, 1.2);
        atlas.ZoomAt(ViewMiddle(atlas), 12000);
        double maximum = panel.BoundAtlasZoom(10000);
        ResizeAtlas(atlas, 381, 311);
        ResizeAtlas(atlas, 583, 461);
        WaitForAtlas(() => atlas.IsPhotoViewportSettled && atlas.CapturePrintJob() != null, atlas);
        VerifyAtlasAnchor(atlas, anchor, maximum);
        var crop = atlas.CapturePrintJob().Reference;
        Assert.That(crop.X + crop.Width / 2, Is.EqualTo(anchor.X).Within(1e-8));
        Assert.That(crop.Y + crop.Height / 2, Is.EqualTo(anchor.Y).Within(1e-8));
        atlas.ZoomAt(ViewMiddle(atlas), -12000);
        VerifyAtlasAnchor(atlas, anchor, .5);
        panel.ResetZoomCommand.Execute(null);
        VerifyAtlasAnchor(atlas, default, 1);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AtlasResizeKeepsGlobeRotationAndShiftPan(bool mars) {
        var atlas = ResizeFixture(out var panel);
        using var settings = panel.AtlasSettings;
        if (mars) {
            atlas.SwitchBody(true);
            SelectOption(atlas.DisplayMode, "Globe view");
        } else SelectDisplayMode(atlas, "Globe view");
        bool Ready() => atlas.CapturePrintJob() != null && (mars ? atlas.Detail.Source != null :
            atlas.Map.ShadowMask?.PixelWidth == LunarAtlasView.GlobeShadowSize);
        WaitForAtlas(Ready, atlas);
        if (mars && Environment.GetEnvironmentVariable("UNPHASED_MARS_DOCK_FIXTURE") != null)
            Assert.That(atlas.MarsTiles.IsEnabled, Is.True);
        var centre = ViewMiddle(atlas);
        var initial = atlas.Map.CoordinatesAt(centre);
        atlas.BeginDrag(centre, allowRotation: true);
        atlas.MoveDrag(centre + new Vector(69, 32));
        atlas.EndDrag();
        WaitForAtlas(() => Ready() && atlas.Map.CoordinatesAt(centre) != initial, atlas);
        PanAtlas(atlas, new Vector(42, -51));
        var rotated = atlas.Map.CoordinatesAt(centre);
        Assert.That(rotated, Is.Not.Null);
        ResizeAtlas(atlas, 474, 362);
        VerifyAtlasAnchor(atlas, new Vector(-42, 51) / 248, 1);
        Assert.That(atlas.Map.CoordinatesAt(ViewMiddle(atlas)), Is.EqualTo(rotated));
        atlas.SwitchBody(!mars);
        ResizeAtlas(atlas, 535, 401);
        atlas.SwitchBody(mars);
        WaitForAtlas(Ready, atlas);
        VerifyAtlasAnchor(atlas, new Vector(-42, 51) / 248, 1);
        Assert.That(atlas.Map.CoordinatesAt(ViewMiddle(atlas)), Is.EqualTo(rotated));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AtlasResizeRestoresInactiveBody(bool mars) {
        var atlas = ResizeFixture(out var panel);
        using var settings = panel.AtlasSettings;
        if (mars) atlas.SwitchBody(true);
        panel.SetAtlasZoom(2);
        var anchor = new Vector(-.21, .12);
        PanAtlas(atlas, -anchor * atlas.Disk.Width);
        VerifyAtlasAnchor(atlas, anchor, 2);
        atlas.SwitchBody(!mars);
        panel.SetAtlasZoom(3);
        var other = new Vector(.1, -.18);
        PanAtlas(atlas, -other * (atlas.Disk.Width * 3 / 2));
        ResizeAtlas(atlas, 480, 384);
        atlas.SwitchBody(mars);
        VerifyAtlasAnchor(atlas, anchor, 2);
        atlas.SwitchBody(!mars);
        VerifyAtlasAnchor(atlas, other, 3);
    }
}
