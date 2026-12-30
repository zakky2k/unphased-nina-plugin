// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

[NonParallelizable, Apartment(ApartmentState.STA)]
public sealed class LunarRecipeTests {
    [Test]
    public void DockGpuUsesOnlyTheSupportedRecipeLayers() {
        var recipe = new LunarLayerRecipe(1, [new("color-16k.jpg", 0, 0)], [new("elevation-16.zlib", 0, 0)],
            null, default, default, default, default);
        Assert.That(recipe.CanTryDockPhotoGpu, Is.True);
        Assert.That(recipe.HasFixedTerrain, Is.True);
        Assert.That((recipe with { Terrain = [.. recipe.Terrain, new("elevation-32.zlib", 100, 200)] }).HasFixedTerrain, Is.False);
        Assert.That((recipe with { Polar = new(300, 500) }).HasFixedTerrain, Is.False);
        Assert.That((recipe with { ArchiveLayers = ["lroc-nac-dtms"] }).HasFixedTerrain, Is.False);
        Assert.That((recipe with { Photos = [] }).CanTryDockPhotoGpu, Is.False);
        Assert.That((recipe with { Photos = [.. recipe.Photos, new("color-8k.jpg", 2, 4)] }).CanTryDockPhotoGpu, Is.False);
        Assert.That((recipe with { BrightnessReference = "color-8k.jpg" }).CanTryDockPhotoGpu, Is.False);
        var tiled = recipe with { Terrain = [new("elevation-64.tiles", 0, 0)] };
        Assert.That(LunarGpuRelief.ViewerRecipeElevation(tiled), Is.Null, "Separate standalone protocol");
        Assert.That(LunarGpuRelief.DockElevation(tiled with { Polar = new(100, 200) }), Is.Null);
        Assert.That(LunarGpuRelief.DockElevation(tiled with { ArchiveLayers = ["lroc-nac-dtms"] }), Is.Null);
        Assert.That(LunarGpuRelief.DockElevation(tiled with { Terrain = [.. tiled.Terrain, .. recipe.Terrain] }), Is.Null);
        Assert.That(LunarGpuRelief.DockElevation(recipe with { Terrain = [] }), Is.Null);
        Assert.That(LunarGpuRelief.DockElevation(recipe with { Terrain = [new("elevation-16.zlib", 1, 2)] }), Is.Null);
        Assert.That(LunarGpuRelief.DockElevation(recipe with { ArchiveLayers = ["lroc-nac-dtms"] }), Is.Null);
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void ArchivePolarGridUsesPixelCentresAndHemisphereOrientation(int pole) {
        const double radius = 1737400;
        const double scale = 20;
        var grid = new LunarArchiveRaster.Grid("polar", -10030, 20010, scale, -scale, pole, 0, radius, 1);
        Assert.That(grid.Valid, Is.True);
        var centre = grid.Pixel(pole * 90, 0);
        Assert.That(centre.X, Is.EqualTo(501.5).Within(1e-8));
        Assert.That(centre.Y, Is.EqualTo(1000.5).Within(1e-8));
        double latitude = pole * (90 - 360 / Math.PI * Math.Atan(1000 / (2 * radius)));
        var onCentralMeridian = grid.Pixel(latitude, 0);
        var east = grid.Pixel(latitude, 90);
        Assert.That(onCentralMeridian.Y, Is.EqualTo(1000.5 + pole * 50).Within(1e-8));
        Assert.That(east.X, Is.EqualTo(551.5).Within(1e-8));
    }

    [Test]
    public void ArchiveCylindricalGridWrapsEastLongitudesAtTheSourceOrigin() {
        var grid = new LunarArchiveRaster.Grid("cylindrical", 270.01, 59.99, .02, -.02, 0, 0, 1737400, 1);
        var sample = grid.Pixel(59.97, -89.97);
        Assert.That(sample.X, Is.EqualTo(1).Within(1e-8));
        Assert.That(sample.Y, Is.EqualTo(1).Within(1e-8));
    }

    [Test]
    public void ArchiveFixtureSamplesAgreeWithOriginalPixelsAndMasks() {
        string? fixture = Environment.GetEnvironmentVariable("UNPHASED_ARCHIVE_READER_FIXTURE");
        if (string.IsNullOrEmpty(fixture)) Assert.Ignore("Set UNPHASED_ARCHIVE_READER_FIXTURE to sample coordinates for an isolated set.");
        var samples = JsonSerializer.Deserialize<ArchiveSample[]>(File.ReadAllText(fixture!))!;
        var previous = LunarAtlasAssets.FolderPath;
        var export = Environment.GetEnvironmentVariable("UNPHASED_NAC_EXPORT");
        var root = string.IsNullOrEmpty(export) ? null : Directory.CreateTempSubdirectory("atlas-nac-reader-");
        try {
            if (root != null) {
                var target = Path.Combine(root.FullName, "lunar-atlas");
                LunarCacheImport.Install(export, target);
                Assert.That(samples, Is.Not.Empty);
                Assert.That(samples.All(x => x.Catalogue == "lroc-nac-dtms" && !x.Photo));
                samples = samples.Select(x => x with { Path = Path.Combine(target, Path.GetFileName(x.Path)) }).ToArray();
                LunarAtlasAssets.FolderPath = target;
                LunarLayerRecipe.Invalidate();
                LunarElevation.Invalidate();
                Assert.That(LunarImageCache.ReadDescription(target).Layers.Any(
                    x => x.Id == "lroc-nac-dtms" && x.Category == "elevation"));
            }
            foreach (var sample in samples) {
                LunarAtlasAssets.FolderPath = Path.GetDirectoryName(sample.Path)!;
                if (LunarKaguyaProduct.IsVariant(sample.Catalogue)) {
                    using var variant = new LunarKaguyaPhoto(null, sample.Catalogue);
                    var value = variant.SampleLayer(sample.Latitude, sample.Longitude, 0, 1);
                    Assert.That(value.Weight, Is.GreaterThan(.99f), sample.Path);
                    Assert.That(value.Color.X, Is.EqualTo(sample.Value).Within(.02), sample.Path);
                    continue;
                }
                using var raster = new LunarArchiveRaster(sample.Path, sample.Catalogue, sample.Photo);
                var (raw, coverage) = raster.Sample(sample.Latitude, sample.Longitude);
                if (sample.Value is { } expected) {
                    Assert.That(coverage, Is.GreaterThan(.99f), sample.Path);
                    Assert.That(raw, Is.EqualTo(expected).Within(.02), sample.Path);
                } else {
                    Assert.That(coverage, Is.Zero, sample.Path);
                }
            }
            if (root != null) {
                var point = samples.First(x => x.Value != null);
                VerifyNacShadows(point, samples.First(x => x.Value == null), Path.GetDirectoryName(fixture)!);
            }
        } finally {
            LunarAtlasAssets.FolderPath = previous;
            if (root != null) {
                LunarLayerRecipe.Invalidate();
                LunarElevation.Invalidate();
                root.Delete(true);
            }
        }
    }

    private static void VerifyNacShadows(ArchiveSample point, ArchiveSample gap, string output) {
        const int size = 96, reviewSize = 384;
        const double zoom = 192;
        var recipe = LunarLayerRecipe.Active;
        Assert.That(recipe.ArchiveLayers, Is.EqualTo(new[] { "lroc-nac-dtms" }));
        Assert.That(recipe.ArchiveTerrain.Weight(zoom), Is.EqualTo(1));
        var policy = Path.Combine(LunarAtlasAssets.FolderPath, LunarLayerRecipe.FileName);
        var scene = LunarAtlasGeometry.Calculate(
            new DateTimeOffset(2026, 1, 27, 18, 0, 0, TimeSpan.Zero), new Site(50.0755, 14.4378, 250));
        var normal = LunarProjection.Direction(point.Latitude, point.Longitude);
        var east = LunarProjection.Direction(0, point.Longitude + 90);
        const double span = 1.8 / LunarAtlasGeometry.RadiusKm;
        var bounds = new Rect(-span / 2, -span / 2, span, span);
        // Keep the installed base identical. Bypass only the regional layer for the control.
        LunarLayerRecipe.UsePreviewRecipe(policy, recipe with { ArchiveLayers = [] });
        using var baseline = new LunarElevation.RenderTerrain(zoom, span / size, detail: true);
        LunarLayerRecipe.UsePreviewRecipe(policy, recipe);
        using var regional = new LunarElevation.RenderTerrain(zoom, span / size, detail: true);
        static float Height(LunarElevation.HeightGrid grid, ArchiveSample location) =>
            grid.SampleKm((float)(.5 + location.Longitude / 360), (float)(.5 - location.Latitude / 180));
        Assert.That(Height(regional.Grid, point), Is.EqualTo(point.Value!.Value / 1000 + 10).Within(.0001));
        Assert.That(Height(regional.Grid, gap), Is.EqualTo(Height(baseline.Grid, gap)));
        var outside = point with { Latitude = point.Latitude + 1 };
        Assert.That(Height(regional.Grid, outside), Is.EqualTo(Height(baseline.Grid, outside)));

        BitmapSource Draw(LunarElevation.HeightGrid grid, int sign, int pixels) {
            var sun = Vector3.Normalize(normal * .05f + sign * east);
            var view = new LunarProjection(scene with { Sun = sun }, false,
                new LunarGlobeView(point.Latitude, point.Longitude));
            return LunarShadowRelief.Render(view, bounds, pixels, pixels, CancellationToken.None,
                refineEdges: true, grid: grid, includeSlope: false, grazingSunlight: true);
        }

        byte[] Capture(string name, BitmapSource mask) {
            byte[] pixels = new byte[reviewSize * reviewSize * 4];
            mask.CopyPixels(pixels, reviewSize * 4, 0);
            byte[] grey = Enumerable.Range(0, reviewSize * reviewSize).Select(i => (byte)(255 - pixels[i * 4 + 3])).ToArray();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(reviewSize, reviewSize, 96, 96, PixelFormats.Gray8, null, grey, reviewSize)));
            using var stream = File.Create(Path.Combine(output, name + ".png"));
            encoder.Save(stream);
            return grey;
        }

