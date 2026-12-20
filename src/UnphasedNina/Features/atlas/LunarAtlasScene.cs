// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Windows;
using System.Windows.Media.Imaging;
using CosineKitty;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

internal static class LunarAtlasScene {
    internal const int ReliefSize = ViewerShadowStages.ReliefSize, MaxReliefSize = ViewerShadowStages.MaxReliefSize;
    internal const int GlobeShadowPreviewSize = ViewerShadowStages.GlobePreviewSize, GlobeShadowSize = ViewerShadowStages.GlobeSize;
    internal static readonly Rect FullDisc = new(-1, -1, 2, 2);

    internal static double FitDiameter(double width, double height) => Math.Max(0, Math.Min(width, height) - 16);

    internal static bool SharesShadowProjection(LunarProjection a, LunarProjection b) =>
        a.IsGlobe == b.IsGlobe && a.ViewDirection == b.ViewDirection && a.Up == b.Up
        && a.Geometry.ObserverDistanceKm == b.Geometry.ObserverDistanceKm && a.Geometry.Sun == b.Geometry.Sun;

    internal static BitmapSource ShadowOverview(LunarProjection frame, int size, bool includeSlope, double zoom,
        CancellationToken token) => frame.IsGlobe
            ? LunarShadowRelief.RenderGlobe(frame, FullDisc, size, size, token, recipeZoom: zoom)
            : LunarShadowRelief.Render(frame, size, token, includeSlope: includeSlope, grazingSunlight: true,
                daySideDetail: true, recipeZoom: zoom);

    internal static BitmapSource RotatingGlobeShadow(LunarProjection frame, LunarShadowRelief.GlobeShadowMask previous,
        CancellationToken token, double zoom = 1) {
        if (previous != null && SharesShadowProjection(previous.Projection, frame)) return previous.Bitmap;
        int size = previous?.Projection.Geometry.Sun == frame.Geometry.Sun ? GlobeShadowSize : GlobeShadowPreviewSize;
        return LunarShadowRelief.RenderGlobe(frame, FullDisc, size, size, token, preview: true, previous: previous, recipeZoom: zoom);
    }

    internal static double ZoomCap(bool globe, bool photo) {
        if (globe) return photo ? 24 : 12;
        if (photo && (LunarRegionalPhoto.Selected() != null || LunarWacPhoto.Enabled)) return 192;

        double factor = 1;
        if (LunarAtlasAssets.Selected(true) is { Tiled: true } elevation)
            factor = Math.Max(factor, elevation.Width / (double)LunarAtlasAssets.ElevationWidth);
        if (LunarAtlasAssets.Selected(false) is { } image)
            factor = Math.Max(factor, image.Width / 8192d);
        if (LunarLayerRecipe.Active is { } recipe) {
            foreach (var asset in LunarAtlasAssets.PhotoOptions.Where(asset => recipe.Photos.Any(layer => layer.File == asset.Cache)))
                factor = Math.Max(factor, asset.Width / 8192d);
            foreach (var asset in LunarAtlasAssets.ElevationOptions.Where(asset => asset.Tiled &&
                recipe.Terrain.Any(layer => layer.File == asset.Cache)))
                factor = Math.Max(factor, asset.Width / (double)LunarAtlasAssets.ElevationWidth);
        }
        return photo && LunarPolarPhoto.Enabled ? 48 : 12 * Math.Min(4, factor);
    }

