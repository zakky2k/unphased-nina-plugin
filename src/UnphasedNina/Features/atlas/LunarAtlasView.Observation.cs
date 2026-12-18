// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    private DockObserver observer;
    private void AttachObserver() {
        observer?.Dispose();
        cameraToken = timeToken = 0;
        observedGlobe = null;
        observedTime = default;
        observer = IsLoaded && DataContext is PlannerDockableVM panel ? DockObserver.Arm(panel) : null;
        previousUtc = currentUtc = null;
        SelectEvidence();
    }

    private DateTimeOffset? previousUtc, currentUtc;
    private void SelectEvidence() {
        observer?.Evidence?.Select(observer.Cache, LunarAtlasAssets.FolderPath, MarsFolder);
    }

    private void RecordEvidence(DockEvidence evidence, DockAction action) {
        try {
            var dpi = VisualTreeHelper.GetDpi(Viewport);
            var settings = dock.AtlasSettings;
            var view = displayed;
            bool matched = settings.EffectiveAtlasSite() is { Lat: 50.0755, Lon: 14.4378, Elev: 0 };
            double? copernicusX = null, copernicusY = null;
            double radius = FitDiameter * dock.AtlasZoom / 2;
            if (matched && !mars && projection is { } camera &&
                camera.TryProject(LunarProjection.Direction(9.62, -20.08), out var target)) {
                copernicusX = (pan.X + target.X * radius) * dpi.DpiScaleX;
                copernicusY = (pan.Y + target.Y * radius) * dpi.DpiScaleY;
            }
            evidence.Record(action.Id, action.LastFrame, observer.Cache, mars,
                mars ? MarsFolder : LunarAtlasAssets.FolderPath, new {
                    utc = matched ? currentUtc : null, previous = matched ? previousUtc : null,
                    presentation = System.Windows.PresentationSource.FromVisual(Viewport)?.CompositionTarget
                        is System.Windows.Interop.HwndTarget surface ? surface.RenderMode.ToString() : "unknown",
                    publicSite = matched, scale = new[] { dpi.DpiScaleX, dpi.DpiScaleY },
                    content = new[] { Viewport.ActualWidth, Viewport.ActualHeight },
                    dockPx = new[] { Math.Round(ActualWidth * dpi.DpiScaleX), Math.Round(ActualHeight * dpi.DpiScaleY) },
                    radius, copernicusX, copernicusY, pan = new[] { pan.X, pan.Y },
                    latitude = globe?.Latitude, longitude = globe?.Longitude,
                    maxZoom = dock.BoundAtlasZoom(double.MaxValue), contrast = ImageContrast.Value,
                    nightVision = settings.Scheme == ChartScheme.Night, grid = settings.AtlasGrid,
                    landings = settings.AtlasLandings, overlayDetail = FeatureDetail.Value,
                    labelSize = settings.AtlasLabelSize, nightLabels = settings.AtlasNightLabels,
                    highContrastLabels = settings.AtlasHighContrastLabels, shadowIntensity = ShadowLevel.Value,
                    polar = view?.PolarPhoto, wac = view?.WacPhoto, regional = mars ? selectedRegion != null : view?.RegionalPhoto != null,
                    marsId = mars ? marsCacheId : null
                });
        } catch (Exception) { evidence.Lost(); }
    }

    private void CaptureSettled(DockAction action, DockEvidence evidence) {
        int frame = action.LastFrame;
        bool Fresh() => IsVisible && Viewport.IsVisible && dock?.Observation?.Current == action &&
            action.LastFrame == frame && action.Scene == Scene() &&
            dock.AtlasSettings.EffectiveAtlasSite() is { Lat: 50.0755, Lon: 14.4378, Elev: 0 };
        Dispatcher.InvokeAsync(() => {
            try {
                var scene = action.Scene;
                if (!Fresh() || (long)scene.Width * scene.Height > 16777216) return;
                var dpi = VisualTreeHelper.GetDpi(Viewport);
                var bitmap = new RenderTargetBitmap(scene.Width, scene.Height,
                    dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                // Render the content in its own coordinate system, excluding the parent layout offset.
                var bounds = new System.Windows.Rect(0, 0, Viewport.ActualWidth, Viewport.ActualHeight);
                var source = bounds;
                source.Offset(VisualTreeHelper.GetOffset(Viewport));
                var visual = new DrawingVisual();
                using (var draw = visual.RenderOpen()) {
                    var brush = new VisualBrush(Viewport) {
                        ViewboxUnits = BrushMappingMode.Absolute, Viewbox = source,
                        Stretch = Stretch.Fill, AutoLayoutContent = false
                    };
                    draw.DrawRectangle(brush, null, bounds);
                }
                bitmap.Render(visual);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var buffer = new MemoryStream();
                encoder.Save(buffer);
                if (Fresh() && buffer.Length <= 12 << 20) evidence.SaveImage(frame, buffer.ToArray());
            } catch (Exception) { /* Leave unconfirmed images absent. */ }
        }, DispatcherPriority.ApplicationIdle);
    }

    private DateTimeOffset observedTime;
    private int timeToken, cameraToken;
    private LunarGlobeView? observedGlobe;
    private DockScene Scene() {
        var dpi = VisualTreeHelper.GetDpi(Viewport);
        var settings = dock.AtlasSettings;
        var utc = dock.AtlasInstant;
        // Exact camera comparison stays inside the view. Export only a per-dock change counter.
        if (observedGlobe != globe) {
            observedGlobe = globe;
            cameraToken++;
        }
        if (utc != observedTime) {
            observedTime = utc;
            timeToken++;
        }
        // Only the published fixture instants are exportable. Arbitrary observing times stay private.
        bool reference = settings.EffectiveAtlasSite() is { Lat: 50.0755, Lon: 14.4378, Elev: 0 }
            && utc.Date == new DateTime(2026, 1, 28) && utc.Hour == 8
            && (utc.Minute == 0 && utc.Second is 0 or 20 || utc.Minute == 2 && utc.Second == 0)
            && utc.Ticks % TimeSpan.TicksPerSecond == 0;
        return new(mars ? "Mars" : "Lunar", globe.HasValue ? IsPhoto ? "globe-photo" : "globe-map"
            : mars || IsPhoto ? "photo" : "map", (int)Math.Round(Viewport.ActualWidth * dpi.DpiScaleX),
            (int)Math.Round(Viewport.ActualHeight * dpi.DpiScaleY), dock.AtlasZoom, settings.AtlasGpuPhoto,
            settings.AtlasGpuRelief, observer.Cache, reference ? utc : null, timeToken,
            dock.AtlasFullShadowResolution, horizonUp, ShadowLevel.Value > 0, !mars && LunarLayerRecipe.Active != null,
            cameraToken);
    }

    private DockRequest Observe(string lane, bool primary = false) {
        var monitor = dock?.Observation;
        if (monitor == null || !IsVisible || !dock.IsAtlasActive) return null;
        var action = monitor.Current is { Done: false } open ? open : monitor.Begin("redraw");
        if (monitor.Evidence != null && primary) {
            DateTimeOffset? next = dock.AtlasSettings.EffectiveAtlasSite() is { Lat: 50.0755, Lon: 14.4378, Elev: 0 }
                ? dock.AtlasInstant.ToUniversalTime() : null;
            if (next != currentUtc) {
                previousUtc = next == null ? null : currentUtc;
                currentUtc = next;
            }
        }
        action.Bind(Scene());
        return action.Request(lane, primary || action.BaseRequest == 0);
    }

    private void Applied(DockRequest job, DockStages stages, string source) {
        if (job == null || dock?.Observation is not { } monitor) return;
        var actual = Scene();
        if (actual.Width <= 0 || actual.Height <= 0) {
            job.Mark("no-viewport");
            return;
        }
        if (job.Action == monitor.Current) job.Action.Bind(actual);
        if (actual.Recipe && !mars) {
            DockStage Policy(DockStage stage, bool requested) =>
                requested && stage.Path == "CPU" ? stage with { Reason = "recipe-cpu" } : stage;
            stages = stages with {
                Photo = Policy(stages.Photo, actual.PhotoGpu),
                Shadow = Policy(stages.Shadow, actual.ReliefGpu),
                Slope = Policy(stages.Slope, actual.ReliefGpu)
            };
        }
        int before = job.Action.LastFrame;
        monitor.Applied(this, job, stages, source);
        if (monitor.Evidence is { } evidence && job.Action == monitor.Current && job.Action.LastFrame > before)
            RecordEvidence(evidence, job.Action);
    }

    private void Reused(string lane, bool primary = false) {
        if (dock?.Observation == null || displayed is not { } view || view.Instant != dock.AtlasInstant ||
            view.Globe != globe || view.Photo != IsPhoto || mars || view.Preview || projection == null ||
            view.Site != dock.AtlasSettings.EffectiveAtlasSite()) return;
        if (Observe(lane, primary) is { } job) {
            job.Mark("reuse");
            Applied(job, new(lane == "shadow-history" || !IsPhoto ? DockStage.NA : DockStage.Reuse,
                lane == "photo-history" || ShadowLevel.Value == 0 || Map.ShadowMask == null ? DockStage.NA : DockStage.Reuse,
                lane == "shadow-history" || !IsPhoto || SlopeSurface.Source == null ? DockStage.NA : DockStage.Reuse), "reuse");
        }
    }

    private void CheckSettle() {
        if (dock?.Observation?.Current is not { Done: false, LastFrame: > 0 } action || !IsVisible ||
            !dock.IsAtlasActive || changingCache || switchingBody || pending != null || resizeTimer.IsEnabled ||
            displayed is not { Preview: false } view || view.Instant != dock.AtlasInstant || view.Globe != globe ||
            projection == null || Status.Text.Length != 0 || action.Scene != Scene() ||
            action.Scene.Width <= 0 || action.Scene.Height <= 0) return;
        if (mars) {
            if (Detail.Source == null || detailPlacement?.Zoom != dock.AtlasZoom) return;
        } else if (imagePending != null || contrastTimer.IsEnabled || passthroughTimer.IsEnabled ||
            (IsPhoto ? !IsPhotoViewportSettled : reliefTimer.IsEnabled || shadowPending != null || NeededShadow().HasValue))
            return;
        action.Settle();
        if (observer?.Evidence is { Images: true } evidence) CaptureSettled(action, evidence);
    }

    internal static DockStages MoonStages(LunarAtlasRenderer.PhotoFrame photo, bool attempted, DockStage shadow) =>
        new(photo.Unlit == null ? DockStage.NA : DockStage.Compute(photo.UsedGpu, attempted,
                "photo-frame", "gpu-detail-no-frame"), shadow,
            photo.Lit == null ? DockStage.NA : DockStage.Compute(photo.GpuSlopes, photo.TriedSlopes,
                "lighting-gains", "gpu-no-gains"));

    internal static DockStages MarsStages(MarsRenderer.Frame image, bool gpu) {
        DockStage Region(int bit, bool usedGpu) => (image.TerrainUsed & bit) == 0 ? DockStage.NA :
            DockStage.Compute(usedGpu, gpu, "mars-mask-sample", image.ShadowPath.Reason ?? "gpu-mask-unavailable");
        var global = Region(1, image.GlobalGpu);
        var local = Region(2, image.RegionalGpu);
        var shadow = global == DockStage.NA ? local : local == DockStage.NA || global == local ? global :
            new DockStage("mixed", "mars-mask-sample");
        return new(new("CPU", "mars-raster"), shadow, image.TerrainUsed == 0 ? DockStage.NA :
            new("CPU", "terrain-incidence"), global, local);
    }
}
