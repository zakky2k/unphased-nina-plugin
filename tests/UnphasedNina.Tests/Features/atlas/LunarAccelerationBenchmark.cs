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
public sealed class LunarAccelerationBenchmark : LunarBenchmarkFixture {
    private static readonly Site Prague = new(50.0755, 14.4378, 250);
    private static readonly DateTimeOffset Instant = new(2027, 3, 18, 19, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private sealed record Motion(string View, string Presentation, int WpfTier, int Frames,
        double FramesPerSecond, double MedianFrameMs, double P95FrameMs);
    private sealed record Candidate(string CaseSha256, string Device, double[] Milliseconds);

    [TestCase(24576, 20480, 9216, 5120, 13926)]
    [TestCase(8192, 12288, 1024, 0, 6092)]
    [TestCase(24576, 4096, 9216, 5120, 0)]
    [TestCase(8192, 4096, 128, 512, 3328)]
    [TestCase(4096, 4096, 1024, 0, 2304)]
    public void PhotoCacheLeavesHeadroomInTheLocalBudget(int dedicated, int budget, int usage, int allocated, int expected) {
        const ulong mib = 1UL << 20;
        Assert.That(LunarGpuPhotoTileCache.BudgetSlots((ulong)dedicated * mib, (ulong)budget * mib, (ulong)usage * mib,
            allocated), Is.EqualTo(expected));
    }

    [Test, Explicit("Checks full-size imagery in the terrain twilight band with installed NASA and native Kaguya caches.")]
    public void GpuShowsNativeDetailAcrossTheTwilightBand() {
        using var terrainPhoto = LunarRegionalPhoto.NativeKaguya.OpenLayer(detail: true);
        Assert.That(LunarRegionalPhoto.NativeKaguya.IsInstalled, Is.True);
        const int width = 512, height = 384;
        var target = LunarProjection.Direction(9.62, -20.08);
        var across = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, target));
        var geo = LunarAtlasGeometry.Calculate(Instant, Prague);
        var twilight = new LunarProjection(geo with { Sun = Vector3.Normalize(across - .035f * target) }, false);
        Assert.That(twilight.TryProject(target, out var centre), Is.True);
        var crop = new Rect(centre.X - .0075, centre.Y - .0055, .015, .011);
        float floor = LunarShadowRelief.PhotoTwilightFloor(LunarShadowRelief.TwilightIncidence(8));
        Assert.That(twilight.MayContainDaylight(crop), Is.False);
        Assert.That(twilight.MayContainSunAbove(crop, floor), Is.True);
        LunarGpuPhoto.Clear();
        try {
            LunarGpuPhoto.Warm().WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
            var old = Draw(twilight, 0, false);
            var cpu = Draw(twilight, floor, false);
            var gpu = Draw(twilight, floor, true);
            Assert.That(gpu.UsedGpu, Is.True);
            Assert.That(LunarGpuPhoto.LastFrame.RequestedTiles, Is.Positive);
            AssertPhotoAgreement(cpu.Unlit, gpu.Unlit, width, height, out double parity, out _);
            var oldPixels = Bgra(old.Unlit);
            var newPixels = Bgra(gpu.Unlit);
            Assert.That(oldPixels.Zip(newPixels, (a, b) => Math.Abs(a - b)).Average(), Is.GreaterThan(.5));
            var night = new LunarProjection(geo with { Sun = Vector3.Normalize(across - .45f * target) }, false);
            var deep = Draw(night, floor, true);
            Assert.That(deep.UsedGpu, Is.False);
            Assert.That(Bgra(deep.Unlit), Is.EqualTo(oldPixels));
            TestContext.Progress.WriteLine($"Twilight detail used {LunarGpuPhoto.LastFrame.RequestedTiles} source tiles and matched CPU within {parity:F3}/255.");
        } finally {
            LunarGpuPhoto.Clear();
        }

