// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

[NonParallelizable, Apartment(ApartmentState.STA)]
public sealed class TerrainBindingTests {
    [Test, Explicit("Requires four TC Ortho products adjoining 0 N 3 E in a disposable cache.")]
    public void KaguyaJunction() {
        string cache = Environment.GetEnvironmentVariable("UNPHASED_KAGUYA_TEST_CACHE");
        Assert.That(Directory.Exists(cache), Is.True);
        string previous = LunarAtlasAssets.FolderPath;
        try {
            LunarAtlasAssets.FolderPath = cache;
            using var imagery = new LunarKaguyaPhoto(null);
            foreach (double lat in new[] { -.01, .01 })
                foreach (double lon in new[] { 2.99, 3.01 })
                    Assert.That(imagery.TrySample(lat, lon, out _, out _, out _, out _), Is.True);
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "lunar-elevation-1024.zlib");
            var asset = new LunarAtlasAssets.NasaAsset("Test", "", "", path, 1024, 512, "", 0, 0, true, false);
            var grid = LunarElevation.ReadRecipeOverview(asset);
            using var terrain = new LunarGpuReliefSession(asset, path, null, null, null, null, 0);
            VerifyAdapter(terrain.Adapter);
            var geo = LunarAtlasGeometry.Calculate(new DateTimeOffset(2027, 3, 18, 19, 0, 0, TimeSpan.Zero),
                new Site(50.0755, 14.4378, 250));
            const int w = 512, h = 384;
            const double pitch = Math.PI / (180 * 4096);
            var crop = new Rect(-w * pitch / 2, -h * pitch / 2, w * pitch, h * pitch);
            var blank = new LunarAtlasRenderer.PhotoTexture(new byte[8 * 4 * 4], 8, 4);
            foreach (double longitude in new[] { 75.0, 93.0, 92.0 }) {
                var frame = new LunarProjection(geo with { Sun = LunarProjection.Direction(0, longitude) },
                    false, new LunarGlobeView(0, 3));
                var mask = Bytes(terrain.Render(frame, crop, w, h));
                var cpuMask = Bytes(LunarShadowRelief.Render(frame, crop, w, h, CancellationToken.None,
                    refineEdges: true, grid: grid, includeSlope: false, grazingSunlight: true, daySideDetail: true));
                var gains = terrain.RenderSlopes(frame, crop, w, h);
                Assert.That(gains.All(x => float.IsFinite(BitConverter.UInt32BitsToSingle(x))), Is.True);
                var actual = Draw(gains);
                var control = Draw(null);
                var raw = Bytes(actual.Unlit);
                Assert.That(raw.AsSpan().SequenceEqual(Bytes(control.Unlit)), Is.True);
                Assert.That(raw.Where((_, i) => i % 4 == 0).Distinct().Count(), Is.GreaterThan(10));
                byte[] lit = Bytes(actual.Lit), cpuLit = Bytes(control.Lit);
                int flips = mask.Zip(cpuMask, (a,b) => (a > 127) != (b > 127)).Count(x => x);
                int peak = lit.Zip(cpuLit, (a,b) => Math.Abs(a-b)).Max();
                int alphaPeak = mask.Zip(cpuMask, (a, b) => Math.Abs(a - b)).Max();
                TestContext.Progress.WriteLine($"Sun {longitude} mask flips vs CPU {flips}, alpha peak {alphaPeak}, lit peak {peak}");

                LunarAccelerationBenchmark.AssertPhotoAgreement(control.Lit, actual.Lit, w, h, out _, out _);
                var times = new List<double>();
                for (int i = 0; i < 12; i++) {
                    var clock = Stopwatch.StartNew();
                    var repeat = terrain.Render(frame, crop, w, h);
                    var slopes = terrain.RenderSlopes(frame, crop, w, h);
                    times.Add(clock.Elapsed.TotalMilliseconds);
                    Assert.That(Bytes(repeat).AsSpan().SequenceEqual(mask), Is.True);
                    Assert.That(slopes.AsSpan().SequenceEqual(gains), Is.True);
                }
                times.Sort();
                TestContext.Progress.WriteLine($"Warm shadow and slopes ms p50 {(times[5]+times[6])/2:F2}, p95 {times[11]:F2}");
                string output = Environment.GetEnvironmentVariable("UNPHASED_TERRAIN_RESULTS");
                if (!string.IsNullOrEmpty(output)) {
                    Directory.CreateDirectory(output);
                    File.WriteAllText(Path.Combine(output, $"camera-{longitude}.json"),
                        System.Text.Json.JsonSerializer.Serialize(new {
                            frame.Geometry.ObserverDistanceKm, LunarAtlasGeometry.RadiusKm,
                            width = w, height = h, pitch, sunLongitude = longitude, longitude = 3,
                            rayStep = LunarShadowRelief.RayStep(grid, false)
                        }));
                    File.WriteAllBytes(Path.Combine(output, $"cpu-{longitude}.bgra"), cpuMask);
                    File.WriteAllBytes(Path.Combine(output, $"mask-{longitude}.bgra"), mask);
                    File.WriteAllBytes(Path.Combine(output, $"lit-{longitude}.bgra"), lit);
                    File.WriteAllBytes(Path.Combine(output, $"raw-{longitude}.bgra"), raw);
                }

                if (longitude == 92) {
                    Assert.That(mask.Any(x => x > 127), Is.True);
                    Assert.That(mask.Where((_, i) => i % 4 == 3).Any(x => x < 128), Is.True);
                }
                Assert.That(flips, Is.Zero);
                LunarAtlasRenderer.PhotoFrame Draw(uint[] lighting) =>
                    LunarAtlasRenderer.RenderPhoto(frame, crop, w, h, CancellationToken.None, false, blank,
                        lighting == null ? grid : null, detail: true, regionalPhoto: imagery,
                        blend: LunarPhotoBlend.AtZoom(192), lightingGains: lighting);
            }
            Assert.Throws<OutOfMemoryException>(() => {
                using var denied = new LunarGpuReliefSession(asset, path, null, null, null, null, 0, availableLimit: 1);
            });
        } finally {
            LunarAtlasAssets.FolderPath = previous;
        }
    }

    [Test, Explicit("Requires four native TC Ortho products meeting at 0 N 3 E, with no neighbouring products.")]
    public void KaguyaPhotoResidency() {
        string previous = LunarAtlasAssets.FolderPath;
        string folder = Environment.GetEnvironmentVariable("UNPHASED_KAGUYA_TEST_CACHE");
        Assert.That(Directory.Exists(folder), Is.True);
        LunarGpuPhoto.Clear();
        try {
            LunarAtlasAssets.FolderPath = folder;
            using var imagery = new LunarKaguyaPhoto(null);
            Assert.That(imagery.Available.Count(), Is.EqualTo(4));
            var geo = LunarAtlasGeometry.Calculate(DateTimeOffset.Parse("2027-03-18T19:00:00Z"), new Site(50, 14, 250));
            var baseMap = new LunarAtlasRenderer.PhotoTexture(Enumerable.Repeat((byte)80, 8 * 4 * 3).ToArray(), 8, 4);
            const int w = 257, h = 193;
            LunarGpuPhoto.Warm(128).WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
            VerifyAdapter(LunarGpuPhoto.Adapter);
            foreach (var (longitude, zoom, night) in new[] {
                (3d, 6, false), (3d, 24, false), (3d, 192, false), (3d, 192, true), (6d, 192, false)
            }) {
                var projection = new LunarProjection(geo, false, new LunarGlobeView(0, longitude));
                double pitch = Math.PI / (180 * 4096) * (192d / zoom);
                var crop = new Rect(-w * pitch / 2, -h * pitch / 2, w * pitch, h * pitch);
                LunarAtlasRenderer.PhotoFrame Draw(bool gpu) => LunarAtlasRenderer.RenderPhoto(projection, crop,
                    w, h, CancellationToken.None, night, baseMap, null, detail: true, regionalPhoto: imagery,
                    gpuPhoto: gpu, requireGpuPhoto: gpu, allowGlobeGpu: true, blend: LunarPhotoBlend.AtZoom(zoom));
                var cpu = Draw(false);
                var first = Draw(true);
                Assert.That(first.UsedGpu, Is.True);
                LunarAccelerationBenchmark.AssertPhotoAgreement(cpu.Unlit, first.Unlit, w, h, out double mean, out _);
                var second = Draw(true);
                Assert.That(second.UsedGpu, Is.True);
                Assert.That(Bytes(first.Unlit).AsSpan().SequenceEqual(Bytes(second.Unlit)), Is.True);
                var stats = LunarGpuPhoto.LastFrame;
                Assert.That(stats.RequestedTiles, Is.Positive);
                Assert.That(stats.UploadedTiles, Is.Zero);
                Assert.That(stats.AllocatedMiB, Is.LessThanOrEqualTo(128));
                TestContext.Progress.WriteLine($"Photo {longitude} E {zoom}x night={night} mean={mean:F4} hits={stats.ViewportHits}");
            }
        } finally {
            LunarGpuPhoto.Clear();
            LunarAtlasAssets.FolderPath = previous;
        }
    }

    private static void VerifyAdapter(string adapter) {
        TestContext.Progress.WriteLine(adapter);
        Assert.That(adapter, Is.Not.Empty);
        string expected = Environment.GetEnvironmentVariable("UNPHASED_EXPECT_TERRAIN");
        if (!string.IsNullOrEmpty(expected))
            Assert.That(adapter, Does.Contain(expected));
    }

    [Test, Explicit("Requires a hardware terrain adapter.")]
    public void PlanetaryRidge() {
        const int size = 128;
        var grid = new float[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 68; x <= 72; x++) grid[y * size + x] = 3;
        var (adapter, upload, render, device) = LunarGpuShadowDevice.OpenPlanet((ulong)grid.Length * 4);
        using var session = device;
        VerifyAdapter(adapter);
        upload(0, grid, size, size);
        const float span = .04f, d = 220;
        var geometry = new TerrainShadowGeometry(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
            LunarProjection.Direction(0, 86), -.02f, -.02f, span / 193, span / 191, d,
            1 / MathF.Sqrt(d*d-1), MathF.PI / (90 * size), 3, 193, 191, size, size);
        var settings = new PlanetShadowSettings(.00305f, 0, false, -.035f, 3396.19f, true, -1, -1, 1, 1);
        var result = render(new(geometry, settings, null));
        Assert.That(result.Length, Is.EqualTo(193*191));
        Assert.That(result[95*193+95] >> 24, Is.GreaterThan(245u));
        Assert.That(result[95*193+130], Is.Zero);
    }

    [Test, Explicit("Requires a hardware terrain adapter.")]
    public void PackedPolarRelief() {
        // Tiny, single-tile grids exercise the packed datum and both polar bindings.
        using var scratch = new TemporaryGrids();
        var dem = scratch.Write("dem", 256, 128, 0);
        var north = scratch.Write("north", 128, 128, 20);
        var south = scratch.Write("south", 128, 128, -20);
        using var terrain = new LunarGpuReliefSession(dem, dem.Path, north, north.Path, south, south.Path, 1000);
        VerifyAdapter(terrain.Adapter);
        var geo = LunarAtlasGeometry.Calculate(new DateTimeOffset(2027, 3, 18, 19, 0, 0, TimeSpan.Zero),
            new Site(50, 14, 250));
        var crop = new Rect(-.002, -.002, .004, .004);
        var centre = new List<float>();
        foreach (int side in new[] { 1, -1 }) {
            var frame = new LunarProjection(geo with { Sun = LunarProjection.Direction(side * 20, 90) },
                false, new LunarGlobeView(side * 89, 0));
            var gains = terrain.RenderSlopes(frame, crop, 65, 65);
            centre.Add(BitConverter.UInt32BitsToSingle(gains[32 * 65 + 32]));
            var mask = Bytes(terrain.Render(frame, crop, 65, 65));
            Assert.That(mask[4 * (32 * 65 + 32) + 3], Is.Zero);
        }
        Assert.That(centre[0], Is.LessThan(1f));
        Assert.That(centre[1], Is.GreaterThan(1f));
    }

