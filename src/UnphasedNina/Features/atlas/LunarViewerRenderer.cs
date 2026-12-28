// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;
using Point = System.Windows.Point;

namespace Zakfo.Unphased.Features.atlas;

/// <summary>One desktop rendering session for an immutable Inventory revision.</summary>
internal sealed class LunarViewerRenderer {
    private sealed record Frame(
        string Action, string Staging, DateTimeOffset? Instant,
        double SiteLatitude = 0, double SiteLongitude = 0, double SiteElevation = 0,
        string Mode = "atlas", bool GlobePhoto = false, bool HorizonUp = true,
        double? Latitude = null, double? Longitude = null,
        double Zoom = 1, double PanX = 0, double PanY = 0, int Width = 768, int Height = 768, double DisplayScale = 1,
        bool Preview = false, bool UseGpu = true, bool Grid = false,
        bool NightLabels = false, bool InvertNight = true, bool Landings = true, bool NamedFeatures = true,
        bool Robbins = false, double OverlayDetail = .2, int LabelSize = 0, bool HighContrastLabels = false,
        double ShadowIntensity = .7, bool FullResolutionShadows = false,
        double Contrast = 1, double Brightness = 0, double Saturation = 1, double ColorPassthrough = 1,
        double LuminosityPassthrough = .35, double DetailPassthrough = .45, bool NightVision = false,
        string SurfaceColor = null, string MareColor = null, string OverlayColor = null,
        string GridColor = null, string BackgroundColor = null, bool PrintProof = false, int PrintBrighten = 0,
        bool PrintLabelOverride = false, double[] PrintCrop = null, string FrameId = null, string CacheId = null,
        string ShadowTicket = null);

    private readonly string cache;
    private readonly bool hasPhoto, hasElevation, hasRobbins, hasPolarPhoto, hasWacPhoto, recipeBacked;
    private readonly LunarRegionalPhoto regionalPhoto;
    private readonly LunarAtlasAssets.NasaAsset recipeElevation;
    private readonly TerrainStamp? tiledTerrain;
    private readonly record struct TerrainStamp(long Bytes, DateTime Written, long RecipeBytes, DateTime RecipeWritten);
    private readonly int? recipeLuminosity;
    private readonly double maxAtlasZoom, maxPhotoZoom;
    private LunarCraterCatalog robbins;
    private (DateTimeOffset Instant, Site Site, LunarAtlasGeometry Geometry)? previousGeometry;
    private (PhotoRequest Request, PhotoRaster Raster)? previousPhoto;
    private (ShadowRequest Request, ShadowRaster Raster)? previousShadow;
    private (double Zoom, LunarShadowRelief.GlobeShadowMask Mask)? previousGlobeShadow;

    private readonly record struct PhotoRequest(LunarProjection Projection, Rect Crop, int Width, int Height,
        double Zoom, bool Preview, bool NightVision, double Contrast, LunarPhotoTone.Grade? Grade, LunarPhotoBlend Blend,
        bool SlopeLighting, bool UseGpu, bool UseReliefGpu, LunarGpuPhoto.Availability PhotoDevice, string ReliefAdapter);
    private readonly record struct PhotoRaster(LunarAtlasRenderer.PhotoFrame Image, bool SlopeGpu,
        LunarGpuPhotoStatistics? GpuTiles, bool Reused = false);

    private readonly record struct ShadowRequest(LunarProjection Projection, Rect Crop, int Width, int Height,
        double Zoom, double FitDiameter, bool Preview, bool FullResolution, bool Photo, bool UseGpu, string ReliefAdapter,
        bool Hybrid);
    private sealed record HybridEvidence(string Api, string Adapter, int Slots, int CpuSamples);
    private readonly record struct ShadowRaster(BitmapSource Mask, Rect Crop, bool Gpu, ViewerStagePath Path = default) {
        internal HybridEvidence Hybrid { get; init; }
    }