        LunarAtlasRenderer.PhotoFrame Draw(LunarProjection frame, float minimum, bool gpu) =>
            LunarAtlasRenderer.RenderPhoto(frame, crop, width, height, CancellationToken.None, false, null, null,
                detail: true, regionalPhoto: terrainPhoto, daySideDetail: true, gpuPhoto: gpu,
                blend: LunarPhotoBlend.AtZoom(50), detailFloor: minimum);
    }

    [Test, Explicit("Probes the Windows adapter selection policy with the graphics drivers installed on this PC.")]
    public void CheckAutomaticPhotoAdapterSelection() {
        foreach (var (vendor, label) in new (uint? Vendor, string Label)[] {
            (null, "Automatic"), (0x10de, "NVIDIA"), (0x1002, "AMD"), (0x8086, "Intel")
        }) {
            try {
#if VULKAN_TERRAIN
                using var session = new VulkanTerrain.PhotoSession(vendor);
                var memory = session.Memory();
                Assert.That(memory.Budget, Is.Positive);
                TestContext.Progress.WriteLine($"{label}: {session.Adapter}, {memory.Budget} bytes budget.");
#else
                string adapter = LunarD3D11.CreateDevice(out nint device, out nint context, out nint budget,
                    out ulong dedicated, vendor);
                try {
                    Assert.That(LunarD3D11.TryQueryMemory(budget, out var memory), Is.True);
                    TestContext.Progress.WriteLine($"{label}: {adapter}, {dedicated / (1UL << 20)} MiB dedicated, "
                        + $"{memory.Budget / (1UL << 20)} MiB DXGI budget.");
                } finally {
                    LunarD3D11.Release(context);
                    LunarD3D11.Release(device);
                    LunarD3D11.Release(budget);
                }
#endif
            } catch (NotSupportedException) when (vendor.HasValue) {
                TestContext.Progress.WriteLine($"{label}: no eligible dedicated device, CPU fallback.");
            }
        }
#if VULKAN_TERRAIN
        Assert.Throws<NotSupportedException>(() => new VulkanTerrain.PhotoSession(uint.MaxValue).Dispose());
#else
        Assert.That(() => LunarD3D11.CreateDevice(out _, out _, out _, out _, vendor: uint.MaxValue),
            Throws.TypeOf<NotSupportedException>());
#endif
    }

    [TestCase(0x10deU, Explicit = true)]
    [TestCase(0x1002U, Explicit = true)]
    [TestCase(0x8086U, Explicit = true)]
    public void PhotoShaderRendersOnSelectedHardware(uint vendor) {
        RenderPhotoShaderOnSelectedHardware(vendor, false);
    }

    [TestCase(0x1002U, Explicit = true)]
    [TestCase(0x8086U, Explicit = true)]
    public void BenchmarkPhotoShaderRendersOnSelectedHardware(uint vendor) {
        Assert.That(AppContext.TryGetSwitch("Unphased.Benchmark.AllowIntegratedGpu", out var enabled) && enabled,
            Is.True, "Run this probe with a benchmark host enabling integrated GPU probes.");
        RenderPhotoShaderOnSelectedHardware(vendor, true);
    }

    private static void RenderPhotoShaderOnSelectedHardware(uint vendor, bool requireDedicated) {

        LunarGpuPhotoDevice device;
        try {
#if VULKAN_TERRAIN
            device = new(vendor: vendor);
#else
            using var shader = new StreamReader(typeof(LunarGpuPhoto).Assembly.GetManifestResourceStream("LunarAtlas.GpuPhoto.hlsl"));
            device = new(shader.ReadToEnd(), vendor, requireDedicated: requireDedicated);
#endif
        } catch (NotSupportedException ex) {
            Assert.Ignore(ex.Message);
            return;
        }
        using (device) {
            const int width = 64, height = 32;
            var tone = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
            using var sources = new LunarGpuPhotoSources(new([37, 99, 167], 1, 1), null, tone, null, null, null, 1);
            const float distance = 220;
            ReadOnlySpan<float> constants = [
                1, 0, 0, 0,     // observer
                0, 1, 0, 0,     // right
                0, 0, 1, 0,     // up
                1, 0, 0, 0,     // sunlight
                -.25f, -.125f, .5f / width, .25f / height,
                distance, 1 / MathF.Sqrt(distance * distance - 1), 0, 0,
                width, height, 0, 0,
                0, 0, 0, (float)LunarAtlasGeometry.RadiusKm,
                0, 0, 0, 0,     // passthrough
                0, 0, 0, 0,    // layer weights
                0, 0, 0, 0     // detail and broad reference
            ];
            var pixels = device.Render(sources, constants, width, height, CancellationToken.None);
            Assert.That(pixels, Has.Length.EqualTo(width * height));
            Assert.That(pixels[height / 2 * width + width / 2], Is.EqualTo(0xffa76325u));
            Assert.That(pixels.All(pixel => (pixel >> 24) == 255), Is.True);
            Assert.That(device.LastFrame.AllocatedMiB, Is.Positive);
            device.ReleaseTiles();
            var rebuilt = device.Render(sources, constants, width, height, CancellationToken.None);
            Assert.That(device.LastFrame.UploadedTiles, Is.EqualTo(1));
            Assert.That(rebuilt, Is.EqualTo(pixels));
            TestContext.Progress.WriteLine($"{device.Adapter}: photo shader and cache release validated.");
        }
    }

    [Test, Explicit("Uses the installed photo caches and enough available VRAM to hold more than the original 384 tiles.")]
    public void PhotoCacheReusesTilesAfterCrossDiskPan() {
        RequireHardware();
        const int width = 2528, height = 869;
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague);
        Assert.That(LunarWacPhoto.HasInstalled, Is.True);
        LunarGpuPhoto.Clear();
        try {
            LunarGpuPhoto.Warm().WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
            var start = Draw(47.50, -31.42, "First viewport");
            var excursion = Draw(-30, 43, "Cross-disk pan");
            var visit = Draw(47.50, -31.42, "Return to first viewport");
            if (visit.Stats.MemoryLimitMiB < 1024) Assert.Inconclusive("The replay needs at least 1 GiB of photo cache budget.");
            Assert.That(start.Stats.UploadedTiles + excursion.Stats.UploadedTiles, Is.GreaterThan(384));
            Assert.That(excursion.Stats.AllocatedMiB, Is.GreaterThan(384));
            Assert.That(visit.Stats.HistoryHits, Is.Positive);
            Assert.That(visit.Stats.UploadedTiles, Is.Zero);
            AssertPhotoAgreement(start.Image, visit.Image, width, height, out double mean, out _);
            Assert.That(mean, Is.Zero);
        } finally {
            LunarGpuPhoto.Clear();
        }

        (BitmapSource Image, LunarGpuPhotoStatistics Stats) Draw(double latitude, double longitude, string step) {
            var point = LunarProjection.Direction(latitude, longitude);
            var frame = new LunarProjection(geometry with { Sun = point }, false);
            Assert.That(frame.TryProject(point, out var centre), Is.True);
            const double spanY = 2d / 14, spanX = spanY * width / height;
            var crop = new Rect(centre.X - spanX / 2, centre.Y - spanY / 2, spanX, spanY);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var wac = LunarWacPhoto.OpenInstalled();
            var timer = Stopwatch.StartNew();
            var image = LunarAtlasRenderer.Render(frame, crop, width, height, timeout.Token,
                detail: true, wacPhoto: wac, daySideDetail: true, gpuPhoto: true);
            double elapsed = timer.Elapsed.TotalMilliseconds;
            var stats = LunarGpuPhoto.LastFrame;
            Assert.That(stats.RequestedTiles, Is.Positive);
            Record(step, elapsed);
            TestContext.Progress.WriteLine($"{latitude:F2} {longitude:F2}: {elapsed:F1} ms, "
                + $"{stats.RequestedTiles} requested, {stats.UploadedTiles} uploaded, {stats.HistoryHits} from retained banks, "
                + $"{stats.AllocatedMiB} of {stats.MemoryLimitMiB} MiB allocated.");
            return (image, stats);
        }
    }

    [TestCase(false, Explicit = true)]
    [TestCase(true, Explicit = true)]
    public void MeasureSinusIridumGpuPhotoProjection(bool slopeLighting) {
        RequireHardware();
        const int width = 2528, height = 869;
        var target = LunarProjection.Direction(47.50, -31.42);
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague) with { Sun = target };
        var view = new LunarProjection(geometry, false);
        Assert.That(view.TryProject(target, out var centre), Is.True);
        Assert.That(LunarWacPhoto.HasInstalled, Is.True, "Install the WAC sectors first.");
        LunarAtlasRenderer.Render(view, new Rect(-1, -1, 2, 2), 128, 128, CancellationToken.None);
        using var terrain = slopeLighting ? OpenBenchmarkTerrain() : null;
        string stage = slopeLighting ? "Photo and GPU slope lighting" : "Photo only";
        TestContext.Progress.WriteLine(stage);
        LunarGpuPhoto.Clear();
        try {
            var setup = Stopwatch.StartNew();
            LunarGpuPhoto.Warm().WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
            double setupMs = setup.Elapsed.TotalMilliseconds;
            Record($"{stage} · device preparation", setupMs);
            TestContext.Progress.WriteLine($"Background device and shader preparation: {setupMs:F0} ms.");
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
                        + $"{stats.RequestedTiles} tiles, {stats.UploadedTiles} uploaded, {stats.HistoryHits} from retained banks. "
                        + $"{stats.AllocatedMiB} of {stats.MemoryLimitMiB} MiB allocated. Visibility {stats.VisibilityMs:F1}, "
                        + $"tiles {stats.PageLoadMs:F1}, draw/readback {stats.DrawMs:F1} ms. "
                        + $"Mean channel error {mean:F3}; ≥16 in {pct16:F3}%.");
                }
                TestContext.Progress.WriteLine($"{zoom * 100}% repeated/pan median: CPU {cpuTimes.Order().ElementAt(1):F1} ms, "
                    + $"GPU {gpuTimes.Order().ElementAt(1):F1} ms.");
                Record($"{stage} · {zoom * 100}% · CPU", cpuTimes.ToArray());
                Record($"{stage} · {zoom * 100}% · GPU", gpuTimes.ToArray());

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

    internal static void AssertPhotoAgreement(BitmapSource cpu, BitmapSource gpu, int width, int height,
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
            Compare("wide Kaguya detail with WAC", 9.62, -20.08, .00018, regional: kaguya, blend: LunarPhotoBlend.AtZoom(10));
            Compare("Kaguya luminosity crossfade", 9.62, -20.08, .000075, regional: kaguya, blend: LunarPhotoBlend.AtZoom(26));
            Compare("Kaguya texture with broad NASA carryover", 9.62, -20.08, .00005, regional: kaguya,
                blend: LunarPhotoBlend.AtZoom(50, luminosity: .7), verifyWacIsolation: true);
            Compare("NASA colour through WAC at the terminator", 20, -30, .00009, terminator: true,
                blend: LunarPhotoBlend.AtZoom(12));
            string source = Path.Combine(LunarKaguyaProduct.Folder, "TCO_MAP_02_N06E003N03E006SC.tiles");
            if (File.Exists(source)) {
                Compare("Kaguya downloaded source boundary", 4.5, 3, .00006, regional: kaguya);
                Compare("blended Kaguya boundary", 4.5, 3, .00006, regional: kaguya, blend: LunarPhotoBlend.AtZoom(32));
            }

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
            ILunarRegionalPhoto regional = null, LunarPolarPhoto polar = null, bool cpuSlopes = false,
            LunarPhotoBlend? blend = null, bool verifyWacIsolation = false) {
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
            if (verifyWacIsolation) {
                var withoutWac = Draw(true, bypassWac: true);
                AssertPhotoAgreement(gpu.Unlit, withoutWac.Unlit, width, height, out double wacError, out _);
                Assert.That(wacError, Is.Zero, "A fully covered Kaguya crop must be independent of WAC.");
            }

            LunarAtlasRenderer.PhotoFrame Draw(bool accelerate, bool bypassWac = false) {
                using var wac = wacEnabled && !bypassWac ? LunarWacPhoto.OpenInstalled() : null;
                if (cpuSlopes)
                    return LunarAtlasRenderer.RenderWithSlopeLighting(frame, crop, width, height, token, terminator,
                        detail: true, regionalPhoto: regional, polarPhoto: polar, wacPhoto: wac,
                        daySideDetail: true, gpuPhoto: accelerate, blend: blend);
                return new(LunarAtlasRenderer.Render(frame, crop, width, height, token, nightVision: terminator,
                    detail: true, contrast: 1.15, regionalPhoto: regional, polarPhoto: polar, wacPhoto: wac,
                    daySideDetail: true, gpuPhoto: accelerate, blend: blend), null);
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
                    Record($"{zoom * 100}% · WAC {(wacEnabled ? "on" : "off")}", ms);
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

    [Test, Explicit("Checks the installed NASA 27k tone profile against rendered photo pixels.")]
    public void MatchedPhotoBrightnessAcrossTheZoomTransitions() {
        const int size = 384;
        var nasa = LunarAtlasAssets.PhotoOptions.Single(asset => asset.File == LunarAtlasAssets.Full2025Photo);
        Assert.That(LunarPhotoCalibration.For(nasa), Is.Not.Null, "Run prepare-lunar-photometry.py on the installed caches.");
        var texture = LunarAtlasAssets.ReadPhoto(nasa);
        Assert.That(texture, Is.Not.Null);
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague);
        using var wac = LunarWacPhoto.OpenInstalled();
        using var kaguya = LunarRegionalPhoto.NativeKaguya.OpenLayer(detail: true);
        Assert.That(kaguya, Is.Not.Null);

        Check("Copernicus", 9.62, -20.08, .045);
        Check("Mare Tranquillitatis", 8.45, 28.45, .012);

        void Check(string name, double latitude, double longitude, double span) {
            var direction = LunarProjection.Direction(latitude, longitude);
            var projection = new LunarProjection(geometry with { Sun = direction }, horizonUp: false);
            Assert.That(projection.TryProject(direction, out var centre), Is.True, name);
            var bounds = new Rect(centre.X - span / 2, centre.Y - span / 2, span, span);
            var master = Draw(8.65, 0, regional: null);
            float brightness = Light(master);
            var intermediate = new[] { 10.38, 12.46 }.Select(zoom => Light(Draw(zoom, 0, regional: null))).ToArray();
            var native = Draw(50, 0, kaguya);
            float nativeBrightness = Light(native);
            TestContext.Progress.WriteLine($"{name}: median lightness on a fixed crop at 865/1038/1246/5000% "
                + $"{brightness:F1}/{intermediate[0]:F1}/{intermediate[1]:F1}/{nativeBrightness:F1} out of 255.");
            Assert.That(intermediate.All(value => Math.Abs(value - brightness) < 10), Is.True, "WAC handoff brightness.");
            Assert.That(Math.Abs(nativeBrightness - brightness), Is.LessThan(15), "Kaguya brightness against NASA 27k.");
            Assert.That(Draw(50, 1, kaguya), Is.EqualTo(native), "The WAC brightness slider cannot wash out fully covered Kaguya.");

            byte[] Draw(double zoom, double luminosity, ILunarRegionalPhoto regional) {
                var photo = LunarAtlasRenderer.Render(projection, bounds, size, size, CancellationToken.None,
                    source: texture, detail: true, regionalPhoto: regional, wacPhoto: wac,
                    blend: LunarPhotoBlend.AtZoom(zoom, colour: 0, luminosity: luminosity, detail: 0));
                var pixels = new byte[size * size * 4];
                photo.CopyPixels(pixels, size * 4, 0);
                return pixels;
            }

            static float Light(byte[] pixels) {
                float[] luminance = new float[pixels.Length / 4];
                for (int i = 0; i < luminance.Length; i++)
                    luminance[i] = LunarPhotoBlend.Light(new(pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2]));
                Array.Sort(luminance);
                return luminance[luminance.Length / 2];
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
        string source = Environment.GetEnvironmentVariable("UNPHASED_WAC_SOURCE_ARCHIVE") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "UnphasedArchive", "LunarSourceArchive", "LROC", "WAC_EMP");
        var product = LunarWacPhoto.Products.First(item => item.Code == "E300N3150" && item.Pitch == 304);
        LunarAtlasAssets.FolderPath = folder;
        try {
            var profile = new LunarWacBuildProfile();
            Directory.CreateDirectory(folder);
            var bands = LunarWacInstallation.SourcesFor(product, LunarWacInstallation.RecipeFor(product));
            var watch = Stopwatch.StartNew();
            LunarArchiveCacheBuilder.BuildWac(product, product.InstalledPath,
                bands.Select(band => Path.Combine(source, band.ArchiveFolder, band.FileName)).ToArray(),
                TestContext.Progress.WriteLine, CancellationToken.None, profile);
            double elapsed = watch.Elapsed.TotalMilliseconds;
            Assert.That(product.InstalledBytes, Is.Positive);
            Record("Build and validate", elapsed);
            Record("Verify source images", 1000 * Seconds(profile.VerifyInputsTicks));
            Record("Convert source images", 1000 * Seconds(profile.ConvertTicks));
            Record("Validate and commit cache", 1000 * Seconds(profile.ValidateAndCommitTicks));
            TestContext.Progress.WriteLine($"Total {elapsed / 1000:F2}s, verify originals {Seconds(profile.VerifyInputsTicks):F2}s, "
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
        var times = new double[3];
        for (int i = 0; i < times.Length; i++) {
            var watch = Stopwatch.StartNew();
            double checksum = 0;
            foreach (var point in positions) {
                var slope = grid.Slopes(point.U, point.V, point.Latitude);
                checksum += slope.X + slope.Y;
            }
            times[i] = watch.Elapsed.TotalMilliseconds;
            Assert.That(double.IsFinite(checksum), Is.True);
            TestContext.Progress.WriteLine($"{positions.Count:N0} samples in {times[i]:F1} ms; "
                + $"sum of slopes {checksum:F6}; DEM {LunarAtlasAssets.Selected(true)?.Cache ?? "bundled"}, "
                + $"caps {LunarAtlasAssets.SelectedPolar()?.Key ?? "off"}.");
        }
        Record("Elevation slope samples", times);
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
            var photoTimes = new Dictionary<bool, List<double>> { [false] = [], [true] = [] };
            var shadowTimes = new Dictionary<bool, List<double>> { [false] = [], [true] = [] };
            foreach (bool dayOnly in new[] { false, true, true, false }) {
                var counts = new LunarShadowRelief.MarchCounters();
                var watch = Stopwatch.StartNew();
                LunarShadowRelief.Render(frame, crop, width, height, CancellationToken.None,
                    refineEdges: true, includeSlope: false, grazingSunlight: true, counters: counts,
                    daySideDetail: dayOnly);
                double shadowMs = watch.Elapsed.TotalMilliseconds;
                shadowTimes[dayOnly].Add(shadowMs);
                watch.Restart();
                using var wac = LunarWacPhoto.OpenInstalled();
                LunarAtlasRenderer.RenderWithSlopeLighting(frame, crop, width, height, CancellationToken.None,
                    false, detail: true, wacPhoto: wac, daySideDetail: dayOnly);
                photoTimes[dayOnly].Add(watch.Elapsed.TotalMilliseconds);
                TestContext.Progress.WriteLine($"{replay.Name} dayOnly={dayOnly}: {shadowMs:F1} ms shadow, "
                    + $"{photoTimes[dayOnly][^1]:F1} ms photo, {counts.Rays:N0} rays, {counts.Probes:N0} probes.");
                if (dayOnly && replay.Name == "deep night") Assert.That(counts.Rays, Is.Zero);
            }
            foreach (bool dayOnly in new[] { false, true }) {
                string workload = $"{replay.Name} · daylight detail {(dayOnly ? "on" : "off")}";
                Record($"{workload} · photo", photoTimes[dayOnly].ToArray());
                Record($"{workload} · shadows", shadowTimes[dayOnly].ToArray());
            }
        }
    }

    [Test, Explicit("Measures globe photos, live globe shadows and detailed shadows on a fixed view.")]
    public void MeasureGlobeShadowCost() {
        const int size = LunarAtlasView.GlobePreviewSize;
        var geometry = LunarAtlasGeometry.Calculate(Instant, Prague);
        var frame = new LunarProjection(geometry, false, new LunarGlobeView(15, -20));
        var bounds = new Rect(-1, -1, 2, 2);
        RenderPhoto();
        var warmMask = RenderMask();
        Assert.That(Bgra(warmMask).Where((_, index) => index % 4 == 3).Any(alpha => alpha > 16), Is.True);
        RenderGlobe(preview: true);
        var previous = new LunarShadowRelief.GlobeShadowMask(frame, RenderGlobe(preview: false));
        var turned = new LunarProjection(geometry, false, new LunarGlobeView(20, -8));
        RenderTurnedGlobe();
        var photos = new double[3];
        var masks = new double[photos.Length];
        var previews = new double[photos.Length];
        var reprojected = new double[photos.Length];
        var settled = new double[photos.Length];
        for (int i = 0; i < photos.Length; i++) {
            var clock = Stopwatch.StartNew();
            RenderPhoto();
            photos[i] = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            RenderMask();
            masks[i] = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            RenderGlobe(preview: true);
            previews[i] = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            RenderTurnedGlobe();
            reprojected[i] = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            RenderGlobe(preview: false);
            settled[i] = clock.Elapsed.TotalMilliseconds;
        }
        Record("Globe photo", photos);
        Record("Globe shadows", masks);
        Record("Globe photo and shadows", photos.Zip(masks, (photo, mask) => photo + mask).ToArray());
        Record("Globe terminator preview", previews);
        Record("Globe terrain shadow reprojection", reprojected);
        Record("Globe overview terrain shadows", settled);

        BitmapSource RenderPhoto() => LunarAtlasRenderer.Render(frame, bounds, size, size, CancellationToken.None);
        BitmapSource RenderMask() => LunarShadowRelief.Render(frame, bounds, size, size, CancellationToken.None,
            includeSlope: false, refineEdges: true, grazingSunlight: true, daySideDetail: true);
        BitmapSource RenderGlobe(bool preview) {
            int pixels = preview ? LunarAtlasView.GlobeShadowPreviewSize : LunarAtlasView.GlobeShadowSize;
            return LunarShadowRelief.RenderGlobe(frame, bounds, pixels, pixels, CancellationToken.None, preview);
        }
        BitmapSource RenderTurnedGlobe() => LunarShadowRelief.RenderGlobe(turned, bounds, LunarAtlasView.GlobeShadowSize,
            LunarAtlasView.GlobeShadowSize, CancellationToken.None, preview: true, previous: previous);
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
