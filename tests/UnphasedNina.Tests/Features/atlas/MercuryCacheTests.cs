// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Tests.Features.atlas;

[TestFixture]
public sealed class MercuryCacheTests {
    private DirectoryInfo root;
    private string PathFor(string name) => Path.Combine(root.FullName, name);
    private string Target => PathFor("mercury-atlas");

    [SetUp]
    public void Prepare() {
        root = Directory.CreateTempSubdirectory("mercury-reader-");
        foreach (string name in new[] { "lunar", "mars" }) {
            Directory.CreateDirectory(PathFor(name));
            File.WriteAllText(Path.Combine(PathFor(name), "original"), name);
        }
    }

    [TearDown]
    public void Cleanup() {
        try {
            foreach (string name in new[] { "lunar", "mars" })
                Assert.That(File.ReadAllText(Path.Combine(PathFor(name), "original")), Is.EqualTo(name));
        } finally { root.Delete(true); }
    }

    private AtlasCachePackage.Result Install(string path) =>
        AtlasCachePackage.Install(path, PathFor("lunar"), PathFor("mars"), mercuryFolder: Target);

    [TestCase(true)]
    [TestCase(false)]
    public void ImportAndReopen(bool terrain) {
        string path = Package(terrain);
        var result = Install(path);
        Assert.That(result.Mercury && !result.Mars, Is.True);
        Assert.That(AtlasCachePackage.CacheLabel(Target, false, true), Is.EqualTo("MDIS"));
        File.Delete(path);
        for (int pass = 0; pass < 2; pass++) {
            using var cache = MercuryCache.OpenViewer(Target, "mercury");
            Assert.That(cache.Bundled, Is.False);
            Assert.That(cache.HasTerrain, Is.EqualTo(terrain));
            Assert.That(cache.Credits, Is.EqualTo("MESSENGER"));
            Assert.That(cache.DisplayCredits, Does.Contain("MDIS BDR").And.Contain("MESSENGER"));
            var black = cache.Read(67.5, 22.5);
            Assert.That(black.Valid, Is.True);
            Assert.That(black.Intensity, Is.Zero);
            Assert.That(black.Height, Is.EqualTo(terrain ? -100f : float.NaN));
            Assert.That(cache.Read(67.5, 22.5, includeTerrain: false).Height, Is.NaN);
            Assert.That(cache.Read(67.5, 67.5).Valid, Is.False);
            Assert.That(cache.Read(67.5, 67.5).Height, Is.NaN);
            Assert.That(cache.Read(-67.5, -22.5).Intensity, Is.EqualTo(31));
            Assert.That(cache.Read(90, 0), Is.EqualTo(cache.Read(90, 360)));
        }
        var index = Path.Combine(Target, MercuryCache.ManifestName);
        File.WriteAllText(index, "{");
        using (var fallback = MercuryCache.OpenViewer(Target, "mercury")) {
            Assert.That(fallback.Bundled && fallback.CacheUnavailable, Is.True);
            Assert.That(fallback.Read(0, 0).Valid, Is.True);
            Assert.That(File.ReadAllText(index), Is.EqualTo("{"));
        }
        Directory.Move(Target, PathFor("removed"));
        using var bundled = MercuryCache.OpenViewer(Target, "mercury");
        Assert.That(bundled.Bundled && !bundled.CacheUnavailable, Is.True);
        Assert.That(Directory.Exists(Target), Is.False);
        foreach (var excluded in new[] { "lunar", "mars", "earth" })
            Assert.Throws<ArgumentOutOfRangeException>(() => MercuryCache.OpenBundled(excluded));
    }

    [TestCase("digest")]
    [TestCase("shape")]
    [TestCase("tile")]
    [TestCase("mask")]
    [TestCase("mixed")]
    [TestCase("body")]
    [TestCase("version")]
    [TestCase("duplicate")]
    [TestCase("path")]
    public void InvalidReplacementPreservesAllBodies(string fault) {
        Install(Package(true));
        string path = Package(false, fault);
        Assert.Throws<InvalidDataException>(() => Install(path));
        using var cache = MercuryCache.Open(Target);
        Assert.That(cache.Read(67.5, 22.5).Height, Is.EqualTo(-100));
        Assert.That(Directory.EnumerateDirectories(root.FullName, ".mercury-atlas-import-*"), Is.Empty);
    }