    private LunarViewerRenderer(string cache) {
        this.cache = Path.GetFullPath(cache);
        if (!Directory.Exists(this.cache)) throw new DirectoryNotFoundException("The selected Atlas cache is unavailable.");
        LunarAtlasAssets.FolderPath = this.cache;
        var recipe = LunarLayerRecipe.Active;
        recipeBacked = recipe != null;
        recipeElevation = LunarGpuRelief.ViewerRecipeElevation(recipe);
        if (recipe?.Terrain is [{ File: "elevation-64.tiles", Start: 0, End: 0 }]
                && recipe.ArchiveLayers?.Any(LunarArchiveRasterSet.IsTerrain) != true
                && LunarAtlasAssets.SelectedPolar() == null)
            tiledTerrain = TerrainIdentity();
        hasPhoto = LunarAtlasAssets.HasPhotoCache;
        hasElevation = recipe != null ? recipe.Terrain.Length > 0 : LunarAtlasAssets.Selected(true) != null;
        hasRobbins = File.Exists(LunarAtlasAssets.RobbinsCachePath);
        hasPolarPhoto = LunarPolarPhoto.Enabled;
        hasWacPhoto = LunarWacPhoto.Enabled;
        regionalPhoto = LunarRegionalPhoto.Selected();
        recipeLuminosity = recipe?.Tone?.Luminance;
        maxAtlasZoom = LunarAtlasScene.ZoomCap(globe: false, photo: false);
        maxPhotoZoom = LunarAtlasScene.ZoomCap(globe: false, photo: true);
    }

    // The launcher attaches the same entry point from the plug-in assembly without loading the N.I.N.A. application.
    internal static (string Capabilities, Action<string, CancellationToken> Render) Open(string cache, Action<string> report) {
        LunarRasterDiagnostics.StandaloneReport = report;
        var viewer = new LunarViewerRenderer(cache);
        return (JsonSerializer.Serialize(new {
            viewer.hasPhoto, hasColour = LunarAtlasAssets.HasColourPhoto, viewer.hasElevation, viewer.hasRobbins, viewer.maxAtlasZoom, viewer.maxPhotoZoom,
            hasBlendSource = viewer.hasPolarPhoto || viewer.hasWacPhoto || viewer.regionalPhoto != null,
            hasKaguya = viewer.regionalPhoto?.IsKaguya == true, viewer.recipeLuminosity,
            shadowProtocol = viewer.tiledTerrain.HasValue ? 1 : 0,
            gpuTerrainSupported = viewer.recipeBacked ? viewer.recipeElevation != null : LunarAtlasAssets.Selected(true)?.Tiled == true
        }), viewer.Render);
    }