        var original = Capture("base", Draw(baseline.Grid, 1, reviewSize));
        var morning = Capture("east", Draw(regional.Grid, 1, reviewSize));
        var evening = Capture("west", Draw(regional.Grid, -1, reviewSize));
        Assert.That(morning.AsSpan().SequenceEqual(original), Is.False);
        Assert.That(morning.AsSpan().SequenceEqual(evening), Is.False);
        // Alternate already-open grids. No file writes, capture or bitmap reads during timing.
        Draw(baseline.Grid, 1, size);
        Draw(regional.Grid, 1, size);
        var timings = new List<double>();
        foreach (var trial in "ABBAABBA") {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            Draw(trial == 'A' ? baseline.Grid : regional.Grid, 1, size);
            timings.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        File.WriteAllText(Path.Combine(output, "terrain-timings.json"), JsonSerializer.Serialize(new {
            grid = "96x96", reviewGrid = "384x384", spanKm = 1.8, sequence = "ABBAABBA", milliseconds = timings,
            changed = morning.Zip(original).Count(pair => pair.First != pair.Second),
            moving = morning.Zip(evening).Count(pair => pair.First != pair.Second)
        }));
    }

    private sealed record ArchiveSample(string Path, string Catalogue, bool Photo,
        double Latitude, double Longitude, double? Value);

