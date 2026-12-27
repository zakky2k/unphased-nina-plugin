// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, you can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using NUnit.Framework;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.atlas;

[TestFixture]
public sealed class LunarCacheImportTests {
    [TestCase(6, 6, false, true, "lunar")]
    [TestCase(6, 6, false, false, "mars")]
    [TestCase(6, 6, false, false, "bad-coordinate")]
    [TestCase(6, 6, false, false, "undeclared")]
    [TestCase(6, 6, false, false, "missing")]
    [TestCase(6, 6, false, true)]
    [TestCase(5, 6, false, false)]
    [TestCase(6, 0, false, false)]
    [TestCase(6, 6, true, false)]
    public void RasterFreeZipRequiresADeclaredVectorOnlyRecipe(int version, int declaredVersion, bool missingTile,
        bool accepted, string snapshot = null) {
        var root = Directory.CreateTempSubdirectory("unphased-vector-import-");
        try {
            string installed = Path.Combine(root.FullName, "lunar-atlas");
            Directory.CreateDirectory(installed);
            string previous = Path.Combine(installed, "color-16k.jpg");
            File.WriteAllText(previous, "previous base photo");
            string zip = Path.Combine(root.FullName, "vector.zip");
            var band = new { start = 0, end = 0 };
            byte[] policy = JsonSerializer.SerializeToUtf8Bytes(new {
                version, photos = Array.Empty<object>(), terrain = Array.Empty<object>(),
                wac = band, kaguyaDetail = band, kaguyaLight = band, polar = band,
                archiveLayers = missingTile ? new[] { "nac-max-north" } : Array.Empty<string>(),
                archivePhoto = band, archiveTerrain = band
            });
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) {
                Write(LunarLayerRecipe.FileName, policy);
                Write(LunarImageCache.FileName, JsonSerializer.SerializeToUtf8Bytes(new {
                    version = 1, label = "Vector", layers = Array.Empty<object>()
                }));
                var requirements = new System.Collections.Generic.Dictionary<string, int>();
                if (declaredVersion != 0) requirements["layerRecipe"] = declaredVersion;
                var files = new System.Collections.Generic.List<object>();
                void Declare(string path, byte[] payload) => files.Add(new {
                    path, bytes = payload.Length, sha256 = Convert.ToHexString(SHA256.HashData(payload))
                });
                Declare(LunarLayerRecipe.FileName, policy);
                if (snapshot != null) {
                    var vectors = new System.Collections.Generic.Dictionary<string, object[]> {
                        ["iau-features"] = [new object[] { "Test crater", "Crater", 1, 2, 3, true }],
                        ["landing-sites"] = [new object[] { "Test site", "Landing site", 0, 0, 0, false }],
                        ["lroc-maria"] = [new[] { snapshot == "bad-coordinate" ? 91 : 1, 2, 3, 4, 5, 6 }]
                    };
                    byte[] data = JsonSerializer.SerializeToUtf8Bytes(new {
                        version = 1, body = snapshot == "mars" ? "mars" : "lunar",
                        coordinates = "latitude-eastLongitude-degrees", vectors,
                        layers = vectors.Keys.Select(id => new { id, featureCount = 1 })
                    });
                    if (snapshot != "undeclared") requirements["overlaySnapshot"] = 1;
                    if (snapshot != "missing") Write(LunarOverlaySnapshot.FileName, data);
                    Declare(LunarOverlaySnapshot.FileName, data);
                }
                Write(LunarImageCache.SetManifestName, JsonSerializer.SerializeToUtf8Bytes(new {
                    version = 1, label = "Vector", readerRequirements = requirements, files
                }));

                void Write(string name, byte[] bytes) {
                    using var output = archive.CreateEntry("lunar-atlas/" + name).Open();
                    output.Write(bytes);
                }
            }

            if (accepted) {
                var result = LunarCacheImport.Install(zip, installed);
                Assert.That(result.Label, Is.EqualTo("Vector"));
                Assert.That(File.ReadAllBytes(Path.Combine(installed, LunarLayerRecipe.FileName)), Is.EqualTo(policy));
                Assert.That(File.Exists(previous), Is.False);
                Assert.That(File.Exists(Path.Combine(result.PreviousCache, Path.GetFileName(previous))), Is.True);
                Assert.That(LunarImageCache.ReadDescription(installed).Layers, Is.Empty);
                if (snapshot != null) {
                    var data = LunarOverlaySnapshot.Read(installed);
                    Assert.That(data.Features[0].Name, Is.EqualTo("Test crater"));
                    Assert.That(data.Maria.Single().Length, Is.EqualTo(3));
                    File.WriteAllText(Path.Combine(installed, LunarOverlaySnapshot.FileName), """{"body":"moon"}""");
                    Assert.That(() => LunarOverlaySnapshot.Read(installed),
                        Throws.TypeOf<InvalidDataException>().With.Message.Contains("Rebuild the Lunar cache"));
                }
            } else {
                Assert.That(() => LunarCacheImport.Install(zip, installed), Throws.TypeOf<InvalidDataException>());
                Assert.That(File.ReadAllText(previous), Is.EqualTo("previous base photo"));
            }
            Assert.That(root.EnumerateDirectories(".lunar-atlas-import-*"), Is.Empty);
        } finally { root.Delete(recursive: true); }
    }

    [Test]
    public void DeleteEstimatesTheInstalledCacheAndKeepsSiblingBackups() {
        var root = Directory.CreateTempSubdirectory("unphased-cache-delete-");
        try {
            string installed = Path.Combine(root.FullName, "lunar-atlas");
            string detail = Path.Combine(installed, "kaguya-native");
            string backup = Path.Combine(root.FullName, "lunar-atlas-backup-old");
            Directory.CreateDirectory(detail);
            Directory.CreateDirectory(backup);
            File.WriteAllBytes(Path.Combine(installed, "color-8k.jpg"), new byte[23]);
            File.WriteAllBytes(Path.Combine(detail, "test.tiles"), new byte[17]);
            File.WriteAllBytes(Path.Combine(backup, "color-16k.jpg"), new byte[33]);

            using (var cancelled = LunarCacheStorage.PrepareDeletion(installed))
                Assert.That(cancelled.Bytes, Is.EqualTo(40));
            Assert.That(Directory.Exists(installed), Is.True);

            using (var confirmed = LunarCacheStorage.PrepareDeletion(installed))
                confirmed.Delete();
            Assert.That(Directory.Exists(installed), Is.False);
            Assert.That(File.Exists(Path.Combine(backup, "color-16k.jpg")), Is.True);
            Assert.That(root.EnumerateDirectories(".lunar-atlas-delete-*"), Is.Empty);
        } finally { root.Delete(recursive: true); }
    }

    [Test]
    public void DeletionWaitsForAnInterruptedDeployment() {
        var root = Directory.CreateTempSubdirectory("unphased-cache-delete-");
        try {
            string installed = Path.Combine(root.FullName, "lunar-atlas");
            Directory.CreateDirectory(installed);
            File.WriteAllText(Path.Combine(root.FullName, ".lunar-atlas-deploy-pending.json"), "{}");
            Assert.That(() => LunarCacheStorage.PrepareDeletion(installed),
                Throws.TypeOf<IOException>().With.Message.Contains("needs recovery"));
            Assert.That(Directory.Exists(installed), Is.True);
        } finally { root.Delete(recursive: true); }
    }

    [Test, Explicit("Supply a private Atlas export and direct deployment under UNPHASED_MOON_ROUNDTRIP")]
    public void AtlasExportMatchesDirectDeployment() {
        var input = Environment.GetEnvironmentVariable("UNPHASED_MOON_ROUNDTRIP");
        Assert.That(input, Is.Not.Null.And.Not.Empty);
        var zip = Directory.GetFiles(Path.Combine(input, "exports"), "*.zip").Single();
        var direct = Path.Combine(input, "direct");
        var root = Directory.CreateTempSubdirectory();
        try {
            var installed = Path.Combine(root.FullName, "lunar-atlas");
            LunarCacheImport.Install(zip, installed);
            var identity = DockEvidence.Read(installed, false);
            Assert.That(identity?.CacheProvenance, Is.Not.Null);
            Assert.That(identity, Is.EqualTo(DockEvidence.Read(direct, false)));
            Assert.That(DockEvidence.VerifyPayload(installed, identity), Is.True);
            Assert.That(DockEvidence.VerifyPayload(direct, identity), Is.True);
        } finally { root.Delete(true); }
    }

    [TestCase("recipe")]
    [TestCase("copernicus")]
    [TestCase("nina")]
    public void MoonExportIdentitySurvivesInstallation(string prefix) {
        var root = Directory.CreateTempSubdirectory();
        try {
            string folder = Path.Combine(root.FullName, "lunar-atlas");
            string zip = Path.Combine(root.FullName, "cache.zip");
            var id = prefix + "-20260128-080000-abcdef12";
            var photo = "color-8k.jpg";
            byte[] data = [42];
            var manifest = JsonSerializer.SerializeToUtf8Bytes(new {
                version = 1, label = "Compact", id, sourceManifestSha256 = new string('a', 64),
                readerRequirements = new { layerRecipe = 1 },
                files = new[] { new { path = photo, bytes = 1, sha256 = Convert.ToHexString(SHA256.HashData(data)) } }
            });
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) {
                using (var file = archive.CreateEntry("lunar-atlas/" + photo).Open()) file.Write(data);
                using (var file = archive.CreateEntry("lunar-atlas/atlas-cache-set.json").Open()) file.Write(manifest);
                using (var file = archive.CreateEntry("lunar-atlas/atlas-image-cache.json").Open())
                    file.Write("""{"version":1,"label":"Compact","layers":[{"category":"base","id":"nasa-2019-8k","title":"NASA 8K","files":[{"path":"color-8k.jpg","bytes":1}]}]}"""u8);
            }
            LunarCacheImport.Install(zip, folder);
            Assert.That(File.ReadAllBytes(Path.Combine(folder, LunarImageCache.SetManifestName)), Is.EqualTo(manifest));
            var identity = DockEvidence.Read(folder, false);
            Assert.That(identity.Id, Is.EqualTo(id));
            Assert.That(DockEvidence.VerifyPayload(folder, identity), Is.True);
            File.WriteAllBytes(Path.Combine(folder, photo), [43]);
            Assert.That(DockEvidence.VerifyPayload(folder, identity), Is.False);
        } finally { root.Delete(true); }
    }

    [TestCase("valid")]
    [TestCase("description")]
    [TestCase("checksum")]
    [TestCase("unsupported")]
    [TestCase("traversal")]
    public void OnlyVerifiedZipReplacesTheInstalledCache(string variant) {
        var root = Directory.CreateTempSubdirectory("unphased-cache-import-");
        try {
            string installed = Path.Combine(root.FullName, "lunar-atlas");
            string previous = Path.Combine(installed, "elevation-16.zlib");
            Directory.CreateDirectory(installed);
            File.WriteAllText(previous, "previous terrain");
            string zip = Path.Combine(root.FullName, "export.zip");
            const string photo = "color-8k.jpg";
            byte[] prepared = "prepared photo"u8.ToArray();
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) {
                string checksum = Convert.ToHexString(SHA256.HashData(prepared));
                Write("atlas-cache-set.json", JsonSerializer.SerializeToUtf8Bytes(new {
                    version = 1, label = "Compact",
                    descriptionSha256 = variant == "description" ? new string('0', 64) : null,
                    readerRequirements = new { layerRecipe = variant == "unsupported" ? 999 : 1 },
                    files = new[] { new { path = photo, bytes = prepared.Length, sha256 = checksum } }
                }));
                Write("atlas-image-cache.json", JsonSerializer.SerializeToUtf8Bytes(new {
                    version = 1, label = "Compact",
                    layers = new[] { new { category = "base", id = "nasa-2019-8k", title = "NASA 8K",
                        files = new[] { new { path = photo, bytes = prepared.Length } } } }
                }));
                Write(photo, variant == "checksum" ? "corrupted data"u8.ToArray() : prepared);
                if (variant == "traversal") Write("../unexpected.txt", "unexpected"u8.ToArray());

                void Write(string name, byte[] bytes) {
                    using var output = archive.CreateEntry("lunar-atlas/" + name).Open();
                    output.Write(bytes);
                }
            }

            if (variant == "valid") {
                var cancelled = AtlasCachePackage.Install(zip, installed, Path.Combine(root.FullName, "mars"), confirm: request => {
                    Assert.That(request.Mars, Is.False);
                    Assert.That(request.Label, Is.EqualTo("Compact"));
                    return AtlasCachePackage.ImportChoice.Cancel;
                });
                Assert.That(cancelled, Is.Null);
                Assert.That(File.Exists(previous), Is.True);
                var result = LunarCacheImport.Install(zip, installed);
                Assert.That(result.Label, Is.EqualTo("Compact"));
                Assert.That(File.ReadAllBytes(Path.Combine(installed, photo)), Is.EqualTo(prepared));
                Assert.That(File.Exists(previous), Is.False);
                Assert.That(File.ReadAllText(Path.Combine(result.PreviousCache, Path.GetFileName(previous))), Is.EqualTo("previous terrain"));
            } else {
                string detail = variant switch {
                    "checksum" or "description" => "SHA-256",
                    "unsupported" => "Update the Unphased Nights plugin",
                    _ => "Unexpected ZIP entry"
                };
                Assert.That(() => LunarCacheImport.Install(zip, installed),
                    Throws.TypeOf<InvalidDataException>().With.Message.Contains(detail));
                Assert.That(File.ReadAllText(previous), Is.EqualTo("previous terrain"));
                Assert.That(File.Exists(Path.Combine(installed, photo)), Is.False);
                Assert.That(root.GetFiles("unexpected.txt"), Is.Empty);
            }
            Assert.That(root.EnumerateDirectories(".lunar-atlas-import-*").Any(), Is.False);
        } finally { root.Delete(recursive: true); }
    }
}
