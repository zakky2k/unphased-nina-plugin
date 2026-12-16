// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

/// <summary>Isolated Copernicus previews for the standalone cache builder.</summary>
internal static class LunarArchiveCachePreview {
    private const double Latitude = 9.62, Longitude = -20.08;
    private const int Width = 576, Height = 384;
    private static readonly Site Prague = new(50.0755, 14.4378, 250);
    private static readonly DateTimeOffset Camera = new(2026, 1, 27, 18, 0, 0, TimeSpan.Zero);
    private static readonly LunarWacProduct Sector = LunarWacPhoto.Products.Single(product =>
        product.Code == "E300N3150" && product.Pitch == 304);

    internal static void Render(string cache, string output, string preset, Action<string> report, CancellationToken token) {
        var sunInstant = preset switch {
            "low" => Camera,
            "middle" => Camera.AddDays(1),
            "high" => new DateTimeOffset(2026, 1, 29, 10, 0, 0, TimeSpan.Zero),
            _ => throw new ArgumentException("Choose a Copernicus Sun preset.")
        };
        // The helper is a separate process. Its cache root and static readers belong to this draft.
        LunarRasterDiagnostics.StandaloneReport = report;
        LunarAtlasAssets.FolderPath = cache;
        var photo = LunarAtlasAssets.Selected(false);
        var elevation = LunarAtlasAssets.Selected(true);
        if (photo?.Cache != "color-2025-full.tiles" || elevation?.Cache != "elevation-64.tiles"
            || LunarAtlasAssets.ReadPhoto(photo) == null)
            throw new InvalidDataException("NINA could not open the fixed Copernicus base photo and elevation.");
        using var terrain = new LunarRasterCache.Reader(elevation.Path, elevation.Width, elevation.Height, true);
        using var sector = Sector.TryOpen() ?? throw new InvalidDataException("NINA could not open the Copernicus WAC sector.");
        using var wac = LunarWacPhoto.OpenInstalled();
        using var kaguya = new LunarKaguyaPhoto(null);
        var products = kaguya.Available.ToArray();
        if (products.Length != 4) throw new InvalidDataException("NINA did not find the four native Kaguya tiles.");
        foreach (var product in products) {
            token.ThrowIfCancellationRequested();
            using var tile = LunarPolarPhoto.TryOpenKaguya(product)
                ?? throw new InvalidDataException($"NINA could not open {product.Key}.");
        }
        var centreSample = kaguya.SampleLayer(Latitude, Longitude, 0, 1);
        if (centreSample.Weight <= 0 || wac.SampleLayer(Latitude, Longitude, 0).Weight <= 0)
            throw new InvalidDataException("The selected Copernicus centre is outside valid WAC or Kaguya coverage.");

        var fixedCamera = LunarAtlasGeometry.Calculate(Camera, Prague);
        var geometry = fixedCamera with { Sun = LunarAtlasGeometry.Calculate(sunInstant, Prague).Sun };
        var frame = new LunarProjection(geometry, horizonUp: false);
        var target = LunarProjection.Direction(Latitude, Longitude);
        if (!frame.TryProject(target, out var centre)) throw new InvalidDataException("Copernicus is outside the preview frame.");
        const double zoom = 50;
        double height = 2 / zoom, width = height * Width / Height;
        var crop = new Rect(centre.X - width / 2, centre.Y - height / 2, width, height);
        report("Rendering the NASA reference and blended imagery with NINA");
        Save(LunarAtlasRenderer.Render(frame, crop, Width, Height, token, detail: true), output, "base.png");
        var blend = LunarAtlasRenderer.RenderWithSlopeLighting(frame, crop, Width, Height, token,
            nightVision: false, detail: true, regionalPhoto: kaguya, wacPhoto: wac, blend: LunarPhotoBlend.AtZoom(zoom));
        Save(blend.Unlit, output, "blend.png");

        report("Rendering terrain shadows with NINA");
        var shadow = LunarShadowRelief.Render(frame, crop, Width, Height, token, refineEdges: true,
            includeSlope: false, grazingSunlight: true);
        Save(shadow, output, "shadow.png");
        var bounds = new Rect(0, 0, Width, Height);
        var scene = new DrawingVisual();
        using (var context = scene.RenderOpen()) {
            context.DrawImage(blend.Unlit, bounds);
            context.DrawImage(blend.Lit, bounds);
            context.DrawImage(shadow, bounds);
        }
        var result = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        result.Render(scene);
        Save(result, output, "lighting.png");
        double altitude = Math.Asin(Math.Clamp(Vector3.Dot(target, geometry.Sun), -1f, 1f)) * 180 / Math.PI;
        File.WriteAllText(Path.Combine(output, "render.json"), JsonSerializer.Serialize(new {
            preset, cameraInstant = Camera, sunInstant, sunAltitude = altitude, latitude = Latitude, longitude = Longitude,
            width = Width, height = Height, zoom, kaguyaTiles = products.Length
        }));
    }

