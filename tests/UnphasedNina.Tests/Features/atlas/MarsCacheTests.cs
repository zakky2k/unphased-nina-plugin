// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.atlas;

[TestFixture]
public sealed class MarsCacheTests {
    public sealed record Probe(string Key, double Lat, double Lon, double Pitch, int[] Rgba, float? Metres);
    public sealed record Inventory(string Zip, int Layers, int Overlays, Probe[] Probes);

    [Test, Explicit("Run the external Mars reader harness with a local Inventory")]
    public void CompareInventorySamples() {
        string cases = Environment.GetEnvironmentVariable("UNPHASED_MARS_READER_CASES");
        Assert.That(cases, Is.Not.Null);
        foreach (var item in JsonSerializer.Deserialize<Inventory[]>(File.ReadAllBytes(cases))) {
            var root = Directory.CreateTempSubdirectory("mars-reader-");
            try {
                string target = Path.Combine(root.FullName, "mars-atlas");
                string moon = Path.Combine(root.FullName, "lunar-atlas");
                TestContext.Progress.WriteLine($"Checking {item.Zip}");
                var result = AtlasCachePackage.Install(item.Zip, moon, target);
                Assert.That(result.Mars, Is.True);
                Assert.That(Directory.Exists(moon), Is.False);
                using var cache = MarsCache.Open(target);
                Assert.That(cache.Layers.Count, Is.EqualTo(item.Layers));
                Assert.That(cache.Overlays.Length, Is.EqualTo(item.Overlays));
                foreach (var p in item.Probes) {
                    var value = cache.Read(p.Key, p.Lat, p.Lon, p.Pitch);
                    string location = $"{p.Key} at {p.Lat}, {p.Lon}, pitch {p.Pitch}";
                    if (p.Rgba == null) {
                        Assert.That(value.Metres, Is.EqualTo(p.Metres ?? float.NaN), location);
                    } else {
                        Assert.That(value.Alpha, Is.EqualTo(p.Rgba[3]), location);
                        if (value.Alpha == 0) continue;
                        int tolerance = cache.Layers[p.Key].Codec == "jpeg" ? 3 : 0;
                        Assert.That(value.Red, Is.EqualTo(p.Rgba[0]).Within(tolerance), location);
                        Assert.That(value.Green, Is.EqualTo(p.Rgba[1]).Within(tolerance), location);
                        Assert.That(value.Blue, Is.EqualTo(p.Rgba[2]).Within(tolerance), location);
                    }
                }
                TestContext.Progress.WriteLine($"Verified {item.Layers} layers, {item.Overlays} overlays and {item.Probes.Length} probes.");
            } finally { root.Delete(true); }
        }
    }

    [Test]
    public void BundledMarsCacheIsUsedUntilAnInstalledManifestExists() {
        var root = Directory.CreateTempSubdirectory("mars-cache-location-");
        try {
            string installed = root.CreateSubdirectory("installed").FullName;
            string bundled = root.CreateSubdirectory("bundled").FullName;
            Assert.That(MarsCache.ResolveCacheFolder(installed, bundled), Is.EqualTo(installed));

            File.WriteAllText(Path.Combine(bundled, MarsCache.ManifestName), "{}");
            Assert.That(MarsCache.ResolveCacheFolder(installed, bundled), Is.EqualTo(bundled));

            File.WriteAllText(Path.Combine(installed, MarsCache.ManifestName), "{}");
            Assert.That(MarsCache.ResolveCacheFolder(installed, bundled), Is.EqualTo(installed));
        } finally { root.Delete(true); }
    }

    [Test]
    public void MenuLabelsDistinguishMissingUnnamedAndNamedCaches() {
        var root = Directory.CreateTempSubdirectory("atlas-label-");
        try {
            foreach (bool mars in new[] { false, true }) {
                string folder = root.CreateSubdirectory(mars ? "mars" : "lunar").FullName;
                string file = Path.Combine(folder, mars ? MarsCache.ManifestName : LunarImageCache.SetManifestName);
                Assert.That(AtlasCachePackage.CacheLabel(folder, mars), Is.EqualTo("No cache installed"));
                File.WriteAllText(file, "{}");
                Assert.That(AtlasCachePackage.CacheLabel(folder, mars), Is.EqualTo("Cache installed"));
                string label = new string('A', 250);
                File.WriteAllText(file, JsonSerializer.Serialize(new { label }));
                Assert.That(AtlasCachePackage.CacheLabel(folder, mars), Is.EqualTo(label));
            }
        } finally { root.Delete(true); }
    }

