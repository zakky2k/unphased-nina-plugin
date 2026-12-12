// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

[NonParallelizable, Apartment(ApartmentState.STA)]
public sealed class LunarKaguyaContainerTests {
    [Test]
    public void AdjacentSourcesInOneContainerKeepTheirSamplesAndIndependentGpuIdentities() {
        var fixture = Directory.CreateTempSubdirectory("unphased-kaguya-container-");
        string previous = LunarAtlasAssets.FolderPath;
        try {
            LunarAtlasAssets.FolderPath = fixture.FullName;
            Directory.CreateDirectory(LunarKaguyaProduct.Folder);
            var west = new LunarKaguyaProduct(0, 3);
            var east = new LunarKaguyaProduct(3, 3);
            foreach (var (product, gray) in new[] { (west, (byte)41), (east, (byte)201) }) {
                using var archive = ZipFile.Open(product.InstalledPath, ZipArchiveMode.Create);
                WriteProduct(archive, "", product, gray);
            }
            LunarPhotoLayer expectedWest, expectedEast;
            using (var loose = new LunarKaguyaPhoto(null)) {
                expectedWest = loose.SampleLayer(2.94, .06, 0, 1);
                expectedEast = loose.SampleLayer(2.94, 3.06, 0, 1);
            }
            Assert.That(expectedWest.Weight, Is.EqualTo(1));
            Assert.That(expectedEast.Weight, Is.EqualTo(1));
            Assert.That(expectedWest.Color, Is.Not.EqualTo(expectedEast.Color));
            string[] products = [west.Key, east.Key];
            const string shard = "group-0001.tiles";
            using (var archive = ZipFile.Open(Path.Combine(LunarKaguyaProduct.Folder, shard), ZipArchiveMode.Create)) {
                WriteJson(archive.CreateEntry("manifest.json"), new { format = "unphased-kaguya-container-v1", products });
                WriteProduct(archive, west.Key + "/", west, 41);
                WriteProduct(archive, east.Key + "/", east, 201);
            }
            File.WriteAllText(Path.Combine(LunarKaguyaProduct.Folder, LunarKaguyaContainer.IndexFile),
                JsonSerializer.Serialize(new { format = "unphased-kaguya-container-index-v1",
                    containers = new[] { new { file = shard, products } } }));
            File.Delete(west.InstalledPath);
            File.Delete(east.InstalledPath);
            LunarKaguyaContainer.VerifySet(LunarKaguyaProduct.Folder, [shard]);
            using var grouped = new LunarKaguyaPhoto(null);
            Assert.That(grouped.Available, Is.EquivalentTo(new[] { west, east }));
            Assert.That(grouped.SampleLayer(2.94, .06, 0, 1), Is.EqualTo(expectedWest));
            Assert.That(grouped.SampleLayer(2.94, 3.06, 0, 1), Is.EqualTo(expectedEast));
            var westVersion = grouped.VersionFor(west, 1);
            var eastVersion = grouped.VersionFor(east, 1);
            Assert.That(westVersion.Path, Is.EqualTo(eastVersion.Path));
            Assert.That(westVersion, Is.Not.EqualTo(eastVersion));
            var westGrid = LunarGpuPhotoGrid.Kaguya(west, 1, grouped);
            var eastGrid = LunarGpuPhotoGrid.Kaguya(east, 1, grouped);
            Assert.That(westGrid.ReadTile(0, 0).Pixels[0] & 255, Is.EqualTo(41));
            Assert.That(eastGrid.ReadTile(0, 0).Pixels[0] & 255, Is.EqualTo(201));
        } finally {
            LunarAtlasAssets.FolderPath = previous;
            fixture.Delete(recursive: true);
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    public void InstallationRequiresDeclaredKaguyaContainerCapability(int declaredVersion) {
        var fixture = Directory.CreateTempSubdirectory("unphased-kaguya-container-import-");
        try {
            string shard = "group-0001.tiles";
            string shardPath = Path.Combine(fixture.FullName, shard);
            var product = new LunarKaguyaProduct(0, 3);
            string[] products = [product.Key];
            using (var archive = ZipFile.Open(shardPath, ZipArchiveMode.Create)) {
                WriteJson(archive.CreateEntry("manifest.json"), new { format = "unphased-kaguya-container-v1", products });
                WriteProduct(archive, product.Key + "/", product, 41);
            }
            const string prefix = "lunar-atlas/";
            string export = Path.Combine(fixture.FullName, "export.zip");
            string target = Path.Combine(fixture.FullName, "installed");
            var payload = new Dictionary<string, byte[]> {
                ["kaguya-native/" + shard] = File.ReadAllBytes(shardPath),
                ["kaguya-native/" + LunarKaguyaContainer.IndexFile] = JsonSerializer.SerializeToUtf8Bytes(
                    new { format = "unphased-kaguya-container-index-v1", containers = new[] { new { file = shard, products } } }),
            };
            const string label = "Grouped Kaguya";
            var readerRequirements = declaredVersion == 0 ? new Dictionary<string, int>()
                : new Dictionary<string, int> { ["kaguyaContainer"] = declaredVersion };
            using (var archive = ZipFile.Open(export, ZipArchiveMode.Create)) {
                WriteJson(archive.CreateEntry(prefix + LunarImageCache.SetManifestName), new {
                    version = 1, label, readerRequirements, files = payload.Select(file => new {
                        path = file.Key, bytes = file.Value.Length, sha256 = Convert.ToHexString(SHA256.HashData(file.Value))
                    })
                });
                WriteJson(archive.CreateEntry(prefix + LunarImageCache.FileName),
                    new { version = 1, label, layers = Array.Empty<object>() });
                foreach (var (name, data) in payload) {
                    using var stream = archive.CreateEntry(prefix + name).Open();
                    stream.Write(data);
                }
            }
            if (declaredVersion == 0) {
                Assert.That(() => LunarCacheImport.Install(export, target), Throws.TypeOf<InvalidDataException>());
                Assert.That(Directory.Exists(target), Is.False);
            } else {
                Assert.That(LunarCacheImport.Install(export, target).Label, Is.EqualTo(label));
                Assert.That(LunarKaguyaContainer.Read(Path.Combine(target, "kaguya-native")).Keys, Is.EqualTo(products.Select(_ => product)));
            }
        } finally {
            fixture.Delete(recursive: true);
        }
    }

    private static void WriteProduct(ZipArchive output, string prefix, LunarKaguyaProduct product, byte gray) {
        int size = LunarKaguyaProduct.Size, tile = LunarRegionalPhoto.NativeTileSize;
        WriteJson(output.CreateEntry(prefix + "manifest.json"), new {
            format = LunarKaguyaProduct.Format, key = product.Key, width = size, height = size, tileSize = tile,
            geometry = new { westSampleCentre = product.West, northSampleCentre = product.North, pixelsPerDegree = 4096 },
            colourMatch = new { gains = new[] { 1, 1, 1 } },
        });
        WritePng(output.CreateEntry(prefix + "0-0"), tile, gray);
        WritePng(output.CreateEntry(prefix + "overview.png"), size / LunarRegionalPhoto.NativeOverviewReduction, gray);
    }

    private static void WritePng(ZipArchiveEntry entry, int size, byte gray) {
        var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null,
            Enumerable.Repeat(gray, size * size).ToArray(), size);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var buffer = new MemoryStream();
        png.Save(buffer);
        using var stream = entry.Open();
        buffer.WriteTo(stream);
    }

    private static void WriteJson<T>(ZipArchiveEntry entry, T value) {
        using var stream = entry.Open();
        JsonSerializer.Serialize(stream, value);
    }
}