    internal static LunarAtlasRenderer.PhotoFrame RenderPhoto(LunarProjection frame, Rect bounds,
        int width, int height, CancellationToken token, bool nightVision, bool usePolarPhoto,
        LunarRegionalPhoto regionalPhoto, double contrast, LunarPhotoBlend blend, bool detail = false,
        bool useWacPhoto = false, bool slopeLighting = true, bool gpuRelief = false, bool gpuPhoto = false,
        float detailFloor = 0, bool requireGpuPhoto = false, double recipeZoom = 1, LunarPhotoTone.Grade? displayGrade = null,
        bool allowViewerRecipeGpu = false, LunarAtlasAssets.NasaAsset viewerRecipeElevation = null) {
        bool includeDetail = frame.MayContainSunAbove(bounds, detailFloor);
        bool wacActive = includeDetail && blend.Wac > 0;
        using var polar = wacActive && usePolarPhoto ? LunarPolarPhoto.TryOpenInstalled() : null;
        bool regionalActive = regionalPhoto?.IsKaguya == true ? includeDetail && blend.UsesKaguya : wacActive;
        using var regional = regionalActive ? regionalPhoto?.OpenLayer(detail) : null;
        using var wac = wacActive && useWacPhoto ? LunarWacPhoto.OpenInstalled() : null;
        if (frame.IsGlobe || !slopeLighting || !includeDetail)
            return LunarAtlasRenderer.RenderPhoto(frame, bounds, width, height, token, nightVision, null, null,
                detail: detail && includeDetail, contrast: contrast, polarPhoto: polar, regionalPhoto: regional,
                wacPhoto: wac, daySideDetail: !frame.IsGlobe && includeDetail, gpuPhoto: gpuPhoto, blend: blend,
                detailFloor: detailFloor, requireGpuPhoto: requireGpuPhoto, recipeZoom: recipeZoom, displayGrade: displayGrade,
                allowGlobeGpu: allowViewerRecipeGpu, allowViewerRecipeGpu: allowViewerRecipeGpu);
        return LunarAtlasRenderer.RenderWithSlopeLighting(frame, bounds, width, height, token, nightVision,
            detail: detail, contrast: contrast, polarPhoto: polar, regionalPhoto: regional, wacPhoto: wac,
            daySideDetail: true, gpuRelief: gpuRelief, gpuPhoto: gpuPhoto, blend: blend,
            detailFloor: detailFloor, requireGpuPhoto: requireGpuPhoto, recipeZoom: recipeZoom, displayGrade: displayGrade,
            allowViewerRecipeGpu: allowViewerRecipeGpu, viewerRecipeElevation: viewerRecipeElevation);
    }

    internal static (string Ra, string Dec, string Alt, string Az, string Phase) ConsoleReadouts(
        DateTimeOffset instant, Site site, LunarAtlasGeometry geometry, Body body = Body.Moon,
        Func<double, double> horizonAt = null, double? centreLongitude = null) {
        var at = new AstroTime(instant.UtcDateTime);
        var observer = new Observer(site.Lat, site.Lon, site.Elev);
        var equator = Astronomy.Equator(body, at, observer, EquatorEpoch.OfDate, Aberration.Corrected);
        var horizon = Astronomy.Horizon(at, observer, equator.ra, equator.dec, Refraction.None);
        string planetPhase = null;
        if (body is Body.Mercury or Body.Venus or Body.Saturn or Body.Jupiter or Body.Uranus or Body.Neptune) {
            string visibility = horizon.altitude > (horizonAt?.Invoke(horizon.azimuth) ?? 0) ? "Above" : "Below";
            planetPhase = FormattableString.Invariant($"{geometry.IlluminatedFraction:P1} lit · {visibility} horizon");
        }
        if (body == Body.Mars) {
            double solarLongitude = Math.Atan2(geometry.Sun.Y, geometry.Sun.X) * 180 / Math.PI;
            double longitude = centreLongitude ?? Math.Atan2(geometry.Observer.Y, geometry.Observer.X) * 180 / Math.PI;
            double hours = (36 + (longitude - solarLongitude) / 15) % 24;
            string visibility = horizon.altitude > (horizonAt?.Invoke(horizon.azimuth) ?? 0) ? "Above" : "Below";
            planetPhase = FormattableString.Invariant($"{geometry.IlluminatedFraction:P1} lit · {visibility} horizon\nMSD {MarsDay(at):F3} · {TimeSpan.FromHours(hours):hh\\:mm} local solar");
        }
        int ra = (int)Math.Round(equator.ra * 3600) % 86400;
        int dec = (int)Math.Round(Math.Abs(equator.dec) * 3600);
        return (
            string.Create(CultureInfo.InvariantCulture, $"{ra / 3600:00}h {ra / 60 % 60:00}m {ra % 60:00}s"),
            string.Create(CultureInfo.InvariantCulture,
                $"{(equator.dec < 0 ? "−" : "+")}{dec / 3600:00}° {dec / 60 % 60:00}′ {dec % 60:00}″"),
            string.Create(CultureInfo.InvariantCulture, $"{horizon.altitude:0.0}°"),
            string.Create(CultureInfo.InvariantCulture, $"{horizon.azimuth:0.0}°"),
            planetPhase ?? string.Create(CultureInfo.InvariantCulture,
                $"{geometry.IlluminatedFraction:P1} lit · {geometry.PhaseName}\n" +
                $"{geometry.PhaseAgeDays:0.0} d old · {geometry.ObserverDistanceKm:N0} km · ⌀ {geometry.AngularDiameterArcMinutes:0.0}′"));
    }

    internal const double SolDays = 1.0274912517;
    internal static double MarsDay(AstroTime instant) => (instant.tt - 4.5) / SolDays + 44796 - .0009626;
}
