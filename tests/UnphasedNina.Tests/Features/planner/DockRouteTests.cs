// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Tests.Features.planner;

public partial class PlannerPanelWiringTests {
    private static void SelectMarsPhoto(LunarAtlasView atlas) {
        atlas.DisplayMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var menu = atlas.DisplayMode.ContextMenu;
        menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "View from Earth")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
    }

    [Test]
    public void DockManifestUsesExactBytesAndRejectsAmbiguousIdentity() {
        var dir = Directory.CreateTempSubdirectory();
        try {
            var path = Path.Combine(dir.FullName, LunarImageCache.SetManifestName);
            Assert.That(DockEvidence.Read(dir.FullName, false), Is.Null);
            var id = "recipe-20260128-080000-abcdef12";
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { id, label = "private label" });
            File.WriteAllBytes(path, bytes);
            var identity = DockEvidence.Read(dir.FullName, false);
            Assert.That(identity.Id, Is.EqualTo(id));
            Assert.That(identity.Digest, Is.EqualTo(Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant()));
            File.AppendAllText(path, " ");
            Assert.That(DockEvidence.Read(dir.FullName, false), Is.Not.EqualTo(identity));
            File.WriteAllText(path, """{"id":"private name"}""");
            Assert.That(DockEvidence.Read(dir.FullName, false), Is.Null);
            File.WriteAllText(path, """{"id":"recipe-20260128-080000-abcdef12","id":"other"}""");
            Assert.That(DockEvidence.Read(dir.FullName, false), Is.Null);
        } finally { dir.Delete(true); }
    }

    [Test]
    public void DeployedMoonRetainsDigestAndLayersWithoutInventoryId() {
        var dir = Directory.CreateTempSubdirectory();
        try {
            var path = Path.Combine(dir.FullName, LunarImageCache.SetManifestName);
            string[] layers = ["color-16k.jpg", "elevation-16.zlib"];
            foreach (var layer in layers) File.WriteAllBytes(Path.Combine(dir.FullName, layer), [42]);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new {
                version = 1, label = "not an identifier", files = layers.Select(name => new { path = name, bytes = 1 })
            });
            File.WriteAllBytes(path, bytes);
            var expected = new DockEvidence.Identity(null, Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant(), layers[0], layers[1]);
            Assert.That(DockEvidence.Read(dir.FullName, false), Is.EqualTo(expected));
            File.AppendAllText(path, " ");
            Assert.That(DockEvidence.Read(dir.FullName, false).Digest, Is.Not.EqualTo(expected.Digest));
            File.WriteAllBytes(path, bytes);
            File.WriteAllText(Path.Combine(dir.FullName, "photo-selected.txt"), "bundled");
            Assert.That(DockEvidence.Read(dir.FullName, false), Is.EqualTo(expected with { Photo = "bundled" }));
            File.WriteAllBytes(Path.Combine(dir.FullName, MarsCache.ManifestName), bytes);
            Assert.That(DockEvidence.Read(dir.FullName, true), Is.Null);
            foreach (var invalid in new[] { "{}", """{"version":1,"files":[]}""",
                         """{"version":2,"files":[{}]}""", """{"version":1,"files":[{}],"id":null}""",
                         """{"version":1,"files":[{}],"id":"private"}""" }) {
                File.WriteAllText(path, invalid);
                Assert.That(DockEvidence.Read(dir.FullName, false), Is.Null);
            }
        } finally { dir.Delete(true); }
    }

    [Test]
    public void DockIsolationDisarmAndReload() {
        var dir = Directory.CreateTempSubdirectory("dock-isolation-");
        var path = Environment.GetEnvironmentVariable("UNPHASED_DOCK_TRACE");
        var optIn = Environment.GetEnvironmentVariable("UNPHASED_DOCK_ISOLATED");
        try {
            Environment.SetEnvironmentVariable("UNPHASED_DOCK_TRACE", dir.FullName);
            Environment.SetEnvironmentVariable("UNPHASED_DOCK_ISOLATED", null);
            var atlas = ResizeFixture(out var panel);
            using var settings = panel.AtlasSettings;
            Assert.That(panel.Observation, Is.Null);
            Assert.That(dir.GetFiles(), Is.Empty);
            Environment.SetEnvironmentVariable("UNPHASED_DOCK_ISOLATED", "1");
            var first = DockObserver.Arm(panel);
            Assert.That(DockObserver.Arm(panel), Is.Null);
            first.Begin("test");
            first.Dispose();
            Assert.That(panel.Observation, Is.Null);
            Assert.That(first.Trace.Completion.Wait(TimeSpan.FromSeconds(5)));
            var second = DockObserver.Arm(panel);
            Assert.That(second.Current, Is.Null);
            try {
                WaitForAtlas(() => dir.GetFiles("*.partial").Length == 1, atlas);
                string name = dir.GetFiles("*.partial").Single().Name;
                File.WriteAllText(Path.Combine(dir.FullName, name[5..37] + ".stop"), "");
                WaitForAtlas(() => panel.Observation == null, atlas);
                Assert.That(second.Trace.Completion.Wait(TimeSpan.FromSeconds(5)));
                Assert.That(dir.GetFiles("*.jsonl"), Has.Length.EqualTo(2));
            } finally { second.Dispose(); }
        } finally {
            Environment.SetEnvironmentVariable("UNPHASED_DOCK_ISOLATED", optIn);
            Environment.SetEnvironmentVariable("UNPHASED_DOCK_TRACE", path);
            dir.Delete(true);
        }
    }

    [Test, Explicit("Compact Moon and optional Mars fixture, offscreen only")]
    public void ObserveDockRoute() {
        var root = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_ACCEL_OUTPUT");
        string route = Environment.GetEnvironmentVariable("UNPHASED_DOCK_ROUTE");
        bool marsShadow = route is "mars-shadow" or "mars-blend", marsDisplay = marsShadow || route == "mars-display", moonShadow = route == "moon-shadow";
        Assert.That(Directory.Exists(root), Is.False);
        Directory.CreateDirectory(root);
        var path = Environment.GetEnvironmentVariable("UNPHASED_DOCK_TRACE");
        var optIn = Environment.GetEnvironmentVariable("UNPHASED_DOCK_ISOLATED");
        try {
            Environment.SetEnvironmentVariable("UNPHASED_DOCK_TRACE", root);
            Environment.SetEnvironmentVariable("UNPHASED_DOCK_ISOLATED", "1");
            DockTrace trace = null;
            RunInteractionBenchmark((panel, _, atlas) => {
                trace = panel.Observation.Trace;
                bool gpu = Environment.GetEnvironmentVariable("UNPHASED_DOCK_GPU") == "1";
                if (gpu) panel.AtlasSettings.AtlasGpuPhoto = panel.AtlasSettings.AtlasGpuRelief = true;
                void Settled(string kind) {
                    WaitInteraction(() => trace.Current?.Done == true, atlas, kind);
                    var current = trace.Current;
                    Assert.That(current.Kind, Is.EqualTo(kind));
                    Assert.That(current.Settled, Is.True, kind);
                    PumpInteractionUi();
                }
                panel.Planner.SetMouseScrub((InteractionInstant - panel.Planner.SelectedNight.Payload.FrameNoon).TotalMinutes);
                panel.ShowAtlasCommand.Execute(null);
                Settled("first");
                if (moonShadow) {
                    Assert.That(atlas.Map.ShadowMask, Is.Not.Null);
                    var overview = atlas.Map.ShadowMask;
                    panel.ShowPlannerCommand.Execute(null);
                    Settled("planner");
                    panel.ShowAtlasCommand.Execute(null);
                    Settled("warm");
                    Assert.That(atlas.Map.ShadowMask, Is.SameAs(overview));

                    SelectDisplayMode(atlas, "Photo");
                    Settled("redraw");
                    panel.AtlasFullShadowResolution = true;
                    atlas.CentreOnCopernicus();
                    WaitInteraction(() => atlas.IsPhotoViewportSettled && trace.Current?.Done == true, atlas, "refined Copernicus");
                    Assert.That(trace.Current.Settled, Is.True);
                    Assert.That(atlas.Map.ShadowDetail, Is.Not.Null);
                    var refined = trace.Current.Id;
                    if (Environment.GetEnvironmentVariable("UNPHASED_DOCK_IMAGES") == "1")
                        atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    var detail = atlas.Map.ShadowDetail.Value;
                    var rasters = new {
                        cold = new { overview.PixelWidth, overview.PixelHeight },
                        zoomedOverview = new { atlas.Map.ShadowMask.PixelWidth, atlas.Map.ShadowMask.PixelHeight },
                        crop = new { detail.Bounds.X, detail.Bounds.Y, detail.Bounds.Width, detail.Bounds.Height,
                            detail.Mask.PixelWidth, detail.Mask.PixelHeight }
                    };
                    Assert.That(rasters.zoomedOverview.PixelWidth, Is.EqualTo(1536), "Full-resolution overview at the maximum zoom");
                    panel.ResetZoomCommand.Execute(null);
                    WaitInteraction(() => trace.Current?.Done == true && trace.Current.Id != refined &&
                        atlas.IsPhotoViewportSettled, atlas, "return to fit");
                    Assert.That(trace.Current.Settled, Is.True);
                    Assert.That(atlas.Map.ShadowDetail, Is.Null);
                    var fit = trace.Current.Id;
                    if (Environment.GetEnvironmentVariable("UNPHASED_DOCK_IMAGES") == "1")
                        atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

                    atlas.ShadowLevel.Value = 0;
                    panel.AtlasInstant = InteractionInstant.AddSeconds(20);
                    Settled("time");
                    File.WriteAllText(Path.Combine(root, "moon-shadow-actions.json"),
                        JsonSerializer.Serialize(new { refined, fit, shadowsOff = trace.Current.Id, rasters }));
                    panel.ShowPlannerCommand.Execute(null);
                    Settled("planner");
                    return [];
                }
                if (marsDisplay) {
                    var fixture = Environment.GetEnvironmentVariable("UNPHASED_MARS_DOCK_FIXTURE");
                    Assert.That(fixture, Is.Not.Null.And.Not.Empty);
                    Assert.That(File.Exists(Path.Combine(fixture, MarsCache.ManifestName)), Is.True);
                    atlas.MarsFolder = fixture;
                    panel.AtlasFullShadowResolution = true;
                    atlas.SwitchBody(true);
                    Settled("body");
                    Assert.That(trace.Current.Scene.Body, Is.EqualTo("Mars"));
                    Assert.That(atlas.Detail.Source, Is.Not.Null);
                    // These routes exercise the Globe camera before the photo or shadow sequence.
                    SelectOption(atlas.DisplayMode, "Globe view");
                    Settled("redraw");
                    if (marsShadow) {
                        int Frame() {
                            if (Environment.GetEnvironmentVariable("UNPHASED_DOCK_IMAGES") == "1")
                                atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                            return trace.Current.Id;
                        }
                        int cold = Frame();
                        panel.AtlasInstant = InteractionInstant.AddSeconds(20);
                        Settled("time");
                        int warm = Frame();
                        // Pin the globe camera without introducing mouse timing into paired runs.
                        typeof(LunarAtlasView).GetMethod("SetDisplayMode",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                            .Invoke(atlas, new object[] { new LunarGlobeView(18.38, 77.45), true });
                        int Zoom(double value) {
                            int previous = trace.Current.Id;
                            panel.SetAtlasZoom(value);
                            WaitInteraction(() => trace.Current?.Done == true && trace.Current.Id != previous,
                                atlas, "Jezero zoom");
                            Assert.That(trace.Current.Settled, Is.True);
                            Assert.That(panel.AtlasZoom, Is.EqualTo(value));
                            return Frame();
                        }
                        var blends = route == "mars-blend"
                            ? new[] { Zoom(5.25), Zoom(7.75), Zoom(5.25) } : Array.Empty<int>();
                        int refined = Zoom(32);
                        var peak = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64;
                        atlas.ShadowLevel.Value = 0;
                        panel.AtlasInstant = InteractionInstant.AddSeconds(40);
                        Settled("time");
                        int off = Frame();
                        File.WriteAllText(Path.Combine(root, "mars-shadow-actions.json"),
                            JsonSerializer.Serialize(new { cold, warm, refined, off, peak, blends }));
                        panel.ShowPlannerCommand.Execute(null);
                        Settled("planner");
                        return [];
                    }
                    SelectMarsPhoto(atlas);
                    Settled("redraw");
                    atlas.ShadowLevel.Value = .55;
                    panel.AtlasInstant = InteractionInstant.AddSeconds(20);
                    Settled("time");
                    Assert.That(atlas.Detail.Source, Is.Not.Null);
                    panel.ShowPlannerCommand.Execute(null);
                    Settled("planner");
                    return [];
                }
                // M12: the Photo controls reduced the available height while the whole disk was in flight.
                var scale = VisualTreeHelper.GetDpi(atlas.Viewport);
                void Layout(int w, int h) => ResizeAtlas(atlas, w / scale.DpiScaleX, h / scale.DpiScaleY);
                Layout(974, 906);
                Settled("resize");
                void SwitchAndResize(string label, string mode, int before, int after) {
                    SelectDisplayMode(atlas, label);
                    var opening = trace.Current;
                    Assert.That(opening.Scene.Height, Is.EqualTo(before));
                    Assert.That(opening.First, Is.Zero);
                    int owner = opening.BaseRequest;
                    Layout(974, after);
                    Assert.That(trace.Current.Id, Is.EqualTo(opening.Id), label + " lost its opening action");
                    Settled("redraw");
                    Assert.That(trace.Current, Is.SameAs(opening));
                    Assert.That(opening.BaseRequest, Is.EqualTo(owner));
                    Assert.That(opening.Scene.Mode, Is.EqualTo(mode));
                    Assert.That(opening.Scene.Height, Is.EqualTo(after));
                    Assert.That(opening.First, Is.Positive);
                }
                SwitchAndResize("Globe photo", "globe-photo", 906, 812);
                var originalCamera = trace.Current.Scene.CameraToken;
                Assert.That(originalCamera, Is.Positive);
                var middle = ViewMiddle(atlas);
                var initial = atlas.Map.CoordinatesAt(middle);
                atlas.BeginDrag(middle, allowRotation: true);
                atlas.MoveDrag(middle + new Vector(69, 32));
                atlas.EndDrag();
                Settled("redraw");
                var rotatedCamera = trace.Current.Scene.CameraToken;
                Assert.That(rotatedCamera, Is.GreaterThan(originalCamera));
                var rotated = atlas.Map.CoordinatesAt(middle);
                Assert.That(rotated, Is.Not.Null.And.Not.EqualTo(initial));
                SwitchAndResize("Globe view", "globe-map", 812, 906);
                Assert.That(trace.Current.Scene.CameraToken, Is.EqualTo(rotatedCamera));
                Assert.That(atlas.Map.CoordinatesAt(ViewMiddle(atlas)), Is.EqualTo(rotated));
                SwitchAndResize("Atlas", "map", 906, 812);
                Layout(974, 906);
                Settled("resize");
                SwitchAndResize("Photo", "photo", 906, 812);
                Layout(InteractionWidth, InteractionHeight);
                Settled("resize");
                panel.AtlasInstant = InteractionInstant.AddMinutes(2);
                Settled("time");
                panel.AtlasInstant = InteractionInstant;
                Settled("time");
                panel.ShowPlannerCommand.Execute(null);
                Settled("planner");
                panel.ShowAtlasCommand.Execute(null);
                Settled("warm");
                Assert.That(panel.AtlasInstant, Is.EqualTo(InteractionInstant));
                panel.ShowPlannerCommand.Execute(null);
                Settled("planner");
                panel.Planner.ClearScrub();
                panel.ShowAtlasCommand.Execute(null);
                Assert.That((DateTimeOffset.UtcNow - panel.AtlasInstant).Duration().TotalSeconds, Is.LessThan(5));
                Settled("warm");
                Assert.That(trace.Current.Scene.ReferenceUtc, Is.Null);
                panel.AtlasInstant = InteractionInstant.AddSeconds(20);
                Settled("time");
                panel.AtlasFullShadowResolution = true;
                atlas.CentreOnCopernicus();
                WaitInteraction(() => atlas.IsPhotoViewportSettled, atlas, "Copernicus");
                if (gpu) {
                    LunarGpuPhoto.Warm().WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
                    WaitInteraction(() => !LunarGpuRelief.IsPreparing, atlas, "GPU preparation");
                    var photos = LunarGpuPhoto.CompletedFrames;
                    var relief = LunarGpuRelief.CompletedRenders;
                    panel.AtlasInstant = InteractionInstant;
                    Settled("time");
                    var end = LunarGpuRelief.CompletedRenders;
                    TestContext.Progress.WriteLine($"Isolated GPU control action {trace.Current.Id} · " +
                        $"photos {LunarGpuPhoto.CompletedFrames - photos}, masks {end.Shadows - relief.Shadows}, slopes {end.Slopes - relief.Slopes}");
                    panel.AtlasInstant = InteractionInstant.AddSeconds(20);
                    Settled("time");
                }
                var zoom = panel.BoundAtlasZoom(double.MaxValue);
                var dpi = VisualTreeHelper.GetDpi(atlas.Viewport);
                var anchor = (ViewMiddle(atlas) - new Point(atlas.DiskPosition.X, atlas.DiskPosition.Y)) /
                    (atlas.Disk.Width * zoom / 2) - new Vector(1, 1);
                VerifyAtlasAnchor(atlas, anchor, zoom);
                foreach (var width in new[] { 960, 1280 }) {
                    ResizeAtlas(atlas, (width + 7) / dpi.DpiScaleX, width * .8 / dpi.DpiScaleY);
                    ResizeAtlas(atlas, width / dpi.DpiScaleX, width * .8 / dpi.DpiScaleY);
                    Settled("resize");
                    Assert.That(trace.Current.Scene.Width, Is.EqualTo(width));
                    VerifyAtlasAnchor(atlas, anchor, zoom);
                }
                var mars = Environment.GetEnvironmentVariable("UNPHASED_MARS_DOCK_FIXTURE");
                if (mars != null && File.Exists(Path.Combine(mars, MarsCache.ManifestName))) {
                    atlas.MarsFolder = mars;
                    atlas.SwitchBody(true);
                    Settled("body");
                    Assert.That(trace.Current.Scene.Body, Is.EqualTo("Mars"));
                    Assert.That(atlas.Detail.Source, Is.Not.Null);
                    atlas.SwitchBody(false);
                    Settled("body");
                    VerifyAtlasAnchor(atlas, anchor, zoom);
                    atlas.SwitchBody(true);
                    atlas.SwitchBody(false);
                    Settled("body");
                    Assert.That(trace.Current.Scene.Body, Is.EqualTo("Moon"));
                    VerifyAtlasAnchor(atlas, anchor, zoom);
                } else TestContext.Progress.WriteLine("SKIP M08 · Mars fixture missing");
                panel.ShowPlannerCommand.Execute(null);
                Settled("planner");
                return [];
            }, loadPlanner: true);
            PumpInteractionUi();
            Assert.That(trace.Completion.Wait(TimeSpan.FromSeconds(5)));
            string file = Directory.GetFiles(root, "dock-*.jsonl").Single();
            var records = File.ReadAllLines(file);
            Assert.That(records.Any(line => line.Contains("stale-apply")), Is.False);
            if (!marsDisplay && !moonShadow) {
                Assert.That(records.Any(line => line.Contains("current-utc")), Is.True);
                Assert.That(records.Any(line => line.Contains("unchanged")), Is.True);
            }
            if (moonShadow) {
                using var ids = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "moon-shadow-actions.json")));
                int refined = ids.RootElement.GetProperty("refined").GetInt32();
                int off = ids.RootElement.GetProperty("shadowsOff").GetInt32();
                bool AppliedStage(int actionId, string lane) => records.Any(line => {
                    using var entry = JsonDocument.Parse(line);
                    var e = entry.RootElement;
                    return e.TryGetProperty("action", out var action) && action.GetInt32() == actionId &&
                        e.GetProperty("lane").GetString() == lane &&
                        e.GetProperty("kind").GetString() is "first" or "applied";
                });
                Assert.That(AppliedStage(1, "shadow-overview"), Is.True);
                Assert.That(AppliedStage(refined, "shadow-detail"), Is.True);
                Assert.That(AppliedStage(off, "shadow-overview") || AppliedStage(off, "shadow-detail"), Is.False);
            }
            if (Environment.GetEnvironmentVariable("UNPHASED_DOCK_PUBLIC_SITE") == "prague-v1") {
                using var sidecar = JsonDocument.Parse(File.ReadAllBytes(Directory.GetFiles(root, "*.context.json").Single()));
                var context = sidecar.RootElement;
                Assert.That(context.GetProperty("incomplete").GetBoolean(), Is.False);
                Assert.That(context.GetProperty("build").GetProperty("host").GetString(), Is.EqualTo("offscreen"));
                Assert.That(context.GetProperty("frames").GetArrayLength(), Is.Positive);
                Assert.That(context.GetProperty("inventory")[0].GetProperty("state").GetString(), Is.EqualTo("stable"));
                foreach (var image in Directory.GetFiles(root, "*.png")) {
                    using var stream = File.OpenRead(image);
                    var bitmap = System.Windows.Media.Imaging.BitmapFrame.Create(stream);
                    var pixel = new byte[4];
                    bitmap.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
                    Assert.That(pixel[3], Is.EqualTo(255), "Viewport has a transparent layout margin");
                }
                Assert.That(context.GetProperty("captured").GetArrayLength(),
                    Environment.GetEnvironmentVariable("UNPHASED_DOCK_IMAGES") == "1" ? Is.Positive : Is.Zero);
            }
            using var footer = JsonDocument.Parse(records.Last());
            Assert.That(footer.RootElement.GetProperty("complete").GetBoolean());
        } finally {
            Environment.SetEnvironmentVariable("UNPHASED_DOCK_ISOLATED", optIn);
            Environment.SetEnvironmentVariable("UNPHASED_DOCK_TRACE", path);
        }
    }
}
