// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, you can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.atlas;

[TestFixture]
public sealed class LunarCacheImportTests {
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

    [TestCase("valid")]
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
                var result = LunarCacheImport.Install(zip, installed);
                Assert.That(result.Label, Is.EqualTo("Compact"));
                Assert.That(File.ReadAllBytes(Path.Combine(installed, photo)), Is.EqualTo(prepared));
                Assert.That(File.Exists(previous), Is.False);
                Assert.That(File.ReadAllText(Path.Combine(result.PreviousCache, Path.GetFileName(previous))), Is.EqualTo("previous terrain"));
            } else {
                string detail = variant switch {
                    "checksum" => "SHA-256",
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
