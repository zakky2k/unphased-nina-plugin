// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Moq;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner {
    public partial class PlannerPanelWiringTests {
        private static readonly JsonSerializerOptions ReplayJson = new(JsonSerializerDefaults.Web);
        private static readonly FieldInfo RawPlannerWindow =
            typeof(NightPlannerVM).GetField("window", BindingFlags.Instance | BindingFlags.NonPublic);
        private sealed record CacheTrial(string State, string FirstNight, int Nights, string Zone, double Latitude,
            double Longitude, long Start, long End, long Marker, long[] Times);
        private sealed record CacheReplay(CacheTrial[] Trials, int DelayMs);

        [Test, Explicit("Run through the Developer native Planner comparison.")]
        public void ReplayPlannerCacheNavigation() {
            var input = Environment.GetEnvironmentVariable("UNPHASED_PLANNER_REPLAY");
            var output = TestContext.CurrentContext.WorkDirectory;
            var replay = JsonSerializer.Deserialize<CacheReplay>(File.ReadAllText(input), ReplayJson);
            Assert.That(replay.DelayMs, Is.AnyOf(0, 300));
            var target = HwndSource.FromHwnd(new WindowInteropHelper(host).Handle).CompositionTarget;
            target.RenderMode = RenderMode.SoftwareOnly;
            host.Width = 1280;
            host.Height = 940;
            var runs = new Dictionary<string, object>();
            foreach (var trial in replay.Trials) {
                runs.Add(trial.State, MeasureCacheNavigation(trial, replay.DelayMs, output));
                File.WriteAllText(Path.Combine(output, "observations.json"), JsonSerializer.Serialize(runs, ReplayJson));
            }
        }

        private object MeasureCacheNavigation(CacheTrial trial, int delay, string output) {
            var expected = DateTime.ParseExact(trial.FirstNight, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var condition = trial.State.Split('-')[1];
            var initial = condition switch {
                "cold" => expected.AddDays(-130),
                "edge" => expected.AddDays(-(NightPlannerVM.FutureNights - NightPlannerVM.EdgeNights)),
                "warm" => expected.AddDays(-1),
                _ => throw new ArgumentException(trial.State)
            };
            var profiles = ProfilesWithNoSite();
            using var settings = new PluginSettings(profiles, Path.Combine(output, trial.State + "-settings.json"));
            settings.Initialize();
            settings.SiteLatOverride = trial.Latitude.ToString(CultureInfo.InvariantCulture);
            settings.SiteLonOverride = trial.Longitude.ToString(CultureInfo.InvariantCulture);
            var zone = TimeZoneInfo.FindSystemTimeZoneById(trial.Zone);
            settings.ObservatoryTimeZoneId = settings.ObservatoryTimeZones.Any(x => x.Key == trial.Zone)
                ? trial.Zone : TimeZoneInfo.TryConvertIanaIdToWindowsId(trial.Zone, out var windowsId) ? windowsId : zone.Id;
            settings.ShowStartupMessages = false;
            var panel = new PlannerDockableVM(profiles,
                new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
            var planner = panel.Planner;
            planner.SelectedDateForPicker = initial;
            planner.SetZoom(trial.Nights);
            planner.ResetPlanetsCommand.Execute(null);
            planner.Planets.Single(choice => choice.Name == "Moon").Enabled = true;
            Assert.That(planner.MoonOverlayVisible, Is.True);
            planner.ChartVisibility.Value = ChartElements.Default;
            var root = Panel(panel);
            try {
                var chart = (NightChartControl)root.FindName("NightChart");
                OpenGroups(root, "DATE");
                host.UpdateLayout();
                var picker = Only<DatePicker>(root);
                planner.EnsureComputed();
                WaitForCacheReplay(() => !planner.Busy && chart.Row?.MorningDay == initial, planner);
                planner.SetScrub(TimeSpan.FromMilliseconds(trial.Marker - trial.Start).TotalMinutes);
                var first = RawWindow(planner);
                var previous = chart.Row;
                var source = PresentationSource.FromVisual(chart);
                var dpi = VisualTreeHelper.GetDpi(root);
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
                    (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY,
                    PixelFormats.Pbgra32);
                bitmap.Render(root);
                bitmap.Clear();

                if (condition == "edge") {
                    picker.SetCurrentValue(DatePicker.SelectedDateProperty, expected.AddDays(-1));
                    WaitForCacheReplay(() => !planner.Busy && chart.Row?.MorningDay == expected.AddDays(-1), planner);
                    previous = chart.Row;
                    Assert.That(RawWindow(planner), Is.EqualTo(first), "edge preparation must retain the original window");
                }
                var readyRow = planner.Nights.SingleOrDefault(r => r.MorningDay == expected);
                bool sawBusy = false;
                using var process = Process.GetCurrentProcess();
                process.Refresh();
                long baselineBytes = process.WorkingSet64;
                long peakBytes = baselineBytes;
                using var sampler = new Timer(_ => {
                    using var sample = Process.GetCurrentProcess();
                    var value = sample.WorkingSet64;
                    long current;
                    do {
                        current = Interlocked.Read(ref peakBytes);
                    } while (value > current && Interlocked.CompareExchange(ref peakBytes, value, current) != current);
                }, null, 10, 10);
                long started = Stopwatch.GetTimestamp();
                if (condition == "cold") {
                    picker.SetCurrentValue(DatePicker.SelectedDateProperty, expected);
                } else {
                    var key = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Up) {
                        RoutedEvent = UIElement.PreviewKeyDownEvent,
                    };
                    chart.RaiseEvent(key);
                    Assert.That(key.Handled, Is.True);
                }
                sawBusy = planner.Busy;
                if (delay != 0) Thread.Sleep(delay);
                WaitForCacheReplay(() => {
                    sawBusy |= planner.Busy;
                    if (chart.Row?.MorningDay != expected || ReferenceEquals(chart.Row, previous) ||
                        chart.Row.Chart.FrameMinutes != (trial.End - trial.Start) / 60000.0) return false;
                    // A seven-night edge row can claim the new span before the
                    // extension supplies all of the Sun and Moon points.
                    var payload = chart.Row.Payload;
                    return payload.SunSeries.Last().Time.ToUnixTimeMilliseconds() >= trial.End &&
                        payload.MoonSamples.Last().Time.ToUnixTimeMilliseconds() >= trial.End;
                }, planner);
                var accepted = chart.Row.Chart;
                bool acceptedPreparedRow = ReferenceEquals(chart.Row, readyRow);
                host.UpdateLayout();
                bitmap.Render(root);
                double chartMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                var acceptedMarker = MarkerAt(accepted);
                WaitForCacheReplay(() => !planner.Busy && chart.Row?.MorningDay == expected, planner);
                double settledMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                sampler.Change(Timeout.Infinite, Timeout.Infinite);
                process.Refresh();
                long residentBytes = process.WorkingSet64;
                var frame = chart.Row.Chart;
                var marker = MarkerAt(frame);
                Assert.That(acceptedMarker, Is.EqualTo(marker), "the first accepted chart and settled chart retain the same marker");
                var last = RawWindow(planner);
                var dayPayloads = last.Where(p => p.FrameNoon.ToUnixTimeMilliseconds() >= trial.Start &&
                    p.FrameNoon.ToUnixTimeMilliseconds() < trial.End).ToArray();
                var windows = new List<long[]>();
                int[] darkMinutes = new int[dayPayloads.Length], moonlessMinutes = new int[dayPayloads.Length];
                for (int i = 0; i < dayPayloads.Length; i++) {
                    var p = dayPayloads[i];
                    var w = ObservingWindows.For(p);
                    darkMinutes[i] = w.DarkMinutes;
                    moonlessMinutes[i] = w.MoonlessMinutes;
                    long At(double minute) => p.FrameNoon.AddMinutes(minute).ToUnixTimeMilliseconds();
                    windows.AddRange(w.Dark.Select(window => new long[] { i, 0, At(window.Start), At(window.End) }));
                    windows.AddRange(w.Moonless.Select(window => new long[] { i, 1, At(window.Start), At(window.End) }));
                }
                var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
                bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
                int firstPixel = BitConverter.ToInt32(pixels, 0);
                int differentPixels = Enumerable.Range(1, pixels.Length / 4 - 1)
                    .Count(i => BitConverter.ToInt32(pixels, 4 * i) != firstPixel);
                long[] Point(NightChartVM drawn, long ms) {
                    var stamp = DateTimeOffset.FromUnixTimeMilliseconds(ms);
                    return new long[] { ms, (long)Math.Round(drawn.SunAltitudeAt(stamp) * 1000),
                        (long)Math.Round(drawn.MoonAltitudeAt(stamp) * 1000),
                        (long)Math.Round(drawn.MoonIllumAt(stamp) * 10000) };
                }
                var series = trial.Times.Select(ms => Point(frame, ms)).ToArray();
                if (!ReferenceEquals(accepted, frame))
                    Assert.That(trial.Times.Select(ms => Point(accepted, ms)).ToArray(), Is.EqualTo(series));
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(Path.Combine(output, trial.State + ".png"))) png.Save(stream);
                var beforeDates = first.Select(p => p.FrameNoon.ToUnixTimeMilliseconds()).ToArray();
                var afterDates = last.Select(p => p.FrameNoon.ToUnixTimeMilliseconds()).ToArray();
                int reused = last.Count(p => first.Any(old => ReferenceEquals(old, p)));
                if (condition == "warm") {
                    planner.PrevNight();
                    WaitForCacheReplay(() => chart.Row?.MorningDay == initial && !planner.Busy, planner);
                    planner.NextNight();
                    WaitForCacheReplay(() => chart.Row?.MorningDay == expected && !planner.Busy, planner);
                    Assert.That(chart.Row, Is.SameAs(readyRow));
                }
                return new {
                    chartMs, settledMs, baselineBytes, residentBytes, peakBytes = Math.Max(peakBytes, residentBytes),
                    sawBusy, acceptedPreparedRow, reused, beforeDates, afterDates,
                    differentPixels, width = bitmap.PixelWidth, height = bitmap.PixelHeight, marker,
                    date = chart.Row.MorningDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    zoom = planner.ZoomNights, siteZone = chart.Row.Payload.TimeZone.Id,
                    latitude = chart.Row.Payload.Location.Lat, longitude = chart.Row.Payload.Location.Lon,
                    start = frame.Payload.FrameNoon.ToUnixTimeMilliseconds(),
                    end = frame.TimeAtMinutes(frame.FrameMinutes).ToUnixTimeMilliseconds(),
                    darkMinutes, moonlessMinutes, series, windows,
                };

                long? MarkerAt(NightChartVM drawn) => planner.ScrubMinutes is double minutes
                    ? drawn.TimeAtMinutes(minutes).ToUnixTimeMilliseconds() : null;
            } finally {
                host.Content = null;
            }
        }

        private static NightPayload[] RawWindow(NightPlannerVM planner) =>
            ((IEnumerable<NightPayload>)RawPlannerWindow.GetValue(planner)).ToArray();

        private static void WaitForCacheReplay(Func<bool> ready, NightPlannerVM planner) {
            var timer = Stopwatch.StartNew();
            do {
                PumpInteractionUi();
                if (ready()) return;
                if (timer.Elapsed.TotalSeconds > 25) Assert.Fail($"Planner did not settle: {planner.StatusText}");
                Thread.Sleep(1);
            } while (true);
        }
    }
}
