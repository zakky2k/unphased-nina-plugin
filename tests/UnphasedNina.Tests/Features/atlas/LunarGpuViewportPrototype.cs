// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

[NonParallelizable, Apartment(ApartmentState.STA)]
public sealed class LunarGpuViewportPrototype : LunarBenchmarkFixture {
    [TestCase("copernicus", .16, 768, 512, Explicit = true)]
    [TestCase("hermite", .13, 768, 512, Explicit = true)]
    [TestCase("hermite", -.024, 768, 512, Explicit = true)]
    [TestCase("hermite", -.024, 1536, 1024, Explicit = true)]
    public void CompareNativeElevationShadowRayMarch(string scene, double sunOffset, int width, int height) {
        RequireHardware();
        var product = LunarAtlasAssets.ElevationOptions.Single(asset => asset.Tiled);
        Assert.That(File.Exists(product.Path), Is.True, "Install the LOLA 64 ppd DEM first.");
        using var dem = new LunarRasterCache.Reader(product.Path, product.Width, product.Height, true);
        bool polar = scene == "hermite";
        var capsTier = polar ? LunarAtlasAssets.PolarTiers.LastOrDefault(tier => tier.Installed) : null;
        if (polar) Assert.That(capsTier, Is.Not.Null, "Install the LOLA caps first.");
        using var polarTerrain = LunarPolarTerrain.TryOpen(capsTier);
        var terrain = LunarElevation.DetailGrid(dem, polarTerrain);
        var instant = polar ? new DateTimeOffset(2027, 3, 18, 19, 0, 0, TimeSpan.Zero)
            : new DateTimeOffset(2026, 1, 29, 10, 0, 0, TimeSpan.Zero);
        var geometry = LunarAtlasGeometry.Calculate(instant,
            new Site(50.0755, 14.4378, 250));
        var direction = polar ? LunarProjection.Direction(87.9403, -51.0219) : LunarProjection.Direction(9.62, -20.08);
        // Fix the Sun angle for reproducible day and twilight comparisons.
        var east = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(System.Numerics.Vector3.UnitZ, direction));
        geometry = geometry with { Sun = System.Numerics.Vector3.Normalize(east + (float)sunOffset * direction) };
        var projection = new LunarProjection(geometry, false);
        Assert.That(projection.TryProject(direction, out var centre), Is.True);
        var bounds = new Rect(centre.X - .024, centre.Y - .016, .048, .032);
        var clock = Stopwatch.StartNew();
        using var gpu = new LunarGpuReliefSession(product, product.Path, capsTier?.North, capsTier?.North.Path,
            capsTier?.South, capsTier?.South.Path, capsTier?.PixelMetres ?? 0);
        double setup = clock.Elapsed.TotalMilliseconds;
        string workload = FormattableString.Invariant($"{scene} · {sunOffset:F3} · {width}×{height}");
        Record($"{workload} · cold GPU setup", setup);
        TestContext.Progress.WriteLine($"{scene} {sunOffset:F3} {width}x{height}, {gpu.Adapter}, cold shader/DEM setup {setup:F0} ms.");
        var results = new List<(double Cpu, double Gpu, double Mean, double Pct16)>();
        var lighting = new List<(double Cpu, double Gains, double Photo)>();
        for (int repeat = 0; repeat < 3; repeat++) {
            clock.Restart();
            var cpu = LunarShadowRelief.Render(projection, bounds, width, height, CancellationToken.None,
                refineEdges: true, grid: terrain, includeSlope: false, grazingSunlight: true, daySideDetail: true);
            double cpuMs = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            var mask = Alpha(gpu.Render(projection, bounds, width, height));
            double gpuMs = clock.Elapsed.TotalMilliseconds;
            using var wac = LunarWacPhoto.OpenInstalled();
            clock.Restart();
            var cpuPhoto = LunarAtlasRenderer.RenderPhoto(projection, bounds, width, height,
                CancellationToken.None, false, null, terrain, detail: true, wacPhoto: wac, daySideDetail: true);
            double cpuPhotoMs = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            var gains = gpu.RenderSlopes(projection, bounds, width, height);
            double gpuGainsMs = clock.Elapsed.TotalMilliseconds;
            TestContext.Progress.WriteLine($"GPU evidence {workload} / {repeat + 1} mask " +
                $"{Convert.ToHexString(SHA256.HashData(mask))} slope " +
                Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(gains.AsSpan()))));
            using var freshWac = LunarWacPhoto.OpenInstalled();
            var gpuPhoto = LunarAtlasRenderer.RenderPhoto(projection, bounds, width, height,
                CancellationToken.None, false, null, null, detail: true, wacPhoto: freshWac, daySideDetail: true, lightingGains: gains);
            double gpuPhotoMs = clock.Elapsed.TotalMilliseconds;
            lighting.Add((cpuPhotoMs, gpuGainsMs, gpuPhotoMs));
            byte[] baseline = Alpha(cpu);
            Assert.That(baseline.Any(alpha => alpha > 16), Is.True, "The crop must contain cast shadows.");
            var error = baseline.Select((alpha, i) => Math.Abs(alpha - mask[i])).ToArray();
            var measurement = (Cpu: cpuMs, Gpu: gpuMs, Mean: error.Average(), Pct16: 100d * error.Count(value => value >= 16) / error.Length);
            results.Add(measurement);
            TestContext.Progress.WriteLine($"CPU {cpuMs:F1} ms; GPU dispatch/readback {gpuMs:F1} ms; "
                + $"mean alpha error {measurement.Mean:F3}, >=16 in {measurement.Pct16:F3}%.");
            var lightError = Pixels(cpuPhoto.Lit).Zip(Pixels(gpuPhoto.Lit), (a, b) => Math.Abs(a - b)).ToArray();
            double pct8 = 100d * lightError.Count(value => value >= 8) / lightError.Length;
            TestContext.Progress.WriteLine($"WAC detail photo {cpuPhotoMs:F1} to {gpuPhotoMs:F1} ms, "
                + $"GPU gain dispatch/readback {gpuGainsMs:F1} ms; mean channel error {lightError.Average():F3}, >=8 in {pct8:F3}%.");
            Assert.That(lightError.Average(), Is.LessThan(1d));
            Assert.That(pct8, Is.LessThan(1d));
        }
        Assert.That(results.Max(result => result.Mean), Is.LessThan(2));
        Assert.That(results.Max(result => result.Pct16), Is.LessThan(1));
        Record($"{workload} · CPU shadow", results.Select(result => result.Cpu).ToArray());
        Record($"{workload} · GPU shadow", results.Select(result => result.Gpu).ToArray());
        Record($"{workload} · CPU photo and slopes", lighting.Select(result => result.Cpu).ToArray());
        Record($"{workload} · GPU slope gains", lighting.Select(result => result.Gains).ToArray());
        Record($"{workload} · photo with GPU gains", lighting.Select(result => result.Gains + result.Photo).ToArray());
    }

    private static byte[] Pixels(BitmapSource source) {
        var bytes = new byte[source.PixelWidth * source.PixelHeight * 4];
        source.CopyPixels(bytes, source.PixelWidth * 4, 0);
        return bytes;
    }

    private static byte[] Alpha(BitmapSource source) {
        var bytes = Pixels(source);
        var alpha = new byte[bytes.Length / 4];
        for (int i = 0; i < alpha.Length; i++) alpha[i] = bytes[4 * i + 3];
        return alpha;
    }

}
