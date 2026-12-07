// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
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
        double zoom, Action<string> report, CancellationToken token) {
        LunarRasterDiagnostics.StandaloneReport = report;
        LunarAtlasAssets.FolderPath = cache;
        var recipe = LunarLayerRecipe.Read(Path.Combine(cache, LunarLayerRecipe.FileName));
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
        double vertical = 2 / zoom, horizontal = vertical * Width / Height;
        var crop = new Rect(-horizontal / 2, -vertical / 2, horizontal, vertical);

        using var regional = LunarRegionalPhoto.Selected()?.OpenLayer(detail: true);
        using var wac = LunarWacPhoto.Enabled ? LunarWacPhoto.OpenInstalled() : null;
        var fallback = recipe.VectorBase ? null : LunarAtlasAssets.PhotoOptions.Single(asset => asset.Cache == recipe.Photos[0].File);
        var reference = fallback == null ? null : LunarAtlasAssets.ReadPhoto(fallback)
            ?? throw new InvalidDataException($"NINA could not read {fallback.Cache}.");
        var blend = LunarPhotoBlend.AtZoom(zoom);
        report("Rendering the saved photo transitions");
        var backdrop = recipe.VectorBase ? LunarVectorMap.RenderBackdrop(frame, crop, Width, Height) : null;
        Save(backdrop ?? LunarAtlasRenderer.Render(frame, crop, Width, Height, token, source: reference, detail: true), output, "base.png");
        var image = LunarAtlasRenderer.RenderWithSlopeLighting(frame, crop, Width, Height, token, nightVision: false,
            detail: true, regionalPhoto: regional, wacPhoto: wac, blend: blend, recipeZoom: zoom);
        Save(image.Unlit, output, "blend.png");

        report("Rendering dynamic shadows from the selected terrain");
        using var terrain = new LunarElevation.RenderTerrain(zoom, vertical / Height, detail: true);
        var shadow = LunarShadowRelief.Render(frame, crop, Width, Height, token, refineEdges: true,
            includeSlope: false, grazingSunlight: true, grid: terrain.Grid, recipeZoom: zoom);
        Save(shadow, output, "shadow.png");
        var bounds = new Rect(0, 0, Width, Height);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) {
            if (backdrop != null) {
                context.DrawImage(backdrop, bounds);
                context.DrawImage(image.Lit ?? image.Unlit, bounds);
            } else {
                context.DrawImage(image.Unlit, bounds);
                if (image.Lit != null) context.DrawImage(image.Lit, bounds);
            }
            context.DrawImage(shadow, bounds);
        }
        var result = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        Save(result, output, "lighting.png");
        File.WriteAllText(Path.Combine(output, "render.json"), JsonSerializer.Serialize(new {
            preset, sunAltitude = altitude, latitude, longitude, zoom, width = Width, height = Height,
            vectorBackdrop = recipe.VectorBase,
            sunDirection = new[] { geometry.Sun.X, geometry.Sun.Y, geometry.Sun.Z },
            photos = LunarLayerRecipe.Layers(recipe.Photos, LunarAtlasAssets.PhotoOptions, zoom)
                .Select(layer => new { file = layer.Asset.Cache, weight = layer.Weight, width = layer.Asset.Width }),
            terrain = LunarLayerRecipe.Layers(recipe.Terrain, LunarAtlasAssets.ElevationOptions, zoom)
                .Select(layer => new { file = layer.Asset.Cache, weight = layer.Weight, width = layer.Asset.Width }),
            terrainKm = terrain.Grid.SampleKm((float)(.5 + longitude / 360), (float)(.5 - latitude / 180)),
            wacAtCentre = wac?.SampleLayer(latitude, longitude, 0).Weight ?? 0,
            kaguyaAtCentre = regional?.SampleLayer(latitude, longitude, 0, 1).Weight ?? 0,
            archiveLayers = recipe.ArchiveLayers ?? [],
            regionalTransitions = new { wac = blend.Wac, kaguyaDetail = blend.KaguyaDetail, kaguyaLight = blend.KaguyaLuminosity }
        }));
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
        Save(Overlay(before), output, "registration-before.png");
        Save(Overlay(after), output, "registration-after.png");
        File.WriteAllText(Path.Combine(output, "registration.json"), JsonSerializer.Serialize(new {
            sector = Sector.Code, shift152 = recipe.Shift, fineShift = new[] { dx, dy },
            latitude = Latitude, longitude = Longitude
        }));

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
