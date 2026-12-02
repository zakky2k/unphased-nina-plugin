// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

[NonParallelizable, Apartment(ApartmentState.STA)]
public sealed class LunarAccelerationBenchmark {
    private static readonly Site Prague = new(50.0755, 14.4378, 250);
    private static readonly DateTimeOffset Instant = new(2027, 3, 18, 19, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private sealed record Motion(string View, string Presentation, int WpfTier, int Frames,
        double FramesPerSecond, double MedianFrameMs, double P95FrameMs);
    private sealed record Candidate(string CaseSha256, string Device, double[] Milliseconds);

    [Test, Explicit("Replays two polar viewport crops and reports the CPU savings from skipping night-side detail.")]
    public void MeasureDaySideOnlyDetail() {
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague);
        var target = LunarProjection.Direction(87.9403, -51.0219);
        var originalFrame = new LunarProjection(geometry, false);
        Assert.That(originalFrame.TryProject(target, out var centre), Is.True);
        var sun = Vector3.Normalize(originalFrame.Right - Vector3.Dot(originalFrame.Right, target) * target);
        const int width = 768, height = 512;
        var crop = new Rect(centre.X - .024, centre.Y - .016, .048, .032);
        foreach (var replay in new[] {
            (Name: "mixed", Sun: sun), (Name: "night", Sun: Vector3.Normalize(sun - target * .03f))
        }) {
            var frame = new LunarProjection(geometry with { Sun = replay.Sun }, false);
            var times = new Dictionary<bool, List<double>> { [false] = [], [true] = [] };
            foreach (bool dayOnly in new[] { false, true, true, false }) {
                var counts = new LunarShadowRelief.MarchCounters();
                var watch = Stopwatch.StartNew();
                LunarShadowRelief.Render(frame, crop, width, height, CancellationToken.None,
                    refineEdges: true, includeSlope: false, grazingSunlight: true, counters: counts,
                    daySideDetail: dayOnly);
                double shadowMs = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                using var wac = LunarWacPhoto.OpenInstalled();
                LunarAtlasRenderer.RenderWithSlopeLighting(frame, crop, width, height, CancellationToken.None,
                    false, detail: true, wacPhoto: wac, daySideDetail: dayOnly);
                times[dayOnly].Add(watch.Elapsed.TotalMilliseconds);
                TestContext.Progress.WriteLine($"{replay.Name} dayOnly={dayOnly}: {shadowMs:F1} ms shadow, "
                    + $"{times[dayOnly][^1]:F1} ms photo, {counts.Rays:N0} rays, {counts.Probes:N0} probes.");
                if (dayOnly && replay.Name == "night") Assert.That(counts.Rays, Is.Zero);
            }
        }
    }