    [Test]
    public void RecipeUsesDisplayedPercentAndKeepsOrderedWeightsNormalized() {
        LunarLayerBand[] layers = [new("color-8k.jpg", 0, 0), new("color-2025-full.tiles", 250, 600)];
        var assets = LunarAtlasAssets.PhotoOptions;
        Assert.That(LunarLayerRecipe.Layers(layers, assets, 2).Single().Asset.Cache, Is.EqualTo("color-8k.jpg"));
        Assert.That(LunarLayerRecipe.Layers(layers, assets, 4.25).Select(layer => layer.Weight), Is.EqualTo(new[] { .5f, .5f }));
        Assert.That(LunarLayerRecipe.Layers(layers, assets, 6.5).Single().Asset.Cache, Is.EqualTo("color-2025-full.tiles"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SphericalRecipeRendersVectorAndOptionalRegionalPhoto(bool regionalPhoto) {
        var root = Directory.CreateTempSubdirectory("atlas-sphere-");
        string previous = LunarAtlasAssets.FolderPath;
        try {
            string path = Path.Combine(root.FullName, LunarLayerRecipe.FileName);
            string[] archiveLayers = regionalPhoto ? ["nac-max-north"] : [];
            File.WriteAllText(path, JsonSerializer.Serialize(new {
                version = 6, photos = Array.Empty<LunarLayerBand>(), terrain = Array.Empty<LunarLayerBand>(), archiveLayers
            }));
            if (regionalPhoto) WriteRegionalPhoto(root.FullName);
            LunarAtlasAssets.FolderPath = root.FullName;
            LunarLayerRecipe.Invalidate();
            var recipe = LunarLayerRecipe.Active;
            Assert.That(recipe, Is.Not.Null);
            Assert.Multiple(() => {
                Assert.That(recipe!.UsesSphericalTerrain, Is.True);
                Assert.That(recipe.VectorBase, Is.True);
                Assert.That(LunarAtlasAssets.HasPhotoCache, Is.EqualTo(regionalPhoto));
            });

            var geometry = LunarAtlasGeometry.Calculate(
                new DateTimeOffset(2026, 1, 27, 18, 0, 0, TimeSpan.Zero), new Site(50.0755, 14.4378, 250));
            var frame = new LunarProjection(geometry with { Sun = Vector3.UnitX }, false, new LunarGlobeView(0, 0));
            var crop = new Rect(-.12, -.12, .24, .24);
            const int size = 96;
            var photo = LunarAtlasScene.RenderPhoto(frame, crop, size, size, CancellationToken.None,
                nightVision: false, usePolarPhoto: false, regionalPhoto: null, contrast: 1,
                blend: LunarPhotoBlend.AtZoom(1), detail: true);
            var samples = new byte[size * size * 4];
            photo.Unlit.CopyPixels(samples, size * 4, 0);
            const int centreAlpha = ((size / 2) * size + size / 2) * 4 + 3;
            var withLighting = LunarAtlasRenderer.RenderWithSlopeLighting(frame, crop, size, size, CancellationToken.None,
                nightVision: false, detail: true, recipeZoom: 1);
            Assert.Multiple(() => {
                Assert.That(photo.VectorBase, Is.True);
                Assert.That(samples[centreAlpha], Is.EqualTo(regionalPhoto ? byte.MaxValue : 0));
                Assert.That(samples[3], Is.Zero, "Uncovered points should reveal the vector backdrop.");
                Assert.That(withLighting.Lit, Is.Null, "Spherical illumination does not render a terrain slope layer.");
            });

            string output = Directory.CreateDirectory(Path.Combine(root.FullName, "preview")).FullName;
            LunarArchiveCachePreview.RenderRecipe(root.FullName, output, "middle", 0, 0, 1,
                _ => { }, CancellationToken.None);
            using var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "render.json")));
            var result = metadata.RootElement;
            Assert.Multiple(() => {
                Assert.That(result.GetProperty("sphericalLighting").GetBoolean(), Is.True);
                Assert.That(result.GetProperty("vectorBackdrop").GetBoolean(), Is.True);
                Assert.That(result.GetProperty("terrain").GetArrayLength(), Is.Zero);
                Assert.That(result.GetProperty("archivePhotosAtCentre").GetArrayLength(), Is.EqualTo(regionalPhoto ? 1 : 0));
                foreach (string image in new[] { "base.png", "blend.png", "shadow.png", "lighting.png" })
                    Assert.That(File.Exists(Path.Combine(output, image)), Is.True, image);
            });
        } finally {
            LunarAtlasAssets.FolderPath = previous;
            LunarLayerRecipe.Invalidate();
            root.Delete(recursive: true);
        }
    }