    internal static void RenderRecipe(string cache, string output, string preset, double latitude, double longitude,
        double zoom, Action<string> report, CancellationToken token) =>
        RenderConfigured(cache, output, preset, latitude, longitude, zoom, report, token, lighting: true);

    internal static void RenderDetailPreview(string cache, string output, string preset, double latitude, double longitude,
        double zoom, Action<string> report, CancellationToken token) =>
        RenderConfigured(cache, output, preset, latitude, longitude, zoom, report, token, lighting: false);

    internal static void RenderInteractive(string cache, string output, string preset, double latitude, double longitude,
        double zoom, bool gpu, Action<string> report, CancellationToken token) =>
        RenderConfigured(cache, output, preset, latitude, longitude, zoom, report, token, lighting: false, gpu: gpu);

    internal static void RenderLitInteractive(string cache, string output, string preset, double latitude, double longitude,
        double zoom, bool gpu, Action<string> report, CancellationToken token) =>
        RenderConfigured(cache, output, preset, latitude, longitude, zoom, report, token, lighting: true, gpu: gpu);

    internal static void SampleCoverage(string cache, string output, string catalogue, double[][] points,
        Action<string> report, CancellationToken token) {
        LunarRasterDiagnostics.StandaloneReport = report;
        LunarAtlasAssets.FolderPath = cache;
        var recipe = LunarLayerRecipe.Read(Path.Combine(cache, LunarLayerRecipe.FileName));
        if (points is not { Length: > 0 and <= 128 } || points.Any(point => point is not { Length: 2 }
            || !double.IsFinite(point[0]) || Math.Abs(point[0]) > 180
            || !double.IsFinite(point[1]) || Math.Abs(point[1]) > 90))
            throw new InvalidDataException("Choose up to 128 lunar coverage points.");

        bool isWac = catalogue is "wac-152" or "wac-304";
        bool isKaguya = catalogue == "kaguya-source";
        bool isRegional = recipe.ArchiveLayers?.Contains(catalogue) == true && LunarArchiveRasterSet.IsPhoto(catalogue);
        bool isGlobal = (catalogue switch {
            "nasa-2019-8k" => "color-8k.jpg",
            "nasa-2019-16k" => "color-16k.jpg",
            "nasa-2019-27k" => "color-2019-full.tiles",
            "nasa-2025" => "color-2025-full.tiles",
            _ => null
        }) is { } file && recipe.Photos.Any(band => band.File == file);
        if (!isWac && !isKaguya && !isRegional && !isGlobal)
            throw new InvalidDataException("Choose an imagery layer in the prepared recipe.");

        using var wac = isWac ? LunarWacPhoto.OpenInstalled(catalogue == "wac-152" ? 152 : 304) : null;
        using var kaguya = isKaguya ? new LunarKaguyaPhoto(null) : null;
        using var archive = isRegional ? new LunarArchiveRasterSet([catalogue], photo: true) : null;
        var valid = new bool[points.Length];
        for (int i = 0; i < points.Length; i++) {
            token.ThrowIfCancellationRequested();
            double longitude = points[i][0], latitude = points[i][1];
            // Use each reader's normal mask and keep candidate centres away from blended edges.
            float coverage = wac?.SampleLayer(latitude, longitude, 0).Weight
                ?? kaguya?.SampleLayer(latitude, longitude, 0, 8).Weight
                ?? archive?.Photo(latitude, longitude, 0, Math.PI / (180 * 512)).Weight
                ?? (isGlobal && Math.Abs(latitude) < 70 ? 1 : 0);
            valid[i] = coverage >= .8f;
        }
        File.WriteAllText(Path.Combine(output, "coverage.json"), JsonSerializer.Serialize(valid));
    }

