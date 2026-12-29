// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

[NonParallelizable, Apartment(ApartmentState.STA)]
public sealed class DockTerrainTests {
    [Test]
    public void PredictiveAndRawTilesYieldTheSameHalfMetreSamples() {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true)) {
            void Write(string name, byte[] payload) {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(payload);
            }
            // Metres [1, 3], [-2, 0]. Deltas reset on each row.
            Write("0-0.dem", [(byte)'D', 1, 2, 254, 2, 0, 0, 255, 0]);
            Write("1-0", [34, 78, 38, 78, 28, 78, 32, 78]);
            Write("2-0.dem", [(byte)'D', 1]);
            Write("3-0", [0]);
        }
        buffer.Position = 0;
        using var input = new ZipArchive(buffer);
        byte[] raw = new byte[8], decoded = new byte[8];
        LunarRasterCache.ReadElevation(input, "0-0", 2, 2, decoded);
        LunarRasterCache.ReadElevation(input, "1-0", 2, 2, raw);
        Assert.That(decoded, Is.EqualTo(raw));
        foreach (string key in new[] { "2-0", "3-0", "missing" })
            Assert.Throws<InvalidDataException>(() => LunarRasterCache.ReadElevation(input, key, 2, 2, decoded));
    }

    [Test]
    public void PolarLatitudesResolveSubcellRayOffsets() {
        double worst = 0;
        foreach (int sign in new[] { -1, 1 })
        foreach (double degrees in new[] { 70, 87.9403, 89.9, 89.99, 89.999, 90 })
        foreach (double longitude in new[] { -179.9, -51.0219, 0, 123.45 }) {
            var point = LunarProjection.Direction(sign * degrees, longitude);
            double reference = sign * degrees * Math.PI / 180;
            double error = Math.Abs(LunarShadowRelief.Latitude(point) - reference) * 1737400;
            worst = Math.Max(worst, error);
            Assert.That(error, Is.LessThan(.5));
        }
        TestContext.Out.WriteLine($"Reference worst latitude error {worst:F4} m");
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void PolarRidgeMatchesGeometricSolarDisc(int pole) {
        // A uniform ring at 4.5 cells from the pole makes the peak position
        // analytic. Project its tip onto the tangent plane in double precision.
        const int rows = 4096, columns = 8;
        const double radius = 1737.4 - 10;
        double arc = 4.5 * Math.PI / rows;
        foreach (float height in new[] { .008f, .014f, .025f }) {
            var samples = new float[rows * columns];
            Array.Fill(samples, height, (pole > 0 ? 4 : rows - 5) * columns, columns);
            var grid = new LunarElevation.HeightGrid(samples, columns, rows);
            double distance = (radius + height) * Math.Sin(arc);
            double rise = (radius + height) * Math.Cos(arc) - radius;
            // The nearest flat sample can hide a low ridge below the local horizon.
            double nearest = -Math.Tan(Math.PI / (4 * rows));
            double offset = Math.Max(nearest, rise / distance) / .00465;
            double expected = (Math.Acos(-offset) + offset * Math.Sqrt(1 - offset * offset)) / Math.PI;
            float actual = LunarShadowRelief.CastOcclusion(grid, pole * Vector3.UnitZ, Vector3.UnitX,
                0, 0, (float)(Math.PI / (2 * rows)), ReliefKernel.Legacy, refineHorizon: false);
            Assert.That(actual, Is.EqualTo(expected).Within(1d / 255));
        }
    }

    [Test, Explicit("Requires a Vulkan adapter and a fixed lunar cache.")]
    public void CompareDockTerrain() {
        var original = LunarAtlasAssets.FolderPath;
        LunarAtlasAssets.FolderPath = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_PERF_CACHE")
            ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_PERF_CACHE.");
        try {
            var elevation = LunarGpuRelief.DockElevation(LunarLayerRecipe.Active);
            Assert.That(elevation, Is.Not.Null);
            Assert.That(elevation.Cache, Is.EqualTo(LunarLayerRecipe.Active.Terrain.Single().File));
            LunarGpuRelief.Clear();
            LunarGpuRelief.Warm(elevation, 1);
            Wait();
            Assert.That(LunarGpuRelief.Adapter, Is.Null);
            Assert.That(LunarGpuRelief.FailureReason, Is.EqualTo("budget-insufficient"));
            TestContext.Out.WriteLine($"Limited budget: {LunarGpuRelief.FailureReason}");
            var check = LunarAtlasGeometry.Calculate(DateTimeOffset.UnixEpoch, new Site(50, 14, 0));
            var projection = new LunarProjection(check, false, LunarGlobeView.FromObserver(check.Sun));
            var visible = new Rect(-.05, -.05, .1, .1);
            Assert.That(LunarGpuRelief.TryRender(projection, visible, 256, 256, CancellationToken.None, elevation, 1, dock: true), Is.Null);
            Assert.That(LunarShadowRelief.Render(projection, visible, 256, 256, CancellationToken.None,
                refineEdges: true, includeSlope: false, grazingSunlight: true, daySideDetail: true), Is.Not.Null);
            LunarGpuRelief.Clear();
            var disc = new Rect(-1, -1, 2, 2);
            var cold = Stopwatch.StartNew();
            Assert.That(LunarGpuRelief.TryRender(projection, disc, 1024, 1024, CancellationToken.None,
                elevation, dock: true), Is.Not.Null);
            TestContext.Out.WriteLine($"Cold fit {cold.Elapsed.TotalMilliseconds:F1} ms");
            Assert.That(LunarGpuRelief.Adapter, Is.Not.Null, LunarGpuRelief.FailureReason);
            TestContext.Out.WriteLine($"{elevation.Cache} {LunarGpuRelief.Adapter} resident {LunarGpuRelief.ResidentTerrainBytes} prepared {LunarGpuRelief.PreparationMs:F0} ms");
            Assert.Throws<OperationCanceledException>(() =>
                LunarGpuRelief.TryRender(projection, visible, 256, 256, new CancellationToken(true), elevation, dock: true));
            var instant = new DateTimeOffset(2026, 1, 28, 8, 0, 0, TimeSpan.Zero);
            var geometry = LunarAtlasGeometry.Calculate(instant, new Site(50.0755, 14.4378, 0));
            using var assertions = Assert.EnterMultipleScope();
            foreach (var (lat, lon, zoom, width, height) in new[] {
                (9.62, -20.08, 7, 512, 320), (87.9403, -51.0219, 24, 512, 320), (0d, 0d, 7, 512, 320),
                (87.9403, -51.0219, 24, 1024, 1024), (-87.9403, -51.0219, 24, 1024, 1024),
                (0d, 0d, 1, 512, 512), (0d, 0d, 1, 1024, 1024), (0d, 0d, 1, 1536, 1536),
                (0d, 0d, 1, 1537, 1537), (0d, 0d, 1, 1833, 1833), (0d, 0d, 1, 1834, 1834),
                (90d, 0d, 1, 1024, 1024), (-90d, 0d, 1, 1024, 1024),
                (90d, 0d, 7, 1024, 1024), (-90d, 0d, 7, 1024, 1024) }) {
                var frame = new LunarProjection(geometry, false, new LunarGlobeView(lat, lon));
                double half = 1d / zoom, y = half * height / width;
                var crop = new Rect(-half, -y, 2*half, 2*y);
                var timer = Stopwatch.StartNew();
                var gpu = LunarGpuRelief.TryRender(frame, crop, width, height, CancellationToken.None, elevation, dock: true);
                Assert.That(gpu, Is.Not.Null);
                double elapsed = timer.Elapsed.TotalMilliseconds;
                timer.Restart();
                var cpu = LunarShadowRelief.Render(frame, crop, width, height, CancellationToken.None,
                    refineEdges: true, includeSlope: false, grazingSunlight: true, daySideDetail: true, recipeZoom: zoom, fixedTerrain: true);
                var ms = timer.Elapsed.TotalMilliseconds;
                var first = new byte[width*height*4];
                var second = new byte[first.Length];
                cpu.CopyPixels(first, width*4, 0);
                gpu.CopyPixels(second, width*4, 0);
                var errors = Enumerable.Range(0,width*height).Select(i => Math.Abs(first[4*i+3]-second[4*i+3])).ToArray();
                TestContext.Out.WriteLine($"{lat} {lon} {zoom}x GPU {elapsed:F1} CPU {ms:F1} ms mean {errors.Average():F5} max {errors.Max()} ge16 {errors.Count(e => e >= 16)}/{errors.Length}");
                Assert.That(errors.Average(), Is.LessThanOrEqualTo(.30));
                Assert.That(errors.Count(e => e >= 16), Is.LessThanOrEqualTo(errors.Length * .0001));
            }

            // Fail a dispatch after preparation. A failed device must be
            // retired and the next retry must be able to recreate it.
            Assert.That(LunarGpuRelief.TryCompute<BitmapSource>(projection, disc, 256, 256,
                CancellationToken.None, elevation, _ => throw new InvalidOperationException("Simulated device loss"),
                dock: true), Is.Null);
            Assert.That(LunarGpuRelief.FailureReason, Is.EqualTo("gpu-render-failed"));
            Assert.That(LunarGpuRelief.TryRender(projection, disc, 256, 256, CancellationToken.None,
                elevation, dock: true), Is.Null);
            Assert.That(SpinWait.SpinUntil(() => LunarGpuRelief.TryRender(projection, disc, 256, 256,
                CancellationToken.None, elevation, dock: true) != null, TimeSpan.FromSeconds(30)), Is.True);
        } finally {
            LunarGpuRelief.Clear();
            LunarElevation.Invalidate();
            LunarAtlasAssets.FolderPath = original;
        }
        static void Wait() => Assert.That(SpinWait.SpinUntil(() => !LunarGpuRelief.IsPreparing, TimeSpan.FromSeconds(60)), Is.True);
    }
}