    private void Render(string json, CancellationToken token) {
        using var tileTrace = AtlasRasterTrace.Begin();
        var elapsed = Stopwatch.StartNew();
        var request = JsonSerializer.Deserialize<Frame>(json) ?? throw new InvalidDataException("A Viewer frame is required.");
        Validate(request);
        var staging = Path.GetFullPath(request.Staging);
        var relative = Path.GetRelativePath(cache, staging);
        if (relative == "." || (relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !Path.IsPathRooted(relative)))
            throw new InvalidDataException("Viewer frames must be written outside the selected cache.");

        var viewport = new ViewerViewport(request.Width, request.Height, request.DisplayScale, request.Zoom,
            request.PanX, request.PanY, request.Latitude, request.Longitude,
            request.PrintCrop is { } area ? new ViewerCrop(area[0], area[1], area[2], area[3]) : null);
        var contract = new ViewerRenderRequest(request.FrameId, "lunar", request.CacheId ?? Path.GetFileName(cache),
            request.Instant?.ToUniversalTime() ?? DateTimeOffset.UtcNow,
            new Site(request.SiteLatitude, request.SiteLongitude, request.SiteElevation), request.Mode, viewport,
            request.HorizonUp, request.Preview, request.UseGpu, request.FullResolutionShadows);
        var instant = contract.Instant;
        var site = contract.Site;
        var geometry = previousGeometry is { } known && known.Instant == instant && known.Site == site
            ? known.Geometry : LunarAtlasGeometry.Calculate(instant, site);
        previousGeometry = (instant, site, geometry);
        var observer = LunarGlobeView.FromObserver(geometry.Observer);
        bool globe = contract.Mode == "globe";
        bool photo = hasPhoto && (request.Mode == "photo" || (globe && request.GlobePhoto));
        string mode = request.Mode == "photo" && !photo ? "atlas" : request.Mode;
        var frame = new LunarProjection(geometry, contract.HorizonUp, globe
            ? new LunarGlobeView(viewport.Latitude ?? observer.Latitude, viewport.Longitude ?? observer.Longitude) : null);
        double maxZoom = globe ? LunarAtlasScene.ZoomCap(globe: true, photo: photo) : photo ? maxPhotoZoom : maxAtlasZoom;
        double zoom = Math.Min(viewport.Zoom, maxZoom);
        var bounds = new Rect(0, 0, viewport.Width, viewport.Height);
        double scale = viewport.Scale;
        var displaySize = new Size(bounds.Width / scale, bounds.Height / scale);
        double fitDiameter = LunarAtlasScene.FitDiameter(displaySize.Width, displaySize.Height);
        double radius = fitDiameter / 2 * zoom;
        var crop = new Rect(viewport.PanX - displaySize.Width / (2 * radius), viewport.PanY - displaySize.Height / (2 * radius),
            displaySize.Width / radius, displaySize.Height / radius);
        if (viewport.Crop is { } printCrop) {
            crop = LunarAtlasPrintSurface.ExpandBounds(new(printCrop.X, printCrop.Y, printCrop.Width, printCrop.Height), displaySize);
            radius = displaySize.Width / crop.Width;
        }

        bool photoGpuAllowed = request.UseGpu && photo && !request.PrintProof;
        var photoPath = ViewerRenderPolicy.Select(request.UseGpu, active: photo,
            eligible: !request.PrintProof && (recipeBacked ? zoom >= 2 : !globe && !request.Preview));
        bool usePhotoGpu = photoPath.TryGpu();
        bool reliefGpuAllowed = photoGpuAllowed && (!globe || request.FullResolutionShadows || zoom > 1.05)
            && hasElevation && request.ShadowIntensity > 0
            && (!recipeBacked || recipeElevation != null);
        var reliefPath = ViewerRenderPolicy.Select(request.UseGpu, active: photo,
            eligible: reliefGpuAllowed && (usePhotoGpu || globe) && !request.Preview);
        bool useReliefGpu = reliefPath.TryGpu();
        if (photoGpuAllowed && (recipeBacked || usePhotoGpu)) _ = LunarGpuPhoto.Warm(tileLimitMiB: 512);
        if (reliefGpuAllowed) LunarGpuRelief.Warm(recipeElevation);
        var photoDevice = usePhotoGpu ? LunarGpuPhoto.Readiness : default;
        string reliefAdapter = useReliefGpu ? LunarGpuRelief.Adapter : null;
        var grade = request.Brightness == 0 && request.Saturation == 1 ? (LunarPhotoTone.Grade?)null :
            new LunarPhotoTone.Grade(Math.Pow(2, request.Brightness), 1, request.Saturation);
        var (imagery, usedGpuSlopes, gpuTiles, reusedPhoto) = photo ? RenderPhoto(new(frame, crop, request.Width, request.Height, zoom,
            request.Preview, request.NightVision, request.Contrast, grade,
            LunarPhotoBlend.AtZoom(zoom, request.ColorPassthrough, request.LuminosityPassthrough, request.DetailPassthrough),
            (hasElevation || request.PrintProof) && request.ShadowIntensity > 0 && !request.Preview, usePhotoGpu, useReliefGpu,
            photoDevice, reliefAdapter), token) : default;
        double photoMs = elapsed.Elapsed.TotalMilliseconds;
        var shadowResult = default(ShadowRaster);
        if (request.ShadowIntensity > 0) {
            shadowResult = request.PrintProof
                ? new(LunarAtlasPrintSurface.RenderShadows(frame, crop, displaySize, scale, photo, request.FullResolutionShadows, token), crop, false)
                : RenderShadows(new(frame, crop, request.Width, request.Height, zoom, fitDiameter * scale, request.Preview,
                    request.FullResolutionShadows, photo, useReliefGpu, reliefAdapter,
                    photoGpuAllowed && globe && !request.Preview && tiledTerrain.HasValue &&
                    Guid.TryParseExact(request.ShadowTicket, "N", out _)), request, token);
        }
        var (shadow, shadowCrop, usedGpuShadow, _) = shadowResult;
        double shadowMs = elapsed.Elapsed.TotalMilliseconds - photoMs;

        var map = new LunarVectorMap();
        map.SetFrame(frame, atlas: !photo, request.NightVision, movingGlobe: request.Preview && globe);
        map.SetViewport(new Point(-crop.X * radius, -crop.Y * radius), radius);
        map.SetOverlays(request.Grid, request.ShadowIntensity, request.NightLabels,
            PlannerPalette.ParseHex(request.OverlayColor)?.Color ?? PlannerPalette.AtlasOverlayDefault.Color,
            PlannerPalette.ParseHex(request.GridColor)?.Color ?? PlannerPalette.AtlasGridDefault.Color,
            request.InvertNight, request.Landings, PlannerPalette.ParseHex(request.SurfaceColor),
            PlannerPalette.ParseHex(request.MareColor), request.NamedFeatures);
        map.SetLevels(request.OverlayDetail);
        map.SetLabelStyle(request.PrintLabelOverride ? Math.Max(3, request.LabelSize) : request.LabelSize,
            request.PrintLabelOverride || request.HighContrastLabels);
        if (shadow != null && !request.PrintProof) map.SetShadowDetail((shadowCrop, shadow));
        if (request.Robbins && hasRobbins && !request.Preview && zoom >= 2 && LunarVectorMap.CatalogueAtDetail(request.OverlayDetail)) {
            robbins ??= LunarCraterCatalog.Load(LunarAtlasAssets.RobbinsCachePath, token);
            map.SetCraterCatalog(robbins);
        }

        var background = PlannerPalette.ParseHex(request.BackgroundColor);
        var bitmap = request.PrintProof
            ? ComposePrintProof(request, map, imagery, shadow, crop, displaySize, background)
            : ComposeFrame(request, map, imagery, bounds, displaySize, photo, background);
        double composeEnd = elapsed.Elapsed.TotalMilliseconds;
        token.ThrowIfCancellationRequested();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var output = new FileStream(Path.Combine(staging, "frame.png"), FileMode.CreateNew, FileAccess.Write)) encoder.Save(output);
        double encodeMs = elapsed.Elapsed.TotalMilliseconds - composeEnd;