    private static void RenderConfigured(string cache, string output, string preset, double latitude, double longitude,
        double zoom, Action<string> report, CancellationToken token, bool lighting, bool gpu = false) {
        var elapsed = Stopwatch.StartNew();
        LunarRasterDiagnostics.StandaloneReport = report;
        LunarAtlasAssets.FolderPath = cache;
        string policy = Path.Combine(cache, LunarLayerRecipe.FileName);
        var recipe = LunarLayerRecipe.Read(policy);
        LunarLayerRecipe.UsePreviewRecipe(policy, recipe);
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || !double.IsFinite(zoom)
            || Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180 || zoom < .5 || zoom > 192)
            throw new ArgumentOutOfRangeException(nameof(zoom), "Choose a valid lunar location and zoom.");
        double altitude = preset switch {
            "low" => 2.5,
            "middle" => 14.5,
            "high" => 22.5,
            _ => throw new ArgumentException("Choose a Sun preset.")
        };
        var camera = LunarAtlasGeometry.Calculate(Camera, Prague);
        var target = LunarProjection.Direction(latitude, longitude);
        var east = LunarProjection.Direction(0, longitude + 90);
        double radians = altitude * Math.PI / 180;
        var geometry = camera with { Sun = target * (float)Math.Sin(radians) + east * (float)Math.Cos(radians) };
        var frame = new LunarProjection(geometry, horizonUp: false, new LunarGlobeView(latitude, longitude));
        int width = lighting ? Width : Width * 2, height = lighting ? Height : Height * 2;
        double vertical = 2 / zoom, horizontal = vertical * width / height;
        var crop = new Rect(-horizontal / 2, -vertical / 2, horizontal, vertical);
        var shadowTerrain = lighting && gpu && !recipe.UsesSphericalTerrain && !recipe.VectorBase
            ? LunarGpuRelief.ViewerRecipeElevation(recipe) : null;
        var shadowPath = ViewerRenderPolicy.Select(gpu, active: lighting && !recipe.UsesSphericalTerrain,
            supported: shadowTerrain != null, eligible: LunarGpuRelief.SupportsViewport(frame, crop, width, height));
        bool attemptGpuShadow = shadowPath.TryGpu();
        // A private diagnostic worker can exercise admission with a lower budget.
        // This cap cannot increase available memory or affect the Viewer.
        ulong? availableLimit = attemptGpuShadow &&
            ulong.TryParse(Environment.GetEnvironmentVariable("ATLAS_LIT_PREVIEW_TEST_GPU_BUDGET_BYTES"), out ulong budget)
            ? budget : null;
        if (attemptGpuShadow) LunarGpuRelief.Warm(shadowTerrain, availableLimit);

