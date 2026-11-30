// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Threading;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.planner {
    public class LunarPrefilteredCache {
        [Test]
        public void PrefilterAveragesTheNeighbourhoodWithoutCuttingAtTheSeamOrThePoles() {
            const int width = 16, height = 8;
            var root = Path.Combine(Path.GetTempPath(), "unphased-prefilter-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var source = Path.Combine(root, "grid.tiles");
            var target = Path.Combine(root, "smooth.tiles");
            try {
                var band = new byte[width * height * 2];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++) {
                        ushort half = (ushort)(x < width / 2 ? 0 : 4000);
                        band[(y * width + x) * 2] = (byte)half;
                        band[(y * width + x) * 2 + 1] = (byte)(half >> 8);
                    }
                LunarRasterCache.Convert(width, height, source, true, CancellationToken.None,
                    (y, rows, write) => Buffer.BlockCopy(band, y * width * 2, write, 0, rows * width * 2));
                LunarElevationPrefilter.Build(source, width, height, target, new Progress<double>(),
                    CancellationToken.None);

                using var reader = new LunarRasterCache.Reader(target, width, height, true);
                Assert.Multiple(() => {
                    // Weights [1 2 1] on each axis: four taps of a constant-in-latitude field,
                    // so an interior sample is the mean of its three longitude neighbours.
                    Assert.That(reader.HeightAt(4, 4), Is.EqualTo(0f), "flat ground is untouched");
                    Assert.That(reader.HeightAt(7, 4), Is.EqualTo(.5f).Within(.001f), "one cell short of the step");
                    Assert.That(reader.HeightAt(8, 4), Is.EqualTo(1.5f).Within(.001f), "the first cell of the step");
                    Assert.That(reader.HeightAt(12, 4), Is.EqualTo(2f).Within(.001f), "well inside the step stays put");
                    Assert.That(reader.HeightAt(0, 4), Is.EqualTo(.5f).Within(.001f), "the seam wraps instead of cutting");
                    Assert.That(reader.HeightAt(8, 0), Is.EqualTo(reader.HeightAt(8, 4)),
                        "the pole clamps instead of dimming the first row");
                    Assert.That(reader.HighestKm, Is.EqualTo(2f).Within(.001f),
                        "the cache maximum follows the filtered data");
                });
            } finally {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void TheDerivedGridIsBuiltLocallyFromTheInstalledFineGrid() {
            var derived = LunarAtlasAssets.Prefiltered;
            Assert.Multiple(() => {
                Assert.That(derived!.Derived, Is.True);
                Assert.That(derived.Url, Is.Empty, "a derived cache has no upstream file to fetch");
                Assert.That(derived.Tiled, Is.True);
                Assert.That(derived.Width, Is.EqualTo(LunarAtlasAssets.PrefilterSource.Width),
                    "the copy has to line up sample for sample with the grid it came from");
                Assert.That(LunarAtlasAssets.ElevationOptions,
                    Has.Some.Property("Cache").EqualTo(LunarAtlasAssets.PrefilterSource.Cache));
            });
        }

        [Test]
        public void BuildingTheDerivedGridAsksFirstWhenItsSourceIsNotInstalled() {
            var derived = LunarAtlasAssets.Prefiltered!;
            Assert.That(File.Exists(LunarAtlasAssets.PrefilterSource.Path), Is.False,
                "the test atlas folder holds no installed NASA grid");
            Assert.That(() => LunarAtlasAssets.DownloadAsync(derived, new Progress<double>(), CancellationToken.None)
                .GetAwaiter().GetResult(),
                Throws.InstanceOf<IOException>().With.Message.Contains("64 ppd"));
        }

        [Test]
        public void AnOlderPreFilteredCopyIsRenamedRatherThanRebuilt() {
            var derived = LunarAtlasAssets.Prefiltered!;
            var legacy = Path.Combine(LunarAtlasAssets.FolderPath, "elevation-64-smooth.tiles");
            try {
                Directory.CreateDirectory(LunarAtlasAssets.FolderPath);
                File.WriteAllText(legacy, "grid");
                LunarAtlasAssets.Select(true, derived);
                var selected = LunarAtlasAssets.Selected(true);
                Assert.Multiple(() => {
                    Assert.That(selected?.Cache, Is.EqualTo(derived.Cache),
                        "a copy written before the filter was named in the file name is the same grid");
                    Assert.That(File.Exists(legacy), Is.False, "one copy is left on disk, not two");
                    Assert.That(new FileInfo(derived.Path).Length, Is.EqualTo(4),
                        "it is renamed in place rather than rebuilt, since rebuilding costs the user a minute");
                });
            } finally {
                File.Delete(legacy);
                File.Delete(derived.Path);
                LunarAtlasAssets.Select(true, null);
            }
        }
    }
}