        var console = LunarAtlasScene.ConsoleReadouts(instant, site, geometry);
        var outcome = new ViewerRenderOutcome(contract, !photo ? null : imagery.UsedGpu ? "GPU" : "CPU",
            shadow == null ? null : usedGpuShadow ? "GPU" : "CPU",
            !photoGpuAllowed || imagery.UsedGpu ? null
                : !usePhotoGpu ? (recipeBacked ? "Full-disk composition" : globe ? "Globe photo" : "Motion preview")
                : photoDevice.Adapter == null ? "GPU unavailable or initializing"
                : gpuTiles?.RequestedTiles > gpuTiles?.MemoryLimitMiB ? "Viewport exceeds the GPU tile budget"
                : recipeBacked ? "Unsupported layer combination or viewport" : "Viewport rendered on CPU",
            elapsed.Elapsed.TotalMilliseconds);
        static object StageEvidence(ViewerStagePath path) => new { backend = path.Backend, reason = path.Reason };
        using var metadata = new FileStream(Path.Combine(staging, "frame.json"), FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(metadata, new {
            width = request.Width, height = request.Height, mode, photo, preview = request.Preview, zoom, maxZoom,
            printProof = request.PrintProof, printBrighten = request.PrintBrighten, printLabelOverride = request.PrintLabelOverride,
            backend = imagery.UsedGpu || usedGpuShadow || usedGpuSlopes ? "GPU" : "CPU",
            photoBackend = outcome.PhotoBackend, shadowBackend = outcome.ShadowBackend, compositionBackend = "CPU",
            shadowWidth = shadow?.PixelWidth, shadowHeight = shadow?.PixelHeight,
            slopeBackend = imagery.Lit == null ? null : usedGpuSlopes ? "GPU" : "CPU",
            adapter = imagery.UsedGpu ? LunarGpuPhoto.Adapter :
                shadowResult.Hybrid?.Adapter ?? (usedGpuShadow || usedGpuSlopes ? LunarGpuRelief.Adapter : null),
            terrainAdapter = usedGpuShadow || usedGpuSlopes ? LunarGpuRelief.Adapter : null,
            hybridShadow = shadowResult.Hybrid,
            photoFallback = outcome.Fallback,
            renderStages = new {
                requested = request.UseGpu ? "Automatic" : "CPU",
                imagery = StageEvidence(photoPath.Complete(imagery.UsedGpu, failure:
                    photoDevice.Adapter == null ? "adapter-unavailable" :
                    gpuTiles?.RequestedTiles > gpuTiles?.MemoryLimitMiB ? "budget-insufficient" : null)),
                relief = imagery.Lit == null ? StageEvidence(default) : StageEvidence(reliefPath.Complete(usedGpuSlopes)),
                shadows = StageEvidence(shadow == null ? default : request.PrintProof ||
                    request.UseGpu && shadowResult.Path is { Backend: "CPU", Reason: null }
                    ? ViewerRenderPolicy.Select(request.UseGpu, eligible: false) : shadowResult.Path)
            },
            photoMs, shadowMs, composeMs = composeEnd - photoMs - shadowMs, encodeMs, elapsedMs = outcome.ElapsedMs,
            tileSelection = tileTrace?.Snapshot(),
            gpuPhoto = gpuTiles is { } tiles ? new {
                reusedFrame = reusedPhoto,
                requestedTiles = tiles.RequestedTiles, uploadedTiles = reusedPhoto ? 0 : tiles.UploadedTiles,
                viewportHits = tiles.ViewportHits, historyHits = tiles.HistoryHits,
                uploadBytes = reusedPhoto ? 0 : tiles.UploadBytes, readbackBytes = reusedPhoto ? 0 : tiles.ReadbackBytes,
                tileBudgetBytes = (ulong)tiles.MemoryLimitMiB * LunarGpuPhotoTileCache.BytesPerTile,
                tileAllocatedBytes = (ulong)tiles.AllocatedMiB * LunarGpuPhotoTileCache.BytesPerTile,
                adapterUsageBytes = tiles.AdapterUsageBytes, adapterBudgetBytes = tiles.AdapterBudgetBytes,
                visibilityMs = reusedPhoto ? 0 : tiles.VisibilityMs, pageLoadMs = reusedPhoto ? 0 : tiles.PageLoadMs,
                drawMs = reusedPhoto ? 0 : tiles.DrawMs
            } : null,
            gpuTerrainBytes = LunarGpuRelief.ResidentTerrainBytes,
            crop = Rectangle(crop),
            projection = new { view = Vector(frame.ViewDirection), up = Vector(frame.Up), right = Vector(frame.Right),
                distanceKm = geometry.ObserverDistanceKm },
            console = new {
                ra = console.Ra, dec = console.Dec, alt = console.Alt, az = console.Az, phase = console.Phase,
                subsolarLatitude = Math.Asin(Math.Clamp(geometry.Sun.Z, -1, 1)) * 180 / Math.PI,
                subsolarLongitude = Math.Atan2(geometry.Sun.Y, geometry.Sun.X) * 180 / Math.PI
            },
            features = map.Targets.Select(hit => new { name = hit.Feature.Name, kind = hit.Feature.Kind,
                latitude = hit.Feature.Latitude, longitude = hit.Feature.Longitude, diameter = hit.Feature.Diameter,
                x = hit.Point.X * scale, y = hit.Point.Y * scale, label = hit.Label.IsEmpty ? null : Rectangle(hit.Label, scale) })
        });
    }

