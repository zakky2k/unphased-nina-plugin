// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moq;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner {
    public partial class PlannerPanelWiringTests {
        private sealed record DisplayModeSample(DateTimeOffset Instant, double PreviewMs, double SettledMs,
            int DiskMaskPixels, int ShadowCropWidth, int ShadowCropHeight, int PhotoCropWidth, int PhotoCropHeight,
            long GpuPhotos, long GpuShadows, long GpuSlopes);

        private sealed record DisplayModeCase(string Mode, string Zoom, double Magnification, string ShadowQuality,
            string Acceleration, int ViewportWidth, int ViewportHeight, DisplayModeSample[] Samples);

        [Test, Explicit("Measures settled Atlas redraws through the normal controls with the installed cache.")]
        public void BenchmarkAtlasDisplayModes() {
            string cache = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_PERF_CACHE")
                ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_PERF_CACHE to the installed cache directory.");
            string output = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_ACCEL_OUTPUT")
                ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_ACCEL_OUTPUT to the benchmark output directory.");
            string previousCache = LunarAtlasAssets.FolderPath;
            LunarAtlasAssets.FolderPath = cache;
            var target = HwndSource.FromHwnd(new WindowInteropHelper(host).Handle).CompositionTarget;
            var previousMode = target.RenderMode;
            try {
                var site = new Site(50.0755, 14.4378, 0);
                var reference = new DateTimeOffset(2026, 1, 28, 8, 0, 0, TimeSpan.Zero);
                var geometry = LunarAtlasGeometry.Calculate(reference, site);
                var crater = LunarProjection.Direction(9.62, -20.08);
                var sunAltitude = Math.Asin(Vector3.Dot(crater, geometry.Sun)) * 180 / Math.PI;
                Assert.That(sunAltitude, Is.GreaterThan(0), "The Copernicus crop must include sunlight.");
                var before = reference.AddMinutes(-4);
                var instants = new[] { reference, reference.AddSeconds(10), reference.AddSeconds(20) };
                var dpi = VisualTreeHelper.GetDpi(host);
                const int viewportWidth = 1280, viewportHeight = 1024;
                host.Width = (viewportWidth + 48) / dpi.DpiScaleX;
                host.Height = (viewportHeight + 270) / dpi.DpiScaleY;
                target.RenderMode = RenderMode.SoftwareOnly;
                var profile = ProfilesWithNoSite();
                using var settings = new PluginSettings(profile, Path.Combine(output, "settings.json"));
                settings.Initialize();
                var panel = new PlannerDockableVM(profile,
                    new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
                settings.SiteLatOverride = "50.0755";
                settings.SiteLonOverride = "14.4378";
                settings.AtlasGpuPhoto = settings.AtlasGpuRelief = false;
                settings.AtlasShadowIntensity = .7;
                settings.AtlasOverlayDetail = .2;
                panel.AtlasFullShadowResolution = false;
                panel.AtlasInstant = before;
                var root = Panel(panel);
                var atlas = Only<LunarAtlasView>(root);
                panel.ShowAtlasCommand.Execute(null);
                foreach (var group in Visual<ControlGroup>(root).ToArray())
                    group.SetCurrentValue(ControlGroup.IsExpandedProperty, ReferenceEquals(group, atlas.Options));
                var scale = VisualTreeHelper.GetDpi(atlas.Viewport);
                atlas.Viewport.Width = viewportWidth / scale.DpiScaleX;
                atlas.Viewport.Height = viewportHeight / scale.DpiScaleY;
                host.UpdateLayout();
                Assert.That(atlas.Viewport.ActualWidth * scale.DpiScaleX, Is.EqualTo(viewportWidth).Within(1));
                Assert.That(atlas.Viewport.ActualHeight * scale.DpiScaleY, Is.EqualTo(viewportHeight).Within(1));
                atlas.Orientation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var orientationMenu = atlas.Orientation.ContextMenu;
                orientationMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Moon North Up"))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                orientationMenu.IsOpen = false;

                var cases = new List<DisplayModeCase>();
                var metadata = new {
                    ReferenceUtc = reference, Site = site, CopernicusSunAltitudeDegrees = sunAltitude,
                    Photo = LunarAtlasAssets.Selected(false)?.Cache ?? "bundled",
                    Elevation = LunarAtlasAssets.Selected(true)?.Cache ?? "bundled",
                    Polar = LunarAtlasAssets.SelectedPolar()?.Key ?? "off",
                    Regional = LunarRegionalPhoto.Selected()?.Key ?? "off",
                    Wac = LunarWacPhoto.Enabled, ShadowIntensity = settings.AtlasShadowIntensity,
                    WpfTier = RenderCapability.Tier >> 16
                };
                var reportPath = Path.Combine(output, "display-modes.json");
                var json = new JsonSerializerOptions { WriteIndented = true };
                bool cpuOnly = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_PERF_DISPLAY_CPU_ONLY") == "1";
                bool[] profiles = cpuOnly ? [false] : [false, true];
                var evidence = WpfEvidence.Start(panel, root, atlas, target, false);

                foreach (bool gpu in profiles) {
                    string acceleration = gpu ? "GPU enabled" : "CPU only";
                    target.RenderMode = gpu ? RenderMode.Default : RenderMode.SoftwareOnly;
                    settings.AtlasGpuPhoto = settings.AtlasGpuRelief = gpu;
                    foreach (string mode in new[] { "Atlas", "Photo", "Globe view", "Globe photo" }) {
                        bool isGlobe = mode.StartsWith("Globe", StringComparison.Ordinal);
                        bool isPhoto = mode is "Photo" or "Globe photo";
                        panel.ResetZoomCommand.Execute(null);
                        panel.AtlasInstant = before;
                        WaitFor(() => atlas.Status.Text.Length == 0 && atlas.Map.ShadowMask != null, "starting frame");
                        SelectDisplayMode(atlas, mode);
                        WaitFor(() => atlas.Status.Text.Length == 0, mode);
                        if (gpu && mode == "Photo") {
                            LunarGpuPhoto.Warm().WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
                            WaitFor(() => !LunarGpuRelief.IsPreparing, "GPU terrain preparation");
                        }

                        foreach (bool maximum in new[] { false, true }) {
                            string zoom = maximum ? "Maximum" : "Full disk";
                            if (maximum) {
                                atlas.CentreOnCopernicus();
                                Assert.That(panel.AtlasZoom, Is.EqualTo(panel.BoundAtlasZoom(double.MaxValue)));
                                evidence?.CheckCentre();
                            }
                            foreach (bool full in new[] { false, true }) {
                                string quality = full ? "High" : "Low";
                                string label = $"{acceleration} · {mode} · {zoom} · {quality}";
                                panel.AtlasFullShadowResolution = full;
                                var viewportDpi = VisualTreeHelper.GetDpi(atlas.Viewport);
                                int width = (int)Math.Ceiling(atlas.Viewport.ActualWidth * viewportDpi.DpiScaleX);
                                int height = (int)Math.Ceiling(atlas.Viewport.ActualHeight * viewportDpi.DpiScaleY);
                                double diskPixels = (Math.Min(atlas.Viewport.ActualWidth, atlas.Viewport.ActualHeight) - 16)
                                    * viewportDpi.DpiScaleX;
                                bool shadowCrop = !isGlobe && (maximum || diskPixels > 1536);
                                bool photoCrop = isPhoto && (maximum || diskPixels > LunarAtlasRenderer.FrameSize);
                                TestContext.Progress.WriteLine($"Measuring {label} at {panel.AtlasZoom:P0}.");

                                Draw(before.AddMinutes(2)); // Let this viewport and its caches settle before measurement.
                                var measurements = instants.Select(Draw).ToArray();
                                if (!gpu) Assert.That(measurements.All(s => s.GpuPhotos + s.GpuShadows + s.GpuSlopes == 0));
                                cases.Add(new(mode, zoom, panel.AtlasZoom, quality, acceleration, width, height, measurements));
                                File.WriteAllText(reportPath, JsonSerializer.Serialize(new { Metadata = metadata, Cases = cases }, json));
                                if (evidence != null && full && !isGlobe) {
                                    foreach (var size in new[] { (960, 768), (viewportWidth, viewportHeight) }) {
                                        var timer = Stopwatch.StartNew();
                                        atlas.Viewport.Width = size.Item1 / scale.DpiScaleX;
                                        atlas.Viewport.Height = size.Item2 / scale.DpiScaleY;
                                        host.UpdateLayout();
                                        double layout = timer.Elapsed.TotalMilliseconds;
                                        WaitFor(() => atlas.Status.Text.Length == 0 && evidence.Resized(isPhoto), "resize and redraw");
                                        evidence.Frame("resize", mode, timer.Elapsed.TotalMilliseconds, layout,
                                            shot: $"size-{cases.Count}-{size.Item1}");
                                    }
                                }

                                DisplayModeSample Draw(DateTimeOffset instant) {
                                    var previousMask = atlas.Map.ShadowMask;
                                    var previousShadow = atlas.Map.ShadowDetail?.Mask;
                                    var previousPhoto = atlas.Detail.Source;
                                    long photoFrames = LunarGpuPhoto.CompletedFrames;
                                    var reliefFrames = LunarGpuRelief.CompletedRenders;
                                    var clock = Stopwatch.StartNew();
                                    panel.AtlasInstant = instant;
                                    WaitFor(() => atlas.Status.Text.Length == 0 && atlas.Map.ShadowMask is { } mask &&
                                        !ReferenceEquals(mask, previousMask), $"{label} overview");
                                    double previewMs = clock.Elapsed.TotalMilliseconds;
                                    WaitFor(() => (!isGlobe || atlas.Map.ShadowMask?.PixelWidth == LunarAtlasView.GlobeShadowSize) &&
                                        (!shadowCrop || atlas.Map.ShadowDetail is { } freshShadow && !ReferenceEquals(freshShadow.Mask, previousShadow)) &&
                                        (!photoCrop || atlas.Detail.Source is BitmapSource freshPhoto && !ReferenceEquals(freshPhoto, previousPhoto)),
                                        $"{label} refinement");
                                    var shadow = shadowCrop ? atlas.Map.ShadowDetail?.Mask : null;
                                    var photo = photoCrop ? atlas.Detail.Source as BitmapSource : null;
                                    var finishedRelief = LunarGpuRelief.CompletedRenders;
                                    double elapsed = clock.Elapsed.TotalMilliseconds;
                                    if (instant >= reference)
                                        evidence?.Frame("display", mode, elapsed,
                                            shot: instant == reference && full ? $"display-{cases.Count}" : null);
                                    return new(instant, previewMs, elapsed, atlas.Map.ShadowMask.PixelWidth,
                                        shadow?.PixelWidth ?? 0, shadow?.PixelHeight ?? 0, photo?.PixelWidth ?? 0, photo?.PixelHeight ?? 0,
                                        LunarGpuPhoto.CompletedFrames - photoFrames, finishedRelief.Shadows - reliefFrames.Shadows,
                                        finishedRelief.Slopes - reliefFrames.Slopes);
                                }
                            }
                        }
                    }
                }
                Assert.That(cases.Count, Is.EqualTo(16 * profiles.Length));

                void WaitFor(Func<bool> ready, string stage) {
                    var clock = Stopwatch.StartNew();
                    while (!ready()) {
                        atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                        if (atlas.Status.Text.StartsWith("Unable to render", StringComparison.Ordinal))
                            Assert.Fail($"{stage}: {atlas.Status.Text}");
                        if (clock.Elapsed > TimeSpan.FromMinutes(3))
                            Assert.Fail($"Timed out waiting for {stage}. {atlas.Status.Text}");
                        Thread.Sleep(2);
                    }
                }
            } finally {
                host.Content = null;
                LunarGpuPhoto.Clear();
                LunarGpuRelief.Clear();
                LunarElevation.Invalidate();
                LunarAtlasRenderer.InvalidateColor();
                LunarAtlasAssets.FolderPath = previousCache;
                target.RenderMode = previousMode;
            }
        }
    }
}