        using var regional = LunarRegionalPhoto.Selected()?.OpenLayer(detail: true);
        using var wac = LunarWacPhoto.Enabled ? LunarWacPhoto.OpenInstalled() : null;
        var fallback = recipe.VectorBase ? null : LunarAtlasAssets.PhotoOptions.Single(asset => asset.Cache == recipe.Photos[0].File);
        var photos = LunarLayerRecipe.Layers(recipe.Photos, LunarAtlasAssets.PhotoOptions, zoom);
        var blend = LunarPhotoBlend.AtZoom(zoom);
        float archiveWeight = recipe.ArchivePhoto.Weight(zoom);
        bool archiveBlend = archiveWeight > 0 && recipe.ArchiveLayers?.Any(LunarArchiveRasterSet.IsPhoto) == true;
        bool regionalBlend = archiveBlend || (blend.Wac > 0 && (wac != null || regional is { IsKaguya: false }))
            || (blend.UsesKaguya && regional is { IsKaguya: true });
        var gpuPreparation = !lighting && gpu && fallback != null ? LunarGpuPhoto.Warm(tileLimitMiB: 512) : null;
        bool gpuInitializing = gpuPreparation is { IsCompleted: false };
        bool gpuReady = !gpuInitializing && gpuPreparation is { IsCompletedSuccessfully: true }
            && LunarGpuPhoto.Adapter != null;
        var metrics = new List<LunarGpuPhotoStatistics>();

        LunarAtlasRenderer.PhotoFrame Project(LunarAtlasAssets.NasaAsset asset, bool requireGpu) {
            var projected = LunarAtlasRenderer.RenderPhoto(frame, crop, width, height, token, false,
                LunarAtlasRenderer.ReadRecipePhoto(asset), null, detail: true, gpuPhoto: gpuReady,
                requireGpuPhoto: requireGpu, displayGrade: recipe.GradeFor(asset.Cache), allowGlobeGpu: gpuReady);
            if (projected.UsedGpu) metrics.Add(LunarGpuPhoto.LastFrame);
            return projected;
        }

