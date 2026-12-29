// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner;

public partial class PlannerPanelWiringTests {
    [Test]
    public void AtlasReviewMarsWithoutImagery() {
        using var renderer = new MarsRenderer(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Assert.That(renderer.Cache, Is.Null);
        Assert.That(renderer.Overlays, Has.Length.EqualTo(6));
        Assert.That(renderer.Overlays.Single(l => l.Id == "mars-landing-sites").Features, Has.Length.EqualTo(17));
        Assert.That(renderer.Overlays.Single(l => l.Id == "mars-iau-features").Features.Any(f => f.Name == "Olympus Mons"));
        Assert.That(renderer.Overlays.Count(l => l.Paths.Length > 0), Is.EqualTo(4));
        var replacement = renderer.Overlays[0] with { Features = [] };
        var merged = MarsRenderer.WithCatalogue([replacement]);
        Assert.That(merged, Has.Length.EqualTo(6));
        Assert.That(merged[0], Is.SameAs(replacement));
    }

    [Test]
    public void AtlasReviewGlobeFitAndReset() {
        var atlas = ResizeFixture(out var panel);
        using var settings = panel.AtlasSettings;
        PanAtlas(atlas, new Vector(48, -32));
        var centre = ViewMiddle(atlas);
        var before = atlas.Map.CoordinatesAt(centre);
        Assert.That(before, Is.Not.Null);
        SelectDisplayMode(atlas, "Globe view");
        WaitForAtlas(() => atlas.Map.ShadowDetail != null && atlas.CapturePrintJob() != null, atlas, 25);
        // The projection uses float vectors. 0.0001 degree is about three metres.
        var after = atlas.Map.CoordinatesAt(centre).Value;
        Assert.That(after.Latitude, Is.EqualTo(before.Value.Latitude).Within(.0001));
        Assert.That(after.Longitude, Is.EqualTo(before.Value.Longitude).Within(.0001));
        panel.ResetZoomCommand.Execute(null);
        VerifyAtlasAnchor(atlas, default, 1);
        Assert.That(((TextBlock)atlas.DisplayMode.Content).Text, Does.StartWith("Globe"));
        atlas.ZoomAt(centre + new Vector(50, 20), 120);
        atlas.ResetAtlasOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitForAtlas(() => atlas.CapturePrintJob() != null, atlas, 20);
        VerifyAtlasAnchor(atlas, default, 1);
        Assert.That(((TextBlock)atlas.DisplayMode.Content).Text, Does.StartWith("View from Earth"));
    }

    [Test, Explicit("Requires a fixed lunar cache and a declared GPU or fallback expectation.")]
    public void CheckDockShadowZoom() {
        var folder = LunarAtlasAssets.FolderPath;
        LunarAtlasAssets.FolderPath = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_PERF_CACHE")
            ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_PERF_CACHE.");
        bool required = Environment.GetEnvironmentVariable("UNPHASED_REQUIRE_GPU_SHADOWS") == "1";
        try {
            LunarGpuRelief.Clear();
            long initial = LunarGpuRelief.CompletedRenders.Shadows;
            // Allow the same cold-start window as the subsequent full-resolution renders.
            var startup = System.Diagnostics.Stopwatch.StartNew();
            var atlas = ResizeFixture(out var panel, firstMaskTimeoutSeconds: 90);
            TestContext.Out.WriteLine($"First shadow mask including fixture setup: {startup.ElapsedMilliseconds} ms");
            using var settings = panel.AtlasSettings;
            settings.AtlasGpuRelief = true;
            SelectDisplayMode(atlas, "Photo");
            panel.SetAtlasZoom(1);
            WaitForAtlas(() => atlas.IsPhotoViewportSettled && atlas.Map.ShadowMask != null, atlas, 90);
            Verify("initial Photo", initial);
            foreach (int zoom in new[] { 7, 24, 1 }) {
                long before = LunarGpuRelief.CompletedRenders.Shadows;
                panel.SetAtlasZoom(zoom);
                panel.AtlasInstant = panel.AtlasInstant.AddMinutes(5);
                WaitForAtlas(() => atlas.IsPhotoViewportSettled && atlas.Map.ShadowMask != null, atlas, 90);
                Assert.That(panel.AtlasZoom, Is.EqualTo(zoom));
                Verify($"Photo {zoom}x", before);
            }
            SelectDisplayMode(atlas, "Globe photo");
            WaitForAtlas(() => atlas.IsPhotoViewportSettled && atlas.Map.ShadowDetail != null, atlas, 90);
            string preview = null;
            atlas.FramePublication = (result, applied) => {
                if (applied && result.Request.Preview) preview = result.ShadowBackend;
            };
            var centre = ViewMiddle(atlas);
            atlas.BeginDrag(centre, allowRotation: true);
            atlas.MoveDrag(centre + new Vector(50, 20));
            atlas.MoveDrag(centre + new Vector(80, 20));
            WaitForAtlas(() => preview != null, atlas, 60);
            atlas.EndDrag();
            Assert.That(preview, Is.EqualTo(required ? "GPU" : "CPU"));
            WaitForAtlas(() => atlas.IsPhotoViewportSettled, atlas, 90);
            foreach (bool full in new[] { false, true })
            foreach (int zoom in new[] { 7, 24, 1 }) {
                panel.AtlasFullShadowResolution = full;
                long before = LunarGpuRelief.CompletedRenders.Shadows;
                panel.SetAtlasZoom(zoom);
                panel.AtlasInstant = panel.AtlasInstant.AddMinutes(5);
                WaitForAtlas(() => atlas.IsPhotoViewportSettled && atlas.Map.ShadowDetail != null, atlas, 90);
                Assert.That(panel.AtlasZoom, Is.EqualTo(zoom));
                Verify($"Globe {zoom}x full={full}", before);
            }

            void Verify(string stage, long before) {
                long count = LunarGpuRelief.CompletedRenders.Shadows - before;
                TestContext.Out.WriteLine($"{stage} GPU shadows {count}, reason {LunarGpuRelief.FailureReason}");
                Assert.That(count > 0, Is.EqualTo(required), stage);
                if (!required) Assert.That(LunarGpuRelief.FailureReason, Is.EqualTo("adapter-unavailable"));
            }
        } finally {
            host.Content = null;
            LunarGpuPhoto.Clear();
            LunarGpuRelief.Clear();
            LunarElevation.Invalidate();
            LunarAtlasRenderer.InvalidateColor();
            LunarAtlasAssets.FolderPath = folder;
        }
    }

    [Test, Explicit("Exercise a supplied lunar cache with automatic and CPU-only terrain.")]
    public void MeasureSettledGlobe() {
        var folder = LunarAtlasAssets.FolderPath;
        LunarAtlasAssets.FolderPath = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_PERF_CACHE")
            ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_PERF_CACHE.");
        try {
            var atlas = ResizeFixture(out var panel);
            using var settings = panel.AtlasSettings;
            settings.AtlasGpuPhoto = settings.AtlasGpuRelief = true;
            SelectDisplayMode(atlas, "Globe photo");
            panel.SetAtlasZoom(7);
            WaitForAtlas(() => atlas.IsPhotoViewportSettled && atlas.Map.ShadowDetail != null, atlas, 60);
            foreach (bool gpu in new[] { true, false }) {
                settings.AtlasGpuPhoto = settings.AtlasGpuRelief = gpu;
                var centre = ViewMiddle(atlas);
                var previous = atlas.Map.ShadowDetail?.Mask;
                long start = LunarGpuRelief.CompletedRenders.Shadows;
                atlas.BeginDrag(centre, allowRotation: true);
                atlas.MoveDrag(centre + new Vector(gpu ? 60 : -60, 10));
                atlas.MoveDrag(centre + new Vector(gpu ? 80 : -80, 20));
                var timer = Stopwatch.StartNew();
                atlas.EndDrag();
                WaitForAtlas(() => atlas.IsPhotoViewportSettled && atlas.Map.ShadowDetail is { } current &&
                    !ReferenceEquals(current.Mask, previous), atlas, 60);
                var mask = atlas.Map.ShadowDetail.Value.Mask;
                long renders = LunarGpuRelief.CompletedRenders.Shadows - start;
                TestContext.Out.WriteLine($"Settled 7x GPU allowed {gpu}, GPU shadows {renders}, {mask.PixelWidth}x{mask.PixelHeight}, {timer.ElapsedMilliseconds} ms");
                if (!gpu) Assert.That(renders, Is.Zero);
                else if (Environment.GetEnvironmentVariable("UNPHASED_REQUIRE_GPU_SHADOWS") == "1")
                    Assert.That(renders, Is.Positive, LunarGpuRelief.FailureReason ?? "No GPU shadow dispatch");
            }
        } finally {
            host.Content = null;
            LunarGpuPhoto.Clear();
            LunarGpuRelief.Clear();
            LunarElevation.Invalidate();
            LunarAtlasRenderer.InvalidateColor();
            LunarAtlasAssets.FolderPath = folder;
        }
    }

    [Test]
    public void AtlasReviewSaturnLabels() {
        var shared = PluginSettings.Shared;
        var atlas = ResizeFixture(out var panel);
        using var settings = panel.AtlasSettings;
        Assert.That(PluginSettings.Shared, Is.SameAs(shared));
        Assert.That(settings, Is.Not.SameAs(PluginSettings.Shared));
        atlas.MercuryFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "mercury-atlas");
        atlas.SwitchBody(false, true, "saturn");
        WaitForAtlas(() => atlas.Detail.Source != null && atlas.CapturePrintJob(true) != null, atlas, 20);
        Assert.That(atlas.SaturnLabels.IsChecked, Is.False);
        SelectOption(atlas.DisplayMode, "Globe view");
        void Toggle(CheckBox control, bool enabled) {
            control.IsChecked = enabled;
            control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Toggle(atlas.SaturnLabels, true);
        WaitForAtlas(() => atlas.RingAnnotations.Source is DrawingImage { Drawing: DrawingGroup g } && g.Children.Count > 1, atlas, 20);
        Toggle(atlas.SaturnRings, false);
        WaitForAtlas(() => atlas.RingAnnotations.Source == null, atlas);
        Assert.That(atlas.SaturnLabels.IsEnabled, Is.False);
        Toggle(atlas.SaturnRings, true);
        WaitForAtlas(() => atlas.RingAnnotations.Source != null, atlas);
        atlas.SwitchBody(false);
        WaitForAtlas(() => atlas.Map.ShadowMask != null, atlas);
        atlas.SwitchBody(false, true, "saturn");
        WaitForAtlas(() => atlas.RingAnnotations.Source != null, atlas);
        Assert.That(atlas.SaturnLabels.IsChecked, Is.True);
        using (var reopened = new PluginSettings(ProfilesWithNoSite(), resizeSettingsPath)) {
            reopened.Initialize();
            Assert.That(reopened.ViewerPreferences("saturn")["RingLabels"].GetBoolean(), Is.True);
        }
        if (Environment.GetEnvironmentVariable("UNPHASED_SATURN_IDLE_SECONDS") is string duration) {
            int redraws = 0;
            atlas.FramePublication = (_, accepted) => { if (accepted) redraws++; };
            using var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            long memory = process.PrivateMemorySize64;
            var time = Stopwatch.StartNew();
            double last = 0, gap = 0;
            WaitForAtlas(() => {
                double now = time.Elapsed.TotalMilliseconds;
                gap = Math.Max(gap, now - last);
                last = now;
                return now > 1000 * int.Parse(duration);
            }, atlas, int.Parse(duration) + 10);
            process.Refresh();
            TestContext.Out.WriteLine($"Saturn idle {time.Elapsed.TotalSeconds:F2}s frames {redraws} CPU {(process.TotalProcessorTime-cpu).TotalSeconds:F2}s private bytes delta {process.PrivateMemorySize64-memory} maximum dispatch sample interval {gap:F1}ms");
            atlas.FramePublication = null;
        }
    }
}
