// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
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

    [TestCase(false, Explicit = true)]
    [TestCase(true, Explicit = true)]
    public void MeasureSinusIridumGpuPhotoProjection(bool slopeLighting) {
        const int width = 2528, height = 869;
        var target = LunarProjection.Direction(47.50, -31.42);
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague) with { Sun = target };
        var view = new LunarProjection(geometry, false);
        Assert.That(view.TryProject(target, out var centre), Is.True);
        Assert.That(LunarWacPhoto.HasInstalled, Is.True, "Install the WAC sectors first.");
        LunarAtlasRenderer.Render(view, new Rect(-1, -1, 2, 2), 128, 128, CancellationToken.None);
        using var terrain = slopeLighting ? OpenBenchmarkTerrain() : null;
        TestContext.Progress.WriteLine(slopeLighting ? "Photo and GPU slope lighting." : "Photo only.");
        LunarGpuPhoto.Clear();
        try {
            var setup = Stopwatch.StartNew();
            LunarGpuPhoto.Warm().WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
            TestContext.Progress.WriteLine($"Background device, shader and tile-bank preparation: {setup.Elapsed.TotalMilliseconds:F0} ms.");
            foreach (int zoom in new[] { 14, 22 }) {
                double spanY = 2d / zoom, spanX = spanY * width / height;
                var crop = new Rect(centre.X - spanX / 2, centre.Y - spanY / 2, spanX, spanY);
                var cpuTimes = new List<double>();
                var gpuTimes = new List<double>();
                using var token = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                for (int repeat = 0; repeat < 4; repeat++) {
                    if (repeat == 2) crop.Offset(spanX * .025, 0);
                    if (repeat == 3) crop.Offset(-spanX * .025, 0);
                    var gpu = Draw(true, out double gpuMs);
                    var stats = LunarGpuPhoto.LastFrame;
                    Assert.That(stats.RequestedTiles, Is.Positive, "The render must execute the GPU backend.");
                    if (repeat == 1) Assert.That(stats.UploadedTiles, Is.Zero, "A repeated viewport must reuse resident tiles.");
                    if (zoom == 22 && repeat == 0) Assert.That(stats.UploadedTiles, Is.LessThan(stats.RequestedTiles),
                        "A zoom into the same area must reuse some of its tiles.");
                    var cpu = Draw(false, out double cpuMs);
                    AssertPhotoAgreement(cpu.Unlit, gpu.Unlit, width, height, out double mean, out double pct16);
                    if (slopeLighting) AssertPhotoAgreement(cpu.Lit, gpu.Lit, width, height, out mean, out pct16);
                    if (repeat > 0) {
                        cpuTimes.Add(cpuMs);
                        gpuTimes.Add(gpuMs);
                    }
                    TestContext.Progress.WriteLine($"{zoom * 100}% frame {repeat + 1}: CPU {cpuMs:F1} ms, GPU {gpuMs:F1} ms; "
                        + $"{stats.RequestedTiles} tiles, {stats.UploadedTiles} uploaded. Visibility {stats.VisibilityMs:F1}, "
                        + $"tiles {stats.PageLoadMs:F1}, draw/readback {stats.DrawMs:F1} ms. "
                        + $"Mean channel error {mean:F3}; ≥16 in {pct16:F3}%.");
                }
                TestContext.Progress.WriteLine($"{zoom * 100}% repeated/pan median: CPU {cpuTimes.Order().ElementAt(1):F1} ms, "
                    + $"GPU {gpuTimes.Order().ElementAt(1):F1} ms.");

                LunarAtlasRenderer.PhotoFrame Draw(bool gpu, out double ms) {
                    var clock = Stopwatch.StartNew();
                    // Hold slope lighting constant so this comparison isolates the photo GPU option.
                    var gains = terrain?.RenderSlopes(view, crop, width, height);
                    using var wac = LunarWacPhoto.OpenInstalled();
                    var image = LunarAtlasRenderer.RenderPhoto(view, crop, width, height, token.Token, false, null, null,
                        detail: true, wacPhoto: wac, daySideDetail: true, lightingGains: gains, gpuPhoto: gpu);
                    ms = clock.Elapsed.TotalMilliseconds;
                    return image;
                }
            }
        } finally {
            LunarGpuPhoto.Clear();
        }

        static LunarGpuReliefSession OpenBenchmarkTerrain() {
            var dem = LunarAtlasAssets.ElevationOptions.Single(asset => asset.Tiled);
            Assert.That(File.Exists(dem.Path), Is.True, "Install the LOLA 64 ppd DEM first.");
            return new(dem, dem.Path, null, null, null, null, 0);
        }
    }

    private static void AssertPhotoAgreement(BitmapSource cpu, BitmapSource gpu, int width, int height,
        out double mean, out double percentageAtLeast16) {
        byte[] reference = new byte[width * height * 4], actual = new byte[reference.Length];
        cpu.CopyPixels(reference, width * 4, 0);
        gpu.CopyPixels(actual, width * 4, 0);
        long total = 0;
        int large = 0, alpha = 0;
        for (int i = 0; i < reference.Length; i++) {
            int error = Math.Abs(reference[i] - actual[i]);
            total += error;
            if (error >= 16) large++;
            if (i % 4 == 3 && error >= 16) alpha++;
        }
        mean = (double)total / reference.Length;
        percentageAtLeast16 = 100d * large / reference.Length;
        Assert.That(mean, Is.LessThan(1d), "Mean byte error.");
        Assert.That(percentageAtLeast16, Is.LessThan(.25), "Percent of bytes with an error of 16 or more.");
        Assert.That(alpha, Is.LessThan(width * height / 1000), "Alpha edge mismatch.");
    }

    [Test, Explicit("Uses installed WAC and Copernicus photo caches to check the GPU's layer transitions.")]
    public void GpuPhotoPreservesDaylightAndSourceBoundaries() {
        const int width = 768, height = 512;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague);
        LunarGpuPhoto.Clear();
        try {
            LunarGpuPhoto.Warm().WaitAsync(token).GetAwaiter().GetResult();
            Compare("north WAC cap boundary", 60, -26, .00007);
            Compare("south WAC cap boundary", -60, -26, .00007);
            Compare("WAC prime meridian", 22, 0, .00007);
            Compare("NASA full-size base", 8, 24, .00008, wacEnabled: false);
            Compare("WAC terminator and red palette", 20, -30, .00009, terminator: true);

            using var kaguya = LunarRegionalPhoto.NativeKaguya.OpenLayer(detail: true);
            Assert.That(kaguya, Is.Not.Null);
            Compare("Kaguya overview", 9.62, -20.08, .00016, regional: kaguya);
            Compare("Kaguya 512 ppd", 9.62, -20.08, .00007, regional: kaguya);
            Compare("Kaguya native", 9.62, -20.08, .000017, regional: kaguya, cpuSlopes: true);
            string source = Path.Combine(LunarKaguyaProduct.Folder, "TCO_MAP_02_N06E003N03E006SC.tiles");
            if (File.Exists(source)) Compare("Kaguya downloaded source boundary", 4.5, 3, .00006, regional: kaguya);

            using var moonTrek = LunarRegionalPhoto.Kaguya.TryOpen();
            if (moonTrek != null) Compare("Moon Trek overlay edge", 9.62, -20.88, .000065, regional: moonTrek);
            if (LunarPolarPhoto.CachePresent(LunarPolarPhoto.NorthPilotKey)) {
                using var north = LunarPolarPhoto.OpenRequired(LunarPolarPhoto.NorthPilotKey);
                Compare("north polar photo preview", 73, -40, .000055, wacEnabled: false, polar: north);
            }
        } finally {
            LunarGpuPhoto.Clear();
        }

        void Compare(string name, double lat, double lon, double pitch, bool wacEnabled = true, bool terminator = false,
            ILunarRegionalPhoto regional = null, LunarPolarPhoto polar = null, bool cpuSlopes = false) {
            var direction = LunarProjection.Direction(lat, lon);
            var sun = terminator ? Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, direction) + direction * .003f) : direction;
            var frame = new LunarProjection(geometry with { Sun = sun }, false);
            Assert.That(frame.TryProject(direction, out var centre), Is.True, name);
            var crop = new Rect(centre.X - pitch * width / 2, centre.Y - pitch * height / 2, pitch * width, pitch * height);
            var cpu = Draw(false);
            var gpu = Draw(true);
            Assert.That(LunarGpuPhoto.LastFrame.RequestedTiles, Is.Positive, name);
            AssertPhotoAgreement(cpu.Unlit, gpu.Unlit, width, height, out double mean, out double pct16);
            if (cpuSlopes) AssertPhotoAgreement(cpu.Lit, gpu.Lit, width, height, out _, out _);
            TestContext.Progress.WriteLine($"{name}: mean byte error {mean:F3}; ≥16 in {pct16:F3}%.");

            LunarAtlasRenderer.PhotoFrame Draw(bool accelerate) {
                using var wac = wacEnabled ? LunarWacPhoto.OpenInstalled() : null;
                if (cpuSlopes)
                    return LunarAtlasRenderer.RenderWithSlopeLighting(frame, crop, width, height, token, terminator,
                        detail: true, regionalPhoto: regional, polarPhoto: polar, wacPhoto: wac,
                        daySideDetail: true, gpuPhoto: accelerate);
                return new(LunarAtlasRenderer.Render(frame, crop, width, height, token, nightVision: terminator,
                    detail: true, contrast: 1.15, regionalPhoto: regional, polarPhoto: polar, wacPhoto: wac,
                    daySideDetail: true, gpuPhoto: accelerate), null);
            }
        }
    }

    [Test, Explicit("Replays a wide Sinus Iridum viewport using installed WAC tiles.")]
    public void MeasureSinusIridumPhotoAtIntermediateZoom() {
        const int width = 2528, height = 869;
        var target = LunarProjection.Direction(47.50, -31.42);
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague) with { Sun = target };
        var view = new LunarProjection(geometry, false);
        Assert.That(view.TryProject(target, out var centre), Is.True);
        Assert.That(LunarWacPhoto.HasInstalled, Is.True, "Install the WAC sectors first.");
        LunarAtlasRenderer.Render(view, new Rect(-1, -1, 2, 2), 128, 128, CancellationToken.None);
        foreach (int zoom in new[] { 10, 14, 22, 32, 48 }) {
            double spanY = 2d / zoom, spanX = spanY * width / height;
            var crop = new Rect(centre.X - spanX / 2, centre.Y - spanY / 2, spanX, spanY);
            foreach (bool wacEnabled in new[] { false, true }) {
                using var wac = wacEnabled ? LunarWacPhoto.OpenInstalled() : null;
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(16));
                var watch = Stopwatch.StartNew();
                try {
                    var image = LunarAtlasRenderer.Render(view, crop, width, height, limit.Token,
                        detail: true, wacPhoto: wac, daySideDetail: true);
                    var ms = watch.Elapsed.TotalMilliseconds;
                    byte[] pixels = new byte[width * height * 4];
                    image.CopyPixels(pixels, width * 4, 0);
                    TestContext.Progress.WriteLine($"{zoom * 100}% WAC {wacEnabled}: {ms:F0} ms, "
                        + Convert.ToHexString(SHA256.HashData(pixels)));
                } catch (OperationCanceledException) when (limit.IsCancellationRequested) {
                    TestContext.Progress.WriteLine($"{zoom * 100}% WAC {wacEnabled}: exceeded 16 s");
                }
            }
        }
    }

    [Test, Explicit("Checks Direct3D availability and measures the CPU work in a native WAC 304 ppd cache build.")]
    public void ProfileCacheBuildAndCheckGpu() {
        int hr = D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0, [0xb100, 0xb000], 2, 7,
            out var device, out uint level, out var context);
        if (context != IntPtr.Zero) Marshal.Release(context);
        if (device != IntPtr.Zero) Marshal.Release(device);
        TestContext.Progress.WriteLine($"D3D11 hardware device HRESULT 0x{hr:X8}; feature level 0x{level:X4}.");

        string previous = LunarAtlasAssets.FolderPath;
        string folder = Path.Combine(Path.GetTempPath(), "lunar-wac-profile-" + Guid.NewGuid().ToString("N"));
        string source = Environment.GetEnvironmentVariable("UNPHASED_WAC_SOURCE_ARCHIVE") ?? LunarWacInstallation.DefaultArchive;
        var product = LunarWacPhoto.Products.First(item => item.Code == "E300N3150" && item.Pitch == 304);
        LunarAtlasAssets.FolderPath = folder;
        try {
            var profile = new LunarWacBuildProfile();
            var setup = new LunarWacInstallation(product, source, archiveOnly: true, profile);
            Assert.That(setup.ArchiveProblems(), Is.Empty);
            var watch = Stopwatch.StartNew();
            setup.InstallAsync(null, CancellationToken.None).GetAwaiter().GetResult();
            Assert.That(product.InstalledBytes, Is.Positive);
            TestContext.Progress.WriteLine($"Total {watch.Elapsed.TotalSeconds:F2}s, verify originals {Seconds(profile.VerifyInputsTicks):F2}s, "
                + $"convert {Seconds(profile.ConvertTicks):F2}s, validate and commit {Seconds(profile.ValidateAndCommitTicks):F2}s.");
            TestContext.Progress.WriteLine($"Convert wall times: read strips {Seconds(profile.ReadRowsTicks):F2}s, "
                + $"tile bands {Seconds(profile.TileBandTicks):F2}s, write archive {Seconds(profile.WriteArchiveTicks):F2}s.");
            TestContext.Progress.WriteLine($"Overlapping worker totals: sample/filter/encode colour values {Seconds(profile.PixelWorkerTicks):F2}s, "
                + $"PNG encoding {Seconds(profile.EncodeWorkerTicks):F2}s. Output {product.InstalledBytes:N0} bytes.");
            Assert.That(profile.ConvertTicks + profile.VerifyInputsTicks + profile.ValidateAndCommitTicks, Is.Positive);
        } finally {
            File.Delete(product.InstalledPath);
            if (Directory.Exists(folder)) Directory.Delete(folder);
            LunarAtlasAssets.FolderPath = previous;
        }

        static double Seconds(long ticks) => (double)ticks / Stopwatch.Frequency;
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(IntPtr adapter, uint driverType, IntPtr software, uint flags,
        [In] uint[] featureLevels, uint levelCount, uint sdkVersion, out IntPtr device, out uint featureLevel,
        out IntPtr context);

    [Test, Explicit("Measures the elevation sampling used by slope lighting without photo or shadow work.")]
    public void ProfileElevationSampling() {
        const int width = 768, height = 512;
        const float step = .0000625f;
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague);
        var frame = new LunarProjection(geometry, false);
        Assert.That(frame.TryProject(LunarProjection.Direction(87.9403, -51.0219), out var centre), Is.True);
        using var tiles = LunarElevation.OpenDetail(step);
        using var caps = tiles == null ? null : LunarPolarTerrain.TryOpen(LunarAtlasAssets.SelectedPolar());
        var grid = tiles == null ? LunarElevation.Current : LunarElevation.DetailGrid(tiles, caps);
        var positions = new List<(float U, float V, float Latitude)>();
        for (int y = 0; y < height; y++) {
            float sy = (float)centre.Y + (y + .5f - height / 2f) * step;
            for (int x = 0; x < width; x++) {
                float sx = (float)centre.X + (x + .5f - width / 2f) * step;
                if (!frame.TryNormalAt(sx, sy, out var normal, out float emission) || emission <= .06f) continue;
                float latitude = MathF.Asin(Math.Clamp(normal.Z, -1, 1));
                positions.Add((.5f + MathF.Atan2(normal.Y, normal.X) / MathF.Tau, .5f - latitude / MathF.PI, latitude));
            }
        }
        Assert.That(positions, Is.Not.Empty);
        for (int i = 0; i < 3; i++) {
            var watch = Stopwatch.StartNew();
            double checksum = 0;
            foreach (var point in positions) {
                var slope = grid.Slopes(point.U, point.V, point.Latitude);
                checksum += slope.X + slope.Y;
            }
            Assert.That(double.IsFinite(checksum), Is.True);
            TestContext.Progress.WriteLine($"{positions.Count:N0} samples in {watch.Elapsed.TotalMilliseconds:F1} ms; "
                + $"sum of slopes {checksum:F6}; DEM {LunarAtlasAssets.Selected(true)?.Cache ?? "bundled"}, "
                + $"caps {LunarAtlasAssets.SelectedPolar()?.Key ?? "off"}.");
        }
    }

    [Test, Explicit("Replays polar viewport crops and measures twilight relief and daytime photo detail.")]
    public void MeasureDaySideOnlyDetail() {
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague);
        var target = LunarProjection.Direction(87.9403, -51.0219);
        var originalFrame = new LunarProjection(geometry, false);
        Assert.That(originalFrame.TryProject(target, out var centre), Is.True);
        var sun = Vector3.Normalize(originalFrame.Right - Vector3.Dot(originalFrame.Right, target) * target);
        const int width = 768, height = 512;
        var crop = new Rect(centre.X - .024, centre.Y - .016, .048, .032);
        foreach (var replay in new[] {
            (Name: "mixed", Sun: sun), (Name: "twilight", Sun: Vector3.Normalize(sun - target * .03f)),
            (Name: "deep night", Sun: Vector3.Normalize(sun - target * .32f))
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
                if (dayOnly && replay.Name == "deep night") Assert.That(counts.Rays, Is.Zero);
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
            IncludeSlope = false, RefineEdges = true, GrazingSunlight = true, DaySideDetail = true,
            TwilightPolicy = "terrain-horizon-15-degrees-v1"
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