    [Test]
    public void ClippedTilesAndOverviewUseTheirOwnGrid() {
        string path = PathFor("overview.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) {
            var files = new List<object>();
            var levels = new List<object>();
            foreach (int width in new[] { 1440, 720 }) {
                string photo = $"photo{levels.Count}.zip";
                int height = width / 2;
                levels.Add(new { width, height, photo });
                using var buffer = new MemoryStream();
                using (var raster = new ZipArchive(buffer, ZipArchiveMode.Create, true)) {
                    for (int y = 0; y < height; y += 512)
                        for (int x = 0; x < width; x += 512) {
                            int pixels = Math.Min(512, width - x) * Math.Min(512, height - y);
                            byte[] data = new byte[2 * pixels];
                            data[^2] = (byte)(width == 720 ? 33 : 77);
                            data[^1] = 255;
                            using var tile = raster.CreateEntry($"{x / 512}_{y / 512}.bin").Open();
                            tile.Write(data);
                        }
                }
                byte[] blob = buffer.ToArray();
                files.Add(new { path = photo, bytes = blob.Length, sha256 = Convert.ToHexString(SHA256.HashData(blob)) });
                using var output = zip.CreateEntry("mercury-atlas/" + photo).Open();
                output.Write(blob);
            }
            using var index = zip.CreateEntry("mercury-atlas/" + MercuryCache.ManifestName).Open();
            JsonSerializer.Serialize(index, new {
                body = "mercury", format = "unphased-mercury-cache-v1", id = Guid.NewGuid().ToString("N"),
                label = "Levels", credits = "Fixture", levels, files,
                sources = new[] { new { id = "photo", credits = "Fixture", sha256 = new string('a', 64) } }
            });
        }
        Install(path);
        using var cache = MercuryCache.Open(Target);
        Assert.That(cache.Read(-90, -0.1).Intensity, Is.EqualTo(77));
        Assert.That(cache.Read(-90, -0.1, 0.5).Intensity, Is.EqualTo(33));
        Assert.That(cache.Read(-90, -0.4).Valid, Is.False);
        Assert.That(cache.Read(-90, -0.4, 0.5).Valid, Is.True);
    }

    [Test]
    public void FailedActivationRestoresPreviousMercuryFolder() {
        Install(Package(true));
        Assert.Catch<IOException>(() => AtlasCachePackage.Activate(PathFor("missing"), Target, "mercury-atlas"));
        using var cache = MercuryCache.Open(Target);
        Assert.That(cache.Read(67.5, 22.5).Height, Is.EqualTo(-100));
    }

    [Test]
    public void CancelReplacement() {
        Install(Package(true));
        var result = AtlasCachePackage.Install(Package(false), PathFor("lunar"), PathFor("mars"), confirm: request => {
            Assert.That(request.Mercury, Is.True);
            Assert.That(request.PreviousLabel, Is.EqualTo("MDIS"));
            return AtlasCachePackage.ImportChoice.Cancel;
        }, mercuryFolder: Target);
        Assert.That(result, Is.Null);
        using var cache = MercuryCache.Open(Target);
        Assert.That(cache.HasTerrain, Is.True);
    }

