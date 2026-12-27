// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.atlas;

[TestFixture]
public sealed class CacheSourceTests {
    [TestCase("mercury", "MESSENGER")]
    [TestCase("io", "Galileo")]
    [TestCase("enceladus", "Cassini")]
    [TestCase("venus", "Magellan")]
    [TestCase("europa", "Voyager")]
    [TestCase("ganymede", "Galileo")]
    [TestCase("callisto", "Galileo")]
    [TestCase("titan", "Cassini")]
    public void ProductCreditsAreAvailableOffline(string body, string mission) {
        Assert.That(CacheSources.Lookup(body, "photo").Credit, Does.Contain(mission));
    }

    [Test]
    public void RecognisedProductsUseCatalogueFacts() {
        Assert.That(CacheSources.RasterCredit("jupiter", "af631n",
            "80c6fc0fbc4c09b4e0a3dae7bd1abfd14e2edaa5441371c7a1501279f3e86ca6", 0), Does.Contain("NASA/ESA"));
        Assert.Throws<InvalidDataException>(() => CacheSources.RasterCredit("venus", "photo", new string('a', 64), 0));
        Assert.That(CacheSources.RasterCredit("mercury", "photo", new string('a', 64), 100), Is.Null);
        Assert.Throws<InvalidDataException>(() => CacheSources.RasterCredit("venus", "photo",
            "6bfcd1ccaa79bad8b6d6943a86b6c77b65c7cf48a6ecbf900e429e334f584f43", 1));
        Assert.That(CacheSources.MarsCredit("mars-hrsc-colour"), Does.Contain("Mars Express"));
        Assert.That(LunarCatalogues.Credit("nasa-2019-27k"), Does.Contain("NASA"));
    }

    [Test, Explicit("Supply a list of cache ZIP paths, one per line, covering all supported bodies.")]
    public void ImportAndReopenExportedCaches() {
        var bodies = new HashSet<string>();
        var paths = File.ReadAllLines(Environment.GetEnvironmentVariable("UNPHASED_CACHE_EXPORT_LIST"));
        foreach (var path in paths) {
            var root = Directory.CreateTempSubdirectory("cache-import-");
            string Folder(string body) => Path.Combine(root.FullName, body);
            try {
                TestContext.Progress.WriteLine(Path.GetFileName(path));
                if (GoldenSampleCollection.Recognize(path)) {
                    var all = GoldenSampleCollection.Packs.ToDictionary(p => p.Body,
                        p => new GoldenSampleCollection.Destination(Folder(p.Body), false));
                    Assert.That(GoldenSampleCollection.Install(path, all, null, default), Has.Count.EqualTo(all.Count));
                    foreach (string id in all.Keys) Reopen(id);
                } else {
                    var result = AtlasCachePackage.Install(path, Folder("lunar"), Folder("mars"), rasterFolder: Folder);
                    Reopen(result.BodyId);
                    bodies.Add(result.BodyId);
                }
                void Reopen(string id) {
                    if (id == "lunar") Assert.That(LunarImageCache.ReadDescription(Folder(id)), Is.Not.Null);
                    else if (id == "mars") {
                        using var mars = MarsCache.Open(Folder(id));
                        Assert.That(mars.Layers, Is.Not.Empty);
                        foreach (var layer in mars.Layers.Values)
                            Assert.That(mars.LayerCredit(layer.Catalogue), Is.Not.Empty);
                    } else {
                        using var cache = MercuryCache.Open(Folder(id), id);
                        Assert.That(cache.DisplayCredits, Does.Contain(cache.Credits));
                    }
                }
            } finally { root.Delete(true); }
        }
        Assert.That(bodies, Is.EquivalentTo(AtlasBodies.All.Keys));
    }
}