#if VULKAN_TERRAIN
    [Test, Explicit("Requires a Vulkan terrain adapter.")]
    public void InterruptedBandUploadLeavesTheSlotAvailableForRetry() {
        const int width = 32, height = 520;
        const ulong bytes = width * height * 2;
        using var terrain = VulkanTerrain.OpenMoon(bytes, false, (128UL << 20) + bytes / 2);
        VerifyAdapter(terrain.Adapter);
        Assert.That(terrain.UsesCompressedHeights, Is.True);

        void Read(int first, Memory<byte> band) => band.Span.Fill((byte)(first / 512));
        Assert.Throws<EndOfStreamException>(() =>
            terrain.UploadCompressedRows(0, width, height, (first, band) => {
                if (first != 0) throw new EndOfStreamException();
                Read(first, band);
            }, default));
        Assert.That(terrain.ResidentLunarBytes, Is.Zero);

        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() =>
            terrain.UploadCompressedRows(0, width, height, (first, band) => {
                Read(first, band);
                if (first != 0) cancel.Cancel();
            }, cancel.Token));
        Assert.That(terrain.ResidentLunarBytes, Is.Zero);

        terrain.UploadCompressedRows(0, width, height, Read, default);
        Assert.That(terrain.ResidentLunarBytes, Is.EqualTo(bytes / 16));
        Assert.Throws<InvalidOperationException>(() =>
            terrain.UploadCompressedRows(0, width, height, (_, _) => Assert.Fail("Unexpected read"), default));
    }

    [Test, Explicit("Requires a Vulkan terrain adapter.")]
    public void CompressedPolarRidgePreservesBothSidesOfTheTransition() {
        using var scratch = new TemporaryGrids();
        var dem = scratch.Write("dem", 256, 128, 0);
        var north = scratch.Write("north", 256, 256, 0, ridge: 10000);
        var south = scratch.Write("south", 256, 256, 0, ridge: 8000);
        // 320 KiB raw. Reserve the usual 128 MiB but leave only 96 KiB for
        // the block headers and residuals. A single flat block needs 8 bytes.
        const ulong limit = 96 * 1024;
        using var raw = new LunarGpuReliefSession(dem, dem.Path, north, north.Path, south, south.Path, 4000);
        using var packed = new LunarGpuReliefSession(dem, dem.Path, north, north.Path, south, south.Path,
            4000, availableLimit: (128UL << 20) + limit);
        VerifyAdapter(packed.Adapter);
        Assert.That(raw.Adapter, Is.EqualTo(packed.Adapter));
        Assert.That(raw.TerrainBytes, Is.EqualTo(320UL * 1024));
        Assert.That(packed.TerrainBytes, Is.InRange(1UL, limit));

        var geo = LunarAtlasGeometry.Calculate(new DateTimeOffset(2027, 3, 18, 19, 0, 0, TimeSpan.Zero),
            new Site(50, 14, 250));
        var crop = new Rect(-.04, -.04, .08, .08);
        foreach (int latitude in new[] { 77, -77, 88, -88 }) {
            var frame = new LunarProjection(geo with { Sun = LunarProjection.Direction(Math.Sign(latitude) * 2, 90) },
                false, new LunarGlobeView(latitude, 0));
            var mask = Bytes(raw.Render(frame, crop, 65, 65));
            var alpha = mask.Where((_, i) => i % 4 == 3).ToArray();
            Assert.That(alpha.Max(), Is.GreaterThan(127), $"missing shadow at {latitude}");
            Assert.That(alpha.Min(), Is.LessThan(128), $"missing light at {latitude}");
            Assert.That(Bytes(packed.Render(frame, crop, 65, 65)), Is.EqualTo(mask));
            Assert.That(packed.RenderSlopes(frame, crop, 65, 65), Is.EqualTo(raw.RenderSlopes(frame, crop, 65, 65)));
        }
    }
#endif

    private sealed class TemporaryGrids : IDisposable {
        private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
        public LunarAtlasAssets.NasaAsset Write(string name, int width, int height, int gradient, int ridge = 0) {
            string path = Path.Combine(folder.FullName, name + ".tiles");
            using var archive = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
            using (var maximum = new BinaryWriter(archive.CreateEntry("maximum").Open()))
                maximum.Write(20000 + Math.Abs(gradient) * (width / 2) + ridge);
            using (var tile = new BinaryWriter(archive.CreateEntry("0-0").Open()))
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        tile.Write((ushort)(20000 + gradient * (x - width / 2) + (x == width / 2 ? ridge : 0)));
            return new(name, "", "", path, width, height, "", 0, 100000, true, true);
        }
        public void Dispose() => folder.Delete(recursive: true);
    }

    private static byte[] Bytes(BitmapSource bitmap) {
        var data = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(data, bitmap.PixelWidth * 4, 0);
        return data;
    }
}
