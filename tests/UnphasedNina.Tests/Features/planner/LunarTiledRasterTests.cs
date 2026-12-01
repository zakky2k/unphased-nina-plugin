// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.planner;

[TestFixture, Apartment(ApartmentState.STA)]
public sealed class LunarTiledRasterTests {
    [Test]
    public void BundledPhotoIsTheSizeTheBasePhotoMenuAdvertises() {
        // The Base photo menu prints these dimensions in its first row, so a hand-written number there
        // goes stale quietly: it said 8,192 × 4,096 after the bundled map became the 4K derivative, which
        // made the 8K download look like nothing at all. One source of truth, checked against the file.
        using var stream = typeof(LunarAtlasRenderer).Assembly.GetManifestResourceStream("LunarAtlas.Color.jpg");
        Assert.That(stream, Is.Not.Null, "the plugin embeds a bundled photo texture");
        var frame = new JpegBitmapDecoder(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        Assert.Multiple(() => {
            Assert.That(frame.PixelWidth, Is.EqualTo(LunarAtlasRenderer.BundledColorWidth),
                "the menu dimension follows the texture that actually ships");
            Assert.That(frame.PixelHeight, Is.EqualTo(LunarAtlasRenderer.BundledColorWidth / 2));
        });
    }

    [Test]
    public void ElevationCachePreservesNativeSamplesAndProducesAveragedPreview() {
        const int width = 1032, height = width / 2;
        var pixels = new ushort[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = (ushort)(10000 + x + y);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray16, null, pixels, width * 2);
        var path = Path.GetTempFileName();
        try {
            LunarRasterCache.Convert(bitmap, path, true, CancellationToken.None);
            using var reader = new LunarRasterCache.Reader(path, width, height, true);
            Assert.That(reader.HeightAt(511, 511), Is.EqualTo(5.511).Within(.0001));
            Assert.That(reader.HeightAt(512, 512), Is.EqualTo(5.512).Within(.0001));
            Assert.That(reader.HeightAt(width - 1, height - 1), Is.EqualTo(reader.HighestKm));
            var average = LunarRasterCache.ReadPreview(path, stream => {
                using var zlib = new System.IO.Compression.ZLibStream(stream, System.IO.Compression.CompressionMode.Decompress);
                using var samples = new BinaryReader(zlib);
                return samples.ReadUInt16();
            });
            Assert.That(average, Is.EqualTo(10003));
        } finally {
            File.Delete(path);
        }
    }

    [Test]
    public void PhotoCacheDecodesTilesAndPreviewAcrossPartialEdges() {
        const int width = 1032, height = width / 2;
        var pixels = new byte[width * height * 3];
        for (int i = 0; i < pixels.Length; i += 3) {
            pixels[i] = 160;
            pixels[i + 1] = 50;
            pixels[i + 2] = 220;
        }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        var path = Path.GetTempFileName();
        try {
            LunarRasterCache.Convert(bitmap, path, false, CancellationToken.None);
            using var reader = new LunarRasterCache.Reader(path, width, height, false);
            int ChannelsAt(int x, int y) => reader.ColorAt(x, y);
            Assert.That(ChannelsAt(511, 511), Is.EqualTo(ChannelsAt(width - 1, height - 1)));
            Assert.That((ChannelsAt(512, 512) & 255), Is.EqualTo(160).Within(3));
            var preview = LunarRasterCache.ReadPreview(path, stream => {
                using var jpeg = new MemoryStream();
                stream.CopyTo(jpeg);
                jpeg.Position = 0;
                return LunarAtlasRenderer.LoadColor(jpeg, width / 4);
            });
            Assert.That(preview.Color[0], Is.EqualTo(160).Within(3));
        } finally {
            File.Delete(path);
        }
    }

    [Test]
    public void Rgb48ReaderKeepsTheHighByteAndChangesRgbToBgr() {
        // The high and low bytes differ so this catches byte-order and channel-order mistakes.
        int[] codes = [256, 0x01, 0x12, 0x02, 0x34, 0x03, 0x56, 257];
        var strip = new byte[9];
        for (int i = 0; i < codes.Length; i++)
            for (int bit = 0; bit < 9; bit++)
                if ((codes[i] & (1 << (8 - bit))) != 0)
                    strip[(i * 9 + bit) / 8] |= (byte)(1 << (7 - (i * 9 + bit) % 8));

        (ushort Tag, ushort Type, uint Count, uint Value)[] tags = [
            (256, 3, 1, 1), (257, 3, 1, 2), (258, 3, 3, 160), (259, 3, 1, 5),
            (262, 3, 1, 2), (273, 4, 2, 168), (277, 3, 1, 3),
            (278, 3, 1, 1), (279, 4, 2, 176)
        ];
        using var source = new MemoryStream();
        using var writer = new BinaryWriter(source);
        writer.Write(0x002a4949u);
        writer.Write(8u);
        writer.Write((ushort)tags.Length);
        foreach (var tag in tags) {
            writer.Write(tag.Tag);
            writer.Write(tag.Type);
            writer.Write(tag.Count);
            writer.Write(tag.Value);
        }
        source.Position = 160;
        for (int i = 0; i < 3; i++) writer.Write((ushort)16);
        source.Position = 168;
        writer.Write(184u);
        writer.Write(184u);
        writer.Write((uint)strip.Length);
        writer.Write((uint)strip.Length);
        writer.Write(strip);
        source.Position = 0;
        var reader = new LunarRgb48Tiff(source, 1, 2);
        var bgr = new byte[3];
        reader.ReadBand(0, 1, bgr, CancellationToken.None);
        Assert.That(bgr, Is.EqualTo(new byte[] { 0x56, 0x34, 0x12 }));
    }

    [TestCase("elevation-64-pf-3x3-1pass.tiles")]
    [TestCase("elevation-64-smooth.tiles")]
    [NonParallelizable]
    public void RetiredElevationSelectionFallsBackToInstalledMaps(string retiredCache) {
        var previousFolder = LunarAtlasAssets.FolderPath;
        var folder = Path.Combine(Path.GetTempPath(), "unphased-elevation-" + Guid.NewGuid().ToString("N"));
        var selection = Path.Combine(folder, "elevation-selected.txt");
        var retired = Path.Combine(folder, retiredCache);
        var fine = Path.Combine(folder, "elevation-64.tiles");
        var standard = Path.Combine(folder, "elevation-16.zlib");
        Directory.CreateDirectory(folder);
        try {
            LunarAtlasAssets.FolderPath = folder;
            File.WriteAllText(selection, retiredCache);
            File.WriteAllText(retired, "retired cache");
            File.WriteAllText(fine, "64 ppd cache");
            File.WriteAllText(standard, "16 ppd cache");

            Assert.That(LunarAtlasAssets.Selected(true)?.Cache, Is.EqualTo("elevation-64.tiles"));
            File.Delete(fine);
            Assert.That(LunarAtlasAssets.Selected(true)?.Cache, Is.EqualTo("elevation-16.zlib"));
            File.Delete(standard);
            Assert.That(LunarAtlasAssets.Selected(true), Is.Null);
            Assert.That(File.ReadAllText(retired), Is.EqualTo("retired cache"));
        } finally {
            LunarAtlasAssets.FolderPath = previousFolder;
            File.Delete(fine);
            File.Delete(standard);
            File.Delete(selection);
            File.Delete(retired);
            Directory.Delete(folder);
        }
    }

    [Test]
    public void AHandFetchedMapOnlyNeedsRoomForTheCacheItProduces() {
        var mosaic = Array.Find(LunarAtlasAssets.PhotoOptions, item => item.File == LunarAtlasAssets.Full2025Photo);
        Assert.That(mosaic, Is.Not.Null);
        Assert.Multiple(() => {
            Assert.That(mosaic.ConvertedBytes, Is.LessThan(100L << 20),
                "2.4 GiB of NASA source converts to a 60 MB tiled cache on a real install");
            Assert.That(mosaic.LocalFreeBytes, Is.LessThan(mosaic.Bytes / 8),
                "a hand-fetched source is already on the drive, so the check must not ask for it twice");
            Assert.That(mosaic.MinimumFreeBytes,
                Is.GreaterThan(mosaic.Bytes).And.LessThan(mosaic.Bytes + (1L << 30)),
                "a download does need source and cache together, but not four gigabytes");
        });
        foreach (var asset in LunarAtlasAssets.PhotoOptions.Concat(LunarAtlasAssets.ElevationOptions))
            Assert.Multiple(() => {
                Assert.That(asset.LocalFreeBytes, Is.GreaterThan(asset.ConvertedBytes),
                    $"{asset.Name}: room for the scratch copies as well as the cache");
                Assert.That(asset.LocalFreeBytes, Is.LessThan(asset.MinimumFreeBytes), asset.Name);
            });
    }

    [Test]
    public async Task AHandPlacedMapIsRejectedUnlessItMatchesThePinnedHash() {
        var previous = LunarAtlasAssets.FolderPath;
        var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "handfetch", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        LunarAtlasAssets.FolderPath = folder;
        try {
            var asset = Array.Find(LunarAtlasAssets.PhotoOptions, item => item.File == LunarAtlasAssets.Color8kFile);
            Assert.That(asset, Is.Not.Null);
            var source = LunarAtlasAssets.SourcePath(asset);
            Assert.That(Path.GetDirectoryName(source), Is.EqualTo(folder),
                "a hand-fetched copy is looked for beside the caches, under the published NASA file name");
            Assert.That(LunarAtlasAssets.SourcePresent(asset), Is.False, "nothing is offered until a file is there");
            File.WriteAllBytes(source, new byte[] { 1, 2, 3 });
            Assert.That(LunarAtlasAssets.SourcePresent(asset), Is.True);
            Exception error = null;
            try {
                await LunarAtlasAssets.InstallLocalAsync(asset, new Progress<double>(_ => { }), CancellationToken.None);
            } catch (InvalidDataException caught) {
                error = caught;
            }
            Assert.That(error, Is.Not.Null, "a file named like the published one is not the published one");
            Assert.That(error.Message, Does.Contain("NASA publishes"));
            Assert.That(LunarAtlasAssets.CacheBytes(asset.Path), Is.Zero,
                "a rejected file leaves no cache behind");
            Assert.That(File.Exists(source), Is.True,
                "a rejected copy stays where it is so the observer can see which file was wrong");
        } finally {
            LunarAtlasAssets.FolderPath = previous;
            Directory.Delete(folder, true);
        }
    }

    [Test, Explicit("Installs the real 8K source from UNPHASED_NASA_FIXTURES as if the observer had fetched it by hand.")]
    public async Task InstallsAHandFetchedMapWithoutDownloading() {
        var fixtures = Environment.GetEnvironmentVariable("UNPHASED_NASA_FIXTURES");
        Assert.That(fixtures, Is.Not.Null);
        var asset = Array.Find(LunarAtlasAssets.PhotoOptions, item => item.File == LunarAtlasAssets.Color8kFile);
        Assert.That(asset, Is.Not.Null);
        var previous = LunarAtlasAssets.FolderPath;
        var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "handfetch", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        LunarAtlasAssets.FolderPath = folder;
        try {
            File.Copy(Path.Combine(fixtures, asset.File), LunarAtlasAssets.SourcePath(asset));
            Assert.That(LunarAtlasAssets.SourcePresent(asset), Is.True);
            await LunarAtlasAssets.InstallLocalAsync(asset, new Progress<double>(_ => { }), CancellationToken.None);
            Assert.That(LunarAtlasAssets.CacheBytes(asset.Path), Is.GreaterThan(100_000),
                "the cache came from the copy in the folder");
            Assert.That(File.Exists(LunarAtlasAssets.SourcePath(asset)), Is.False,
                "the source is discarded once the cache exists, as a download would be");
            using (var stream = File.OpenRead(asset.Path)) {
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                Assert.That(frame.PixelWidth, Is.EqualTo(asset.Width),
                    "the installed cache carries the resolution the menu advertises");
            }
            // The installed size is what the free-space check is built from, so it is printed rather
            // than left to memory.
            TestContext.WriteLine($"hand-back install: {new FileInfo(asset.Path).Length} bytes cache from {asset.Bytes} bytes source");
        } finally {
            LunarAtlasAssets.FolderPath = previous;
            Directory.Delete(folder, true);
        }
    }

    [TestCase("lroc_color_poles.tif"), TestCase("lroc_color_poles_8k.tif"), TestCase("lroc_color_poles_16k.tif"), TestCase("lroc_color_16bit_srgb.tif"), TestCase("ldem_64_uint.tif")]
    [Explicit("Converts a full-size NASA TIFF in UNPHASED_NASA_FIXTURES and measures the cache.")]
    public void ConvertsPublishedNasaSource(string file) {
        var folder = Environment.GetEnvironmentVariable("UNPHASED_NASA_FIXTURES");
        Assert.That(folder, Is.Not.Null);
        var options = file.StartsWith("ldem", StringComparison.Ordinal)
            ? LunarAtlasAssets.ElevationOptions : LunarAtlasAssets.PhotoOptions;
        var asset = Array.Find(options, item => item.File == file);
        Assert.That(asset, Is.Not.Null);
        var path = Path.Combine(folder, file + ".test-cache");
        using var source = File.OpenRead(Path.Combine(folder, file));
        Assert.That(source.Length, Is.EqualTo(asset.Bytes));
        Assert.That(Convert.ToHexString(SHA256.HashData(source)), Is.EqualTo(asset.Checksum));
        source.Position = 0;
        try {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            LunarAtlasAssets.ConvertNasa(source, path, asset, CancellationToken.None);
            if (asset.Tiled || asset.Elevation) {
                using var reader = new LunarRasterCache.Reader(path, asset.Width, asset.Height, asset.Elevation);
                if (asset.Elevation) {
                    Assert.That(reader.HeightAt(asset.Width - 1, asset.Height - 1), Is.InRange(0, reader.HighestKm));
                } else {
                    Assert.That(reader.ColorAt(asset.Width / 2, asset.Height / 2), Is.Not.Zero);
                }
            } else {
                // The photo upgrades that are not tiled ship as a plain JPEG, which the tile reader
                // cannot open; it used to be checked with the tile reader and failed for 8K and 16K.
                using var stream = File.OpenRead(path);
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                Assert.That(frame.PixelWidth, Is.EqualTo(asset.Width));
                Assert.That(frame.PixelHeight, Is.EqualTo(asset.Height));
            }
            TestContext.WriteLine($"{file}: {source.Length} bytes source, {new FileInfo(path).Length} bytes cache, {timer.Elapsed.TotalSeconds:F1} s");
        } finally {
            File.Delete(path);
        }
    }

    /// <summary>
    /// The polar caps are offered as a pair and their free-space figures are read from the same
    /// ConvertedBytes as every other map, so each one has to carry a measured cache size rather than the
    /// zero it ships with before anything has been converted.
    /// </summary>
    [Test]
    public void EachPolarCapCarriesAMeasuredCacheSizeAndAFingerprint() {
        Assert.That(LunarAtlasAssets.PolarTiers, Has.Length.EqualTo(2));
        foreach (var tier in LunarAtlasAssets.PolarTiers) {
            Assert.That(tier.North.Width, Is.EqualTo(tier.South.Width), tier.Name);
            Assert.That(tier.North.Polar && tier.South.Polar, Is.True, tier.Name);
            foreach (var cap in tier.Caps) {
                Assert.That(cap.ConvertedBytes, Is.GreaterThan(0).And.LessThan(cap.Bytes), cap.Name);
                Assert.That(cap.Checksum, Has.Length.EqualTo(64), cap.Name);
                Assert.That(cap.LocalFreeBytes, Is.GreaterThan(cap.ConvertedBytes).And.LessThan(cap.MinimumFreeBytes), cap.Name);
            }
            Assert.That(tier.LocalFreeBytes, Is.LessThan(tier.DownloadFreeBytes), tier.Name);
        }
    }

    /// <summary>
    /// Converts a published LOLA polar cap and measures the cache it produces, in the same way every
    /// other map's figure was measured, and reads back the pole's own sample so a datum shift in the
    /// wrong direction shows up as a height nobody has rather than as a map that looks plausible.
    /// </summary>
    [TestCase("ldem_75n_120m.img"), TestCase("ldem_75s_120m.img"), TestCase("ldem_75n_60m.img"), TestCase("ldem_75s_60m.img")]
    [Explicit("Converts a LOLA polar cap in UNPHASED_NASA_FIXTURES and measures its cache.")]
    public void ConvertsPublishedPolarCap(string file) {
        var folder = Environment.GetEnvironmentVariable("UNPHASED_NASA_FIXTURES");
        Assert.That(folder, Is.Not.Null.And.Not.Empty, "point UNPHASED_NASA_FIXTURES at the LOLA polar caps");
        var asset = LunarAtlasAssets.PolarTiers.SelectMany(tier => tier.Caps).First(item => item.File == file);
        var path = Path.Combine(folder, file + ".test-cache");
        using var source = File.OpenRead(Path.Combine(folder, file));
        Assert.That(source.Length, Is.EqualTo(asset.Bytes));
        Assert.That(Convert.ToHexString(SHA256.HashData(source)), Is.EqualTo(asset.Checksum));
        source.Position = 0;
        try {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            LunarAtlasAssets.ConvertNasa(source, path, asset, CancellationToken.None);
            using var reader = new LunarRasterCache.Reader(path, asset.Width, asset.Height, true);
            // The pole is the middle sample of the square (index size/2 - 1), and a height of a few
            // kilometres is what the LOLA polar region actually reports on either datum.
            var pole = reader.HeightAt(asset.Width / 2 - 1, asset.Height / 2 - 1);
            Assert.That(pole, Is.InRange(0, reader.HighestKm));
            Assert.That(pole, Is.LessThan(12f).And.GreaterThan(-12f), "the pole's height looks like a datum slip");
            TestContext.WriteLine($"{file}: {source.Length} bytes source, {new FileInfo(path).Length} bytes cache, "
                + $"pole {pole * 1000:F0} m above the cache datum, {timer.Elapsed.TotalSeconds:F1} s");
        } finally {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Reads the two full-size colour mosaics by sampled scanlines and reports colour spread and
    /// horizontal detail per latitude band, so a claim that one is sharper near the poles or that the
    /// other carries more colour can be settled with numbers instead of by eye.
    /// </summary>
    [Test, Explicit("Needs both full-size colour mosaics in UNPHASED_NASA_FIXTURES; reads about a gigabyte per file.")]
    public void ComparesTheTwoFullSizeColourMosaics() {
        var folder = Environment.GetEnvironmentVariable("UNPHASED_NASA_FIXTURES");
        Assert.That(folder, Is.Not.Null.And.Not.Empty, "point UNPHASED_NASA_FIXTURES at the two full-size mosaics");
        foreach (var file in new[] { "lroc_color_poles.tif", LunarAtlasAssets.Full2025Photo }) {
            var asset = Array.Find(LunarAtlasAssets.PhotoOptions, item => item.File == file);
            Assert.That(asset, Is.Not.Null);
            using var source = File.OpenRead(Path.Combine(folder, file));
            Assert.That(source.Length, Is.EqualTo(asset.Bytes), file);
            var buffer = new byte[asset.Width * 3];
            Func<int, byte[]> row;
            if (file == LunarAtlasAssets.Full2025Photo) {
                var rgb = new LunarRgb48Tiff(source, asset.Width, asset.Height);
                row = y => { rgb.ReadBand(y, 1, buffer, CancellationToken.None); return buffer; };
            } else {
                var decoder = new TiffBitmapDecoder(source, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                var frame = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgr24, null, 0);
                Assert.That(frame.PixelWidth, Is.EqualTo(asset.Width));
                row = y => {
                    frame.CopyPixels(new System.Windows.Int32Rect(0, y, asset.Width, 1), buffer, asset.Width * 3, 0);
                    return buffer;
                };
            }
            var chroma = new double[18];
            var luma = new double[18];
            var gradient = new double[18];
            var clipped = new long[18];
            var pixels = new long[18];
            for (int y = 0; y < asset.Height; y += 16) {
                var bgr = row(y);
                double latitude = 90 - (y + .5) * 180.0 / asset.Height;
                int band = (int)Math.Floor((latitude + 90) / 10);
                double previous = 0;
                for (int x = 0; x < asset.Width; x++) {
                    int i = x * 3;
                    int blue = bgr[i], green = bgr[i + 1], red = bgr[i + 2];
                    chroma[band] += Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue));
                    double light = .299 * red + .587 * green + .114 * blue;
                    luma[band] += light;
                    if (x > 0) gradient[band] += Math.Abs(light - previous);
                    previous = light;
                    if (red >= 250 && green >= 250 && blue >= 250) clipped[band]++;
                    pixels[band]++;
                }
            }
            for (int band = 0; band < 18; band++)
                TestContext.WriteLine($"{file,-26} lat {band * 10 - 90,4} to {band * 10 - 80,4}"
                    + $"  chroma {chroma[band] / pixels[band],6:F2}"
                    + $"  luma {luma[band] / pixels[band],6:F1}  gradient {gradient[band] / pixels[band],7:F3}"
                    + $"  white {100.0 * clipped[band] / pixels[band],5:F1}%");
        }
    }
}