    private static BitmapSource ComposePrintProof(Frame request, LunarVectorMap map, LunarAtlasRenderer.PhotoFrame imagery,
        BitmapSource shadows, Rect crop, Size displaySize, Brush background) {
        var ground = LunarAtlasPrintSurface.Ground(map, crop, displaySize, request.DisplayScale, imagery.Unlit,
            imagery.Lit, imagery.VectorBase, request.ShadowIntensity, request.Width, request.Height);
        return LunarAtlasPrintSurface.Compose(map, ground, shadows, displaySize, request.DisplayScale,
            request.ShadowIntensity, request.PrintBrighten / 100d, background, request.Width, request.Height);
    }

    private static BitmapSource ComposeFrame(Frame request, LunarVectorMap map, LunarAtlasRenderer.PhotoFrame imagery,
        Rect bounds, Size displaySize, bool photo, Brush background) {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen()) {
            if (background != null) drawing.DrawRectangle(background, null, bounds);
            var displayTransform = new ScaleTransform(request.DisplayScale, request.DisplayScale);
            if (photo) {
                if (imagery.VectorBase) {
                    drawing.PushTransform(displayTransform);
                    drawing.DrawDrawing(map.CaptureBackdrop());
                    drawing.Pop();
                }
                if (imagery.Unlit != null) drawing.DrawImage(imagery.Unlit, bounds);
                if (imagery.Lit != null) {
                    drawing.PushOpacity(request.ShadowIntensity);
                    drawing.DrawImage(imagery.Lit, bounds);
                    drawing.Pop();
                }
            }
            drawing.PushTransform(displayTransform);
            map.DrawFrame(drawing, displaySize);
            drawing.Pop();
        }
        var bitmap = new RenderTargetBitmap(request.Width, request.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    // A memory-limited CPU frame stays reusable until there is room for the original
    // request. No tile discovery ran if the device had no available memory at all.
    internal static bool RetryPhotoBudget(LunarGpuPhotoStatistics? tiles, int availableMiB) {
        if (tiles is not { } last) return false;
        int required = Math.Max(2, last.RequestedTiles);
        return last.MemoryLimitMiB < required && availableMiB >= required;
    }

    private PhotoRaster RenderPhoto(PhotoRequest request, CancellationToken token) {
        if (previousPhoto is { } known && known.Request == request &&
            (!request.UseGpu || known.Raster.Image.UsedGpu ||
                !RetryPhotoBudget(known.Raster.GpuTiles, LunarGpuPhoto.AvailableMemoryMiB)))
            return known.Raster with { Reused = true };
        long previousGpuSlopes = LunarGpuRelief.CompletedRenders.Slopes;
        long previousGpuPhotos = LunarGpuPhoto.AttemptedFrames;
        var image = LunarAtlasScene.RenderPhoto(request.Projection, request.Crop, request.Width, request.Height, token,
            request.NightVision, hasPolarPhoto, regionalPhoto, request.Contrast, request.Blend,
            detail: !request.Preview || request.Zoom > 1, useWacPhoto: hasWacPhoto,
            slopeLighting: request.SlopeLighting, gpuPhoto: request.UseGpu, gpuRelief: request.UseReliefGpu,
            recipeZoom: request.Zoom, displayGrade: request.Grade, allowViewerRecipeGpu: recipeBacked && request.UseGpu,
            viewerRecipeElevation: recipeElevation);
        var result = new PhotoRaster(image, LunarGpuRelief.CompletedRenders.Slopes > previousGpuSlopes,
            LunarGpuPhoto.AttemptedFrames > previousGpuPhotos ? LunarGpuPhoto.LastFrame : null);
        if (!request.UseReliefGpu || request.ReliefAdapter == LunarGpuRelief.Adapter)
            previousPhoto = (request, result);
        return result;
    }

    private ShadowRaster RenderShadows(ShadowRequest request, Frame scene, CancellationToken token) {
        var frame = request.Projection;
        var viewport = new ViewerShadowRaster(
            new ViewerCrop(request.Crop.X, request.Crop.Y, request.Crop.Width, request.Crop.Height),
            request.Width, request.Height);
        var plan = ViewerShadowStages.Plan(new(request.FitDiameter, request.Zoom, viewport,
            Globe: frame.IsGlobe, Moving: request.Preview, FullResolution: request.FullResolution, HasTerrain: hasElevation));
        if (plan.Stage == ViewerShadowStage.Skip) return default;
        bool overview = plan.Stage == ViewerShadowStage.Overview;
        if (overview) {
            var raster = plan.Raster.Value;
            request = request with { Crop = LunarAtlasScene.FullDisc, Width = raster.Width, Height = raster.Height, FitDiameter = 0,
                FullResolution = false, Photo = !frame.IsGlobe && request.Photo, UseGpu = false, ReliefAdapter = null, Hybrid = false };
        }
        if (previousShadow is { } known && known.Request == request &&
                (!request.Hybrid || TerrainIdentity() == tiledTerrain)) return known.Raster;
        var result = overview ? ShadowOverview(request, token) with {
            Path = ViewerRenderPolicy.Select(request.UseGpu, eligible: false)
        } : ShadowDetail(request, scene, token);
        // A temporary device/budget failure must not pin this view to the CPU.
        if (result.Gpu || result.Path.Reason == "workload-ineligible" ||
            (!request.Hybrid && (!request.UseGpu || request.ReliefAdapter == LunarGpuRelief.Adapter)))
            previousShadow = (request, result);
        return result;
    }

    private ShadowRaster ShadowOverview(ShadowRequest request, CancellationToken token) {
        var frame = request.Projection;
        BitmapSource bitmap;
        if (request.Preview && frame.IsGlobe) {
            bitmap = LunarAtlasScene.RotatingGlobeShadow(frame,
                previousGlobeShadow is { } previous && previous.Zoom == request.Zoom ? previous.Mask : null, token, request.Zoom);
        } else if (request.Preview || !hasElevation) {
            bitmap = LunarShadowRelief.Render(frame, LunarAtlasScene.FullDisc, request.Width, request.Height, token,
                includeTerrain: false, recipeZoom: request.Zoom);
        } else {
            bitmap = LunarAtlasScene.ShadowOverview(frame, request.Width, !request.Photo, request.Zoom, token);
            if (frame.IsGlobe) previousGlobeShadow = (request.Zoom, new(frame, bitmap));
        }
        return new(bitmap, LunarAtlasScene.FullDisc, false);
    }

    private TerrainStamp? TerrainIdentity() {
        try {
            var tiles = new FileInfo(Path.Combine(cache, "elevation-64.tiles"));
            var policy = new FileInfo(Path.Combine(cache, LunarLayerRecipe.FileName));
            if (tiles.Exists && policy.Exists)
                return new TerrainStamp(tiles.Length, tiles.LastWriteTimeUtc, policy.Length, policy.LastWriteTimeUtc);
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return null;
    }

    // The standalone launcher owns stdin and serializes frames. Only a client that
    // negotiated shadowProtocol 1 supplies a ticket. Never accept a path over the pipe.
    private ShadowRaster HybridShadow(ShadowRequest request, Frame scene, Rect bounds, int width, int height,
            CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (TerrainIdentity() != tiledTerrain) throw new InvalidDataException("Stale terrain.");
        var projection = request.Projection;
        var geometry = projection.Geometry;
        Console.WriteLine("@atlas-viewer " + JsonSerializer.Serialize(new {
            status = "shadow-mask", version = 1, ticket = scene.ShadowTicket, frame = scene.FrameId, cache = scene.CacheId,
            width, height, crop = Rectangle(bounds),
            projection = new { view = Vector(projection.ViewDirection), up = Vector(projection.Up),
                right = Vector(projection.Right), distanceKm = geometry.ObserverDistanceKm },
            console = new {
                subsolarLatitude = Math.Asin(Math.Clamp(geometry.Sun.Z, -1, 1)) * 180 / Math.PI,
                subsolarLongitude = Math.Atan2(geometry.Sun.Y, geometry.Sun.X) * 180 / Math.PI
            }
        }));
        string line = Console.In.ReadLine();
        token.ThrowIfCancellationRequested();
        int count = checked(width * height);
        if (line == null || line.Length > 4 * ((count + 2) / 3) + 65536)
            throw new InvalidDataException("Invalid shadow response size.");
        using var response = JsonDocument.Parse(line);
        var body = response.RootElement;
        if (body.GetProperty("ticket").GetString() != scene.ShadowTicket)
            throw new InvalidDataException("Wrong shadow ticket.");
        if (body.TryGetProperty("failure", out var failure)) {
            string reason = failure.GetString() switch {
                "MemoryError" => "budget-insufficient",
                "Unavailable" or "ImportError" or "ModuleNotFoundError" => "adapter-unavailable",
                "TimeoutError" => "hybrid-timeout",
                "stale-request" => "stale-request",
                _ => "hybrid-failed"
            };
            return new(null, bounds, false, new ViewerStagePath("CPU", reason));
        }
        var alpha = body.GetProperty("alpha").GetBytesFromBase64();
        var indices = body.GetProperty("repair");
        if (alpha.Length != count || !LunarTerrainPolicy.AcceptCorrections(indices.GetArrayLength(), count))
            throw new InvalidDataException("Invalid shadow plane.");
        var repair = new int[indices.GetArrayLength()];
        for (int i = 0; i < repair.Length; i++) {
            int index = indices[i].GetInt32();
            if (index < 0 || index >= count || (i > 0 && index <= repair[i - 1]))
                throw new InvalidDataException("Invalid shadow index.");
            repair[i] = index;
        }
        var evidence = new HybridEvidence(body.GetProperty("api").GetString(), body.GetProperty("adapter").GetString(),
            body.GetProperty("slots").GetInt32(), repair.Length);
        if (TerrainIdentity() != tiledTerrain) throw new InvalidDataException("Terrain changed during dispatch.");
        var mask = LunarShadowRelief.Render(projection, bounds, width, height, token, refineEdges: true,
            includeSlope: false, grazingSunlight: true, daySideDetail: true, recipeZoom: request.Zoom,
            suppliedAlpha: alpha, repair: repair);
        if (TerrainIdentity() != tiledTerrain) throw new InvalidDataException("Terrain changed during correction.");
        return new ShadowRaster(mask, bounds, true, new ViewerStagePath("GPU", null)) { Hybrid = evidence };
    }

    private ShadowRaster ShadowDetail(ShadowRequest request, Frame scene, CancellationToken token) {
        var raster = AtlasRenderCoordinator.ShadowCrop(request.Crop, request.Width, request.Height, request.FullResolution);
        bool eligible = !(raster.Width is <= 0 or > 8192 || raster.Height is <= 0 or > 8192 ||
                (long)raster.Width * raster.Height > 1024 * 1024 ||
                Math.Min(raster.Bounds.Width / raster.Width, raster.Bounds.Height / raster.Height)
                    >= Math.Tau / LunarAtlasAssets.ElevationWidth);
        var path = ViewerRenderPolicy.Select(request.UseGpu || request.Hybrid, eligible: !request.Hybrid || eligible);
        if (request.Hybrid && path.TryGpu()) {
            try {
                var result = HybridShadow(request, scene, raster.Bounds, raster.Width, raster.Height, token);
                if (result.Gpu) return result;
                path = result.Path;
            } catch (Exception error) when (error is not OperationCanceledException) {
                path = path.Complete(false, failure: "hybrid-" + error.GetType().Name);
            }
        } else if (path.TryGpu() && LunarGpuRelief.TryRender(request.Projection, raster.Bounds, raster.Width, raster.Height, token,
                recipeElevation) is { } accelerated)
            return new(accelerated, raster.Bounds, true, path);
        token.ThrowIfCancellationRequested();
        var cpu = LunarShadowRelief.Render(request.Projection, raster.Bounds, raster.Width, raster.Height, token,
            refineEdges: hasElevation, includeSlope: !request.Photo, grazingSunlight: hasElevation,
            daySideDetail: true, includeTerrain: hasElevation, recipeZoom: request.Zoom);
        return new(cpu, raster.Bounds, false, path.Complete(false));
    }

    private static double[] Rectangle(Rect bounds, double scale = 1) =>
        [bounds.X * scale, bounds.Y * scale, bounds.Width * scale, bounds.Height * scale];
    private static float[] Vector(Vector3 vector) => [vector.X, vector.Y, vector.Z];

    private static void Validate(Frame request) {
        if (request.Action != "render-viewer" || string.IsNullOrEmpty(request.Staging) ||
            request.Mode is not ("atlas" or "photo" or "globe") ||
            request.Width is < 32 or > 4096 || request.Height is < 32 or > 4096 || request.Width * request.Height > 9_000_000 ||
            !Within(request.DisplayScale, .01, 8) || Math.Min(request.Width, request.Height) <= 16 * request.DisplayScale ||
            !Within(request.Latitude ?? 0, -90, 90) || !Within(request.Longitude ?? 0, -180, 180) ||
            !Within(request.SiteLatitude, -90, 90) || !Within(request.SiteLongitude, -180, 180) ||
            !Within(request.SiteElevation, -12000, 12000) || !Within(request.Zoom, .5, 192) ||
            !Within(request.PanX, -4, 4) || !Within(request.PanY, -4, 4) ||
            !Within(request.Contrast, .5, 1.5) || !Within(request.Brightness, -1, 1) ||
            !Within(request.Saturation, 0, 2) || !Within(request.ShadowIntensity, 0, 1) ||
            !Within(request.OverlayDetail, 0, 1) || request.LabelSize is < 0 or > 7 ||
            !Within(request.ColorPassthrough, 0, 1) || !Within(request.LuminosityPassthrough, 0, 1) ||
            !Within(request.DetailPassthrough, 0, 1) || request.PrintBrighten is not (0 or 12 or 25) ||
            (request.PrintProof && request.Preview) ||
            (!request.PrintProof && (request.PrintBrighten != 0 || request.PrintLabelOverride || request.PrintCrop != null)) ||
            (request.PrintCrop != null && (request.PrintCrop is not [var x, var y, var width, var height] ||
                !Within(x, -1024, 1024) || !Within(y, -1024, 1024) ||
                !Within(width, .001, 1024) || !Within(height, .001, 1024))))
            throw new InvalidDataException("Viewer scene settings are outside the supported range.");

        static bool Within(double value, double minimum, double maximum) => value >= minimum && value <= maximum;
    }
}