    [Test, Explicit("Supply the 8 by 4 photo + terrain fixture exported by the Python Mercury builder.")]
    public void ImportPythonExport() {
        // The extra workspace uses the same MDIS portable format with elevation disabled.
        if (Environment.GetEnvironmentVariable("UNPHASED_PROBE_ZIP") is { Length: > 0 } path) {
            var probeFolder = PathFor("probe");
            // The production dispatcher must reject an unregistered ID even with a familiar reader.
            Assert.Throws<InvalidDataException>(() =>
                AtlasCachePackage.Install(path, PathFor("lunar"), PathFor("mars"), mercuryFolder: Target));
            using var zip = ZipFile.OpenRead(path);
            MercuryCache.Install(zip, probeFolder, null, _ => true, "probe");
            using var probe = MercuryCache.Open(probeFolder, "probe");
            Assert.That(probe.HasTerrain, Is.False);
            Assert.That(probe.Read(67.5, 22.5).Intensity, Is.EqualTo(4));
            Assert.That(probe.Read(67.5, 202.5).Valid, Is.False);
        }
        Install(Environment.GetEnvironmentVariable("UNPHASED_MERCURY_TEST_ZIP"));
        using var cache = MercuryCache.Open(Target);
        Assert.That(cache.Credits, Is.Not.Empty);
        Assert.That(cache.Read(67.5, 22.5), Is.EqualTo(new MercuryCache.Sample(4, true, -100)));
        Assert.That(cache.Read(67.5, 67.5), Is.EqualTo(new MercuryCache.Sample(5, true, 0)));
        Assert.That(cache.Read(67.5, 112.5), Is.EqualTo(new MercuryCache.Sample(6, true, 200)));
        Assert.That(cache.Read(67.5, 157.5).Height, Is.NaN);
        Assert.That(cache.Read(67.5, 202.5).Valid, Is.False);
        Assert.That(cache.Read(67.5, -22.5).Intensity, Is.EqualTo(3));
        bool rounded = Environment.GetEnvironmentVariable("UNPHASED_MERCURY_ROUNDED") == "1";
        Assert.That(cache.Read(67.5, -22.5).Height, Is.EqualTo(rounded ? 4f : 3.5f));
    }

    private string Package(bool terrain, string fault = null) => Package(root.FullName, terrain, fault);

    // Keep the real odd pyramid dimensions. Repeated constant tiles make a small
    // portable fixture without teaching the production reader a test-only grid.
    private static readonly Lazy<byte[][]> CallistoTiles = new(() =>
        new[] {15138, 7569, 3784, 1892, 946}.Select(w => CallistoLevel(w, null)).ToArray());