    [TestCase(4, false)]
    [TestCase(5, true)]
    [TestCase(6, true)]
    public void ReaderMaintainsLegacyEmptyTerrainRules(int version, bool readable) {
        var folder = Directory.CreateTempSubdirectory("atlas-layer-policy-");
        try {
            string path = Path.Combine(folder.FullName, LunarLayerRecipe.FileName);
            File.WriteAllText(path, JsonSerializer.Serialize(new {
                version, photos = Array.Empty<LunarLayerBand>(), terrain = Array.Empty<LunarLayerBand>(),
                tone = version == 4 ? new { luminance = 0, brightness = 0, contrast = 0, saturation = 100 } : null
            }));
            if (readable) {
                var recipe = LunarLayerRecipe.Read(path, folder.FullName);
                Assert.That(recipe.UsesSphericalTerrain, Is.EqualTo(version >= 6));
            } else {
                Assert.Throws<InvalidDataException>(() => LunarLayerRecipe.Read(path, folder.FullName));
            }
        } finally {
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public void ProjectedRasterRejectsOversizedManifestBeforeParsing() {
        var folder = Directory.CreateTempSubdirectory();
        try {
            string file = Path.Combine(folder.FullName, "archive-nac-max-north-fixture.tiles");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            using (var stream = zip.CreateEntry("manifest.json").Open())
                stream.Write(new byte[16385]);
            Assert.That(() => new LunarArchiveRaster(file, "nac-max-north", true),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains("oversized"));
        } finally {
            folder.Delete(recursive: true);
        }
    }

    [TestCase(64)]
    [TestCase(32)]
    public void ProjectedPhotoChecksDimensionsBeforeDecode(int imageSize) {
        var folder = Directory.CreateTempSubdirectory();
        try {
            WriteRegionalPhoto(folder.FullName, imageSize);
            using var raster = new LunarArchiveRaster(folder.GetFiles("*.tiles").Single().FullName, "nac-max-north", true);
            if (imageSize == 64)
                Assert.That(raster.Sample(0, 0).Coverage, Is.Positive);
            else
                Assert.That(() => raster.Sample(0, 0), Throws.TypeOf<InvalidDataException>()
                    .With.Message.Contains("unexpected PNG dimensions"));
        } finally {
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public void AdjacentPolarPhotosKeepCoverageOnlyAcrossValidEdges() {
        var folder = Directory.CreateTempSubdirectory();
        string previous = LunarAtlasAssets.FolderPath;
        try {
            LunarAtlasAssets.FolderPath = folder.FullName;
            Write("north", .5, 31.5, 0);
            Write("south", .5, -.5 + 3e-12, 180);
            Write("east", 32.5, 31.5, 100);
            Write("southeast", 32.5, -.5, 120);
            Write("offset", .75, 63.5, 200);
            using var set = new LunarArchiveRasterSet(["nac-max-north"], photo: true);
            Zakfo.Unphased.Features.atlas.LunarPhotoLayer At(double x, double y) {
                double lat = 90 - 360 / Math.PI * Math.Atan(Math.Sqrt(x*x + y*y) / (2 * 1737400));
                return set.Photo(lat, Math.Atan2(x, -y) * 180 / Math.PI, 0, 0);
            }
            Assert.That(At(16.5, .5).Weight, Is.EqualTo(1).Within(1e-6));
            Assert.That(At(16.5, .5).Color.X, Is.Zero.Within(.001)); // valid black
            Assert.That(At(16.5, -.5).Color.X, Is.EqualTo(180).Within(.001));
            Assert.That(At(16.5, 0).Color.X, Is.EqualTo(90).Within(.001));
            Assert.That(At(32, 16.5).Color.X, Is.EqualTo(50).Within(.001));
            Assert.That(At(32, 16.5).Weight, Is.EqualTo(1).Within(1e-6));
            Assert.That(At(32, 0).Color.X, Is.EqualTo(100).Within(.001)); // four-way mean
            Assert.That(At(12.5, .5).Weight, Is.LessThan(.02)); // missing neighbor pixel
            Assert.That(At(12.5, -.5).Weight, Is.LessThan(1e-6));
            Assert.That(At(.5, .5).Weight, Is.EqualTo(.011230469).Within(1e-6)); // exposed corner
            Assert.That(At(16.5, 31.5).Weight, Is.EqualTo(.011230469).Within(1e-6));
        } finally {
            LunarAtlasAssets.FolderPath = previous;
            folder.Delete(recursive: true);
        }

        void Write(string key, double x, double y, byte value) {
            const int size = 32;
            using var archive = ZipFile.Open(Path.Combine(folder.FullName, $"archive-nac-max-north-{key}.tiles"), ZipArchiveMode.Create);
            using (var stream = archive.CreateEntry("manifest.json").Open())
                JsonSerializer.Serialize(stream, new LunarArchiveRaster.Header("unphased-archive-raster-v1", "nac-max-north",
                    key, size, size, 512, "photo", new("polar", x, y, 1, -1, 1, 0, 1737400, 1), null),
                    new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            var pixels = Enumerable.Repeat(0xff000000u | (uint)value * 0x010101u, size * size).ToArray();
            if (key == "south") pixels[12] = 0;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4)));
            using var image = archive.CreateEntry("0-0.png").Open();
            using var encoded = new MemoryStream();
            encoder.Save(encoded);
            encoded.Position = 0;
            encoded.CopyTo(image);
        }
    }

    private static void WriteRegionalPhoto(string folder, int imageSize = 64) {
        const int size = 64;
        using var archive = ZipFile.Open(Path.Combine(folder, "archive-nac-max-north-fixture.tiles"), ZipArchiveMode.Create);
        using (var stream = archive.CreateEntry("manifest.json").Open())
            JsonSerializer.Serialize(stream, new LunarArchiveRaster.Header("unphased-archive-raster-v1", "nac-max-north",
                "fixture", size, size, 512, "photo",
                new LunarArchiveRaster.Grid("cylindrical", -2, 2, 4d / (size - 1), -4d / (size - 1), 0, 0, 1737400, 1), null),
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var pixels = Enumerable.Repeat((byte)184, imageSize * imageSize).ToArray();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(imageSize, imageSize, 96, 96, PixelFormats.Gray8, null, pixels, imageSize)));
        using var encoded = new MemoryStream();
        encoder.Save(encoded);
        encoded.Position = 0;
        using var image = archive.CreateEntry("0-0.png").Open();
        encoded.CopyTo(image);
    }

    [Test]
    public void InstalledAtlasViewUsesSavedRecipeAndTerrainTransitions() {
        string? path = Environment.GetEnvironmentVariable("UNPHASED_RECIPE_TEST_CACHE");
        if (string.IsNullOrEmpty(path)) Assert.Ignore("Set UNPHASED_RECIPE_TEST_CACHE to the isolated deployed recipe.");
        string original = LunarAtlasAssets.FolderPath;
        try {
            LunarAtlasAssets.FolderPath = path!;
            LunarAtlasRenderer.InvalidateColor();
            LunarElevation.Invalidate();
            var recipe = LunarLayerRecipe.Active;
            Assert.That(recipe, Is.Not.Null);
            Assert.That(LunarAtlasAssets.Selected(false)?.Cache, Is.EqualTo("color-8k.jpg"));
            Assert.That(LunarAtlasAssets.Selected(true)?.Cache, Is.EqualTo("elevation-16.zlib"));
            Assert.That(LunarAtlasAssets.SelectedPolar(), Is.Null);
            var geometry = LunarAtlasGeometry.Calculate(
                new DateTimeOffset(2026, 1, 27, 18, 0, 0, TimeSpan.Zero), new Site(50.0755, 14.4378, 250));
            const double latitude = 9.62, longitude = -20.08;
            var centre = LunarProjection.Direction(latitude, longitude);
            var sun = Vector3.Normalize(centre * .0436f + LunarProjection.Direction(0, longitude + 90));
            var frame = new LunarProjection(geometry with { Sun = sun }, false, new LunarGlobeView(latitude, longitude));
            var crop = new Rect(-.035, -.035, .07, .07);
            const int size = 96;

            var low = Draw(2);
            Assert.That(low.Length, Is.EqualTo(size * size * 4));
            if (recipe.Photos.Length == 1) {
                Assert.That(recipe.Terrain.Length, Is.EqualTo(1));
                Assert.That(LunarRegionalPhoto.Selected(), Is.Null);
                Assert.That(LunarWacPhoto.Enabled, Is.False);
                Assert.That(Draw(6.5), Is.EqualTo(low));
                return;
            }

            Assert.That(LunarRegionalPhoto.Selected(), Is.EqualTo(LunarRegionalPhoto.NativeKaguya));
            Assert.That(LunarWacPhoto.Enabled, Is.True);
            var middle = Draw(4.25);
            var high = Draw(6.5);
            Assert.That(low.AsSpan().SequenceEqual(high), Is.False);
            Assert.That(Enumerable.Range(0, low.Length).Max(i => Math.Abs(middle[i] - (low[i] + high[i]) / 2f)), Is.LessThanOrEqualTo(1));
            Assert.That(Draw(4.25, gpu: true), Is.EqualTo(middle));
            float u = (float)(.5 + longitude / 360), v = (float)(.5 - latitude / 180);
            using var coarse = new LunarElevation.RenderTerrain(2, crop.Width / size, detail: true);
            using var blend = new LunarElevation.RenderTerrain(4.25, crop.Width / size, detail: true);
            using var fine = new LunarElevation.RenderTerrain(6.5, crop.Width / size, detail: true);
            float first = coarse.Grid.SampleKm(u, v), last = fine.Grid.SampleKm(u, v);
            Assert.That(Math.Abs(first - last), Is.GreaterThan(.0001));
            Assert.That(blend.Grid.SampleKm(u, v), Is.EqualTo((first + last) / 2).Within(1e-5));
            var lowerShadow = LunarShadowRelief.Render(frame, crop, size, size, CancellationToken.None,
                grid: coarse.Grid, includeSlope: false, grazingSunlight: true);
            var upperShadow = LunarShadowRelief.Render(frame, crop, size, size, CancellationToken.None,
                grid: fine.Grid, includeSlope: false, grazingSunlight: true);
            Assert.That(Pixels(lowerShadow).AsSpan().SequenceEqual(Pixels(upperShadow)), Is.False);

            byte[] Draw(double zoom, bool gpu = false) => Pixels(LunarAtlasScene.RenderPhoto(frame, crop, size, size,
                CancellationToken.None, false, false, null, 1, LunarPhotoBlend.AtZoom(zoom), detail: true,
                slopeLighting: false, gpuPhoto: gpu, recipeZoom: zoom).Unlit);

            static byte[] Pixels(BitmapSource image) {
                var result = new byte[size * size * 4];
                image.CopyPixels(result, size * 4, 0);
                return result;
            }
        } finally {
            LunarAtlasAssets.FolderPath = original;
            LunarAtlasRenderer.InvalidateColor();
            LunarElevation.Invalidate();
        }
    }
}