    [Test, Explicit("Uses a live WPF window and writes the motion results and a CPU shadow reference.")]
    public void MeasureGlobePresentationAndCompareShadowBackend() {
        string output = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_ACCEL_OUTPUT")
            ?? Path.Combine(Path.GetTempPath(), "lunar-acceleration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague);
        var motion = new List<Motion>();
        foreach (bool photo in new[] { false, true }) {
            foreach (var mode in new[] { RenderMode.Default, RenderMode.SoftwareOnly }) {
                var result = MeasureMotion(geometry, photo, mode);
                motion.Add(result);
                TestContext.Progress.WriteLine($"{result.View} {result.Presentation}: {result.FramesPerSecond:F1} fps; "
                    + $"p95 {result.P95FrameMs:F1} ms");
            }
        }
        File.WriteAllText(Path.Combine(output, "globe-motion.json"), JsonSerializer.Serialize(motion, Json));

        var frame = new LunarProjection(geometry, horizonUp: false);
        Assert.That(frame.TryProject(LunarProjection.Direction(87.9403, -51.0219), out var centre), Is.True);
        const int width = 1024, height = 640, zoom = 48;
        const double cropHeight = 2d / zoom, cropWidth = cropHeight * width / height;
        var crop = new Rect(centre.X - cropWidth / 2, centre.Y - cropHeight / 2, cropWidth, cropHeight);
        var elevation = LunarAtlasAssets.Selected(true);
        var caps = LunarAtlasAssets.SelectedPolar();
        var inputs = (caps?.Caps ?? []).Concat(elevation == null ? [] : new[] { elevation });
        var shadowCase = new {
            Scene = "Hermite A", Instant, Observer = Prague, Width = width, Height = height, Zoom = zoom,
            Bounds = new { crop.X, crop.Y, crop.Width, crop.Height },
            Elevation = elevation?.Cache ?? "bundled", Caps = caps?.Key ?? "off",
            Inputs = inputs.Select(asset => new { asset.Cache, Sha256 = Digest(asset.Path) }).ToArray(),
            IncludeSlope = false, RefineEdges = true, GrazingSunlight = true, DaySideDetail = true
        };
        var caseBytes = JsonSerializer.SerializeToUtf8Bytes(shadowCase, Json);
        string caseHash = Convert.ToHexString(SHA256.HashData(caseBytes));
        File.WriteAllBytes(Path.Combine(output, "shadow-case.json"), caseBytes);
        var times = new double[3];
        BitmapSource mask = null;
        for (int i = 0; i < times.Length; i++) {
            var clock = Stopwatch.StartNew();
            mask = LunarShadowRelief.Render(frame, crop, width, height, CancellationToken.None,
                refineEdges: true, includeSlope: false, grazingSunlight: true, daySideDetail: true);
            times[i] = clock.Elapsed.TotalMilliseconds;
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(mask));
        using (var png = File.Create(Path.Combine(output, "cpu-shadow.png"))) encoder.Save(png);

        var candidate = CompareCandidate(Environment.GetEnvironmentVariable("UNPHASED_LUNAR_ACCEL_SHADOW_RESULT"),
            caseHash, mask, Percentile(times, .5));
        File.WriteAllText(Path.Combine(output, "shadow-timing.json"), JsonSerializer.Serialize(
            new { CaseSha256 = caseHash, CpuMilliseconds = times, CpuMedianMs = Percentile(times, .5), Candidate = candidate }, Json));
        TestContext.Progress.WriteLine($"CPU shadow median {Percentile(times, .5):F0} ms. Results in {output}");
    }

    private static Motion MeasureMotion(LunarAtlasGeometry geometry, bool photo, RenderMode mode) {
        const int viewWidth = 720, viewHeight = 540, warmup = 8, samples = 48;
        var image = new Image { Width = 512, Height = 512 };
        var map = new LunarVectorMap();
        var panel = new Grid { Background = Brushes.Black };
        panel.Children.Add(image);
        panel.Children.Add(map);
        map.SetViewport(new Point(viewWidth / 2, viewHeight / 2), 256);
        var window = new Window {
            Width = viewWidth, Height = viewHeight, Content = panel, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false
        };
        var intervals = new List<double>(samples);
        var pump = new DispatcherFrame();
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        timeout.Tick += (_, _) => pump.Continue = false;
        TimeSpan? previousFrame = null;
        long start = 0;
        int step = 0;
        void Draw(object sender, EventArgs e) {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (previousFrame == now) return;
            previousFrame = now;
            long tick = Stopwatch.GetTimestamp();
            if (step > warmup) intervals.Add(Stopwatch.GetElapsedTime(start, tick).TotalMilliseconds);
            if (intervals.Count == samples) {
                pump.Continue = false;
                return;
            }
            start = tick;
            var projection = new LunarProjection(geometry, false, new LunarGlobeView(15, -20 + 3 * step++));
            if (photo) image.Source = LunarAtlasRenderer.Render(projection, new Rect(-1, -1, 2, 2),
                LunarAtlasView.GlobePreviewSize, LunarAtlasView.GlobePreviewSize, CancellationToken.None);
            map.SetFrame(projection, atlas: !photo, night: false, movingGlobe: true);
        }

        try {
            window.Show();
            var target = ((HwndSource)PresentationSource.FromVisual(window)).CompositionTarget;
            target.RenderMode = mode;
            CompositionTarget.Rendering += Draw;
            timeout.Start();
            Dispatcher.PushFrame(pump);
        } finally {
            timeout.Stop();
            CompositionTarget.Rendering -= Draw;
            window.Close();
        }
        Assert.That(intervals, Has.Count.EqualTo(samples), "Run the benchmark in an interactive Windows session.");
        return new(photo ? "Photo" : "Vector", mode.ToString(), RenderCapability.Tier >> 16, intervals.Count,
            1000 / intervals.Average(), Percentile(intervals, .5), Percentile(intervals, .95));
    }

    private static object CompareCandidate(string folder, string caseHash, BitmapSource cpu, double cpuMs) {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var candidate = JsonSerializer.Deserialize<Candidate>(File.ReadAllText(Path.Combine(folder, "gpu-timing.json")));
        Assert.That(candidate?.CaseSha256, Is.EqualTo(caseHash), "The GPU output must replay the same shadow case.");
        Assert.That(candidate.Milliseconds, Has.Length.GreaterThanOrEqualTo(3));
        Assert.That(candidate.Milliseconds.All(ms => double.IsFinite(ms) && ms > 0), Is.True);
        Assert.That(candidate.Device, Is.Not.Empty);
        using var file = File.OpenRead(Path.Combine(folder, "gpu-shadow.png"));
        var gpu = BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Assert.That((gpu.PixelWidth, gpu.PixelHeight), Is.EqualTo((cpu.PixelWidth, cpu.PixelHeight)));
        var reference = Bgra(cpu);
        var actual = Bgra(gpu);
        long sum = 0, changed = 0;
        for (int i = 3; i < reference.Length; i += 4) {
            int delta = Math.Abs(reference[i] - actual[i]);
            sum += delta;
            if (delta >= 16) changed++;
        }
        double pixels = (double)cpu.PixelWidth * cpu.PixelHeight, median = Percentile(candidate.Milliseconds, .5);
        return new { candidate.Device, candidate.Milliseconds, MedianMs = median, Speedup = cpuMs / median,
            MeanAlphaError = sum / pixels, PercentOfPixelsWithAlphaErrorAtLeast16 = 100 * changed / pixels };
    }

    private static string Digest(string path) {
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    private static double Percentile(IEnumerable<double> values, double fraction) {
        var sorted = values.Order().ToArray();
        return sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];
    }

    private static byte[] Bgra(BitmapSource source) {
        var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = bitmap.PixelWidth * 4;
        var bytes = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(bytes, stride, 0);
        return bytes;
    }
}