    [TestCase("Cancel")]
    [TestCase("KeepBackup")]
    [TestCase("Replace")]
    [TestCase("CleanupFailure")]
    public void ReplacementOnlyChangesTheSelectedInstallation(string action) {
        var root = Directory.CreateTempSubdirectory("atlas-choice-");
        try {
            string target = root.CreateSubdirectory("mars-atlas").FullName;
            string moon = root.CreateSubdirectory("lunar-atlas").FullName;
            string other = root.CreateSubdirectory("mars-atlas-backup-existing").FullName;
            string old = Path.Combine(target, "previous");
            File.WriteAllText(old, "saved");
            if (action == "CleanupFailure") File.SetAttributes(old, FileAttributes.ReadOnly);
            var (zip, _) = Package(root.FullName, "mars-viking");
            var result = AtlasCachePackage.Install(zip, moon, target, confirm: request => {
                Assert.That(request.Mars, Is.True);
                Assert.That(request.PreviousBytes, Is.EqualTo(5));
                Assert.That(request.PreviousLabel, Is.EqualTo("Cache installed"));
                Assert.That(File.Exists(old), Is.True);
                return action == "CleanupFailure" ? AtlasCachePackage.ImportChoice.Replace
                    : Enum.Parse<AtlasCachePackage.ImportChoice>(action);
            });
            Assert.That(Directory.Exists(other) && Directory.Exists(moon) && File.Exists(zip), Is.True);
            if (action == "Cancel") {
                Assert.That(result, Is.Null);
                Assert.That(File.ReadAllText(old), Is.EqualTo("saved"));
                return;
            }
            Assert.That(AtlasCachePackage.CacheLabel(target, true), Is.EqualTo(result.Label));
            Assert.That(result.CleanupWarning != null, Is.EqualTo(action == "CleanupFailure"));
            Assert.That(result.PreviousCache != null, Is.EqualTo(action == "KeepBackup"));
            Assert.That(root.GetDirectories("mars-atlas-backup-*").Length, Is.EqualTo(action == "Replace" ? 1 : 2));
        } finally {
            foreach (var file in root.GetFiles("previous", SearchOption.AllDirectories)) file.IsReadOnly = false;
            root.Delete(true);
        }
    }

    [Test]
    public void FailedActivationRestoresDetachedCache() {
        var root = Directory.CreateTempSubdirectory("atlas-rollback-");
        try {
            string target = root.CreateSubdirectory("mars-atlas").FullName;
            string previous = Path.Combine(target, "previous");
            File.WriteAllText(previous, "saved");
            Assert.Catch<IOException>(() => AtlasCachePackage.Activate(
                Path.Combine(root.FullName, "missing-stage"), target, "mars-atlas"));
            Assert.That(File.ReadAllText(previous), Is.EqualTo("saved"));
        } finally { root.Delete(true); }
    }