    private static byte[] CallistoLevel(int width, string fault, int? rows = null) {
        int height = rows ?? width/2;
        using var buffer = new MemoryStream();
        var tile = new byte[512 * 512 * 2];
        for (int i = 0; i < tile.Length; i += 2) {
            tile[i] = 62;
            tile[i + 1] = 255;
        }
        if (fault == "mask") tile[1] = 7;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true)) {
            for (int y = 0; y < height; y += 512)
            for (int x = 0; x < width; x += 512) {
                using var output = zip.CreateEntry($"{x/512}_{y/512}.bin", CompressionLevel.Fastest).Open();
                int length = Math.Min(512,width-x) * Math.Min(512,height-y) * 2;
                output.Write(tile, 0, fault == "truncated" ? length-1 : length);
            }
        }
        return buffer.ToArray();
    }

    internal static string TitanPackage(string folder, bool damaged = false) {
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        var files = new List<object>();
        var levels = new List<object>();
        void Add(string name, byte[] bytes) {
            using var output = archive.CreateEntry("titan-atlas/" + name).Open();
            output.Write(bytes);
            files.Add(new {path = name, bytes = bytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(bytes))});
        }
        for (int w = 23048; ; w /= 2) {
            string photo = $"photo{levels.Count}.zip";
            levels.Add(new {width = w, height = w/2, photo});
            Add(photo, CallistoLevel(w,null));
            if (w <= 1024) break;
        }
        var ids = damaged ? new[] { "photo", "radar00n036" } : TitanGrid.All.Keys.ToArray();
        foreach (var id in ids.Skip(1)) {
            var region = TitanGrid.All[id];
            Add(id+".zip", CallistoLevel(region.Width,null,region.Height));
        }
        Add(MercuryCache.ManifestFor("titan"), JsonSerializer.SerializeToUtf8Bytes(new {
            body="titan", channels="LA", observations=ids.Skip(1),
            format="unphased-titan-cache-v2", id=Guid.NewGuid().ToString("N"), label="Cassini ISS",
            credits="USGS ISS 938 nm", files, levels, codecs=ids.ToDictionary(id=>id,_=>"deflate"),
            sources=ids.Select(id => {
                var grid=TitanGrid.All[id];
                return new {id,sha256=grid.Sha256,credits="USGS",bytes=grid.Size,
                    grid = new {grid.Width, grid.Height, grid.Doi, grid.Limits, Label = damaged ? null : grid.Label}};
            })
        },MarsCache.Json));
        return path;
    }

    internal static string CallistoPackage(string folder, string fault) {
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, byte[] bytes) {
            using var output = archive.CreateEntry("callisto-atlas/" + name).Open();
            output.Write(bytes);
        }
        var grid = GalileoGrid.Callisto["photo"];
        var files = new List<object>();
        var levels = new List<object>();
        int width = 15138;
        foreach (var original in CallistoTiles.Value) {
            int i = levels.Count;
            string photo = $"photo{i}.zip";
            byte[] data = i == 4 && fault is "truncated" or "mask" ? CallistoLevel(width, fault) : original;
            string sha256 = fault == "digest" ? new string('0',64) : Convert.ToHexString(SHA256.HashData(data));
            files.Add(new {path = photo, bytes = data.Length, sha256});
            levels.Add(new {width, height = width/2 + (fault == "odd" && i == 1 ? 1 : 0), photo});
            Add(photo, data);
            width /= 2;
        }
        if (fault == "mixed") archive.CreateEntry("mars-atlas/" + MarsCache.ManifestName);
        Add(MercuryCache.ManifestFor("callisto"), JsonSerializer.SerializeToUtf8Bytes(new {
            body = fault == "body" ? "europa" : "callisto", channels = "LA", observations = Array.Empty<string>(),
            format = "unphased-callisto-cache-v2", id = Guid.NewGuid().ToString("N"), label = "Galileo SSI",
            credits = "USGS Galileo SSI", files, levels, codecs = new {photo = "deflate"},
            sources = new[] {new {id = "photo", sha256 = grid.Sha256, credits = "USGS",
                bytes = grid.Size + (fault == "bytes" ? 1 : 0), grid = fault == "grid" ? GalileoGrid.Europa["photo"] : grid}}
        }, MarsCache.Json));
        return path;
    }

    internal static string GalileoPackage(string folder, string fault, bool ganymede) {
        string body = ganymede ? "ganymede" : "europa";
        var products = ganymede ? GalileoGrid.Ganymede : GalileoGrid.Europa;
        int global = ganymede ? 516 : 8;
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, byte[] bytes) {
            using var output = archive.CreateEntry(body + "-atlas/" + name).Open();
            output.Write(bytes);
        }
        var layers = ganymede ? new[] { "photo", "colour" } : new[] { "photo", "pwyll", "pwylldem" };
        var files = new List<object>();
        foreach (var key in layers) {
            var g = products[key];
            int width = key == "photo" || ganymede ? global : g.Width, height = key == "photo" || ganymede ? global/2 : g.Height;
            using var raster = new MemoryStream();
            using (var tiles = new ZipArchive(raster, ZipArchiveMode.Create, true)) {
                for (int y=0; y<height; y+=512)
                for (int x=0; x<width; x+=512) {
                    using var writer = new BinaryWriter(tiles.CreateEntry($"{x/512}_{y/512}.bin").Open());
                    int count = Math.Min(512,width-x) * Math.Min(512,height-y);
                    if (fault == "truncated" && key == layers[^1]) count--;
                    if (key == "pwylldem") {
                        for (int i=0; i<count; i++) writer.Write(-217.5f);
                    } else if (key == "colour") {
                        byte[] sample = [140, 128, 116, x == 0 ? (byte)255 : (byte)0];
                        for (int i=0; i<count; i++) writer.Write(sample);
                    } else {
                        var pixels = new byte[count*2];
                        for (int i=0; i<count; i++) {
                            pixels[2*i] = key == "pwyll" ? (byte)123 : (byte)45;
                            pixels[2*i+1] = fault == "mask" ? (byte)7 : (byte)255;
                        }
                        writer.Write(pixels);
                    }
                }
            }
            byte[] data = raster.ToArray();
            string sha256 = Convert.ToHexString(SHA256.HashData(data));
            string name = key == "photo" || ganymede ? key+"0.zip" : key+".zip";
            files.Add(new { path = name, bytes = data.Length, sha256 });
            if (fault == "digest") data[0] ^= 1;
            Add(name, data);
        }
        if (fault == "mixed") archive.CreateEntry("mars-atlas/" + MarsCache.ManifestName);
        Add(MercuryCache.ManifestFor(body), JsonSerializer.SerializeToUtf8Bytes(new {
            body = fault == "body" ? "io" : body, channels = "LA", observations = layers.Skip(1),
            codecs = layers.ToDictionary(key => key, key => "deflate"),
            registration = ganymede ? (fault == "edition" ? "wrong" : "usgs-ssi-v1") : null,
            bands = ganymede ? layers : null,
            format = $"unphased-{body}-cache-v2", id = Guid.NewGuid().ToString("N"),
            label = "Galileo SSI", credits = "Galileo SSI", files,
            sources = layers.Select(id => new { id, sha256 = products[id].Sha256, credits = "USGS",
                grid = products[fault == "grid" && id == "photo" ? layers[1] : id] }),
            levels = new[] { new { width = global, height = global/2, photo = "photo0.zip", colour = ganymede ? "colour0.zip" : null } }
        }, MarsCache.Json));
        return path;
    }

    [TestCase("jupiter")]
    [TestCase("saturn")]
    [TestCase("uranus")]
    [TestCase("neptune")]
    public void IncorrectOpalSourceLeavesPreviousInstallationIntact(string body) {
        string zip = ObservationPackage(root.FullName, "source", saturn: body == "saturn",
            ice: body is "uranus" or "neptune" ? body : null);
        string previous = root.CreateSubdirectory(body).FullName;
        File.WriteAllText(Path.Combine(previous, "previous"), "ok");
        Assert.That(() => AtlasCachePackage.Install(zip, PathFor("lunar"), PathFor("mars"), rasterFolder: PathFor),
            Throws.TypeOf<InvalidDataException>().With.Message.Contains("source SHA-256"));
        Assert.That(File.ReadAllText(Path.Combine(previous, "previous")), Is.EqualTo("ok"));
    }

    internal static string ObservationPackage(string folder, string fault = null, bool venus = false, bool saturn = false, string ice = null) {
        string body = venus ? "venus" : saturn ? "saturn" : ice ?? "jupiter";
        const string radar = "sar258106_26470_8_4";
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, byte[] bytes) {
            using var output = archive.CreateEntry(MercuryCache.PrefixFor(body) + name).Open();
            output.Write(bytes);
        }
        var bands = venus ? new[] { "photo", radar } : body == "neptune"
            ? new[] { "photo", "rgbB", "rgbC", "methaneA", "methaneB", "methaneC" } : new[] { "photo", "rgbB", "methaneA", "methaneB" };
        var files = new List<object>();
        foreach (var band in bands) {
            using var raster = new MemoryStream();
            using (var tiles = new ZipArchive(raster, ZipArchiveMode.Create, true))
            using (var writer = new BinaryWriter(tiles.CreateEntry("0_0.bin").Open())) {
                for (byte i = 0; i < 32; i++) {
                    writer.Write((byte)(i + Array.IndexOf(bands, band) * 32));
                    if (band != radar && !band.StartsWith("methane")) { writer.Write((byte)80); writer.Write((byte)120); }
                    writer.Write((byte)(fault == "mask" ? 7 : 255));
                }
            }
            byte[] data = raster.ToArray();
            string sha256 = Convert.ToHexString(SHA256.HashData(data));
            string name = band + (band == radar ? ".zip" : "0.zip");
            files.Add(new { path = name, bytes = data.Length, sha256 });
            if (fault == "digest") data[0] ^= 1;
            Add(name, data);
        }
        var sources = (ice != null ? bands.SelectMany(band => {
            var r = band == "photo" ? "a" : band[^1..].ToLowerInvariant();
            return band.StartsWith("methane") ? new[] { r+"fq727n" } : new[] { r+"f657n", r+"f547m", r+"f467m" };
        }) : new[] { "af631n", "af502n", "af395n", "bf631n", "bf502n", "bf395n", saturn ? "afq727n" : "afq889n", saturn ? "bfq727n" : "bfq889n" })
            .Select(id => new { id, rotation = fault == "rotation" ? "A" : id[..1].ToUpperInvariant(),
                filter = fault == "filter" ? "F631N" : id[1..].ToUpperInvariant(), credits = "OPAL", sha256 = fault == "source" ? new string('0', 64) : CacheSources.Lookup(body, id).Sha256 });
        if (fault == "mixed") archive.CreateEntry("mars-atlas/" + MarsCache.ManifestName);
        if (venus) {
            Add(MercuryCache.ManifestFor("venus"), JsonSerializer.SerializeToUtf8Bytes(new {
                body = fault == "body" ? "io" : "venus", channels = "RGBA", observations = new[] { radar },
                codecs = bands.ToDictionary(key => key, key => "deflate"),
                radarEdition = fault == "edition" ? "changed" : "f242b14ace35ace3f9c81422c9c1a2ee-6979",
                radar = new[] { new { code = radar, look = fault == "look" ? "right" : "left", width = 8, height = 4 } },
                format = "unphased-venus-cache-v2", id = Guid.NewGuid().ToString("N"),
                label = "Magellan", credits = "Magellan", files,
                sources = bands.Select(id => new {
                    id,
                    sha256 = fault == "source" && id == "photo" ? new string('0', 64)
                        : CacheSources.Lookup(body, id).Sha256 ?? new string('a', 64),
                    credits = "Magellan"
                }),
                levels = new[] { new { width = 8, height = 4, photo = "photo0.zip" } }
            }));
            return path;
        }
        Add(MercuryCache.ManifestFor(body), JsonSerializer.SerializeToUtf8Bytes(new {
            body = fault == "body" ? "io" : body, channels = "OPAL", bands,
            codecs = bands.ToDictionary(key => key, key => "deflate"),
            format = $"unphased-{body}-cache-v2", id = Guid.NewGuid().ToString("N"),
            label = "OPAL", credits = "OPAL", sources, files,
            levels = new[] { new { width = 8, height = 4, photo = "photo0.zip", rgbB = "rgbB0.zip",
                rgbC = body == "neptune" ? "rgbC0.zip" : null, methaneC = body == "neptune" ? "methaneC0.zip" : null,
                methaneA = "methaneA0.zip", methaneB = "methaneB0.zip" } }
        }));
        return path;
    }

    internal static string Package(string folder, bool terrain, string fault = null, string bodyId = "mercury") {
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, byte[] bytes) {
            using var output = archive.CreateEntry(MercuryCache.PrefixFor(bodyId) + name).Open();
            output.Write(bytes);
        }
        var files = new List<object>();
        var sources = new List<object>();
        foreach (string id in terrain ? new[] { "photo", "terrain" } : new[] { "photo" }) {
            using var raster = new MemoryStream();
            using (var tiles = new ZipArchive(raster, ZipArchiveMode.Create, true))
            using (var writer = new BinaryWriter(tiles.CreateEntry("0_0.bin").Open())) {
                for (byte i = 0; i < (fault == "tile" ? 31 : 32); i++) {
                    if (id == "photo") {
                        writer.Write(i);
                        if (bodyId == "io") { writer.Write((byte)80); writer.Write((byte)120); }
                        writer.Write((byte)(fault == "mask" ? 7 : i == 1 ? 0 : 255));
                    } else writer.Write(i == 1 ? float.NaN : i - 100f);
                }
            }
            byte[] data = raster.ToArray();
            string sha256 = Convert.ToHexString(SHA256.HashData(data));
            string name = fault == "path" ? "../photo0.zip" : id + "0.zip";
            sources.Add(new { id, sha256, credits = "MESSENGER" });
            files.Add(new { path = name, bytes = data.Length, sha256 });
            if (fault == "digest") data[0] ^= 1;
            Add(name, data);
            if (fault == "duplicate") Add(name, data);
        }
        if (fault == "mixed") archive.CreateEntry("mars-atlas/" + MarsCache.ManifestName);
        Add(MercuryCache.ManifestFor(bodyId), JsonSerializer.SerializeToUtf8Bytes(new {
            body = fault == "body" ? "mars" : bodyId,
            channels = bodyId == "io" ? "RGBA" : null,
            observations = bodyId == "io" ? Array.Empty<string>() : null,
            codecs = bodyId == "io" ? new { photo = "deflate" } : null,
            format = bodyId == "io" ? "unphased-io-cache-v2" : fault == "version" ? "unphased-mercury-cache-v2" : $"unphased-{bodyId}-cache-v1",
            id = Guid.NewGuid().ToString("N"), label = bodyId == "mercury" ? "MDIS" : "ISS", credits = bodyId == "io" ? "Galileo" : bodyId == "mercury" ? "MESSENGER" : "Cassini", sources, files,
            levels = new[] { new { width = fault == "shape" ? int.MaxValue : 8, height = 4,
                photo = "photo0.zip", terrain = terrain ? "terrain0.zip" : null } }
        }));
        return path;
    }
}
