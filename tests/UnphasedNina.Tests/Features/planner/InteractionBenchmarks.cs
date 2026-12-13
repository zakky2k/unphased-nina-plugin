// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CosineKitty;
using Moq;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner {
    public partial class PlannerPanelWiringTests {
        private const int InteractionWidth = 1280, InteractionHeight = 1024;
        private static readonly DateTimeOffset InteractionInstant = new(2026, 1, 28, 8, 0, 0, TimeSpan.Zero);

        private sealed record InteractionSamples(string Name, double[] Samples, string Unit = "ms");

        private static readonly FramingTarget[] InteractionTargets = [
            new("M 31", "M 31", 0.7123, 41.269, "GALXY"),
            new("M 33", "M 33", 1.5641, 30.660, "GALXY"),
            new("M 42", "M 42", 5.588, -5.390, "BRTNB"),
            new("M 45", "M 45", 3.790, 24.117, "OPNCL"),
            new("M 1", "M 1", 5.5756, 22.015, "SNREM"),
            new("M 35", "M 35", 6.1497, 24.333, "OPNCL"),
            new("M 44", "M 44", 8.6728, 19.667, "OPNCL"),
            new("M 81", "M 81", 9.9259, 69.065, "GALXY"),
            new("M 82", "M 82", 9.9313, 69.679, "GALXY"),
            new("NGC 1499", "California Nebula", 4.055, 36.422, "BRTNB"),
        ];

        [Test, Explicit("Replays a loaded Planner scrub and Atlas navigation with Compact - MedDetail.")]
        public void BenchmarkPlannerAndAtlasNavigation() => RunInteractionBenchmark((panel, root, atlas) => {
            var planner = panel.Planner;
            var night = planner.SelectedNight;
            double atlasMinute = (InteractionInstant - night.Payload.FrameNoon).TotalMinutes;
            Assert.That(atlasMinute, Is.InRange(0, night.Chart.FrameMinutes));
            OpenGroups(root, "OVERLAYS", "CHART ELEMENTS");
            host.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(root);
            var capture = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
                (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            double[] scrubTimes = Enumerable.Range(0, 41)
                .Select(i => night.Chart.FrameMinutes * (.15 + .7 * i / 40)).ToArray();
            var evidence = WpfEvidence.Start(panel, root, atlas, HwndSource.FromHwnd(new WindowInteropHelper(host).Handle).CompositionTarget, true);
            int index = -41;
            Scrub();
            var scrub = Enumerable.Range(0, 3).SelectMany(_ => Scrub()).ToArray();

            var cold = SwitchToAtlas(cold: true);
            var warm = Enumerable.Range(0, 3).Select(_ => {
                panel.ShowPlannerCommand.Execute(null);
                host.UpdateLayout();
                PumpInteractionUi();
                return SwitchToAtlas(cold: false);
            }).ToArray();

            if (evidence != null) {
                var previous = atlas.Map.ShadowMask;
                var clock = Stopwatch.StartNew();
                panel.AtlasInstant = InteractionInstant.AddMinutes(1);
                WaitInteraction(() => atlas.Status.Text.Length == 0 && atlas.Map.ShadowMask != null &&
                    !ReferenceEquals(previous, atlas.Map.ShadowMask), atlas, "changed instant");
                evidence.Frame("changed", "Atlas", clock.Elapsed.TotalMilliseconds);
                panel.AtlasInstant = InteractionInstant;
                WaitInteraction(() => atlas.Status.Text.Length == 0 && atlas.Map.ShadowMask != null, atlas, "restore");
            }
            var results = new List<InteractionSamples> {
                new("Planner scrub redraw (median)", scrub),
                new("Planner scrub redraw (p95)", [P95(scrub)]),
                new("Atlas switch (first frame, cold)", [cold]),
                new("Atlas switch (first frame, warm)", warm),
            };
            foreach (string mode in new[] { "Photo", "Globe photo" }) {
                SelectDisplayMode(atlas, mode);
                WaitInteraction(() => atlas.IsPhotoViewportSettled, atlas, mode + " starting frame");
                double maximum = panel.BoundAtlasZoom(double.MaxValue);
                Assert.That(maximum, Is.GreaterThan(2));
                var zoomIn = new List<double>();
                var zoomOut = new List<double>();
                for (int repeat = 0; repeat < 3; repeat++) {
                    zoomIn.Add(ZoomSweep(1, maximum, mode));
                    zoomOut.Add(ZoomSweep(maximum, 1, mode));
                }
                results.Add(new($"{mode} zoom in to {maximum.ToString("P0", CultureInfo.InvariantCulture)} (settled)", zoomIn.ToArray()));
                results.Add(new($"{mode} zoom out to full disk (settled)", zoomOut.ToArray()));
            }
            return results;

            double[] Scrub() => scrubTimes.Select(minute => {
                long start = Stopwatch.GetTimestamp();
                planner.SetMouseScrub(minute);
                host.UpdateLayout();
                double layout = evidence == null ? 0 : Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                PumpInteractionUi();
                capture.Clear();
                capture.Render(root);
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (index >= 0) evidence?.Scrub(index, layout, elapsed, capture);
                index++;
                return elapsed;
            }).ToArray();

            double SwitchToAtlas(bool cold) {
                planner.SetMouseScrub(atlasMinute);
                var oldMask = atlas.Map.ShadowMask;
                long start = Stopwatch.GetTimestamp();
                panel.ShowAtlasCommand.Execute(null);
                PumpInteractionUi();
                // Reopening the same instant can immediately reuse the existing image.
                WaitInteraction(() => atlas.IsVisible && atlas.Status.Text.Length == 0 &&
                    atlas.Map.ShadowMask is { } mask && (!cold || !ReferenceEquals(mask, oldMask)),
                    atlas, cold ? "first Atlas frame" : "warm Atlas frame");
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                evidence?.Frame(cold ? "cold" : "warm", "Atlas", elapsed,
                    reused: ReferenceEquals(oldMask, atlas.Map.ShadowMask), shot: cold ? "first-atlas" : null);
                return elapsed;
            }

            double ZoomSweep(double from, double to, string mode) {
                const int steps = 12, intervalMs = 80;
                var clock = Stopwatch.StartNew();
                for (int i = 1; i < steps; i++) {
                    WaitUntil(clock, i * intervalMs);
                    panel.SetAtlasZoom(from * Math.Pow(to / from, (double)i / steps));
                }
                WaitUntil(clock, steps * intervalMs);
                long start = Stopwatch.GetTimestamp();
                panel.SetAtlasZoom(to);
                WaitInteraction(() => atlas.IsPhotoViewportSettled, atlas, $"{mode} at {to:P0}");
                Assert.That(panel.AtlasZoom, Is.EqualTo(to));
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                evidence?.Frame(to == 1 ? "out" : "in", mode, elapsed);
                return elapsed;
            }
        }, loadPlanner: true);

        [Test, Explicit("Replays a fixed drag on Photo Globe at 200% zoom with Compact - MedDetail.")]
        public void BenchmarkPhotoGlobeRotation() => MeasurePhotoGlobeRotation(requireCompact: true);

        [Test, Explicit("Replay the same rotation on the saved detailed cache specified by UNPHASED_LUNAR_PERF_CACHE.")]
        public void BenchmarkSavedCachePhotoGlobeRotation() => MeasurePhotoGlobeRotation(requireCompact: false);

        private void MeasurePhotoGlobeRotation(bool requireCompact) => RunInteractionBenchmark((panel, _, atlas) => {
            panel.ShowAtlasCommand.Execute(null);
            panel.AtlasInstant = InteractionInstant;
            WaitInteraction(() => atlas.Map.ShadowMask != null, atlas, "initial Atlas frame");
            const int durationMs = 3000, updates = 90, repeats = 3;
            var intervals = new List<double>();
            var first = new List<double>();
            var counts = new List<double>();
            var settled = new List<double>();
            for (int run = 0; run < repeats; run++) {
                // Leaving globe mode resets the camera for the next replay.
                SelectDisplayMode(atlas, "Atlas");
                WaitInteraction(() => atlas.Status.Text.Length == 0, atlas, "reset globe camera");
                SelectDisplayMode(atlas, "Globe photo");
                panel.SetAtlasZoom(2);
                WaitInteraction(() => atlas.IsPhotoViewportSettled, atlas, "Photo Globe at 200%");
                Assert.That(panel.AtlasZoom, Is.EqualTo(2));

                var center = new Point(atlas.Viewport.ActualWidth / 2, atlas.Viewport.ActualHeight / 2);
                var dpi = VisualTreeHelper.GetDpi(atlas.Viewport);
                var path = new Vector(384 / dpi.DpiScaleX, 96 / dpi.DpiScaleY);
                var preview = atlas.Surface.Source;
                var arrivals = new List<double>();
                atlas.BeginDrag(center, allowRotation: true);
                var clock = Stopwatch.StartNew();
                for (int step = 1; step <= updates; step++) {
                    WaitUntil(clock, durationMs * step / (double)updates, ObserveFrame);
                    atlas.MoveDrag(center + path * (step / (double)updates));
                }
                ObserveFrame();
                long released = Stopwatch.GetTimestamp();
                atlas.EndDrag();
                WaitInteraction(() => atlas.IsPhotoViewportSettled, atlas, "Photo Globe after release");
                settled.Add(Stopwatch.GetElapsedTime(released).TotalMilliseconds);
                Assert.That(arrivals, Has.Count.GreaterThanOrEqualTo(2), "The drag must publish enough preview frames to measure intervals.");
                first.Add(arrivals[0]);
                counts.Add(arrivals.Count);
                intervals.AddRange(arrivals.Zip(arrivals.Skip(1), (a, b) => b - a));

                void ObserveFrame() {
                    if (atlas.Surface.Source is not BitmapSource bitmap ||
                        bitmap.PixelWidth != LunarAtlasView.GlobePreviewSize || ReferenceEquals(preview, bitmap)) return;
                    preview = bitmap;
                    arrivals.Add(clock.Elapsed.TotalMilliseconds);
                }
            }
            return [
                new("Photo Globe 200% preview frame interval (median)", intervals.ToArray()),
                new("Photo Globe 200% preview frame interval (p95)", [P95(intervals)]),
                new("Photo Globe 200% first preview", first.ToArray()),
                new("Photo Globe 200% preview frames", counts.ToArray(), "frames"),
                new("Photo Globe 200% release to settled", settled.ToArray()),
            ];
        }, loadPlanner: false, requireCompact: requireCompact);

        private void RunInteractionBenchmark(Func<PlannerDockableVM, FrameworkElement, LunarAtlasView, IReadOnlyList<InteractionSamples>> measure,
            bool loadPlanner, bool requireCompact = true) {
            var cache = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_PERF_CACHE")
                ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_PERF_CACHE to Compact - MedDetail.");
            var output = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_ACCEL_OUTPUT")
                ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_ACCEL_OUTPUT to the benchmark output directory.");
            var previousCache = LunarAtlasAssets.FolderPath;
            LunarAtlasAssets.FolderPath = cache;
            var target = HwndSource.FromHwnd(new WindowInteropHelper(host).Handle).CompositionTarget;
            var previousMode = target.RenderMode;
            try {
                if (requireCompact) {
                    Assert.That(LunarAtlasAssets.Selected(false)?.Cache, Is.AnyOf("color-8k.jpg", "color-16k.jpg"));
                    Assert.That(LunarAtlasAssets.Selected(true)?.Cache, Is.EqualTo("elevation-16.zlib"));
                } else {
                    Assert.That(LunarAtlasAssets.HasPhotoCache, Is.True, "The selected cache must contain photography.");
                }
                target.RenderMode = RenderMode.SoftwareOnly;
                var dpi = VisualTreeHelper.GetDpi(host);
                host.Width = (InteractionWidth + 48) / dpi.DpiScaleX;
                host.Height = (InteractionHeight + 270) / dpi.DpiScaleY;
                var profile = ProfilesWithNoSite();
                using var settings = new PluginSettings(profile, Path.Combine(output, "settings.json"));
                settings.Initialize();
                settings.SiteLatOverride = "50.0755";
                settings.SiteLonOverride = "14.4378";
                settings.ObservatoryTimeZoneId = "UTC";
                settings.AtlasGpuPhoto = settings.AtlasGpuRelief = false;
                settings.AtlasShadowIntensity = .7;
                settings.AtlasOverlayDetail = .2;
                settings.ShowStartupMessages = false;
                var panel = new PlannerDockableVM(profile, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object,
                    null, settings, BenchmarkOverlayAltitude);
                panel.AtlasFullShadowResolution = false;
                if (loadPlanner) {
                    var planner = panel.Planner;
                    planner.SelectedDate = InteractionInstant;
                    planner.GlyphStyle = PlanetGlyphStyle.Photorealistic;
                    planner.ChartVisibility.Value = ChartElements.Default;
                    foreach (var targetObject in InteractionTargets) planner.AddFramingTarget(targetObject);
                    planner.SelectAllPlanetsCommand.Execute(null);
                    planner.SelectAllTargetsCommand.Execute(null);
                    Assert.That(planner.Planets.Count(planet => planet.Enabled), Is.EqualTo(8));
                    Assert.That(planner.Targets.Count(item => item.Enabled), Is.EqualTo(10));
                }
                var root = Panel(panel);
                var atlas = Only<LunarAtlasView>(root);
                var scale = VisualTreeHelper.GetDpi(atlas.Viewport);
                atlas.Viewport.Width = InteractionWidth / scale.DpiScaleX;
                atlas.Viewport.Height = InteractionHeight / scale.DpiScaleY;
                host.UpdateLayout();
                if (loadPlanner) {
                    var planner = panel.Planner;
                    WaitInteraction(() => !planner.Busy && planner.SelectedNight?.MorningDay == InteractionInstant.Date &&
                        planner.OverlayTracks.Count == 17, atlas, "all Planner tracks");
                    Assert.That(planner.OverlayLegend.All(item => item.ShowCurve), Is.True);
                }
                var result = measure(panel, root, atlas);
                Assert.That(atlas.Viewport.ActualWidth * scale.DpiScaleX, Is.EqualTo(InteractionWidth).Within(1));
                Assert.That(atlas.Viewport.ActualHeight * scale.DpiScaleY, Is.EqualTo(InteractionHeight).Within(1));
                File.WriteAllLines(Path.Combine(output, "samples.jsonl"), result.Select(item => JsonSerializer.Serialize(item)));
            } finally {
                host.Content = null;
                LunarElevation.Invalidate();
                LunarAtlasRenderer.InvalidateColor();
                LunarAtlasAssets.FolderPath = previousCache;
                target.RenderMode = previousMode;
            }
        }

        // Position calculations happen before measurement. Keep the fixture portable
        // across machines without shipping the host application's native ephemeris files.
        private static double BenchmarkOverlayAltitude(OverlayChoice choice, Site site, DateTimeOffset instant) {
            var time = new AstroTime(instant.UtcDateTime);
            var observer = new Observer(site.Lat, site.Lon, site.Elev);
            Equatorial coordinates;
            if (choice.Planet is { } planet) {
                coordinates = Astronomy.Equator(Enum.Parse<Body>(planet.ToString()), time, observer,
                    EquatorEpoch.OfDate, Aberration.Corrected);
            } else {
                const double radians = Math.PI / 180;
                double ra = choice.Target.RightAscensionHours * 15 * radians;
                double dec = choice.Target.DeclinationDegrees * radians;
                var vector = new AstroVector(Math.Cos(ra) * Math.Cos(dec), Math.Sin(ra) * Math.Cos(dec), Math.Sin(dec), time);
                coordinates = Astronomy.EquatorFromVector(Astronomy.RotateVector(Astronomy.Rotation_EQJ_EQD(time), vector));
            }
            return Astronomy.Horizon(time, observer, coordinates.ra, coordinates.dec, Refraction.None).altitude;
        }

        private static double P95(IEnumerable<double> values) {
            var sorted = values.Order().ToArray();
            return sorted[(int)Math.Ceiling(sorted.Length * .95) - 1];
        }

        private static void PumpInteractionUi() =>
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        private static void WaitUntil(Stopwatch clock, double deadlineMs, Action observe = null) {
            while (clock.Elapsed.TotalMilliseconds < deadlineMs) {
                PumpInteractionUi();
                observe?.Invoke();
                Thread.Sleep(2);
            }
        }

        private static void WaitInteraction(Func<bool> ready, LunarAtlasView atlas, string stage) {
            var timer = Stopwatch.StartNew();
            while (!ready()) {
                PumpInteractionUi();
                if (atlas.Status.Text.StartsWith("Unable to render", StringComparison.Ordinal) ||
                    timer.Elapsed > TimeSpan.FromMinutes(2))
                    Assert.Fail($"Waiting for {stage}: {atlas.Status.Text}");
                Thread.Sleep(2);
            }
        }
    }
}