    [TestCase("mars-viking")]
    [TestCase("mars-ctx-jezero")]
    [TestCase("mars-mola")]
    [TestCase("mars-hrsc-colour")]
    [TestCase("mars-hrsc-areoid")]
    public void SingleLayerWithPortableVectors(string catalogue) {
        var root = Directory.CreateTempSubdirectory("mars-layer-");
        try {
            string target = Path.Combine(root.FullName, "mars-atlas"), moon = Path.Combine(root.FullName, "lunar-atlas");
            var (zip, key) = Package(root.FullName, catalogue);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "previous"), "saved");
            var result = AtlasCachePackage.Install(zip, moon, target);
            Assert.That(File.ReadAllText(Path.Combine(result.PreviousCache, "previous")), Is.EqualTo("saved"));
            Assert.That(Directory.Exists(moon), Is.False);
            using var cache = MarsCache.Open(target);
            Assert.That(cache.Overlays[0].Features.Single().Name, Is.EqualTo("Test site"));
            Assert.That(cache.Overlays[1].Paths.Single()[1].Longitude, Is.EqualTo(76));
            Assert.That(cache.Draft.ArchivePhoto.Start, Is.EqualTo(400));
            Assert.That(cache.Read(key, 17, 73).Alpha, Is.Zero);
            if (catalogue == "mars-ctx-jezero")
                Assert.That(cache.LayerCredit(catalogue), Does.Contain("Mars Reconnaissance Orbiter").And.Contain("Murray Lab"));
            Assert.That(cache.Read(key, 17, 71).Alpha, Is.Zero);
            var pixel = cache.Read(key, 17, 75 - 360);
            Assert.That(pixel.Alpha, Is.EqualTo(255));
            if (cache.Layers[key].Kind == "height") {
                Assert.That(pixel.Metres, Is.EqualTo(-321.25f));
                Assert.That(cache.Layers[key].HeightDatum, Does.Contain("areoid"));
                // Only the eastern half of this terrain fixture contains valid samples.
                using var renderer = new MarsRenderer(target);
                var geometry = LunarAtlasGeometry.CalculateMars(DateTimeOffset.UnixEpoch, new Site(50, 14),
                    out double solar, true);
                var options = new MarsRenderer.Options(32, .6, .8, new(1, 1, 1), false, false, true, []);
                int Sample(double longitude, MarsRenderer.Options settings) {
                    var projection = new LunarProjection(geometry, false, new LunarGlobeView(18, longitude), MarsRenderer.Radius);
                    return renderer.Render(projection, new System.Windows.Rect(-.002, -.002, .004, .004),
                        16, 16, (float)solar, settings, default, observe: true).TerrainUsed;
                }
                int bit = catalogue == "mars-mola" ? 1 : 2;
                Assert.That(Sample(75.5, options), Is.EqualTo(bit));
                Assert.That(Sample(75.5, options with { Moving = true }), Is.EqualTo(bit));
                Assert.That(Sample(76.5, options), Is.Zero);
                Assert.That(Sample(75.5, options with { Shadow = 0 }), Is.Zero);
                Assert.That(Sample(75.5, options with { Hidden = [catalogue] }), Is.Zero);
            } else {
                Assert.That((pixel.Red, pixel.Green, pixel.Blue), Is.EqualTo(((byte)111, (byte)97, (byte)5)));
            }
        } finally { root.Delete(true); }
    }

    [TestCase("body")]
    [TestCase("mixed")]
    [TestCase("checksum")]
    [TestCase("path")]
    [TestCase("count")]
    [TestCase("grid")]
    [TestCase("missing-overlay")]
    [TestCase("overlay-body")]
    [TestCase("overlay-coordinates")]
    [TestCase("source-name")]
    [TestCase("source-hash")]
    [TestCase("source-resolution")]
    [TestCase("overlay-hash")]
    [TestCase("dimensions")]
    [TestCase("duplicate")]
    public void InvalidPackagesLeaveBothInstallationsIntact(string problem) {
        var root = Directory.CreateTempSubdirectory("mars-invalid-");
        try {
            string target = Path.Combine(root.FullName, "mars-atlas"), moon = Path.Combine(root.FullName, "lunar-atlas");
            foreach (string folder in new[] { target, moon }) {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "original"), folder);
            }
            var (zip, _) = Package(root.FullName, "mars-ctx-jezero", problem);
            Assert.Throws<InvalidDataException>(() => AtlasCachePackage.Install(zip, moon, target));
            foreach (string folder in new[] { target, moon })
                Assert.That(File.ReadAllText(Path.Combine(folder, "original")), Is.EqualTo(folder));
            Assert.That(root.GetDirectories(".mars-atlas-import-*"), Is.Empty);
        } finally { root.Delete(true); }
    }

    [Test]
    public void PredictiveHeightsHaveSignedDeltasRowResetsMissingAndFloatFallback() {
        var raw = new byte[1 + 129 * 4];
        raw[0] = (byte)'D';
        raw[1] = 255;
        raw[257] = 255;
        raw[2] = 1;
        raw[257 + 1] = 128;
        raw[3] = 42;
        raw[513] = 17;
        var heights = MarsRasterReader.DecodeHeights(raw, 2, 129, true);
        Assert.That(heights[0], Is.EqualTo(-1));
        Assert.That(float.IsNaN(heights[1]), Is.True);
        Assert.That(heights[2], Is.EqualTo(42));
        Assert.That(heights[256], Is.EqualTo(17));
        Assert.That(MarsRasterReader.DecodeHeights([(byte)'F', .. BitConverter.GetBytes(-8.5f)], 1, 1, true)[0],
            Is.EqualTo(-8.5f));
        Assert.Throws<InvalidDataException>(() => MarsRasterReader.DecodeHeights([0, 0, 0], 1, 1, true));
    }

    internal static (string Zip, string Key) Package(string folder, string catalogue, string problem = "",
            float[,] heights = null) {
        bool hrsc = catalogue.StartsWith("mars-hrsc-", StringComparison.Ordinal);
        bool terrain = catalogue is "mars-mola" or "mars-hrsc-areoid";
        string key = catalogue + ":" + (hrsc ? "13E10" : catalogue == "mars-ctx-jezero" ? "E072_N16" : "global");
        string file = key.Replace(':', '-') + ".tiles";
        string kind = terrain ? "height" : "photo";
        string heightDatum = terrain ? hrsc ? "Mars GMM3 areoid (metres)" : "Mars MOLA areoid" : null;
        int[] bounds = [72, 16, 76, 20];
        int width = heights?.GetLength(1) ?? 2, height = heights?.GetLength(0) ?? 1;
        double dx = 4d / width, dy = 4d / height;
        static void Write(ZipArchive zip, string name, byte[] bytes) {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(bytes);
        }
        using var buffer = new MemoryStream();
        using (var raster = new ZipArchive(buffer, ZipArchiveMode.Create, true)) {
            var geometry = new { projection = "cylindrical", pole = 0, longitude = 0, radius = hrsc ? 3396000 : 3396190,
                factor = 1, x = 72 + dx / 2, y = 20 - dy / 2, dx = problem == "grid" ? 1 : dx, dy = -dy };
            Write(raster, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(new {
                format = "unphased-archive-raster-v1", body = "mars", key, catalogue, width = problem == "dimensions" ? 1 : width,
                height, tileSize = 512, tiles = problem == "count" ? 2 : 1, kind, heightDatum, bounds, geometry
            }));
            if (terrain) {
                heights ??= new float[,] { { float.NaN, -321.25f } };
                Write(raster, "0-0.f32", heights.Cast<float>().SelectMany(BitConverter.GetBytes).ToArray());
            } else {
                Write(raster, "0-0.png", Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGPMT2RlYGAAAAShANdB4sTAAAAAAElFTkSuQmCC"));
                Write(raster, "0-0.mask.png", Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAAAAADRSSBWAAAAC0lEQVR4nGNg+A8AAQIBAEK+vGgAAAAASUVORK5CYII="));
            }
        }
        byte[] data = buffer.ToArray();
        const string sites = "mars-landing-sites", track = "mars-curiosity-track", vectorsName = "atlas-overlays.json";
        var vectors = new System.Collections.Generic.Dictionary<string, object> {
            [sites] = new object[][] { ["Test site", "landing", 18, 75, 0, true] },
            [track] = new int[][] { [18, 75, problem == "overlay-coordinates" ? 91 : 19, 76] }
        };
        byte[] overlay = JsonSerializer.SerializeToUtf8Bytes(new {
            version = 1, body = problem == "overlay-body" ? "lunar" : "mars", coordinates = "latitude-eastLongitude-degrees",
            layers = new[] { new { id = sites, featureCount = 1 }, new { id = track, featureCount = 1 } }, vectors
        });
        static object Member(string path, byte[] value, bool corrupt) =>
            new { path, bytes = value.Length, sha256 = corrupt ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(value)) };
        var files = new System.Collections.Generic.List<object> { Member(problem == "path" ? "../escape" : file, data, problem == "checksum") };
        if (problem != "missing-overlay") files.Add(Member(vectorsName, overlay, problem == "overlay-hash"));
        byte[] index = JsonSerializer.SerializeToUtf8Bytes(new {
            format = "unphased-mars-cache-v1", body = problem == "body" ? "lunar" : "mars", id = Guid.NewGuid().ToString("N"),
            label = "Test", files, credits = new { CTX = "Murray Lab" }, overlays = new { }, draft = new { archivePhoto = new { start = 400, end = 900 } },
            layers = new[] { new { file, key, catalogue, kind, bounds, heightDatum, samples = new[] { width, height },
                source = problem.StartsWith("source-") ? new {
                    filename = problem == "source-name" ? "wrong.tif" : "MurrayLab_GlobalCTXMosaic_V01_E072_N16.zip",
                    sha256 = problem == "source-hash" ? "unknown" : new string('a', 64),
                    nativeMetresPerPixel = problem == "source-resolution" ? 10 : 5
                } : null } }
        });
        string path = Path.Combine(folder, "test.zip");
        using var package = ZipFile.Open(path, ZipArchiveMode.Create);
        Write(package, "mars-atlas/" + MarsCache.ManifestName, index);
        Write(package, "mars-atlas/" + file, data);
        if (problem != "missing-overlay") Write(package, "mars-atlas/" + vectorsName, overlay);
        if (problem == "mixed") Write(package, "lunar-atlas/atlas-cache-set.json", index);
        if (problem == "duplicate") Write(package, "mars-atlas/" + file, data);
        return (path, key);
    }
}