        report("Rendering the saved photo transitions");
        var backdrop = recipe.VectorBase ? LunarVectorMap.RenderBackdrop(frame, crop, width, height) : null;
        var baseFrame = fallback == null ? default : Project(fallback, requireGpu: false);
        Save(backdrop ?? baseFrame.Unlit, output, "base.png");
        BitmapSource merged = null;
        if (gpuReady && !archiveBlend) merged = regionalBlend ? ProjectRegionalStack() : ProjectGlobalStack();
        var raw = merged ?? LunarAtlasRenderer.RenderPhoto(frame, crop, width, height, token, false, null, null,
            detail: true, regionalPhoto: regional, wacPhoto: wac, blend: blend, recipeZoom: zoom, applyRecipeTone: false).Unlit;
        Save(raw, output, "blend-raw.png");
        using var terrain = recipe.UsesSphericalTerrain
            ? null : new LunarElevation.RenderTerrain(zoom, vertical / height, detail: true);
        double? shadowMs = null, composeMs = null;
        bool usedShadowGpu = false;
        if (lighting) {
            report(recipe.UsesSphericalTerrain ? "Rendering spherical illumination"
                : "Rendering dynamic shadows from the selected terrain");
            var image = LunarAtlasRenderer.RenderWithSlopeLighting(frame, crop, width, height, token, nightVision: false,
                detail: true, regionalPhoto: regional, wacPhoto: wac, blend: blend, recipeZoom: zoom);
            Save(image.Unlit, output, "blend.png");
            double shadowStart = elapsed.Elapsed.TotalMilliseconds;
            var shadow = attemptGpuShadow
                ? LunarGpuRelief.TryRender(frame, crop, width, height, token, shadowTerrain, availableLimit) : null;
            usedShadowGpu = shadow != null;
            var gpuFailure = LunarGpuRelief.IsPreparing ? "adapter-initializing" :
                LunarGpuRelief.FailureReason ?? (LunarGpuRelief.Adapter == null ? "adapter-unavailable" : null);
            shadowPath = shadowPath.Complete(usedShadowGpu, failure: gpuFailure);
            token.ThrowIfCancellationRequested();
            shadow ??= LunarShadowRelief.Render(frame, crop, width, height, token, refineEdges: true,
                includeSlope: false, grazingSunlight: true, grid: terrain?.Grid, recipeZoom: zoom);
            shadowMs = elapsed.Elapsed.TotalMilliseconds - shadowStart;
            Save(shadow, output, "shadow.png");
            double composeStart = elapsed.Elapsed.TotalMilliseconds;
            var bounds = new Rect(0, 0, width, height);
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen()) {
                context.DrawImage(backdrop ?? image.Unlit, bounds);
                if (backdrop != null || image.Lit != null)
                    context.DrawImage(image.Lit ?? image.Unlit, bounds);
                context.DrawImage(shadow, bounds);
            }
            var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            result.Render(visual);
            composeMs = elapsed.Elapsed.TotalMilliseconds - composeStart;
            Save(result, output, "lighting.png");
        } else {
            var result = raw;
            if (recipe.Tone is { } tone) {
                var grade = tone.CreateGrade();
                var pixels = new byte[width * height * 4];
                raw.CopyPixels(pixels, width * 4, 0);
                for (int i = 0; i < pixels.Length; i += 4) grade.Apply(pixels, i);
                result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
            }
            Save(result, output, "blend.png");
        }
        using var archivePhoto = archiveBlend
            ? new LunarArchiveRasterSet(recipe.ArchiveLayers, photo: true) : null;
        var archivePhotosAtCentre = new HashSet<string>();
        archivePhoto?.Photo(latitude, longitude, 0, vertical / height, archivePhotosAtCentre);
        token.ThrowIfCancellationRequested();
        File.WriteAllText(Path.Combine(output, "render.json"), JsonSerializer.Serialize(new {
            preset, sunAltitude = altitude, latitude, longitude, zoom, width, height, lighting, archivePhotosAtCentre,
            previewRender = new {
                reference = recipe.VectorBase ? "vector" : baseFrame.UsedGpu ? "GPU" : "CPU",
                merged = merged == null ? "CPU" : regionalBlend ? "GPU regional photo" : "GPU photo",
                adapter = !lighting && gpu ? LunarGpuPhoto.Adapter : null,
                fallback = lighting || !gpu || merged != null ? null : recipe.VectorBase ? "Vector-backed recipe" :
                    gpuInitializing ? "GPU initializing" :
                    !gpuReady ? "GPU unavailable" :
                    regionalBlend ? "Regional recipe or GPU budget requires CPU blending" : "GPU projection fell back",
                uploadedTiles = metrics.Sum(item => item.UploadedTiles),
                reusedTiles = metrics.Sum(item => Math.Max(0, item.RequestedTiles - item.UploadedTiles)),
                peakTileMiB = metrics.Count == 0 ? 0 : metrics.Max(item => item.AllocatedMiB),
                tileBudgetMiB = metrics.Count == 0 ? 0 : metrics.Max(item => item.MemoryLimitMiB)
            },
            terrainShadow = !lighting ? null : new {
                requested = gpu ? "Automatic" : "CPU",
                backend = shadowPath.Backend ?? "Spherical",
                reason = shadowPath.Reason,
                adapter = usedShadowGpu ? LunarGpuRelief.Adapter : null,
                residentTerrainBytes = attemptGpuShadow ? LunarGpuRelief.ResidentTerrainBytes : 0,
                preparationMs = usedShadowGpu ? LunarGpuRelief.PreparationMs : null,
                shadowMs, composeMs, helperMs = elapsed.Elapsed.TotalMilliseconds,
            },
            vectorBackdrop = recipe.VectorBase,
            sphericalLighting = recipe.UsesSphericalTerrain,
            sunDirection = new[] { geometry.Sun.X, geometry.Sun.Y, geometry.Sun.Z },
            photos = LunarLayerRecipe.Layers(recipe.Photos, LunarAtlasAssets.PhotoOptions, zoom)
                .Select(layer => new { file = layer.Asset.Cache, weight = layer.Weight, width = layer.Asset.Width }),
            terrain = LunarLayerRecipe.Layers(recipe.Terrain, LunarAtlasAssets.ElevationOptions, zoom)
                .Select(layer => new { file = layer.Asset.Cache, weight = layer.Weight, width = layer.Asset.Width }),
            terrainKm = terrain?.Grid.SampleKm((float)(.5 + longitude / 360), (float)(.5 - latitude / 180)),
            wacAtCentre = wac?.SampleLayer(latitude, longitude, 0).Weight ?? 0,
            kaguyaAtCentre = regional?.SampleLayer(latitude, longitude, 0, 1).Weight ?? 0,
            archiveLayers = recipe.ArchiveLayers ?? [],
            regionalTransitions = new { wac = blend.Wac, kaguyaDetail = blend.KaguyaDetail, kaguyaLight = blend.KaguyaLuminosity },
            luminancePassthrough = blend.Luminosity
        }));

        BitmapSource ProjectRegionalStack() {
            var projected = LunarAtlasRenderer.RenderPhoto(frame, crop, width, height, token, false, null, null,
                detail: true, regionalPhoto: regional, wacPhoto: wac, gpuPhoto: true, blend: blend, requireGpuPhoto: true,
                recipeZoom: zoom, applyRecipeTone: false, allowGlobeGpu: true, allowPreviewRecipeGpu: true);
            if (!projected.UsedGpu) return null;
            metrics.Add(LunarGpuPhoto.LastFrame);
            return projected.Unlit;
        }

        BitmapSource ProjectGlobalStack() {
            if (photos.Count == 0) return null;
            var layers = new List<(BitmapSource Image, float Weight)>();
            foreach (var (asset, weight) in photos) {
                var projected = asset == fallback && baseFrame.UsedGpu ? baseFrame : Project(asset, requireGpu: true);
                if (!projected.UsedGpu) return null;
                layers.Add((projected.Unlit, weight));
            }
            if (layers.Count == 1) return layers[0].Image;

            var samples = new byte[width * height * 4];
            var blendPixels = new float[samples.Length];
            foreach (var (image, weight) in layers) {
                token.ThrowIfCancellationRequested();
                image.CopyPixels(samples, width * 4, 0);
                for (int i = 0; i < samples.Length; i++) blendPixels[i] += samples[i] * weight;
            }
            for (int i = 0; i < samples.Length; i++) samples[i] = (byte)Math.Clamp(MathF.Round(blendPixels[i]), 0, 255);
            return BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, samples, width * 4);
        }
    }

    internal static void Registration(string[] originals, string output, Action<string> report, CancellationToken token) {
        var recipe = LunarWacInstallation.RecipeFor(Sector);
        var sources = LunarWacInstallation.SourcesFor(Sector, recipe);
        using var coarse = new LunarWacBand(sources[0], File.OpenRead(originals[0]));
        using var fine = new LunarWacBand(sources[3], File.OpenRead(originals[3]));
        // Match the converter's stated-bounds grid, pixel centres, and shift convention.
        const int width = 300, height = 220;
        int left = (int)((Longitude + 90) * 304) - width / 2;
        int top = (int)((60 - Latitude) * 304) - height / 2;
        double dx = recipe.Shift[0] * 2, dy = recipe.Shift[1] * 2;
        fine.ReadRows(top - 4 + (int)Math.Floor(Math.Min(0, dy)), top + height + 4 + (int)Math.Ceiling(Math.Max(0, dy)));
        coarse.ReadRows(top / 2 - 4, (top + height) / 2 + 4);
        report("Comparing the nominal and registered WAC red grids");
        var reference = new float[width * height];
        var before = new float[reference.Length];
        var after = new float[reference.Length];
        for (int row = 0; row < height; row++) {
            token.ThrowIfCancellationRequested();
            for (int column = 0; column < width; column++) {
                int index = row * width + column, x = left + column, y = top + row;
                reference[index] = Edge(coarse, (x + .5) / 2 - .5, (y + .5) / 2 - .5, .5);
                before[index] = Edge(fine, x, y, 1);
                after[index] = Edge(fine, x + dx, y + dy, 1);
            }
        }
        // The two resolutions produce different gradient magnitudes. Use a fixed
        // scale per source across both comparisons so alignment shows up as white.
        float coarseRange = EdgeRange(reference), fineRange = EdgeRange(before.Concat(after));
        double nominalScore = Agreement(before, 0, 0), correctedScore = Agreement(after, 0, 0);
        double bestScore = correctedScore;
        int residualX = 0, residualY = 0;
        for (int dyTest = -3; dyTest <= 3; dyTest++)
            for (int dxTest = -3; dxTest <= 3; dxTest++) {
                token.ThrowIfCancellationRequested();
                double candidate = Agreement(after, dxTest, dyTest);
                if (candidate > bestScore) (bestScore, residualX, residualY) = (candidate, dxTest, dyTest);
            }
        bool review = correctedScore < .25 || bestScore - correctedScore > .025;
        Save(Overlay(before), output, "registration-before.png");
        Save(Overlay(after), output, "registration-after.png");
        File.WriteAllText(Path.Combine(output, "registration.json"), JsonSerializer.Serialize(new {
            sector = Sector.Code, shift152 = recipe.Shift, fineShift = new[] { dx, dy },
            latitude = Latitude, longitude = Longitude, status = review ? "review" : "success",
            nominalScore, correctedScore, bestScore, residualPixels = new[] { residualX, residualY }
        }));

        double Agreement(float[] fineEdges, int shiftX, int shiftY) {
            double a = 0, b = 0, aa = 0, bb = 0, ab = 0;
            int count = 0;
            for (int y = 3; y < height - 3; y++)
                for (int x = 3; x < width - 3; x++) {
                    double first = Math.Min(1, reference[y * width + x] / coarseRange);
                    double second = Math.Min(1, fineEdges[(y + shiftY) * width + x + shiftX] / fineRange);
                    a += first;
                    b += second;
                    aa += first * first;
                    bb += second * second;
                    ab += first * second;
                    count++;
                }
            double denominator = Math.Sqrt(Math.Max(0, (aa - a * a / count) * (bb - b * b / count)));
            return denominator > 0 ? (ab - a * b / count) / denominator : 0;
        }

        BitmapSource Overlay(float[] fineEdges) {
            var pixels = new byte[width * height * 3];
            for (int i = 0; i < reference.Length; i++) {
                pixels[i * 3] = pixels[i * 3 + 1] = Encode(fineEdges[i], fineRange);
                pixels[i * 3 + 2] = Encode(reference[i], coarseRange);
            }
            return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        }

        static byte Encode(float value, float range) => (byte)(255 * Math.Clamp(value / range, 0, 1));

        static float EdgeRange(IEnumerable<float> values) {
            var sorted = values.OrderBy(value => value).ToArray();
            return Math.Max(1e-8f, sorted[(int)(sorted.Length * .98)]);
        }
    }

    private static float Edge(LunarWacBand band, double x, double y, double step) {
        float dx = band.Interpolate(x + step, y) - band.Interpolate(x - step, y);
        float dy = band.Interpolate(x, y + step) - band.Interpolate(x, y - step);
        return float.IsFinite(dx) && float.IsFinite(dy) ? MathF.Sqrt(dx * dx + dy * dy) : 0;
    }

    private static void Save(BitmapSource bitmap, string output, string name) {
        using var stream = File.Create(Path.Combine(output, name));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
    }
}
