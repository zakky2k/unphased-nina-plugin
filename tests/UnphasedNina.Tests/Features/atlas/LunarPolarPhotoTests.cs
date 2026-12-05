// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

#nullable enable annotations

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

/// <summary>
/// A polar colour map is only useful if it lands where the terrain already does, so these tests drive
/// the sampler with a synthetic grid whose every pixel says which grid cell it came from. The pilot
/// mosaic itself is measured by tools/prepare-wac-emp-polar.py and by the render benchmark; this file
/// checks the sampler against generated data it can predict exactly.
/// </summary>
[NonParallelizable, Apartment(ApartmentState.STA)]
public sealed class LunarPolarPhotoTests {
    private const double RadiusKm = 1737.4;
    // Coarser than the pilot product on purpose: the grid has to be big enough that its own edge sits
    // below the blend range, so a sample that returns false is failing for the reason under test.
    private const double ScaleKm = 2.0;
    private const int Size = 1024, Tile = 512;
    private const double Centre = Size / 2.0 - 0.5;

    private string folder = "";
    private string previousFolder = "";

    [SetUp]
    public void SetUp() {
        previousFolder = LunarAtlasAssets.FolderPath;
        folder = Path.Combine(Path.GetTempPath(), "unphased-polar-photo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        LunarAtlasAssets.FolderPath = folder;
    }

    [TearDown]
    public void TearDown() {
        LunarAtlasAssets.FolderPath = previousFolder;
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Test]
    public void SamplesTheGridCellItsOwnGeometryPointsAt() {
        Write("exact", (column, row) => (column % 251, row % 249, (column * 7 + row * 13) % 253, 255));
        using var photo = LunarPolarPhoto.OpenRequired("exact");
        // Grid coordinates are continuous, so cell 642 is centred at 642.5. Landing exactly on a cell
        // centre leaves the bilinear weights zero and any offset in the projection shows up at once.
        var (latitude, longitude) = Projection(642.5, 554.5);
        Assert.That(photo.TrySample(latitude, longitude, out float red, out float green, out float blue,
            out float weight), Is.True);
        Assert.That(red, Is.EqualTo(642 % 251).Within(0.01), "wrong column");
        Assert.That(green, Is.EqualTo(554 % 249).Within(0.01), "wrong row");
        Assert.That(blue, Is.EqualTo((642 * 7 + 554 * 13) % 253).Within(0.01), "wrong channel");
        Assert.That(weight, Is.EqualTo(1f).Within(0.001));
        Assert.That(latitude, Is.GreaterThan(photo.BlendToDegrees).And.LessThan(90));
        Assert.That(photo.CoverageLatitudeDegrees, Is.EqualTo(60));
    }

    [Test]
    public void AppliesTheLatitudeBlendAndStaysOutsideTheCap() {
        Write("ramp", (_, _) => (10, 20, 30, 255));
        using var photo = LunarPolarPhoto.OpenRequired("ramp");
        // Inside coverage but before the blend starts the mosaic keeps the pixel, so the map reports
        // nothing rather than a zero it would have to blend.
        Assert.That(photo.TrySample(65, 0, out _, out _, out _, out _), Is.False);
        Assert.That(photo.TrySample(70, 0, out _, out _, out _, out float middle), Is.True);
        Assert.That(middle, Is.EqualTo(.5f).Within(0.01), "half way through the blend should be half weight");
        Assert.That(photo.TrySample(80, 0, out _, out _, out _, out float full), Is.True);
        Assert.That(full, Is.EqualTo(1f).Within(0.001));
        // The grid itself only reaches 60 degrees, so a point beyond its edge has nothing to offer.
        Assert.That(photo.TrySample(59.5, 0, out _, out _, out _, out _), Is.False);
    }

    [Test]
    public void FallsBackToTheMosaicInsideAHoleAndFadesAroundIt() {
        Write("holes", (column, row) => column is >= 500 and <= 509 && row is >= 500 and <= 509
            ? (0, 0, 0, 0) : (200, 100, 50, 255));
        using var photo = LunarPolarPhoto.OpenRequired("holes");
        // In the middle of a ten by ten hole none of the four taps survives, so the caller keeps the
        // mosaic sample it already had instead of a hole punching through the composite.
        Assert.That(SampleAt(photo, 504.5, 504.5), Is.False);
        // At the hole's edge only the taps over real data survive. They keep their proportions, so the
        // colour is undistorted and the weight says how little of the map is really there.
        var (latitude, longitude) = Projection(509.9, 504.5);
        Assert.That(photo.TrySample(latitude, longitude, out float red, out _, out _, out float weight), Is.True);
        Assert.That(red, Is.EqualTo(200f).Within(0.01));
        Assert.That(weight, Is.InRange(.3f, .5f));
    }

    [Test]
    public void InterpolatesAcrossTileEdgesWithoutAStep() {
        Write("seam", (column, _) => (column < Tile ? 20 : 220, 0, 0, 255));
        using var photo = LunarPolarPhoto.OpenRequired("seam");
        // Column 511 is the last cell of one tile and 512 the first of the next. At 511.9 the weight
        // of the second cell is 0.4 because the sample centres are 511.5 and 512.5.
        var (latitude, longitude) = Projection(511.9, Centre + 300);
        Assert.That(photo.TrySample(latitude, longitude, out float red, out _, out _, out _), Is.True);
        Assert.That(red, Is.EqualTo(20 * .6f + 220 * .4f).Within(0.5), "the seam broke the interpolation");
    }

    [Test]
    public void KeepsTheChannelsInCacheOrderAndScalesByTheMatch() {
        Write("gains", (_, _) => (200, 100, 50, 255), gains: [1.25, 1.0, 0.5]);
        using var photo = LunarPolarPhoto.OpenRequired("gains");
        Assert.That(photo.TrySample(80, 0, out float red, out float green, out float blue, out _), Is.True);
        Assert.That(red, Is.EqualTo(250f).Within(0.01));
        Assert.That(green, Is.EqualTo(100f).Within(0.01));
        Assert.That(blue, Is.EqualTo(25f).Within(0.01));
        Write("clipped", (_, _) => (250, 250, 250, 255), gains: [2, 2, 2]);
        using var clipped = LunarPolarPhoto.OpenRequired("clipped");
        Assert.That(clipped.TrySample(80, 0, out float over, out _, out _, out _), Is.True);
        Assert.That(over, Is.EqualTo(255f), "a gain past the cache range clips rather than wraps");
    }

    [Test]
    public void RefusesASidecarItCannotTrust() {
        Write("broken", (_, _) => (1, 2, 3, 255));
        string sidecar = Path.Combine(folder, "broken.json");
        File.WriteAllText(sidecar, File.ReadAllText(sidecar).Replace(LunarPolarPhoto.Format, "unphased-polar-photo-v9"));
        Assert.That(() => LunarPolarPhoto.OpenRequired("broken"), Throws.TypeOf<InvalidDataException>());
        Write("reversed", (_, _) => (1, 2, 3, 255), blendFrom: 75, blendTo: 72);
        Assert.That(() => LunarPolarPhoto.OpenRequired("reversed"), Throws.TypeOf<InvalidDataException>());
        Assert.That(LunarPolarPhoto.TryOpen("never-installed"), Is.Null);
    }

    [Test]
    public void RegionalBenchmarkUsesPixelCentresAndLongitudeWrapping() {
        const string key = "regional";
        Write(key, (column, row) => (column % 251, row % 249, 30, 255));
        File.WriteAllText(LunarPolarPhoto.SidecarPath(key), JsonSerializer.Serialize(new {
            format = "unphased-regional-photo-v1", key, width = Size, height = Size, tileSize = Tile,
            geometry = new { westSampleCentre = -21.0, northSampleCentre = 10.0, pixelsPerDegree = 304 },
            colourMatch = new { gains = new[] { 1, 1, 1 } },
        }));
        Assert.That(() => LunarPolarPhoto.OpenRequired(key), Throws.TypeOf<InvalidDataException>());
        using var photo = LunarPolarPhoto.OpenRequired(key, allowRegional: true);
        Assert.That(photo.TrySample(10 - 26d / 304, 339 + 43d / 304, out float red, out float green,
            out float blue, out float weight), Is.True);
        Assert.That(red, Is.EqualTo(43f).Within(.0001));
        Assert.That(green, Is.EqualTo(26f).Within(.0001));
        Assert.That(blue, Is.EqualTo(30f));
        Assert.That(weight, Is.EqualTo(1f));
        Assert.That(photo.TrySample(10, -22, out _, out _, out _, out _), Is.False);
        Assert.That(photo.TrySample(11, -21, out _, out _, out _, out _), Is.False);
    }

    [Test]
    public void FullCoverageProductsUsePublishedCodesAndBoundedTileGrids() {
        string[] codes = ["E300N0450", "E300N1350", "E300N2250", "E300N3150", "P900N0000",
            "E300S0450", "E300S1350", "E300S2250", "E300S3150", "P900S0000"];
        Assert.That(LunarWacPhoto.Products.GroupBy(product => product.Code).Select(group => group.Key), Is.EqualTo(codes));
        foreach (var group in LunarWacPhoto.Products.GroupBy(product => product.Code))
            Assert.That(group.Select(product => product.Pitch), Is.EqualTo(new[] { 304, 152 }));
        var sector = LunarWacPhoto.Products.Single(product => product.Key == "wac-emp-e300n3150-304");
        var south = LunarWacPhoto.Products.Single(product => product.Key == "wac-emp-p900s0000-152");
        Assert.Multiple(() => {
            Assert.That((sector.Width, sector.Height, sector.EntryLimit), Is.EqualTo((27360, 18240, 1945)));
            Assert.That((south.Width, south.Height, south.EntryLimit), Is.EqualTo((9312, 9312, 362)));
            Assert.That(LunarWacPhoto.Products.Max(product => product.FileLimit), Is.LessThan(1L << 32));
        });
    }

    [Test]
    public void WacSectorFindsArchivedAndHandFetchedBandsAndPreservesTheCacheOnFailure() {
        var product = LunarWacPhoto.Products.Single(p => p.Key == "wac-emp-e300n0450-304");
        string sourceRoot = Path.Combine(folder, "sources");
        var empty = new LunarWacInstallation(product, sourceRoot);
        Assert.That(empty.DownloadBytes, Is.EqualTo(3493598400L));
        var missing = empty.Missing.ToArray();
        Assert.That(missing.Select(source => source.FileName), Is.EqualTo(new[] {
            "WAC_EMP_643NM_E300N0450_152P.IMG", "WAC_EMP_566NM_E300N0450_152P.IMG",
            "WAC_EMP_415NM_E300N0450_152P.IMG", "WAC_EMP_643NM_E300N0450_304P.IMG"
        }));

        string archived = Path.Combine(sourceRoot, missing[0].ArchiveFolder);
        Directory.CreateDirectory(archived);
        File.WriteAllText(Path.Combine(archived, missing[0].FileName), "invalid original");
        File.WriteAllText(Path.Combine(folder, missing[1].FileName), "invalid original");
        var partial = new LunarWacInstallation(product, sourceRoot);
        Assert.That(partial.DownloadBytes, Is.EqualTo(2495396160L));
        Assert.That(partial.LocalPaths.Count(), Is.EqualTo(2));

        foreach (var source in missing.Skip(2)) File.WriteAllText(Path.Combine(folder, source.FileName), "invalid original");
        File.WriteAllText(product.InstalledPath, "previous cache");
        var complete = new LunarWacInstallation(product, sourceRoot);
        Assert.That(complete.DownloadBytes, Is.Zero);
        Assert.That(() => complete.InstallAsync(null!, CancellationToken.None).GetAwaiter().GetResult(),
            Throws.TypeOf<InvalidDataException>().With.Message.Contains(missing[0].FileName));
        Assert.That(File.ReadAllText(product.InstalledPath), Is.EqualTo("previous cache"));
        Assert.That(Directory.EnumerateFiles(folder, "*.part"), Is.Empty);
    }

    [TestCase(152, 30, 14059770624L)]
    [TestCase(304, 40, 32818532784L)]
    public void FullWacArchiveRequiresTheScriptLayoutAndSkipsInstalledSectors(int pitch, int files, long bytes) {
        string archive = Path.Combine(folder, "WAC_EMP");
        var product = LunarWacPhoto.Products.First(p => p.Pitch == pitch);
        var source = new LunarWacInstallation(product, archive).Missing.First();
        File.WriteAllText(Path.Combine(folder, source.FileName), "This file belongs to the single-sector inbox.");

        var empty = new LunarWacBatch(pitch, archive);
        Assert.That(empty.Pending, Is.EqualTo(10));
        Assert.That(empty.DownloadBytes, Is.EqualTo(bytes));
        Assert.That(empty.ArchiveProblems(), Has.Length.EqualTo(files));
        Assert.That(() => empty.InstallAsync(null!, CancellationToken.None).GetAwaiter().GetResult(),
            Throws.TypeOf<InvalidDataException>().With.Message.Contains(source.FileName));

        string destination = Path.Combine(archive, source.ArchiveFolder, source.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllText(destination, "An incomplete archived original.");
        var partial = new LunarWacBatch(pitch, archive);
        Assert.That(partial.ArchiveProblems(), Has.Some.EqualTo("Unexpected size for " + Path.GetRelativePath(archive, destination)));

        File.WriteAllText(product.InstalledPath, "Completed sector from an earlier batch.");
        var resumed = new LunarWacBatch(pitch, archive);
        Assert.That(resumed.AlreadyInstalled, Is.EqualTo(1));
        Assert.That(resumed.Pending, Is.EqualTo(9));
        Assert.That(resumed.ArchiveProblems(), Has.Length.EqualTo(files - (pitch == 304 ? 4 : 3)));
        Assert.That(Directory.EnumerateFiles(folder, "*.part"), Is.Empty);
    }

    [Test, Explicit("Set UNPHASED_WAC_SOURCE_ARCHIVE to the original WAC_EMP archive to build all ten sectors.")]
    public void BuildsTheFullWacSetFromOneArchiveFolder() {
        string archive = Environment.GetEnvironmentVariable("UNPHASED_WAC_SOURCE_ARCHIVE")
            ?? throw new InvalidOperationException("Set UNPHASED_WAC_SOURCE_ARCHIVE to the original WAC_EMP archive.");
        var plan = new LunarWacBatch(304, archive);
        Assert.That(plan.ArchiveProblems(), Is.Empty);
        var progress = new List<LunarWacBatchProgress>();
        plan.InstallAsync(new WacProgress(progress), CancellationToken.None).GetAwaiter().GetResult();

        var complete = LunarWacPhoto.Products.Where(product => product.Pitch == 304).ToArray();
        Assert.That(complete.All(product => product.InstalledBytes > 0), Is.True);
        Assert.That(progress.Where(step => step.Fraction == 1).Select(step => step.Current), Is.EqualTo(Enumerable.Range(1, 10)));
        Assert.That(new LunarWacBatch(304, archive).AlreadyInstalled, Is.EqualTo(10));
        Assert.That(Directory.EnumerateFiles(folder, "*.part"), Is.Empty);
        TestContext.Progress.WriteLine($"Installed {complete.Length} caches using {complete.Sum(product => product.InstalledBytes):N0} bytes.");
    }

    private sealed record WacProgress(List<LunarWacBatchProgress> Progress) : IProgress<LunarWacBatchProgress> {
        public void Report(LunarWacBatchProgress step) {
            Progress.Add(step);
            if (step.Fraction == 1) TestContext.Progress.WriteLine($"Building {step.Current}/{step.Total} {step.Sector}.");
        }
    }

    [Test]
    public void CompleteWacCoverageHasReadableNavigationAndNoDownloadActions() {
        foreach (var product in LunarWacPhoto.Products.Where(product => product.Pitch == 304))
            File.WriteAllText(product.InstalledPath, "installed");
        LunarWacPhoto.Select(true);
        Assert.That(new LunarWacBatch(152).Pending, Is.Zero);
        var atlas = new LunarAtlasView();
        atlas.DownloadColor.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        var menu = atlas.DownloadColor.ContextMenu;
        try {
            var group = menu.Items.OfType<System.Windows.Controls.MenuItem>()
                .Single(item => item.Header.ToString().StartsWith("WAC_EMP sector photos"));
            var rows = Descendants(group).Prepend(group).ToArray();
            Assert.That(rows, Has.All.Property("IsEnabled").EqualTo(true));
            Assert.That(rows.All(row => DependencyPropertyHelper.GetValueSource(row,
                System.Windows.Controls.Control.ForegroundProperty).IsExpression), Is.True);
            Assert.That(rows.Select(item => item.Header.ToString()), Has.None.Contains("Download"));
            Assert.That(rows.Select(item => item.Header.ToString()), Has.Some.Contains("304 ppd · colour + brightness detail (active)"));
        } finally {
            menu.IsOpen = false;
        }

        static IEnumerable<System.Windows.Controls.MenuItem> Descendants(System.Windows.Controls.MenuItem root) =>
            root.Items.OfType<System.Windows.Controls.MenuItem>().SelectMany(child => Descendants(child).Prepend(child));
    }

    [Test]
    public void EarthFacingNightPixelsUseOnlyTheOverviewWhileGlobeRetainsDetail() {
        Write("day-side-test", (_, _) => (255, 0, 0, 255));
        using var polar = LunarPolarPhoto.OpenRequired("day-side-test");
        var geometry = new LunarAtlasGeometry(new(0, 0, 1), new(-1, 0, 0), new(0, 1, 0), new(0, 1, 0), new(0, 1, 0), 384400);
        var frame = new LunarProjection(geometry, false);
        var crop = new Rect(-.12, -.08, .24, .16);
        const int width = 64, height = 48;
        var overview = new LunarAtlasRenderer.PhotoTexture(Enumerable.Repeat((byte)80, 8 * 4 * 3).ToArray(), 8, 4);
        byte[] basePixels = Bytes(LunarAtlasRenderer.Render(frame, crop, width, height, CancellationToken.None, source: overview));
        byte[] restricted = Bytes(LunarAtlasRenderer.Render(frame, crop, width, height, CancellationToken.None,
            source: overview, polarPhoto: polar, daySideDetail: true));
        Assert.That(frame.MayContainDaylight(new Rect(.08, -.04, .02, .08)), Is.False);
        Assert.That(frame.MayContainDaylight(crop), Is.True);
        var globe = new LunarProjection(geometry, false, new LunarGlobeView(90, -90));
        byte[] global = Bytes(LunarAtlasRenderer.Render(globe, crop, width, height, CancellationToken.None,
            source: overview, polarPhoto: polar, daySideDetail: true));
        bool changedDay = false, retainedGlobeDetail = false;
        for (int y = 0; y < height; y++) {
            for (int x = 0; x < width; x++) {
                int i = (y * width + x) * 4;
                bool equal = restricted.AsSpan(i, 4).SequenceEqual(basePixels.AsSpan(i, 4));
                if (x >= width / 2) {
                    Assert.That(equal, Is.True, $"night pixel ({x},{y})");
                    retainedGlobeDetail |= !global.AsSpan(i, 4).SequenceEqual(basePixels.AsSpan(i, 4));
                } else changedDay |= !equal;
            }
        }
        Assert.That(changedDay && retainedGlobeDetail, Is.True);
        var counts = new LunarShadowRelief.MarchCounters();
        var deepNight = new LunarProjection(geometry with { Sun = new(0, 0, -1) }, false);
        LunarShadowRelief.Render(deepNight, new Rect(.005, -.025, .02, .05), width, height, CancellationToken.None,
            refineEdges: true, grazingSunlight: true, counters: counts, daySideDetail: true);
        Assert.That(counts.Rays, Is.Zero);
        Assert.That(counts.Probes, Is.Zero);
    }

    [Test]
    public void TwilightLightsAnExposedRimButRejectsTerrainBelowTheHorizon() {
        const int width = 2048, height = width / 2;
        var ridge = new float[width * height];
        for (int row = 0; row < height; row++) {
            ridge[row * width + width / 2 - 2] = 18;
            ridge[row * width + width / 2 - 1] = 16;
            ridge[row * width + width / 2] = 13;
        }
        var relief = new LunarElevation.HeightGrid(ridge, width, height);
        var flat = new LunarElevation.HeightGrid(Enumerable.Repeat(16f, 64 * 32).ToArray(), 64, 32);
        Assert.That(Render(3, relief, dayOnly: false).Alpha, Is.EqualTo(255), "former approximately 2° strip");
        var rim = Render(3, relief, dayOnly: true);
        Assert.That(rim.Alpha, Is.LessThan(255));
        Assert.That(rim.Rays, Is.Positive);
        Assert.That(Render(3, flat, dayOnly: true).Alpha, Is.EqualTo(255));
        Assert.That(Render(15, relief, dayOnly: true), Is.EqualTo((255, 0L)));

        static (int Alpha, long Rays) Render(double depression, LunarElevation.HeightGrid grid, bool dayOnly) {
            float angle = (float)(depression * Math.PI / 180);
            var geometry = new LunarAtlasGeometry(new(1, 0, 0), new(-MathF.Sin(angle), MathF.Cos(angle), 0),
                new(0, 0, 1), new(0, 0, 1), new(0, 0, 1), 384400);
            var counters = new LunarShadowRelief.MarchCounters();
            var mask = LunarShadowRelief.Render(new LunarProjection(geometry, false), new Rect(-.0001, -.0001, .0002, .0002),
                1, 1, CancellationToken.None, grid: grid, grazingSunlight: true, counters: counters, daySideDetail: dayOnly);
            return (Bytes(mask)[3], counters.Rays);
        }
    }

    [Test]
    public void ActivatingBestCachesSelectsAvailableMapsAndLeavesWacFallbacks() {
        foreach (var asset in LunarAtlasAssets.PhotoOptions.Concat(LunarAtlasAssets.ElevationOptions))
            File.WriteAllText(asset.Path, "available");
        foreach (var cap in LunarAtlasAssets.PolarTiers[0].Caps)
            File.WriteAllText(cap.Path, "available");
        File.WriteAllText(LunarAtlasAssets.PolarNorth60.Path, "only one cap");
        File.WriteAllText(LunarRegionalPhoto.Kaguya.InstalledPath, "available");
        File.WriteAllText(LunarPolarPhoto.InstalledPath, "available");
        File.WriteAllText(Path.Combine(folder, "regional-photo-selected.txt"), LunarRegionalPhoto.Kaguya.Key);
        File.WriteAllText(LunarWacPhoto.Products.First().InstalledPath, "available");
        LunarAtlasAssets.UseBestInstalledCaches();
        Assert.That(LunarAtlasAssets.Selected(false), Is.EqualTo(LunarAtlasAssets.PhotoOptions.Last()));
        Assert.That(LunarAtlasAssets.Selected(true), Is.EqualTo(LunarAtlasAssets.ElevationOptions.Last()));
        Assert.That(LunarAtlasAssets.SelectedPolar(), Is.EqualTo(LunarAtlasAssets.PolarTiers[0]));
        Assert.That(LunarWacPhoto.Enabled && LunarPolarPhoto.Enabled, Is.True);
        Assert.That(LunarRegionalPhoto.Selected(), Is.Null);

        var copernicus = LunarWacPhoto.Products.First(product => product.Code == "E300N3150" && product.Pitch == 304);
        File.WriteAllText(copernicus.InstalledPath, "available");
        File.WriteAllText(LunarRegionalPhoto.NativeKaguya.InstalledPath, "available");
        LunarRegionalPhoto.Select(LunarRegionalPhoto.NativeKaguya);
        LunarAtlasAssets.UseBestInstalledCaches();
        Assert.That(LunarRegionalPhoto.Selected(), Is.EqualTo(LunarRegionalPhoto.NativeKaguya));
        Assert.That(LunarWacPhoto.Enabled, Is.True);
    }

    [Test]
    public void ExportsAllInstalledCachesAndImportsOnlyMissingCaches() {
        string bundle = Path.Combine(folder, "bundle");
        string target = Directory.CreateDirectory(Path.Combine(folder, "receiver")).FullName;
        var elevation = LunarAtlasAssets.ElevationOptions[0];
        WriteElevationCache(elevation);
        var photo = LunarAtlasAssets.PhotoOptions[0];
        WritePhotoCache(photo);
        WriteRegionalImport(LunarRegionalPhoto.Wac.InstalledPath);
        File.WriteAllText(LunarAtlasAssets.SourcePath(elevation), "source TIFF");
        File.WriteAllText(Path.Combine(folder, "photo-selected.txt"), "bundled");
        File.WriteAllText(Path.Combine(folder, "wac-photo.enabled"), "");
        var existing = Path.Combine(target, elevation.Cache);
        var choice = Path.Combine(target, "photo-selected.txt");
        File.WriteAllText(existing, "receiver elevation");
        File.WriteAllText(choice, "receiver choice");

        var installed = LunarAtlasCacheBundle.Installed(folder);
        LunarAtlasCacheBundle.ExportAsync(folder, bundle, installed, null, CancellationToken.None).GetAwaiter().GetResult();
        var entries = LunarAtlasCacheBundle.Read(bundle);
        Assert.That(entries.Select(file => file.Name), Is.EquivalentTo(new[] { elevation.Cache, photo.Cache }));
        LunarAtlasCacheBundle.ImportAsync(bundle, target, entries, null, CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(File.ReadAllText(existing), Is.EqualTo("receiver elevation"));
        Assert.That(File.ReadAllText(choice), Is.EqualTo("receiver choice"));
        Assert.That(File.ReadAllBytes(Path.Combine(target, photo.Cache)), Is.EqualTo(File.ReadAllBytes(Path.Combine(bundle, photo.Cache))));
        Assert.That(LunarAtlasCacheBundle.Missing(target, entries), Is.Empty);
    }

    [TestCase("checksum")]
    [TestCase("dimensions")]
    public void RejectsBrokenBundlesBeforeApplyingAnyCache(string fault) {
        string bundle = Path.Combine(folder, "bundle");
        string target = Directory.CreateDirectory(Path.Combine(folder, "receiver")).FullName;
        var elevation = LunarAtlasAssets.ElevationOptions[0];
        WriteElevationCache(elevation);
        var photo = LunarAtlasAssets.PhotoOptions[0];
        WritePhotoCache(photo, fault == "dimensions");
        LunarAtlasCacheBundle.ExportAsync(folder, bundle, LunarAtlasCacheBundle.Installed(folder), null, CancellationToken.None)
            .GetAwaiter().GetResult();
        var entries = LunarAtlasCacheBundle.Read(bundle);
        if (fault == "checksum") {
            using var broken = File.OpenWrite(Path.Combine(bundle, photo.Cache));
            broken.WriteByte(0);
        }

        string previous = Path.Combine(target, LunarAtlasAssets.PhotoOptions[1].Cache);
        File.WriteAllText(previous, "existing");
        Assert.That(() => LunarAtlasCacheBundle.ImportAsync(bundle, target, entries, null, CancellationToken.None)
            .GetAwaiter().GetResult(), Throws.TypeOf<InvalidDataException>().With.Message.Contains(fault));
        Assert.That(Directory.EnumerateFiles(target), Is.EqualTo(new[] { previous }));
        Assert.That(File.ReadAllText(previous), Is.EqualTo("existing"));
        Assert.That(Directory.EnumerateDirectories(target), Is.Empty);
    }

    [Test]
    public void BundleIndexAcceptsOnlyKnownInstalledFileNames() {
        File.WriteAllText(Path.Combine(folder, LunarAtlasCacheBundle.ManifestName), JsonSerializer.Serialize(new {
            Version = 1, Files = new[] { new LunarAtlasCacheBundle.Entry("../color-16k.jpg", 1, new string('A', 64)) }
        }));
        Assert.That(() => LunarAtlasCacheBundle.Read(folder), Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void BundleIndexSkipsRetiredPilotsInExistingBundles() {
        string digest = new('A', 64);
        var elevation = new LunarAtlasCacheBundle.Entry(LunarAtlasAssets.ElevationOptions[0].Cache, 1, digest);
        var retired = new LunarAtlasCacheBundle.Entry(Path.GetFileName(LunarRegionalPhoto.Kaguya.InstalledPath), 1, digest);
        File.WriteAllText(Path.Combine(folder, LunarAtlasCacheBundle.ManifestName), JsonSerializer.Serialize(new {
            Version = 1, Files = new[] { retired, elevation }
        }));
        Assert.That(LunarAtlasCacheBundle.Read(folder), Is.EqualTo(new[] { elevation }));
    }

    [Test, Explicit("Set UNPHASED_LUNAR_CACHE_TRANSFER_FIXTURE to an installed Lunar Atlas cache folder.")]
    public void TransfersRealAtlasCachesWithoutRebuilding() {
        string fixture = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_CACHE_TRANSFER_FIXTURE")
            ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_CACHE_TRANSFER_FIXTURE first.");
        string bundle = fixture;
        if (!File.Exists(Path.Combine(fixture, LunarAtlasCacheBundle.ManifestName))) {
            string source = Directory.CreateDirectory(Path.Combine(folder, "source")).FullName;
            foreach (var file in LunarAtlasCacheBundle.Installed(fixture))
                File.Copy(Path.Combine(fixture, file.Name), Path.Combine(source, file.Name));
            string overlays = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_BENCH_OVERLAYS");
            if (Directory.Exists(overlays)) {
                foreach (var sector in LunarWacPhoto.Products.Where(product => product.Pitch == 304)) {
                    string installed = Path.Combine(source, Path.GetFileName(sector.InstalledPath));
                    if (!File.Exists(installed)) File.Copy(Path.Combine(overlays, sector.Key + ".tiles"), installed);
                }
            }
            bundle = Path.Combine(folder, "bundle");
            var files = LunarAtlasCacheBundle.Installed(source);
            Assert.That(files, Is.Not.Empty);
            LunarAtlasCacheBundle.ExportAsync(source, bundle, files, null, CancellationToken.None).GetAwaiter().GetResult();
        }
        string target = Path.Combine(folder, "receiver");
        var entries = LunarAtlasCacheBundle.Read(bundle);
        LunarAtlasCacheBundle.ImportAsync(bundle, target, entries, null, CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(LunarAtlasCacheBundle.Missing(target, entries), Is.Empty);
        foreach (var file in entries) {
            using var cache = File.OpenRead(Path.Combine(target, file.Name));
            Assert.That(Convert.ToHexString(SHA256.HashData(cache)), Is.EqualTo(file.Sha256));
        }
        TestContext.Progress.WriteLine($"Transferred {entries.Length} real caches ({entries.Sum(file => file.Bytes):N0} bytes).");
    }

    private static void WriteElevationCache(LunarAtlasAssets.NasaAsset elevation) {
        using var file = File.Create(elevation.Path);
        using var zlib = new ZLibStream(file, CompressionLevel.Fastest);
        var row = new byte[elevation.Width * 2];
        for (int i = 0; i < elevation.Height; i++) zlib.Write(row);
    }

    private static void WritePhotoCache(LunarAtlasAssets.NasaAsset photo, bool wrongSize = false) {
        int width = wrongSize ? 8 : photo.Width, height = wrongSize ? 4 : photo.Height;
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null,
            new byte[width * height], width);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(photo.Path);
        encoder.Save(output);
    }

    [TestCase("wac-emp-e300n3150-152", Explicit = true)]
    [TestCase("wac-emp-e300n3150-304", Explicit = true)]
    [TestCase("wac-emp-p900s0000-304", Explicit = true)]
    public void BuildsWacSectorFromOriginalsToMatchTheApprovedPhoto(string key) {
        string sources = Environment.GetEnvironmentVariable("UNPHASED_WAC_SOURCE_ARCHIVE")
            ?? throw new InvalidOperationException("Set UNPHASED_WAC_SOURCE_ARCHIVE to the original WAC_EMP archive.");
        string fixtures = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_BENCH_OVERLAYS")
            ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_BENCH_OVERLAYS to the approved WAC caches.");
        var product = LunarWacPhoto.Products.Single(p => p.Key == key);
        var plan = new LunarWacInstallation(product, sources);
        Assert.That(plan.DownloadBytes, Is.Zero, "This test uses the archived originals.");
        plan.InstallAsync(null!, CancellationToken.None).GetAwaiter().GetResult();

        using var actual = ZipFile.OpenRead(product.InstalledPath);
        using var expected = ZipFile.OpenRead(Path.Combine(fixtures, key + ".tiles"));
        Assert.That(actual.Entries.Count, Is.EqualTo(expected.Entries.Count));
        int samples = 0, differences = 0, maximum = 0;
        foreach (var tile in expected.Entries.Where((entry, i) => entry.Name != "manifest.json" && i % 53 == 0)) {
            var reference = PngPixels(tile);
            var built = PngPixels(actual.GetEntry(tile.Name)!);
            Assert.That(built.Length, Is.EqualTo(reference.Length));
            for (int i = 0; i < reference.Length; i += 4) {
                if (built[i + 3] != reference[i + 3]) Assert.Fail($"Alpha differs in {tile.Name} at {i / 4}.");
                if (reference[i + 3] == 0) continue;
                for (int ch = 0; ch < 3; ch++) {
                    int error = Math.Abs(built[i + ch] - reference[i + ch]);
                    maximum = Math.Max(maximum, error);
                    differences += error > 0 ? 1 : 0;
                    samples++;
                }
            }
        }
        Assert.That(samples, Is.GreaterThan(100_000));
        Assert.That(maximum, Is.LessThanOrEqualTo(1));
        Assert.That((double)differences / samples, Is.LessThan(.001));
        TestContext.Progress.WriteLine($"{key}: {product.InstalledBytes:N0} cache bytes. Compared {samples:N0} channels, "
            + $"{differences:N0} differ by one level.");
        Assert.That(Directory.EnumerateFiles(folder, "*.part"), Is.Empty);

        static byte[] PngPixels(ZipArchiveEntry tile) {
            using var input = tile.Open();
            using var stream = new MemoryStream();
            input.CopyTo(stream);
            stream.Position = 0;
            var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            return Bytes(new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0));
        }
    }

    [Test]
    public void GlobeDragReachesTheFarSideAndKeepsAStableBasisAtThePoles() {
        var geometry = LunarAtlasGeometry.Calculate(new DateTimeOffset(2026, 1, 29, 10, 0, 0, TimeSpan.Zero),
            new Site(50.0755, 14.4378, 250));
        var earth = new LunarProjection(geometry, horizonUp: false);
        var initial = LunarGlobeView.FromObserver(geometry.Observer);
        var rotated = initial.Drag(new Vector(400, 0), diskRadius: 200);
        var globe = new LunarProjection(geometry, horizonUp: false, rotated);
        Assert.That(earth.TryProject(globe.ViewDirection, out _), Is.False);
        Assert.That(globe.TryProject(globe.ViewDirection, out Point centre), Is.True);
        Assert.That((centre - new Point()).Length, Is.LessThan(1e-6));
        Assert.That(globe.Geometry, Is.EqualTo(geometry));

        foreach (int height in new[] { -800, 800 }) {
            var polar = new LunarProjection(geometry, horizonUp: false, rotated.Drag(new Vector(0, height), 200));
            Assert.That(polar.ViewDirection.Z, Is.EqualTo(Math.Sign(height)).Within(1e-6));
            Assert.That(polar.Up.Length(), Is.EqualTo(1).Within(1e-6));
            Assert.That(polar.Right.Length(), Is.EqualTo(1).Within(1e-6));
            Assert.That(polar.TryNormalAt(.4f, -.3f, out var normal, out _), Is.True);
            Assert.That(polar.TryProject(normal, out Point point), Is.True);
            Assert.That((point - new Point(.4, -.3)).Length, Is.LessThan(1e-6));
        }
    }

    [Test, Explicit("Set UNPHASED_LUNAR_BENCH_OVERLAYS to the prepared full-coverage WAC packages.")]
    public void GlobeRendersTheInstalledWacFarSideSector() {
        string fixtures = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_BENCH_OVERLAYS")
            ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_BENCH_OVERLAYS.");
        var product = LunarWacPhoto.Products.Single(p => p.Key == "wac-emp-e300n1350-304");
        product.ImportAsync(Path.Combine(fixtures, product.Key + ".tiles"), null!, CancellationToken.None)
            .GetAwaiter().GetResult();
        var geometry = LunarAtlasGeometry.Calculate(new DateTimeOffset(2026, 1, 29, 10, 0, 0, TimeSpan.Zero),
            new Site(50.0755, 14.4378, 250));
        var centre = new LunarGlobeView(20, 140);
        var earth = new LunarProjection(geometry, horizonUp: false);
        var globe = new LunarProjection(geometry, horizonUp: false, centre);
        Assert.That(earth.TryProject(globe.ViewDirection, out _), Is.False);
        using var wac = LunarWacPhoto.OpenInstalled();
        Assert.That(wac.TrySample(centre.Latitude, centre.Longitude, out _, out _, out _, out var weight), Is.True);
        Assert.That(weight, Is.EqualTo(1).Within(1e-6));

        var crop = new Rect(-.01, -.01, .02, .02);
        var fallback = LunarAtlasRenderer.Render(globe, crop, 256, 256, CancellationToken.None, detail: true);
        var photo = LunarAtlasRenderer.Render(globe, crop, 256, 256, CancellationToken.None, detail: true, wacPhoto: wac);
        Assert.That(Bytes(photo), Is.Not.EqualTo(Bytes(fallback)));
    }

    [TestCase("file size", "unexpected file size")]
    [TestCase("directory", "unsupported ZIP directory")]
    [TestCase("tile count", "unexpected number of entries")]
    [TestCase("manifest size", "manifest.json is missing or oversized")]
    [TestCase("tile size", "1-0 is missing or oversized")]
    [TestCase("tile format", "not a PNG")]
    [TestCase("dimensions", "unexpected PNG dimensions")]
    public void RejectedRegionalImportKeepsTheInstalledCache(string invalid, string expectedMessage) {
        var option = LunarRegionalPhoto.Wac;
        string source = Path.Combine(folder, "good.tiles");
        string rejected = Path.Combine(folder, "rejected.tiles");
        WriteRegionalImport(source);
        option.ImportAsync(source, null!, CancellationToken.None).GetAwaiter().GetResult();
        var native = LunarRegionalPhoto.NativeKaguya;
        File.WriteAllText(native.InstalledPath, "available");
        LunarRegionalPhoto.Select(native);
        byte[] original = File.ReadAllBytes(source);

        if (invalid == "file size") {
            using var oversized = File.Create(rejected);
            oversized.SetLength(LunarPhotoArchive.RegionalFileLimit + 1);
        } else {
            WriteRegionalImport(rejected, invalid);
        }

        Assert.That(() => option.ImportAsync(rejected, null!, CancellationToken.None).GetAwaiter().GetResult(),
            Throws.TypeOf<InvalidDataException>().With.Message.Contains(expectedMessage));
        Assert.Multiple(() => {
            Assert.That(File.ReadAllBytes(LunarPolarPhoto.CachePath(option.Key + "-installed")), Is.EqualTo(original));
            Assert.That(LunarRegionalPhoto.Selected(), Is.EqualTo(native));
            Assert.That(Directory.EnumerateFiles(folder, "*.part"), Is.Empty);
        });
    }

    [Test, Explicit("Set UNPHASED_LUNAR_BENCH_OVERLAYS to the prepared native Copernicus package.")]
    public void ImportsNativeKaguyaWithOverviewAndNativeSamples() {
        string fixtures = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_BENCH_OVERLAYS")
            ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_BENCH_OVERLAYS.");
        var option = LunarRegionalPhoto.NativeKaguya;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        option.ImportAsync(Path.Combine(fixtures, option.Key + ".tiles"), null!, CancellationToken.None)
            .GetAwaiter().GetResult();
        TestContext.Progress.WriteLine($"Validated and imported {option.InstalledBytes:N0} bytes in {clock.Elapsed.TotalSeconds:F2}s.");
        Assert.That(LunarRegionalPhoto.Selected(), Is.Null);
        LunarRegionalPhoto.Select(option);
        Assert.That(LunarRegionalPhoto.Selected(), Is.EqualTo(option));
        using var photo = option.TryOpen();
        Assert.That(photo, Is.Not.Null);
        Assert.That(photo!.Width, Is.EqualTo(49152));
        Assert.That(photo.RegionalReduction(.001), Is.EqualTo(32));
        Assert.That(photo.RegionalReduction(.00008), Is.EqualTo(8));
        Assert.That(photo.RegionalReduction(.00001), Is.EqualTo(1));
        foreach (int reduction in new[] { 1, 8, 32 }) {
            Assert.That(photo.TrySample(9.62, -20.08, out float red, out float green, out float blue, out float weight, reduction));
            Assert.That(red, Is.EqualTo(green).And.EqualTo(blue));
            Assert.That(weight, Is.EqualTo(1));
            Assert.That(photo.TrySample(16, -20.08, out _, out _, out _, out _, reduction), Is.False);
        }
    }

    [TestCase(4.5, 3.0, "TCO_MAP_02_N06E003N03E006SC")]
    [TestCase(-4.5, -1.5, "TCO_MAP_02_S03E357S06E360SC")]
    [TestCase(0, -180, "TCO_MAP_02_N00E180S03E183SC")]
    public void KaguyaProductKeepsSourceGridAndWrap(double latitude, double longitude, string expected) {
        var product = LunarKaguyaProduct.At(latitude, longitude);
        Assert.That(product.Key, Is.EqualTo(expected));
        Assert.That(LunarKaguyaProduct.TryParse(expected, out var parsed), Is.True);
        Assert.That(parsed, Is.EqualTo(product));
    }

    [Test, Explicit("Set UNPHASED_KAGUYA_EXPANSION_FIXTURE to the Atlas cache root.")]
    public void RendersDownloadedKaguyaBeyondCopernicusAcrossProductEdges() {
        string fixtures = Environment.GetEnvironmentVariable("UNPHASED_KAGUYA_EXPANSION_FIXTURE")
            ?? throw new InvalidOperationException("Set UNPHASED_KAGUYA_EXPANSION_FIXTURE.");
        LunarAtlasAssets.FolderPath = fixtures;
        try {
            LunarPolarPhoto.VerifyKaguya(LunarKaguyaProduct.At(-4.5, -1.5), CancellationToken.None);
            using var photo = LunarRegionalPhoto.NativeKaguya.OpenLayer(detail: true);
            foreach (int reduction in new[] { 1, 8, 32 }) {
                foreach (double longitude in new[] { 2.999999, 3.0, 3.000001 }) {
                    Assert.That(photo.TrySample(4.5, longitude, out float red, out float green, out float blue,
                        out float weight, reduction), Is.True);
                    Assert.That(red, Is.EqualTo(green).And.EqualTo(blue));
                    Assert.That(weight, Is.EqualTo(1));
                }
                Assert.That(photo.TrySample(4.5, 165, out _, out _, out _, out _, reduction), Is.False);
            }
            var projection = new LunarProjection(LunarAtlasGeometry.Calculate(
                new DateTimeOffset(2026, 1, 29, 10, 0, 0, TimeSpan.Zero), new Site(50.0755, 14.4378, 250)), false);
            Assert.That(projection.TryProject(LunarProjection.Direction(4.5, 3.0), out var centre), Is.True);
            var crop = new Rect(centre.X - .027, centre.Y - .012, .054, .024);
            var plain = LunarAtlasRenderer.Render(projection, crop, 768, 384, CancellationToken.None, detail: true);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var expanded = LunarAtlasRenderer.Render(projection, crop, 768, 384, CancellationToken.None,
                detail: true, regionalPhoto: photo);
            Assert.That(Bytes(expanded), Is.Not.EqualTo(Bytes(plain)));
            TestContext.Progress.WriteLine($"Rendered Kaguya across 3°E at 768 × 384 in {watch.Elapsed.TotalMilliseconds:F0} ms.");
        } finally {
            LunarAtlasAssets.FolderPath = folder;
            LunarAtlasRenderer.InvalidateColor();
        }
    }

    [Test, Explicit("Set UNPHASED_LUNAR_BENCH_OVERLAYS to the prepared Copernicus packages.")]
    public void HistoricalCopernicusPhotosRemainReadableForBenchmarks() {
        string fixtures = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_BENCH_OVERLAYS")
            ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_BENCH_OVERLAYS.");
        var wac = LunarRegionalPhoto.Wac;
        var kaguya = LunarRegionalPhoto.Kaguya;
        string wacPath = Path.Combine(fixtures, wac.Key + ".tiles");
        string kaguyaPath = Path.Combine(fixtures, kaguya.Key + ".tiles");
        wac.ImportAsync(wacPath, null!, CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(LunarRegionalPhoto.Selected(), Is.Null);
        Assert.That(() => LunarRegionalPhoto.Select(wac), Throws.ArgumentException);
        Assert.That(() => wac.ImportAsync(kaguyaPath, null!, CancellationToken.None).GetAwaiter().GetResult(),
            Throws.TypeOf<InvalidDataException>());
        kaguya.ImportAsync(kaguyaPath, null!, CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(() => LunarRegionalPhoto.Select(kaguya), Throws.ArgumentException);

        var projection = new LunarProjection(LunarAtlasGeometry.Calculate(
            new DateTimeOffset(2026, 1, 29, 10, 0, 0, TimeSpan.Zero), new Site(50.0755, 14.4378, 250)), false);
        Assert.That(projection.TryProject(LunarProjection.Direction(9.62, -20.08), out var centre), Is.True);
        var crop = new Rect(centre.X - .005, centre.Y - .004, .01, .008);
        using var wacPhoto = wac.TryOpen();
        using var kaguyaPhoto = kaguya.TryOpen();
        Assert.That(wacPhoto, Is.Not.Null);
        Assert.That(kaguyaPhoto, Is.Not.Null);
        var plain = LunarAtlasRenderer.Render(projection, crop, 96, 80, CancellationToken.None);
        var colour = LunarAtlasRenderer.Render(projection, crop, 96, 80, CancellationToken.None,
            detail: true, regionalPhoto: wacPhoto);
        var mono = LunarAtlasRenderer.Render(projection, crop, 96, 80, CancellationToken.None,
            detail: true, regionalPhoto: kaguyaPhoto);
        Assert.That(Bytes(colour), Is.Not.EqualTo(Bytes(plain)));
        Assert.That(Bytes(mono), Is.Not.EqualTo(Bytes(colour)));
        var pixels = Bytes(mono);
        int at = (40 * 96 + 48) * 4;
        Assert.That(pixels[at], Is.EqualTo(pixels[at + 1]).And.EqualTo(pixels[at + 2]));
        kaguya.Remove();
        Assert.That(LunarRegionalPhoto.Selected(), Is.Null);
        Assert.That(wac.InstalledBytes, Is.Positive);
        Assert.That(Directory.EnumerateFiles(folder, "*.part"), Is.Empty);
    }

    [Test, Explicit("Set UNPHASED_WAC_EMP_TEST_ARCHIVE to the prepared north cache.")]
    public void ImportsThePreparedNorthArchiveAndKeepsTheLastGoodCopy() {
        string source = Environment.GetEnvironmentVariable("UNPHASED_WAC_EMP_TEST_ARCHIVE")
            ?? throw new InvalidOperationException("Set UNPHASED_WAC_EMP_TEST_ARCHIVE.");
        LunarPolarPhoto.ImportNorthAsync(source, null!, CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(LunarPolarPhoto.InstalledBytes, Is.EqualTo(new FileInfo(source).Length));
        Assert.That(LunarPolarPhoto.Enabled, Is.False);
        LunarPolarPhoto.SelectInstalled(true);
        Assert.That(LunarPolarPhoto.Enabled, Is.True);
        string installedPath = LunarPolarPhoto.CachePath(LunarPolarPhoto.NorthPilotKey + "-installed");
        byte[] originalHash = Hash(installedPath);

        string oversized = Path.Combine(folder, "oversized.tiles");
        using (var file = File.Create(oversized))
            file.SetLength(LunarPhotoArchive.NorthFileLimit + 1);
        Assert.That(() => LunarPolarPhoto.ImportNorthAsync(oversized, null!, CancellationToken.None).GetAwaiter().GetResult(),
            Throws.TypeOf<InvalidDataException>().With.Message.Contains("unexpected file size"));

        string partial = Path.Combine(folder, "partial.tiles");
        using (var original = ZipFile.OpenRead(source))
        using (var broken = ZipFile.Open(partial, ZipArchiveMode.Create)) {
            foreach (string name in new[] { "manifest.json", "0-0" }) {
                using var input = original.GetEntry(name)!.Open();
                using var output = broken.CreateEntry(name).Open();
                input.CopyTo(output);
            }
        }
        Assert.That(() => LunarPolarPhoto.ImportNorthAsync(partial, null!, CancellationToken.None).GetAwaiter().GetResult(),
            Throws.TypeOf<InvalidDataException>());
        Assert.Multiple(() => {
            Assert.That(Hash(installedPath), Is.EqualTo(originalHash));
            Assert.That(LunarPolarPhoto.Enabled, Is.True);
            Assert.That(Directory.EnumerateFiles(folder, "*.part"), Is.Empty);
        });

        using var installed = LunarPolarPhoto.TryOpenInstalled();
        Assert.That(installed, Is.Not.Null);
        Assert.That(installed!.CentreRow, Is.EqualTo(4655));
        LunarPolarPhoto.SelectInstalled(false);
        Assert.That(LunarPolarPhoto.Enabled, Is.False);
        LunarPolarPhoto.RemoveInstalled();
        Assert.That(LunarPolarPhoto.InstalledBytes, Is.Zero);
        Assert.That(LunarPolarPhoto.TryOpenInstalled(), Is.Null);

        static byte[] Hash(string path) {
            using var file = File.OpenRead(path);
            return SHA256.HashData(file);
        }
    }

    [Test, Explicit("Set UNPHASED_WAC_EMP_TEST_ARCHIVE and UNPHASED_WAC_EMP_TEST_SOURCES.")]
    public void ConvertsThePublishedNorthBandsLikeTheApprovedPilot() {
        string source = Environment.GetEnvironmentVariable("UNPHASED_WAC_EMP_TEST_SOURCES")
            ?? throw new InvalidOperationException("Set UNPHASED_WAC_EMP_TEST_SOURCES.");
        string reference = Environment.GetEnvironmentVariable("UNPHASED_WAC_EMP_TEST_ARCHIVE")
            ?? throw new InvalidOperationException("Set UNPHASED_WAC_EMP_TEST_ARCHIVE.");
        string output = Path.Combine(folder, "native.tiles");
        LunarPolarPhoto.BuildNorthArchiveAsync(output, source, CancellationToken.None).GetAwaiter().GetResult();
        LunarPolarPhoto.ImportNorthAsync(output, null!, CancellationToken.None).GetAwaiter().GetResult();
        using var native = ZipFile.OpenRead(output);
        using var pilot = ZipFile.OpenRead(reference);
        Assert.That(native.Entries.Count, Is.EqualTo(pilot.Entries.Count));
        foreach (var tile in pilot.Entries.Where(tile => tile.Name != "manifest.json")) {
            var actual = Decode(native.GetEntry(tile.Name)!);
            var expected = Decode(tile);
            Assert.That(actual.AsSpan().SequenceEqual(expected), Is.True, tile.Name);
        }
        TestContext.Progress.WriteLine($"Native WAC archive uses {new FileInfo(output).Length:N0} bytes.");

        static byte[] Decode(ZipArchiveEntry tile) {
            using var input = tile.Open();
            using var stream = new MemoryStream();
            input.CopyTo(stream);
            stream.Position = 0;
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return Bytes(new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0));
        }
    }

    [Test]
    public void AnOverlayThatNeverReachesTheCropLeavesTheRenderByteIdentical() {
        var geometry = LunarAtlasGeometry.Calculate(new DateTimeOffset(2026, 1, 27, 12, 0, 0, TimeSpan.Zero),
            new Site(50.0755, 14.4378, 250));
        var projection = new LunarProjection(geometry, horizonUp: false);
        Assert.That(projection.TryProject(LunarProjection.Direction(9.62, -20.08), out var centre), Is.True);
        var crop = new Rect(centre.X - .01, centre.Y - .01, .02, .02);
        // Coverage at 88 degrees: the map is installed and loaded, it simply has nowhere to apply in an
        // equatorial crop.
        Write("distant", (_, _) => (255, 0, 0, 255), coverage: 88, blendFrom: 89, blendTo: 90);
        using var photo = LunarPolarPhoto.OpenRequired("distant");
        var contribution = new byte[64 * 64 * 4];
        var with = LunarAtlasRenderer.RenderWithSlopeLighting(projection, crop, 64, 64, CancellationToken.None,
            nightVision: false, polarPhoto: photo, polarContribution: contribution);
        var without = LunarAtlasRenderer.RenderWithSlopeLighting(projection, crop, 64, 64, CancellationToken.None,
            nightVision: false);
        Assert.That(Bytes(with.Unlit), Is.EqualTo(Bytes(without.Unlit)),
            "an installed polar map that reaches nothing must not disturb the mosaic");
        Assert.That(Enumerable.Range(0, 64 * 64).All(i =>
            contribution[i * 4] == 0 && contribution[i * 4 + 1] == 0 &&
            contribution[i * 4 + 2] == 0 && contribution[i * 4 + 3] == 255),
            Is.True, "zero contribution is opaque black on the visible disc");
    }

    private static bool SampleAt(LunarPolarPhoto photo, double column, double row) {
        var (latitude, longitude) = Projection(column, row);
        return photo.TrySample(latitude, longitude, out _, out _, out _, out _);
    }

    /// <summary>Grid coordinates in the sidecar's continuous convention to planetocentric degrees.</summary>
    private static (double Latitude, double Longitude) Projection(double column, double row) {
        double x = (column - Centre) * ScaleKm, y = (row - Centre) * ScaleKm;
        double latitude = 90 - 2 * Math.Atan(Math.Sqrt(x * x + y * y) / (2 * RadiusKm)) * 180 / Math.PI;
        double longitude = Math.Atan2(x, y) * 180 / Math.PI % 360;
        return (latitude, longitude < 0 ? longitude + 360 : longitude);
    }

    private static byte[] Bytes(BitmapSource bitmap) {
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    private static void WriteRegionalImport(string path, string? invalid = null) {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        const int edgeWidth = 44, height = 256;
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new {
            format = "unphased-regional-photo-v1", key = LunarRegionalPhoto.Wac.Key, width = 300,
            height, tileSize = 256, colourMatch = new { gains = new[] { 1, 1, 1 } },
            geometry = new { westSampleCentre = -21, northSampleCentre = 10.2, pixelsPerDegree = 304 }
        });
        using (var entry = archive.CreateEntry("manifest.json").Open())
            entry.Write(invalid == "manifest size" ? new byte[LunarPhotoArchive.ManifestLimit + 1] : manifest);
        WritePng(archive, "0-0", 256, height, new byte[256 * height * 4]);
        if (invalid is "tile size" or "tile format") {
            using var entry = archive.CreateEntry("1-0").Open();
            if (invalid == "tile size") entry.Write(new byte[edgeWidth * height * 5 + 65537]);
            else entry.Write("not a PNG"u8);
        } else {
            int width = invalid == "dimensions" ? edgeWidth - 1 : edgeWidth;
            WritePng(archive, "1-0", width, height, new byte[width * height * 4]);
        }
        if (invalid == "tile count") archive.CreateEntry("2-0");
        if (invalid == "directory") archive.Comment = "Unexpected archive comment";
    }

    private static void WritePng(ZipArchive archive, string name, int width, int height, byte[] pixels) {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        using var entry = archive.CreateEntry(name).Open();
        stream.WriteTo(entry);
    }

    /// <summary>Write the pair a pilot install would carry: the tile archive and its sidecar.</summary>
    private void Write(string key, Func<int, int, (int Red, int Green, int Blue, int Alpha)> pattern,
        double[]? gains = null, double coverage = 60, double blendFrom = 68, double blendTo = 72) {
        using (var archive = ZipFile.Open(Path.Combine(folder, key + ".tiles"), ZipArchiveMode.Create)) {
            for (int row = 0; row * Tile < Size; row++) {
                for (int column = 0; column * Tile < Size; column++) {
                    int width = Math.Min(Tile, Size - column * Tile), height = Math.Min(Tile, Size - row * Tile);
                    var data = new byte[width * height * 4];
                    for (int y = 0; y < height; y++) {
                        for (int x = 0; x < width; x++) {
                            var (red, green, blue, alpha) = pattern(column * Tile + x, row * Tile + y);
                            int at = (y * width + x) * 4;
                            data[at] = (byte)blue;
                            data[at + 1] = (byte)green;
                            data[at + 2] = (byte)red;
                            data[at + 3] = (byte)alpha;
                        }
                    }
                    WritePng(archive, $"{column}-{row}", width, height, data);
                }
            }
        }
        File.WriteAllText(Path.Combine(folder, key + ".json"), JsonSerializer.Serialize(new {
            format = LunarPolarPhoto.Format, key, width = Size, height = Size, tileSize = Tile,
            geometry = new {
                size = Size, mapScaleKm = ScaleKm, centreColumn = Centre, centreRow = Centre,
                orientation = "identity", north = true, matrix = new { a = 1, b = 0, c = 0, d = 1 }
            },
            coverageLatitudeDegrees = coverage, blendFromDegrees = blendFrom, blendToDegrees = blendTo,
            colourMatch = new { gains = gains ?? new double[] { 1, 1, 1 } }
        }));
    }
}
