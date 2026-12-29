// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NINA.Core.Utility;
using NINA.Profile.Interfaces;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using UserControl = System.Windows.Controls.UserControl;

namespace Zakfo.Unphased.Features.atlas {
    public partial class LunarAtlasView : UserControl {
        // The shipped starting point, used until the settings say otherwise: the panel opens on
        // what the person left it at, and these are what a fresh install and the defaults on the
        // Options page both begin from. The numbers themselves live with the settings.
        public const double DefaultOverlayDetail = PluginSettings.DefaultOverlayDetail;
        public const double DefaultShadowIntensity = PluginSettings.DefaultShadowIntensity;
        public const double DefaultPhotoContrast = PluginSettings.DefaultPhotoContrast;

        // Ray-marched relief resolution for the disk underlay; the vector overlays stay sharp.
        internal const int GlobePreviewSize = 512;
        internal const int GlobePhotoSize = 1024;
        internal const int GlobeShadowPreviewSize = LunarAtlasScene.GlobeShadowPreviewSize;
        internal const int GlobeShadowSize = LunarAtlasScene.GlobeShadowSize;
        private bool globePhoto;
        private readonly AtlasRenderCoordinator renders = new();
        // Per-view probes used by the offline dock test after the worker lane is free.
        internal Func<ViewerRenderOutcome, Task> BeforeFramePublication { get; set; }
        internal Action<ViewerRenderOutcome, bool> FramePublication { get; set; }
        internal Func<Task> BeforeShadowPublication { get; set; }
        internal Action<bool> ShadowPublication { get; set; }
        private PlannerDockableVM dock;
        private IAstrometrySettings astrometry;
        private CancellationTokenSource pending;
        private CancellationTokenSource detailPending;
        private CancellationTokenSource shadowPending;
        private ShadowRequest? pendingShadow;
        private LunarProjection? shadowProjection;
        private LunarShadowRelief.GlobeShadowMask globeShadow;
        private bool shadowPreviewCurrent;
        private ViewportRaster? refinedShadow;
        private readonly AtlasViewportHistory<(ViewportRaster Raster, BitmapSource Mask)> shadowHistory = new();
        private readonly AtlasViewportHistory<CachedPhoto> photoHistory = new();
        private readonly DispatcherTimer detailTimer;
        private readonly DispatcherTimer reliefTimer;
        private readonly DispatcherTimer contrastTimer;
        private readonly DispatcherTimer passthroughTimer;
        private readonly DispatcherTimer resizeTimer;
        private DispatcherOperation overlayUpdate;
        private CancellationTokenSource imagePending;
        private (DateTimeOffset Instant, Site Site, bool Horizon, bool NightVision, bool Photo, bool PolarPhoto,
            LunarRegionalPhoto RegionalPhoto, bool WacPhoto, LunarGlobeView? Globe, bool Preview)? displayed;
        private LunarProjection? projection;
        private (Rect Bounds, double Zoom)? detailPlacement;
        private LunarGlobeView? globe;
        private Vector pan;
        private double panFitDiameter;
        private Point dragPosition;
        private Point dragStart;
        private bool movedDuringDrag;
        private bool rotateDrag;
        private int craterCatalogRevision;
        private LunarCraterCatalog craterCatalog;
        private bool horizonUp = true;

        private readonly record struct ViewportRaster(Rect Display, Rect Bounds, int Width, int Height);
        private readonly record struct ShadowRequest(int PreviewSize, ViewportRaster? Detail, double RecipeZoom = 1);
        private double shadowRecipeZoom = 1;
        private readonly record struct PhotoInputs(double Contrast, LunarPhotoTone.Grade? Grade, LunarPhotoBlend Blend,
            bool GpuRelief, float DetailFloor);
        private readonly record struct CachedPhoto(ViewportRaster Raster, PhotoInputs Inputs, LunarAtlasRenderer.PhotoFrame Photo);
        private const long MiB = 1L << 20;

        private bool photoMode;
        private bool initialMoonModeSet;
        private bool clearGpuOnFrame;
        private bool IsPhoto => globe.HasValue ? globePhoto : photoMode;
        private bool GlobePreview => rotateDrag && movedDuringDrag && globe.HasValue;
        internal bool IsPhotoViewportSettled => dock is { } active && displayed is { Photo: true, Preview: false } &&
            IsPhoto && pending == null && !detailTimer.IsEnabled && detailPending == null &&
            (!NeedsPhotoDetail(active.AtlasZoom, FitDiameter * active.AtlasZoom) ||
                (detailPlacement?.Zoom == active.AtlasZoom && Detail.Source != null)) &&
            !reliefTimer.IsEnabled && shadowPending == null && !NeededShadow().HasValue;

        // The dock hosts these controls in its wrapping header. The Atlas view still
        // owns their namescope and rendering handlers.
        public ControlGroup Options => OptionsGroup;

        public LunarAtlasView() {
            InitializeComponent();
            InitializeSections();
            AddPercentEditor(PhotoContrast, ImageContrast);
            AddPercentEditor(PhotoBrightness, ImageBrightness);
            AddPercentEditor(MercurySolarPanel, MercurySolar);
            // ElementName bindings inside the Options group follow its new parent.
            // Keep a local scope for the width and readout bindings when it's hosted there.
            var optionsScope = new NameScope();
            NameScope.SetNameScope(OptionsGroup, optionsScope);
            optionsScope.RegisterName(nameof(OptionRows), OptionRows);
            optionsScope.RegisterName(nameof(FeatureDetail), FeatureDetail);
            optionsScope.RegisterName(nameof(FeatureSearch), FeatureSearch);
            optionsScope.RegisterName(nameof(FeatureQuery), FeatureQuery);
            optionsScope.RegisterName(nameof(MarsNight), MarsNight);
            optionsScope.RegisterName(nameof(ShadowLevel), ShadowLevel);
            optionsScope.RegisterName(nameof(ImageContrast), ImageContrast);
            optionsScope.RegisterName(nameof(ImageBrightness), ImageBrightness);
            optionsScope.RegisterName(nameof(ImageSaturation), ImageSaturation);
            Map.SetLevels(FeatureDetail.Value);
            UpdateOverlays();
            detailTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            detailTimer.Tick += (_, _) => {
                detailTimer.Stop();
                RequestDetail();
            };
            // Keep the preview while moving and refine the visible portion after input settles.
            reliefTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            reliefTimer.Tick += (_, _) => {
                reliefTimer.Stop();
                RefreshShadowMask();
            };
            // Contrast only recolors the photo layers, so redraw those without redoing the shadows.
            contrastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            contrastTimer.Tick += (_, _) => {
                contrastTimer.Stop();
                RefreshImage();
            };
            // Let the current crop finish while coalescing rapid slider changes.
            passthroughTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            passthroughTimer.Tick += (_, _) => {
                if (detailPending != null || detailTimer.IsEnabled || imagePending != null || contrastTimer.IsEnabled) return;
                passthroughTimer.Stop();
                RequestDetail();
            };
            resizeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ResizePreview.SettleDelay };
            resizeTimer.Tick += (_, _) => {
                resizeTimer.Stop();
                if (IsVisible) {
                    UpdateViewport();
                    if (dock?.Observation?.Current is { Kind: "resize", Done: false, LastFrame: 0 }) Reused("viewport", true);
                    CheckSettle();
                }
            };
            Loaded += (_, _) => { AttachObserver(); Connect(); };
            Unloaded += (_, _) => { Disconnect(); observer?.Dispose(); observer = null; };
            DataContextChanged += (_, _) => { AttachObserver(); Connect(); };
            IsVisibleChanged += (_, _) => Connect();
        }

        private void Connect() {
            var visibleDock = IsLoaded && IsVisible ? DataContext as PlannerDockableVM : null;
            if (ReferenceEquals(dock, visibleDock)) return;
            Disconnect();
            dock = visibleDock;
            if (dock == null) return;
            dock.SelectAtlasBody(mars, mercury, rasterId);
            if (craterCatalogRevision == 0) RefreshCraterCatalog();
            dock.PropertyChanged += OnDockChanged;
            dock.AtlasFitRequested += OnFit;
            dock.AtlasSettings.PropertyChanged += OnSiteChanged;
            // The panel opens with the settings the observer last used.
            if (!mars && !mercury) {
                if (!initialMoonModeSet) {
                    initialMoonModeSet = true;
                    SetDisplayMode(null, LunarAtlasAssets.HasPhotoCache);
                }
                FeatureDetail.Value = dock.AtlasSettings.AtlasOverlayDetail;
                ShadowLevel.Value = dock.AtlasSettings.AtlasShadowIntensity;
                ImageContrast.Value = dock.AtlasSettings.AtlasPhotoContrast;
                var saved = dock.AtlasSettings.ViewerPreferences("lunar");
                ImageBrightness.Value = ViewerDisplaySettings.Resolve("lunar", "photo",
                    new Dictionary<string, bool>(), saved).Settings["Brightness"].GetDouble();
            }
            UpdateOverlays();
            ObserveAstrometry();
            UpdateZoomCap();
            UpdateViewport();
            RequestFrame();
        }

        private void Disconnect() {
            if (dock != null) {
                dock.Observation?.Hidden();
                dock.PropertyChanged -= OnDockChanged;
                dock.AtlasFitRequested -= OnFit;
                dock.AtlasSettings.PropertyChanged -= OnSiteChanged;
                dock = null;
            }
            ObserveAstrometry();
            pending?.Cancel();
            pending = null;
            ReleaseMercury();
            ReleaseMars();
            detailTimer?.Stop();
            detailPending?.Cancel();
            reliefTimer?.Stop();
            shadowPending?.Cancel();
            photoHistory.Clear();
            shadowHistory.Clear();
            contrastTimer?.Stop();
            passthroughTimer?.Stop();
            resizeTimer?.Stop();
            imagePending?.Cancel();
            if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
        }

        private void ObserveAstrometry() {
            var active = dock?.AtlasSettings.ActiveAstrometry;
            if (ReferenceEquals(astrometry, active)) return;
            if (astrometry != null) astrometry.PropertyChanged -= OnAstrometryChanged;
            astrometry = active;
            if (astrometry != null) astrometry.PropertyChanged += OnAstrometryChanged;
        }

        private void OnSiteChanged(object sender, PropertyChangedEventArgs e) {
            if ((mars || mercury) && e.PropertyName is nameof(PluginSettings.AtlasGpuRelief) or nameof(PluginSettings.ActiveHorizon)) {
                Dispatcher.InvokeAsync(RequestFrame);
                return;
            }
            if (e.PropertyName == nameof(PluginSettings.AtlasGpuPhoto)) {
                Dispatcher.InvokeAsync(async () => {
                    if (mars) return;
                    photoHistory.Clear();
                    if (displayed is not { Photo: true, Globe: null }) return;
                    if (dock?.AtlasSettings.AtlasGpuPhoto == true) {
                        var preparation = await renders.RunAsync(LunarGpuPhoto.Warm, CancellationToken.None);
                        await preparation;
                    }
                    if (displayed is { Photo: true, Globe: null }) RequestDetail();
                });
                return;
            }
            if (e.PropertyName == nameof(PluginSettings.AtlasGpuRelief)) {
                Dispatcher.InvokeAsync(() => {
                    if (dock?.AtlasSettings.AtlasGpuRelief == true && displayed is { Photo: true })
                        _ = renders.RunAsync(LunarGpuRelief.WarmDock);
                    RefreshShadowQuality();
                    RequestDetail();
                });
                return;
            }
            if (e.PropertyName == nameof(PluginSettings.Scheme)) {
                Dispatcher.InvokeAsync(RequestFrame);
                return;
            }
            // The Options toggles and Atlas Colours swatches bind directly to these settings.
            if (e.PropertyName is nameof(PluginSettings.AtlasOverlayColor) or nameof(PluginSettings.AtlasGridColor)
                or nameof(PluginSettings.AtlasSurfaceColor) or nameof(PluginSettings.AtlasMareColor)
                or nameof(PluginSettings.AtlasNightInvert) or nameof(PluginSettings.AtlasNightLabels)
                or nameof(PluginSettings.AtlasGrid) or nameof(PluginSettings.AtlasLandings)
                or nameof(PluginSettings.AtlasLabelSize) or nameof(PluginSettings.AtlasHighContrastLabels)) {
                if (overlayUpdate?.Status != DispatcherOperationStatus.Pending)
                    overlayUpdate = Dispatcher.InvokeAsync(UpdateOverlays);
                return;
            }
            if (e.PropertyName is nameof(PluginSettings.ActiveAstrometry) or nameof(PluginSettings.SiteLatOverride)
                or nameof(PluginSettings.SiteLonOverride)) {
                Dispatcher.InvokeAsync(() => {
                    ObserveAstrometry();
                    RequestFrame();
                });
            }
        }

        private void OnAstrometryChanged(object sender, PropertyChangedEventArgs e) {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(IAstrometrySettings.Latitude)
                or nameof(IAstrometrySettings.Longitude) or nameof(IAstrometrySettings.Elevation))
                Dispatcher.InvokeAsync(RequestFrame);
        }

        private void OnDockChanged(object sender, PropertyChangedEventArgs e) {
            if (e.PropertyName == nameof(PlannerDockableVM.AtlasInstant)) {
                if (mercury && IoObservation.SelectedIndex > 0 && SelectedIoDay() == null)
                    IoObservation.SelectedIndex = 0;
                else if (!mercury || !globe.HasValue || rasterId is "saturn" or "mercury") RequestFrame();
            }
            if (e.PropertyName == nameof(PlannerDockableVM.AtlasZoom)) UpdateViewport();
            if (e.PropertyName == nameof(PlannerDockableVM.AtlasFullShadowResolution)) {
                if (mars) RequestFrame();
                else RefreshShadowQuality();
            }
        }

        // The "Smooth shadow relief" experiment averaged elevations during each ray march.
        // It reduced high-frequency variation in the mask but pushed a deep-zoom redraw
        // close to a minute without a comparable visible improvement. Keep the measurement
        // here and the experimental pass in the renderer and its tests.
        //
        // private ReliefKernel ShadowRelief => dock?.AtlasSmoothShadowRelief == true
        //     ? ReliefKernel.Filtered : ReliefKernel.Legacy;

        // March the relief at the on-screen disk size, quantized to 256 px buckets so
        // small zoom gestures do not each trigger a re-march.
        private double ShadowFitDiameter => FitDiameter * VisualTreeHelper.GetDpi(Viewport).DpiScaleX;

        private int ReliefPixels => ViewerShadowStages.OverviewResolution(
            ShadowFitDiameter * (dock?.AtlasZoom ?? 1),
            dock?.AtlasFullShadowResolution == true);

        private async void RequestFrame() {
            if (dock == null || changingCache || switchingBody) return;
            if (mercury) { RequestMercury(); return; }
            if (mars) { RequestMars(); return; }
            var site = dock.AtlasSettings.EffectiveAtlasSite();
            bool canPhoto = IsPhoto && LunarAtlasAssets.HasPhotoCache;
            bool polar = canPhoto && LunarPolarPhoto.Enabled, wac = canPhoto && LunarWacPhoto.Enabled;
            var regional = canPhoto ? LunarRegionalPhoto.Selected() : null;
            var display = CaptureDisplay(!IsPhoto || canPhoto, wac || polar || regional != null, regional?.IsKaguya == true);
            var request = (Instant: dock.AtlasInstant, Site: site.GetValueOrDefault(), Horizon: display.Flag("HorizonUp"),
                NightVision: dock.AtlasSettings.Scheme == ChartScheme.Night, Photo: display.Photo,
                PolarPhoto: polar, RegionalPhoto: regional, WacPhoto: wac, Globe: globe, Preview: GlobePreview);
            var savedTone = LunarLayerRecipe.Active?.Tone;
            ColourPassthrough.IsEnabled = display.State.Available.Contains("ColorPassthrough");
            LuminosityPassthrough.IsEnabled = display.State.Available.Contains("LuminosityPassthrough") && savedTone == null;
            LiveLuminosityReadout.Visibility = savedTone == null ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            RecipeLuminosityReadout.Visibility = savedTone == null ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            RecipeLuminosityReadout.Text = savedTone == null ? "" : $"{savedTone.Luminance}%";
            LuminosityPassthrough.ToolTip = savedTone == null
                ? "Trim WAC brightness toward the base photo after calibration."
                : "This cache uses the luminance passthrough saved in its Build recipe.";
            DetailPassthrough.IsEnabled = display.State.Available.Contains("DetailPassthrough");
            FullShadowControl.IsEnabled = display.State.Available.Contains("FullResolutionShadows");
            if (site.HasValue && displayed == request && !clearGpuOnFrame) {
                Reused("unchanged", true);
                CheckSettle();
                return;
            }
            bool globeTransition = request.Globe.HasValue || projection is { IsGlobe: true };
            var previewGeometry = request.Preview && displayed is { } previous &&
                previous.Instant == request.Instant && previous.Site == request.Site ? projection?.Geometry : null;
            bool showShadows = display.Number("ShadowIntensity") > 0;
            var visibleShadow = showShadows ? shadowProjection : null;
            var previousGlobeShadow = globeShadow;
            int shadowSize = ReliefPixels;
            pending?.Cancel();
            pending = null;
            reliefTimer.Stop();
            shadowPending?.Cancel();
            contrastTimer.Stop();
            passthroughTimer.Stop();
            imagePending?.Cancel();
            displayed = null;
            if (!request.Preview) projection = null;
            refinedShadow = null;
            shadowHistory.Clear();
            photoHistory.Clear();
            ClearDetail(keepImage: site.HasValue && !globeTransition);
            if (clearGpuOnFrame) {
                clearGpuOnFrame = false;
                // Queue this behind canceled renders and ahead of all work in the new mode.
                _ = renders.RunAsync(() => {
                    LunarGpuPhoto.Clear();
                    LunarGpuRelief.Clear();
                });
            }
            Status.Text = !site.HasValue ? "Set an observer location in the N.I.N.A. profile or Unphased options."
                : request.Preview ? string.Empty : "Rendering Moon…";
            if (!site.HasValue) {
                dock.Observation?.Current?.End("failed", "missing-site");
                shadowProjection = null;
                globeShadow = null;
                shadowPreviewCurrent = false;
                Map.SetShadowMask(null);
                Map.SetFrame(null, !request.Photo, request.NightVision);
                VectorFallback.SetFrame(null, false, request.NightVision);
                Surface.Source = SlopeSurface.Source = null;
                DiskLayer.Visibility = System.Windows.Visibility.Collapsed;
                dock.SetAtlasConsole(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
                return;
            }

            double contrast = display.Number("Contrast");
            var displayGrade = display.MoonGrade;
            bool earthPhoto = request.Photo && !request.Globe.HasValue;
            var settings = dock.AtlasSettings;
            using var job = new CancellationTokenSource();
            pending = job;
            var observed = Observe("lunar", true);
            int size = request.Preview ? GlobePreviewSize
                : request.Globe.HasValue ? GlobePhotoSize : LunarAtlasRenderer.FrameSize;
            var contract = display.Apply(new ViewerRenderRequest(Guid.NewGuid().ToString("N"), "lunar",
                Path.GetFileName(Path.TrimEndingDirectorySeparator(LunarAtlasAssets.FolderPath)),
                request.Instant.ToUniversalTime(), request.Site,
                request.Globe.HasValue ? "globe" : request.Photo ? "photo" : "atlas",
                new ViewerViewport(size, size, 1, 1, 0, 0, request.Globe?.Latitude, request.Globe?.Longitude,
                    new ViewerCrop(-1, -1, 2, 2)),
                request.Horizon, request.Preview, settings.AtlasGpuPhoto || settings.AtlasGpuRelief,
                dock.AtlasFullShadowResolution));
            FrameSettingsResolved?.Invoke(contract, display, null);
            try {
                if (!contract.Preview) await Task.Delay(90, job.Token).ConfigureAwait(false);
                var frame = await renders.RunAsync(() => {
                    var started = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (earthPhoto && display.GpuPhoto) _ = LunarGpuPhoto.Warm();
                    if (request.Photo && !request.Preview && display.GpuRelief) LunarGpuRelief.WarmDock();
                    var geometry = previewGeometry ?? LunarAtlasGeometry.Calculate(contract.Instant, contract.Site);
                    var projection = new LunarProjection(geometry, contract.HorizonUp, request.Globe);
                    var photo = request.Photo
                        ? LunarAtlasScene.RenderPhoto(projection, new Rect(-1, -1, 2, 2), contract.Viewport.Width,
                            contract.Viewport.Height, job.Token,
                            request.NightVision, request.PolarPhoto, request.RegionalPhoto, contrast, LunarPhotoBlend.AtZoom(1),
                            displayGrade: displayGrade)
                        : default;
                    // A mask in a different camera or with a different Sun belongs to the old frame.
                    // Keep the entire old view on screen while the replacement preview renders.
                    BitmapSource shadow = null;
                    bool gpuShadow = false;
                    if (showShadows && !(visibleShadow is { } shown && LunarAtlasScene.SharesShadowProjection(shown, projection))) {
                        var recipe = LunarLayerRecipe.Active;
                        var elevation = request.Photo ? LunarGpuRelief.DockElevation(recipe) : null;
                        bool gpu = ViewerRenderPolicy.Select(display.GpuRelief,
                            eligible: request.Photo && (recipe == null || elevation != null)).TryGpu();
                        int pixels = !projection.IsGlobe ? shadowSize :
                            request.Preview ? LunarAtlasScene.GlobeShadowPreviewSize : GlobeShadowSize;
                        if (gpu)
                            shadow = TryGpuOverview(projection, pixels, job.Token, elevation);
                        gpuShadow = shadow != null;
                        if (shadow == null && projection.IsGlobe)
                            shadow = LunarAtlasScene.RotatingGlobeShadow(projection, previousGlobeShadow, job.Token);
                        else if (shadow == null && visibleShadow.HasValue)
                            shadow = RenderOverview(projection, pixels, !request.Photo, 1, job.Token, false, elevation).Mask;
                    }
                    var readout = contract.Preview ? default : LunarAtlasScene.ConsoleReadouts(contract.Instant, contract.Site, geometry);
                    var outcome = new ViewerRenderOutcome(contract, !request.Photo ? null : photo.UsedGpu ? "GPU" : "CPU",
                        shadow == null ? null : gpuShadow ? "GPU" : "CPU", null, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    return (Projection: projection, Photo: photo, Shadow: shadow, Readout: readout, Outcome: outcome);
                }, job.Token, observed).ConfigureAwait(false);
                if (BeforeFramePublication is { } beforePublication)
                    await beforePublication(frame.Outcome).ConfigureAwait(false);
                await PublishOnUi(() => {
                    if (!frame.Outcome.CanPresent(pending == job ? contract.Id : null, job.IsCancellationRequested)) {
                        observed?.Discard(job.IsCancellationRequested);
                        FramePublication?.Invoke(frame.Outcome, false);
                        return;
                    }
                    // Site and palette notifications can race the render worker.
                    if (dock.AtlasSettings.EffectiveAtlasSite() != request.Site ||
                        (dock.AtlasSettings.Scheme == ChartScheme.Night) != request.NightVision) {
                        observed?.Discard(false);
                        FramePublication?.Invoke(frame.Outcome, false);
                        RequestFrame();
                        return;
                    }
                    Surface.Source = frame.Photo.Unlit;
                    SlopeSurface.Source = frame.Photo.Lit;
                    projection = frame.Projection;
                    shadowPreviewCurrent = frame.Shadow != null;
                    if (frame.Projection.IsGlobe && !request.Preview && frame.Outcome.ShadowBackend == "GPU")
                        globeShadow = new(frame.Projection, frame.Shadow);
                    if (frame.Shadow != null || shadowProjection is not { } shown || !LunarAtlasScene.SharesShadowProjection(shown, frame.Projection)) {
                        Map.SetShadowMask(frame.Shadow);
                        shadowProjection = frame.Shadow == null ? null : frame.Projection;
                    }
                    Map.SetFrame(projection, !request.Photo, request.NightVision, movingGlobe: request.Preview);
                    VectorFallback.SetFrame(request.Photo && frame.Photo.VectorBase ? projection : null,
                        false, request.NightVision, movingGlobe: request.Preview);
                    if (!request.Preview) {
                        ShowFeature(Map.Selected);
                        dock.SetAtlasConsole(frame.Readout.Ra, frame.Readout.Dec, frame.Readout.Alt,
                            frame.Readout.Az, frame.Readout.Phase);
                    }
                    displayed = request;
                    DiskLayer.Visibility = request.Photo ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
                    Status.Text = string.Empty;
                    ClearDetail();
                    if (observed != null) Applied(observed, MoonStages(frame.Photo, false, frame.Shadow != null ?
                        new(frame.Outcome.ShadowBackend, "shadow-overview") :
                        Map.ShadowMask != null ? DockStage.Reuse : DockStage.NA), "scene-applied");
                    UpdateViewport();
                    if (ShadowLevel.Value > 0 && !frame.Projection.IsGlobe) {
                        reliefTimer.Stop();
                        RefreshShadowMask();
                    }
                    if (request.Photo && (ImageContrast.Value != contrast || DisplayPhotoGrade() != displayGrade)) {
                        contrastTimer.Stop();
                        contrastTimer.Start();
                    }
                    FramePublication?.Invoke(frame.Outcome, true);
                });
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
                observed?.Discard(true);
            } catch (Exception ex) {
                if (observed != null) await PublishOnUi(observed.Failed);
                await PublishOnUi(() => {
                    if (pending != job) return;
                    Status.Text = "Unable to render the lunar atlas.";
                    Logger.Error("Unphased could not render the lunar atlas.", ex);
                });
            } finally {
                await PublishOnUi(() => {
                    FinishGlobeFrame(job, request.Globe);
                });
            }
        }

        private async Task PublishOnUi(Action action) {
            try {
                await Dispatcher.InvokeAsync(action);
            } catch (OperationCanceledException) when (Dispatcher.HasShutdownStarted) {
            }
        }

        private void OnOrientationMenu(object sender, RoutedEventArgs e) {
            var menu = new ContextMenu();
            menu.Items.Add(ModeOption("Horizon Up", "Aligns the view with the local sky at the selected site and time.", horizonUp, () => horizonUp = true));
            menu.Items.Add(ModeOption(mercury ? "North Up" : mars ? "Mars North Up" : "Lunar North Up", mercury ? "Keep celestial north at the top." : "Keep the north pole at the top for comparison with maps.", !horizonUp, () => horizonUp = false));
            OpenMenu(Orientation, menu);
        }

        private void OnDisplayMode(object sender, RoutedEventArgs e) {
            var menu = new ContextMenu();
            if (mars || mercury) {
                menu.Items.Add(ModeOption(DisplayModeLabel(false, true), "View the body from the selected observing site.", !globe.HasValue,
                    () => { pan = default; SetDisplayMode(null, true); UpdateViewport(); }));
                menu.Items.Add(ModeOption(DisplayModeLabel(true, true), "Drag to rotate. Shift-drag to pan.", globe.HasValue, () => OpenGlobe(true)));
                OpenMenu(DisplayMode, menu);
                return;
            }
            bool hasPhoto = LunarAtlasAssets.HasPhotoCache;
            const string installPhoto = "Deploy a cache with imagery from Atlas Cache Builder.";
            menu.Items.Add(ModeOption(DisplayModeLabel(false, false), "Draws Earth's view with surface and mare colours, feature outlines and labels.", !photoMode && !globe.HasValue, () => SetDisplayMode(null, photo: false)));
            menu.Items.Add(ModeOption(DisplayModeLabel(false, true), hasPhoto ? "Shows Earth's view with cached imagery and lunar overlays." : installPhoto,
                photoMode && !globe.HasValue, () => SetDisplayMode(null, photo: true), hasPhoto));
            menu.Items.Add(ModeOption(DisplayModeLabel(true, false), "Rotate the vector globe. Shift-drag to pan. Fit centres the disc. Reset All restores Earth's view.",
                globe.HasValue && !globePhoto, () => OpenGlobe(false)));
            menu.Items.Add(ModeOption(DisplayModeLabel(true, true), hasPhoto ? "Rotate the globe with cached imagery." : installPhoto,
                globe.HasValue && globePhoto, () => OpenGlobe(true), hasPhoto));
            OpenMenu(DisplayMode, menu);
        }

        private MenuItem ModeOption(string label, string description, bool selected, Action select, bool available = true) {
            var item = MenuEntry(label, selected ? $"Currently selected. {description}" : description);
            item.IsCheckable = true;
            item.IsChecked = selected;
            item.IsEnabled = available && !selected;
            item.Click += (_, _) => {
                if (selected) return;
                var previous = projection;
                select();
                if (!mars && !mercury && previous is { } from) {
                    var to = new LunarProjection(from.Geometry, horizonUp, globe);
                    pan = Reframe(from, to, pan, FitDiameter * dock.AtlasZoom / 2);
                    UpdateViewport();
                }
                RequestFrame();
            };
            return item;
        }

        internal static Vector Reframe(LunarProjection from, LunarProjection to, Vector offset, double radius) {
            if (radius <= 0 || from.ViewDirection == to.ViewDirection && from.Up == to.Up ||
                !from.TryNormalAt((float)(-offset.X / radius), (float)(-offset.Y / radius), out var anchor, out _))
                return offset;
            if (!to.TryProject(anchor, out var point)) {
                // A hidden far-side anchor can only be approached on the visible limb.
                double length = Math.Sqrt(point.X * point.X + point.Y * point.Y);
                if (length < 1e-5) return default;
                point = new Point(point.X / length, point.Y / length);
            }
            return new Vector(-point.X * radius, -point.Y * radius);
        }

        private void OpenGlobe(bool photo) {
            if (mercury && rasterId == "saturn") {
                SetDisplayMode(globe ?? new LunarGlobeView(18, 0), photo);
                return;
            }
            SetDisplayMode(globe ?? (projection is { } frame
                ? LunarGlobeView.FromObserver(frame.Geometry.Observer) : default(LunarGlobeView)), photo);
        }

        private string DisplayModeLabel(bool freeGlobe, bool photo) {
            string viewpoint = freeGlobe ? "Globe view" : "View from Earth";
            return mars || mercury ? viewpoint : viewpoint + (photo ? " · Photo" : " · Atlas");
        }

        private void SetDisplayMode(LunarGlobeView? view, bool photo) {
            clearGpuOnFrame |= IsPhoto != photo;
            if (view.HasValue) globePhoto = photo;
            else {
                photoMode = photo;
                globeShadow = null;
            }
            globe = view;
            if (mars && !switchingBody) SetMarsLight();
            ((TextBlock)DisplayMode.Content).Text = DisplayModeLabel(view.HasValue, photo) + " ▾";
            dock?.SetMercuryPhoto(mercury && !view.HasValue);
            Orientation.IsEnabled = !view.HasValue;
            PhotoPassthrough.Visibility = IsPhoto && !mars && !mercury ? Visibility.Visible : Visibility.Collapsed;
            UpdateSaturation();
            MercurySolarPanel.Visibility = mercury && rasterId == "mercury" && view.HasValue
                ? Visibility.Visible : Visibility.Collapsed;
            PhotoContrast.Visibility = PhotoBrightness.Visibility = PhotoSaturation.Visibility =
                (IsPhoto || mercury) ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            UpdateZoomCap();
        }

        private void UpdateSaturation() {
            bool colour = mars || (mercury && RasterBody.DisplayProfile == "rasterColour" &&
                (rasterId != "ganymede" || mercuryCache?.Bundled == true || SelectedBand == "colour") && !MercuryCache.Methane(SelectedBand) && SelectedBand?.StartsWith("sar") != true) || (!mercury && (!IsPhoto || LunarAtlasAssets.HasColourPhoto));
            ImageSaturation.IsEnabled = colour;
            PhotoSaturation.ToolTip = colour ? null : "This image is monochrome.";
            ImageSaturation.ToolTip = colour ? "Adjust colour strength. At 0% the image is grayscale." : "This image is monochrome.";
        }

        private void OnResetOptions(object sender, RoutedEventArgs e) {
            if (dock == null) return;
            if (mercury) {
                if (rasterId == "saturn") SetSaturnOptions();
                MercuryGrid.IsChecked = false;
                MercuryRelief.IsChecked = true;
                if (rasterId == "mercury") MercurySolar.Value = .7;
                ImageBrightness.Value = 0;
                ImageContrast.Value = ImageSaturation.Value = 1;
                SavePlanetDisplay();
                RequestMercury();
                return;
            }
            if (mars) { ResetMarsOptions(); return; }
            // The button returns the Atlas to the values recorded as defaults on the Options
            // page. Restore the Earth-facing camera without changing the map or imagery style.
            horizonUp = true;
            SetDisplayMode(null, IsPhoto);
            dock.ResetZoomCommand.Execute(null);
            var settings = dock.AtlasSettings;
            settings.ResetAtlasDefaults(resetBehaviour: true);
            FeatureDetail.Value = settings.AtlasOverlayDetail;
            ShadowLevel.Value = settings.AtlasShadowIntensity;
            ImageContrast.Value = settings.AtlasPhotoContrast;
            ImageBrightness.Value = 0;
            ImageSaturation.Value = 1;
            // The Robbins overlay layer is a data choice like the map selection, not a behaviour
            // default, so someone who turned it off stays with it off.
            RequestFrame();
        }

        private void InvalidateScene() {
            displayed = null;
            RequestFrame();
        }

        private void UpdateOverlays() {
            if (mercury) return;
            var settings = dock?.AtlasSettings;
            var display = settings == null ? null : CaptureDisplay();
            var surface = PlannerPalette.ParseHex(settings?.AtlasSurfaceColor);
            var mare = PlannerPalette.ParseHex(settings?.AtlasMareColor);
            Map.SetOverlays(display?.Flag("Grid") == true, display?.Number("ShadowIntensity") ?? ShadowLevel.Value,
                !mars && display != null ? display.Flag("NightLabels") : settings?.AtlasNightLabels == true,
                (settings?.AtlasOverlayColorBrush ?? PlannerPalette.AtlasOverlayDefault).Color,
                (settings?.AtlasGridColorBrush ?? PlannerPalette.AtlasGridDefault).Color,
                !mars && display != null ? display.Flag("InvertNight") : settings?.AtlasNightInvert != false,
                !mars && display != null ? display.Flag("Landings") : settings?.AtlasLandings != false,
                surface, mare);
            VectorFallback?.SetBackdropColours(surface, mare);
            Map.SetLabelStyle(!mars && display != null ? (int)display.Number("LabelSize") : settings?.AtlasLabelSize ?? 0,
                !mars && display != null ? display.Flag("HighContrastLabels") : settings?.AtlasHighContrastLabels == true);
            ShowFeature(Map.Selected);
        }

        private void OnShadowStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            // The initial XAML value fires this handler before the rest of the view exists.
            if (Map == null || ShadowLevel == null) return;
            if (switchingBody) return;
            if (mars) { OnMarsLighting(sender, e); return; }
            if (dock != null) dock.AtlasSettings.AtlasShadowIntensity = ShadowLevel.Value;
            UpdateOverlays();
            if (ShadowLevel.Value == 0) shadowPending?.Cancel();
            ScheduleShadowRefresh();
        }

        private void OnDetailLevelChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            // The initial XAML value fires this handler before the rest of the view exists.
            if (Map == null || FeatureDetail == null) return;
            if (dock != null && !mars && !switchingBody) dock.AtlasSettings.AtlasOverlayDetail = FeatureDetail.Value;
            double detail = dock != null && !mars && !switchingBody
                ? CaptureDisplay().Number("OverlayDetail") : FeatureDetail.Value;
            Map.SetLevels(detail);
            if (FeatureDetail.Value == 0) ShowFeature(Map.Selected);
        }

        private void OnImageCache(object sender, RoutedEventArgs e) {
            if (mars) { MarsMenu(false); return; }
            var recipe = LunarLayerRecipe.Active;
            var deployed = LunarImageCache.ReadInstalled();
            var layers = deployed?.Layers ?? LunarImageCache.DescribeLegacy(recipe).ToArray();
            var menu = new ContextMenu();
            if (!string.IsNullOrWhiteSpace(deployed?.Label)) {
                menu.Items.Add(CacheMapRow(deployed.Label, recipe == null ? "Installed cache set."
                    : "Installed cache set. Edit its layer recipe in Cache Builder."));
                menu.Items.Add(new Separator());
            }
            menu.Items.Add(ImageCacheCategory("base", "Base photo", "Global imagery for photographic views.", layers, recipe));
            menu.Items.Add(ImageCacheCategory("detail", "Detail layer", "Regional imagery used at closer zoom.", layers, recipe));
            menu.Items.Add(ImageCacheCategory("elevation", "Elevation map", "Terrain used for lighting and shadows.", layers, recipe));
            menu.Items.Add(new Separator());
            AddImport(menu);
            bool installed = Directory.Exists(LunarAtlasAssets.InstalledFolder);
            var delete = MenuEntry("Delete installed cache…", installed
                ? "See the estimated space to recover and confirm deletion."
                : "There is no locally installed cache to delete.");
            delete.IsEnabled = installed && !changingCache;
            delete.Click += OnDeleteCache;
            menu.Items.Add(delete);
            OpenMenu(ImageCache, menu);
        }

        private void AddImport(ContextMenu menu) {
            var import = MenuEntry("Import…", "Select an Unphased cache ZIP and install it as the active image cache.");
            import.IsEnabled = !changingCache;
            import.Click += OnImportCache;
            menu.Items.Add(import);
        }

        private MenuItem ImageCacheCategory(string category, string title, string description,
            LunarImageCache.Layer[] layers, LunarLayerRecipe recipe) {
            var group = MenuEntry(title, description);
            bool elevation = category == "elevation";
            bool global = category != "detail";
            var selected = global ? LunarAtlasAssets.Selected(elevation) : null;
            var recipeMaps = elevation ? recipe?.Terrain : recipe?.Photos;
            if (category == "base" && (recipe?.VectorBase ?? (selected == null)))
                group.Items.Add(CacheMapRow("Bundled vector globe", "Shown wherever the active cache has no base photo."));
            var assets = elevation ? LunarAtlasAssets.ElevationOptions : LunarAtlasAssets.PhotoOptions;
            foreach (var layer in layers.Where(layer => layer.Category == category)) {
                var asset = global ? assets.FirstOrDefault(map => layer.Files.Any(file => file.Path == map.Cache)) : null;
                bool inRecipe = asset != null && recipeMaps?.Any(map => map.File == asset.Cache) == true
                    || recipe?.ArchiveLayers?.Contains(layer.Id) == true;
                bool active = asset != null && recipe == null && asset == selected
                    || layer.Id is "wac-152" or "wac-304" && LunarWacPhoto.Enabled
                    || layer.Id == "wac-152-north" && LunarPolarPhoto.Enabled
                    || layer.Id == "kaguya-source" && LunarRegionalPhoto.Selected() != null
                    || elevation && layer.Files.Any(file => LunarAtlasAssets.SelectedPolar()?.North.Cache == file.Path);
                string resolution = asset == null ? "" : $" · {asset.Width:N0} × {asset.Height:N0}";
                string tiles = layer.TileCount > 1 ? $" · {layer.TileCount:N0} tiles" : "";
                string coverage = layer.Id is "lola-60" or "lola-120" or "polar-60" or "polar-120"
                    ? $" · {(layer.Files.Length > 1 ? "both poles" : layer.Files[0].Path.EndsWith("n.tiles") ? "North pole" : "South pole")}"
                    : "";
                string state = inRecipe ? " (recipe)" : active ? " (active)" : "";
                string offline = $"Offline cache · {FormatBytes(layer.Files.Sum(file => file.Bytes))}.";
                var product = asset?.Name ?? LunarCatalogues.Credit(layer.Id);
                if (product != null && product != layer.Title) offline += "\n" + product;
                group.Items.Add(CacheMapRow(layer.Title + resolution + coverage + tiles + state,
                    string.IsNullOrWhiteSpace(layer.Notes) ? offline : $"{offline}\n\n{layer.Notes}"));
            }
            if (!group.HasItems) group.Items.Add(CacheMapRow(elevation ? "No elevation map installed" : "No detail layer installed",
                "Build and deploy a cache from Atlas Cache Builder."));
            return group;
        }

        private MenuItem CacheMapRow(string title, string description) {
            var row = MenuEntry(title, description);
            row.SetResourceReference(ForegroundProperty, "PluginText");
            row.IsEnabled = false;
            return row;
        }

        private void OnOverlayOptions(object sender, RoutedEventArgs e) {
            if (mars) { MarsMenu(true); return; }
            var menu = new ContextMenu();
            var settings = dock?.AtlasSettings;
            const string sliderHint = "Adjust the Overlay Details slider.\nOff hides this layer.";
            string nightLabels = settings?.AtlasNightLabels == true
                ? "Night-side labels are on." : "Night-side labels are off.";
            menu.Items.Add(MenuAction(LunarCatalogues.Name("iau-features") + " (bundled)",
                $"Shows lunar names and outlines.\n{sliderHint}\n{nightLabels}",
                () => Dispatcher.InvokeAsync(() => FeatureDetail.Focus(), DispatcherPriority.Input)));
            if (settings != null) {
                menu.Items.Add(MenuAction("Landing and impact sites (bundled)",
                    $"Select to {(settings.AtlasLandings ? "hide" : "show")} landing and impact sites.\n{sliderHint}\n{nightLabels}",
                    () => settings.AtlasLandings = !settings.AtlasLandings));
            }
            OpenMenu(OverlayOptions, menu);
        }

        internal void CentreOnCopernicus() {
            if (dock == null || projection is not { } frame) return;
            if (!frame.TryProject(LunarProjection.Direction(9.62, -20.08), out var target)) {
                Status.Text = "Copernicus is behind the lunar limb at the selected time.";
                return;
            }
            double zoom = dock.BoundAtlasZoom(192);
            double radius = FitDiameter * zoom / 2;
            pan = new Vector(-target.X * radius, -target.Y * radius);
            dock.SetAtlasZoom(zoom);
            UpdateViewport();
        }

        private static void OpenMenu(Button button, ContextMenu menu) {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            button.ContextMenu = menu;
            menu.IsOpen = true;
        }

        private static MenuItem MenuEntry(string header, string description) {
            var entry = new MenuItem {
                Header = header,
                ToolTip = new TextBlock {
                    Text = description, TextWrapping = TextWrapping.Wrap, MaxWidth = 300,
                },
            };
            ToolTipService.SetShowOnDisabled(entry, true);
            ToolTipService.SetInitialShowDelay(entry, 350);
            return entry;
        }

        private MenuItem MenuAction(string header, string description, Action action) {
            var entry = MenuEntry(header, description);
            entry.Click += (_, _) => {
                try {
                    action();
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    Status.Text = "Could not update the local lunar map.";
                    Logger.Error("Unphased could not update the local lunar map.", ex);
                }
            };
            return entry;
        }

        // Deep zoom is only useful while a NASA map finer than the bundled ones is active.
        private void UpdateZoomCap() {
            if (dock == null) return;
            if (mercury) { dock.SetAtlasZoomCap(rasterId is "venus" or "saturn" or "europa" ? 512 : 64, regionalPhoto: true); return; }
            if (mars) { dock.SetAtlasZoomCap(192, true); return; }
            double limit = LunarAtlasScene.ZoomCap(globe.HasValue, IsPhoto);
            dock.SetAtlasZoomCap(limit, regionalPhoto: limit > 48);
        }
        private async void RefreshCraterCatalog() {
            int revision = ++craterCatalogRevision;
            string path = LunarAtlasAssets.RobbinsCachePath;
            if (!File.Exists(path)) {
                craterCatalog = null;
                ApplyCraterCatalog();
                return;
            }
            try {
                var catalog = await Task.Run(() => LunarCraterCatalog.Load(path));
                if (revision != craterCatalogRevision) return;
                craterCatalog = catalog;
                ApplyCraterCatalog();
            } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) {
                if (revision != craterCatalogRevision) return;
                craterCatalog = null;
                ApplyCraterCatalog();
                Status.Text = "Crater cache unreadable";
                Logger.Error("Unphased could not load the Robbins crater cache.", ex);
            }
        }

        private void ApplyCraterCatalog() {
            if (mars || mercury) return;
            Map.SetCraterCatalog(craterCatalog);
            ShowFeature(Map.Selected);
        }

        private static string FormatBytes(long bytes) =>
            bytes >= 1L << 30 ? $"{bytes / 1073741824.0:F1} GiB" : $"{bytes / 1048576.0:F0} MiB";

        private void OnFit(object sender, EventArgs e) {
            pan = default;
            if (mercury && globe.HasValue) globe = new LunarGlobeView(rasterId == "saturn" ? 18 : 0, 0);
            else if (!mars && !mercury && Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
            UpdateViewport();
        }

        private double FitDiameter => mercury ? .92 * Math.Min(Viewport.ActualWidth, Viewport.ActualHeight) : LunarAtlasScene.FitDiameter(Viewport.ActualWidth, Viewport.ActualHeight);
        private Point ViewCenter => new(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);

        private void UpdateViewport(bool resizing = false) {
            double fit = FitDiameter;
            if (dock == null || fit <= 0) return;
            // Pan is in viewport DIPs. Keep the same point under the centre as the disk
            // resizes. Wheel zoom already adjusts pan around its own pointer anchor.
            if (panFitDiameter > 0 && panFitDiameter != fit) pan *= fit / panFitDiameter;
            panFitDiameter = fit;
            double zoom = dock.AtlasZoom;
            double diameter = fit * zoom;
            var center = ViewCenter;
            double radius = diameter / 2;
            double maxX = radius + Math.Max(0, center.X - 32);
            double maxY = radius + Math.Max(0, center.Y - 32);
            pan = new Vector(Math.Clamp(pan.X, -maxX, maxX), Math.Clamp(pan.Y, -maxY, maxY));
            DiskScale.ScaleX = DiskScale.ScaleY = zoom;
            DiskPosition.X = center.X + pan.X - radius;
            DiskPosition.Y = center.Y + pan.Y - radius;
            if (mercury) {
                if (detailPlacement is { } current) PlaceDetailCrop(current.Bounds);
                if (!resizing) RequestMercury();
                return;
            }
            Map.SetViewport(center + pan, radius, resizing);
            VectorFallback.SetViewport(center + pan, radius, resizing);
            if (mars) {
                if (detailPlacement is { } placed) PlaceDetailCrop(placed.Bounds);
                if (!resizing) RequestMars();
                return;
            }
            if (resizing || switchingBody) return;
            ScheduleShadowRefresh();
            bool needsDetail = NeedsPhotoDetail(zoom, diameter);
            bool keepPreview = needsDetail && detailPlacement is { } preview &&
                (LunarLayerRecipe.Active == null ? CanPreviewAtZoom(preview.Zoom, zoom) : preview.Zoom == zoom);
            ClearDetail(keepImage: keepPreview);
            if (keepPreview) PlaceDetailCrop(detailPlacement.Value.Bounds);
            if (needsDetail && VisibleRaster() is { } visible &&
                !TryRestorePhoto(projection.Value, visible, zoom, LunarGpuPhoto.AvailableMemoryMiB))
                detailTimer.Start();
        }

        private bool NeedsPhotoDetail(double zoom, double diameter) =>
            IsPhoto && !GlobePreview && projection.HasValue && diameter > 0 && dock != null &&
            (LunarLayerRecipe.Active != null || zoom > 1.05 ||
                diameter * VisualTreeHelper.GetDpi(Viewport).DpiScaleX > LunarAtlasRenderer.FrameSize);

        private static bool CanPreviewAtZoom(double previous, double next) =>
            // Keep the last crop anchored to the ground during motion. Drop it when zooming out
            // across a layer's cutoff so stale source brightness cannot linger below it.
            !(previous > LunarPhotoBlend.KaguyaStartZoom && next <= LunarPhotoBlend.KaguyaStartZoom
                || previous > LunarPhotoBlend.WacStartZoom && next <= LunarPhotoBlend.WacStartZoom
                || previous > LunarPhotoBlend.DetailStartZoom && next <= LunarPhotoBlend.DetailStartZoom);

        private void ScheduleShadowRefresh() {
            if (reliefTimer == null || changingCache) return;
            reliefTimer.Stop();
            if (LunarLayerRecipe.Active is { HasFixedTerrain: false } && dock is { } controller && controller.AtlasZoom != shadowRecipeZoom) {
                shadowRecipeZoom = controller.AtlasZoom;
                refinedShadow = null;
                shadowHistory.Clear();
                shadowPreviewCurrent = false;
                Map.SetShadowDetail(null);
                if (projection is { IsGlobe: true }) InvalidateGlobeShadow();
            }
            var crop = ShadowViewport();
            if (crop.HasValue && !Covers(refinedShadow, crop.Value)) {
                // The detail stays on the ground it covers. The disk mask fills the rest
                // of the viewport until a new crop or a complete cached crop is available.
                if (shadowHistory.TryGet(saved => Covers(saved.Raster, crop.Value), out var saved)) {
                    refinedShadow = saved.Raster;
                    Map.SetShadowDetail((saved.Raster.Bounds, saved.Mask));
                    Reused("shadow-history");
                }
            } else if (!crop.HasValue && shadowPreviewCurrent && Map.ShadowMask?.PixelWidth == ReliefPixels
                && Map.ShadowDetail.HasValue) {
                refinedShadow = null;
                Map.SetShadowDetail(null);
            }
            var request = NeededShadow();
            if (pendingShadow.HasValue && pendingShadow != request) shadowPending?.Cancel();
            if (request.HasValue && !(pendingShadow == request && shadowPending is { IsCancellationRequested: false }))
                reliefTimer.Start();
        }

        private ViewportRaster? ShadowViewport() => dock != null && (projection is { IsGlobe: true } ||
            ViewerShadowStages.NeedsVisibleCrop(ShadowFitDiameter, dock.AtlasZoom)) ? VisibleRaster() : null;

        private ShadowRequest? NeededShadow() {
            if (dock == null || projection is not { } frame || ShadowLevel.Value == 0) return null;
            var mask = Map.ShadowMask;
            int currentOverviewWidth = frame.IsGlobe
                ? mask != null && mask == globeShadow?.Bitmap ? GlobeShadowSize : 0
                : shadowPreviewCurrent ? mask?.PixelWidth ?? 0 : 0;
            var detail = ShadowViewport();
            ViewerShadowRaster? viewport = detail is { } raster
                ? new(new(raster.Bounds.X, raster.Bounds.Y, raster.Bounds.Width, raster.Bounds.Height), raster.Width, raster.Height)
                : null;
            var plan = ViewerShadowStages.Plan(new(ShadowFitDiameter, dock.AtlasZoom, viewport,
                Globe: frame.IsGlobe, Moving: GlobePreview, FullResolution: dock.AtlasFullShadowResolution,
                SeparateOverview: true, CurrentOverviewWidth: currentOverviewWidth,
                CurrentCropCovers: detail is { } visible && Covers(refinedShadow, visible)));
            return plan.Stage switch {
                ViewerShadowStage.Overview => new(plan.Raster.Value.Width, null, shadowRecipeZoom),
                ViewerShadowStage.Refine => new(0, detail, shadowRecipeZoom),
                _ => null
            };
        }

        private void InvalidateGlobeShadow() {
            globeShadow = null;
            if (shadowProjection is { IsGlobe: true }) shadowProjection = null;
        }

        private static bool Covers(ViewportRaster? previous, ViewportRaster next) {
            if (previous is not { } raster) return false;
            var coverage = raster.Bounds;
            // Projection and clipping may put a nominal disc edge just outside [-1, 1].
            coverage.Inflate(1e-9, 1e-9);
            return coverage.Contains(next.Bounds)
                && Math.Abs(raster.Display.Width / raster.Bounds.Width - next.Display.Width / next.Bounds.Width) < .01;
        }

        private void RefreshShadowQuality() {
            if (mars || mercury || switchingBody) return;
            refinedShadow = null;
            shadowHistory.Clear();
            shadowPending?.Cancel();
            ScheduleShadowRefresh();
        }

        private async void RefreshShadowMask() {
            if (mars || mercury || switchingBody) return;
            if (changingCache || projection is not { } frame || NeededShadow() is not { } request) return;
            if (pendingShadow == request && shadowPending is { IsCancellationRequested: false }) return;
            shadowPending?.Cancel();
            using var job = new CancellationTokenSource();
            shadowPending = job;
            pendingShadow = request;
            var observed = Observe(request.Detail.HasValue ? "shadow-detail" : "shadow-overview");
            bool includeSlope = !IsPhoto;
            try {
                var display = CaptureDisplay();
                bool fullResolution = display.FullShadows;
                var recipe = LunarLayerRecipe.Active;
                var elevation = !includeSlope
                    ? LunarGpuRelief.DockElevation(recipe) : null;
                var path = ViewerRenderPolicy.Select(display.GpuRelief,
                    eligible: !includeSlope && (recipe == null || elevation != null));
                bool gpu = path.TryGpu();
                var result = await renders.RunAsync(() => request.Detail is { } visible
                    ? RenderShadowDetail(frame, visible, fullResolution, gpu, includeSlope, job.Token, request.RecipeZoom, elevation)
                    : RenderOverview(frame, request.PreviewSize, includeSlope, request.RecipeZoom, job.Token, gpu, elevation),
                    job.Token, observed).ConfigureAwait(false);
                if (BeforeShadowPublication is { } beforePublication)
                    await beforePublication().ConfigureAwait(false);
                await PublishOnUi(() => {
                    if (shadowPending != job || job.IsCancellationRequested || NeededShadow() != request) {
                        observed?.Discard(job.IsCancellationRequested);
                        ShadowPublication?.Invoke(false);
                        return;
                    }
                    pendingShadow = null;
                    if (request.Detail.HasValue) {
                        refinedShadow = result.Raster;
                        if (result.Gpu || !fullResolution)
                            shadowHistory.Save((result.Raster, result.Mask), BitmapBytes(result.Mask),
                                (result.Gpu ? 144 : 6) * MiB, result.Gpu ? 12 : 3);
                        Map.SetShadowDetail((result.Raster.Bounds, result.Mask));
                    } else {
                        bool keepDetail = ShadowViewport().HasValue;
                        if (!keepDetail) refinedShadow = null;
                        shadowProjection = frame;
                        if (frame.IsGlobe) globeShadow = new(frame, result.Mask);
                        shadowPreviewCurrent = true;
                        Map.SetShadowMask(result.Mask, keepDetail);
                    }
                    if (observed != null) Applied(observed, new(DockStage.NA,
                        DockStage.Compute(result.Gpu, gpu, "shadow-mask", path.Complete(result.Gpu).Reason),
                        includeSlope ? new("CPU", "shadow-slope") : DockStage.NA), "mask-applied");
                    ShadowPublication?.Invoke(true);
                    ScheduleShadowRefresh();
                });
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
                observed?.Discard(true);
            } catch (Exception ex) {
                if (observed != null) await PublishOnUi(observed.Failed);
                Logger.Error("Unphased could not render the lunar shadow mask.", ex);
            } finally {
                await PublishOnUi(() => {
                    if (shadowPending == job) {
                        shadowPending = null;
                        pendingShadow = null;
                    }
                    CheckSettle();
                });
            }
        }

        private static BitmapSource TryGpuOverview(LunarProjection frame, int size, CancellationToken token,
            LunarAtlasAssets.NasaAsset elevation) =>
            LunarGpuRelief.TryRender(frame, new Rect(-1, -1, 2, 2), size, size, token, elevation, dock: true);

        private static (BitmapSource Mask, ViewportRaster Raster, bool Gpu) RenderOverview(LunarProjection frame,
            int size, bool includeSlope, double zoom, CancellationToken token, bool gpu, LunarAtlasAssets.NasaAsset elevation) {
            if (gpu && TryGpuOverview(frame, size, token, elevation) is { } accelerated)
                return (accelerated, default, true);
            if (elevation != null)
                return (LunarShadowRelief.Render(frame, new Rect(-1, -1, 2, 2), size, size, token,
                    refineEdges: true, includeSlope: false, grazingSunlight: true, daySideDetail: true,
                    recipeZoom: zoom, fixedTerrain: true), default, false);
            return (LunarAtlasScene.ShadowOverview(frame, size, includeSlope, zoom, token), default, false);
        }

        private static (BitmapSource Mask, ViewportRaster Raster, bool Gpu) RenderShadowDetail(LunarProjection frame,
            ViewportRaster visible, bool fullResolution, bool gpu, bool includeSlope, CancellationToken token, double recipeZoom,
            LunarAtlasAssets.NasaAsset elevation) {
            var crop = AtlasRenderCoordinator.ShadowCrop(visible.Bounds, visible.Width, visible.Height, fullResolution);
            if (gpu && fullResolution && LunarGpuRelief.ReadyTwilightIncidence.HasValue) {
                var padded = AtlasRenderCoordinator.GpuCrop(visible.Bounds, visible.Width, visible.Height,
                    Math.Max(.14, GpuPadding(LunarGpuPhoto.AvailableMemoryMiB)));
                if (padded != crop && LunarGpuRelief.TryRender(frame, padded.Bounds, padded.Width, padded.Height, token, elevation, dock: true) is { } expanded)
                    return (expanded, RenderedRaster(visible, padded), true);
            }
            if (gpu && LunarGpuRelief.TryRender(frame, crop.Bounds, crop.Width, crop.Height, token, elevation, dock: true) is { } accelerated)
                return (accelerated, RenderedRaster(visible, crop), true);
            token.ThrowIfCancellationRequested();
            var mask = LunarShadowRelief.Render(frame, crop.Bounds, crop.Width, crop.Height, token,
                refineEdges: true, includeSlope: includeSlope, grazingSunlight: true, daySideDetail: true, recipeZoom: recipeZoom, fixedTerrain: elevation != null);
            return (mask, RenderedRaster(visible, crop), false);
        }

        // The slider remains the source of truth for rendering, persistence and reset.
        private static void AddPercentEditor(StackPanel host, Slider slider) {
            var title = System.Windows.Automation.AutomationProperties.GetName(slider);
            var row = new DockPanel { Margin = new Thickness(4, 0, 4, 0), MinHeight = 24 };
            row.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "PluginText");
            var editor = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            var entry = new TextBox { MinWidth = 43, Padding = new Thickness(2), TextAlignment = TextAlignment.Right,
                VerticalContentAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(entry, title + " percent");
            entry.SetResourceReference(ForegroundProperty, "PluginText");
            entry.SetResourceReference(BackgroundProperty, "BackgroundBrush");
            void Sync() => entry.Text = Math.Round(slider.Value * 100).ToString(CultureInfo.CurrentCulture);
            void Commit() {
                if (int.TryParse(entry.Text, out int percent) && percent >= slider.Minimum * 100 && percent <= slider.Maximum * 100)
                    slider.Value = percent / 100d;
                Sync();
            }
            void Step(int delta) {
                slider.Value = Math.Clamp((Math.Round(slider.Value * 100) + delta) / 100, slider.Minimum, slider.Maximum);
                Sync();
            }
            Button Change(int delta) {
                var button = new Button { Content = delta < 0 ? "−" : "+", MinWidth = 23, Padding = new Thickness(2) };
                button.SetResourceReference(ForegroundProperty, "PluginCaption");
                button.SetResourceReference(BackgroundProperty, "ButtonBackgroundBrush");
                System.Windows.Automation.AutomationProperties.SetName(button,
                    (delta < 0 ? "Decrease " : "Increase ") + title + " by one percentage point");
                button.Click += (_, _) => Step(delta);
                return button;
            }
            entry.LostKeyboardFocus += (_, _) => Commit();
            entry.PreviewKeyDown += (_, e) => {
                switch (e.Key) {
                    case Key.Enter: Commit(); break;
                    case Key.Escape: Sync(); break;
                    case Key.Up: Step(1); break;
                    case Key.Down: Step(-1); break;
                    case Key.PageUp: Step(5); break;
                    case Key.PageDown: Step(-5); break;
                    default: return;
                }
                e.Handled = true;
            };
            slider.ValueChanged += (_, _) => Sync();
            Sync();
            editor.Children.Add(Change(-1));
            editor.Children.Add(entry);
            editor.Children.Add(new TextBlock { Text = "%", VerticalAlignment = VerticalAlignment.Center });
            editor.Children.Add(Change(1));
            DockPanel.SetDock(editor, Dock.Right);
            row.Children.Add(editor);
            row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0), TextWrapping = TextWrapping.Wrap });
            host.Children.Insert(0, row);
        }

        private void OnContrastChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            if (switchingBody) return;
            if (mercury || mars) {
                SavePlanetDisplay();
                if (mercury) RequestMercury();
                else RequestFrame();
                return;
            }
            if (dock != null && sender == ImageContrast) dock.AtlasSettings.AtlasPhotoContrast = ImageContrast.Value;
            if (dock != null && sender == ImageBrightness) {
                var saved = dock.AtlasSettings.ViewerPreferences("lunar");
                if (!saved.TryGetValue("Brightness", out var current) || current.ValueKind != System.Text.Json.JsonValueKind.Number
                    || !current.TryGetDouble(out var value)
                    || value != ImageBrightness.Value) {
                    var updated = saved.ToDictionary(item => item.Key, item => (object)item.Value);
                    updated["Brightness"] = ImageBrightness.Value;
                    dock.AtlasSettings.SaveViewerPreferences("lunar", updated);
                }
            }
            if (dock == null || !IsPhoto || displayed is not { Photo: true } || projection == null) return;
            imagePending?.Cancel();
            detailPending?.Cancel();
            contrastTimer.Stop();
            contrastTimer.Start();
        }

        private LunarPhotoTone.Grade? DisplayPhotoGrade() => CaptureDisplay().MoonGrade;

        private void OnPhotoPassthroughChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            if (switchingBody) return;
            if (mars) {
                MarsColourLabel.Text = $"{MarsColour.Value:P0}";
                if (sender == MarsColour && projection.HasValue) RequestFrame();
                return;
            }
            if (dock?.AtlasZoom > LunarPhotoBlend.DetailStartZoom && displayed is { Photo: true } && projection.HasValue)
                passthroughTimer.Start();
        }

        // Recolor the photo layers with the current tone curve without touching the shadow mask.
        private async void RefreshImage() {
            if (mars || mercury || switchingBody) return;
            if (changingCache || displayed is not { Photo: true } key || projection is not { } frame) return;
            imagePending?.Cancel();
            using var job = new CancellationTokenSource();
            imagePending = job;
            var observed = Observe("recolour");
            try {
                var display = CaptureDisplay();
                double contrast = display.Number("Contrast");
                var displayGrade = display.MoonGrade;
                var photo = await renders.RunAsync(() => LunarAtlasScene.RenderPhoto(frame, new Rect(-1, -1, 2, 2),
                    LunarAtlasRenderer.FrameSize, LunarAtlasRenderer.FrameSize, job.Token, key.NightVision,
                    key.PolarPhoto, key.RegionalPhoto, contrast, LunarPhotoBlend.AtZoom(1), displayGrade: displayGrade),
                    job.Token, observed).ConfigureAwait(false);
                await PublishOnUi(() => {
                    if (imagePending != job || job.IsCancellationRequested || displayed != key) {
                        observed?.Discard(job.IsCancellationRequested);
                        return;
                    }
                    Surface.Source = photo.Unlit;
                    SlopeSurface.Source = photo.Lit;
                    if (observed != null) Applied(observed, MoonStages(photo, false, DockStage.NA), "recolour-applied");
                    RequestDetail();
                });
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
                observed?.Discard(true);
            } catch (Exception ex) {
                if (observed != null) await PublishOnUi(observed.Failed);
                Logger.Error("Unphased could not recolor the lunar photo.", ex);
            } finally {
                await PublishOnUi(() => {
                    if (imagePending == job) imagePending = null;
                    CheckSettle();
                });
            }
        }

        private void ClearDetail(bool keepImage = false) {
            detailTimer?.Stop();
            detailPending?.Cancel();
            if (!keepImage) {
                Detail.Source = SlopeDetail.Source = RingAnnotations.Source = null;
                detailPlacement = null;
            }
        }

        private ViewportRaster? VisibleRaster() {
            if (dock == null) return null;
            double diameter = FitDiameter * dock.AtlasZoom;
            if (diameter <= 0) return null;
            double radius = diameter / 2;
            var crop = Rect.Intersect(new Rect(DiskPosition.X, DiskPosition.Y, diameter, diameter),
                new Rect(0, 0, Viewport.ActualWidth, Viewport.ActualHeight));
            if (crop.IsEmpty || crop.Width < 1 || crop.Height < 1) return null;
            var rect = new Rect((crop.X - DiskPosition.X) / radius - 1, (crop.Y - DiskPosition.Y) / radius - 1,
                crop.Width / radius, crop.Height / radius);
            var dpi = VisualTreeHelper.GetDpi(Viewport);
            int width = Math.Clamp((int)Math.Ceiling(crop.Width * dpi.DpiScaleX), 1, 4096);
            int height = Math.Clamp((int)Math.Ceiling(crop.Height * dpi.DpiScaleY), 1, 4096);
            return new(crop, rect, width, height);
        }

        private async void RequestDetail() {
            if (mars || mercury || switchingBody) return;
            if (changingCache || dock == null || projection is not { } frame || displayed is not { Photo: true } key ||
                VisibleRaster() is not { } crop) return;
            detailPending?.Cancel();
            double zoom = dock.AtlasZoom;
            var display = CaptureDisplay();
            var recipe = LunarLayerRecipe.Active;
            var path = ViewerRenderPolicy.Select(display.GpuPhoto,
                eligible: !frame.IsGlobe && (recipe == null || (zoom >= 2 && recipe.CanTryDockPhotoGpu)));
            int memory = path.TryGpu() ? LunarGpuPhoto.AvailableMemoryMiB : 0;
            if (path.TryGpu()) path = ViewerRenderPolicy.Select(true, requiredBytes: 1,
                availableBytes: memory * MiB);
            if (TryRestorePhoto(frame, crop, zoom, memory, display)) {
                CheckSettle();
                return;
            }
            var input = DetailInputs(zoom, memory > 0, display);
            using var job = new CancellationTokenSource();
            detailPending = job;
            var observed = Observe("photo-detail");
            try {
                var result = await renders.RunAsync(() => {
                    var exact = (crop.Bounds, crop.Width, crop.Height);
                    if (path.TryGpu()) {
                        var expanded = AtlasRenderCoordinator.GpuCrop(crop.Bounds, crop.Width, crop.Height, GpuPadding(memory));
                        var photo = Draw(expanded, true);
                        if (photo.UsedGpu) return (Photo: photo, Raster: RenderedRaster(crop, expanded));
                        if (expanded != exact) {
                            photo = Draw(exact, true);
                            if (photo.UsedGpu) return (Photo: photo, Raster: crop);
                        }
                    }
                    job.Token.ThrowIfCancellationRequested();
                    return (Photo: Draw(exact, false), Raster: crop);
                }, job.Token, observed).ConfigureAwait(false);
                await PublishOnUi(() => {
                    if (detailPending != job || job.IsCancellationRequested || displayed != key) {
                        observed?.Discard(job.IsCancellationRequested);
                        return;
                    }
                    if (result.Photo.UsedGpu && recipe == null)
                        photoHistory.Save(new(result.Raster, input, result.Photo), BitmapBytes(result.Photo.Unlit)
                            + BitmapBytes(result.Photo.Lit), PhotoCacheBytes(LunarGpuPhoto.AvailableMemoryMiB), 16);
                    ShowPhotoDetail(result.Photo, result.Raster.Bounds, zoom);
                    if (observed != null) Applied(observed, MoonStages(result.Photo, memory > 0, DockStage.NA), "crop-applied");
                });
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
                observed?.Discard(true);
            } catch (Exception ex) {
                if (observed != null) await PublishOnUi(observed.Failed);
                Logger.Error("Unphased could not redraw the zoomed lunar photo.", ex);
            } finally {
                await PublishOnUi(() => {
                    if (detailPending == job) detailPending = null;
                    CheckSettle();
                });
            }

            LunarAtlasRenderer.PhotoFrame Draw((Rect Bounds, int Width, int Height) raster, bool gpu) =>
                LunarAtlasScene.RenderPhoto(frame, raster.Bounds, raster.Width, raster.Height, job.Token, key.NightVision,
                    key.PolarPhoto, key.RegionalPhoto, input.Contrast, input.Blend, detail: true, useWacPhoto: key.WacPhoto,
                    gpuRelief: input.GpuRelief, gpuPhoto: gpu, detailFloor: gpu ? input.DetailFloor : 0, requireGpuPhoto: gpu,
                    recipeZoom: zoom, displayGrade: input.Grade, allowViewerRecipeGpu: gpu && recipe != null,
                    viewerRecipeElevation: input.GpuRelief ? LunarGpuRelief.DockElevation(recipe) : null);
        }

        private static PhotoInputs DetailInputs(double zoom, bool gpu, DockDisplay display) =>
            new(display.Number("Contrast"), display.MoonGrade, display.Blend(zoom),
            display.GpuRelief, gpu ? LunarShadowRelief.PhotoTwilightFloor(
                (display.GpuRelief ? LunarGpuRelief.ReadyTwilightIncidence : null)
                ?? LunarShadowRelief.HighestPossibleTwilightIncidence) : 0);

        private bool TryRestorePhoto(LunarProjection frame, ViewportRaster visible, double zoom, int memory, DockDisplay display = null) {
            if (frame.IsGlobe || LunarLayerRecipe.Active != null) return false;
            display ??= CaptureDisplay();
            if (!display.GpuPhoto) return false;
            photoHistory.Trim(PhotoCacheBytes(memory), 16);
            if (memory <= 0) return false;
            var input = DetailInputs(zoom, true, display);
            if (!photoHistory.TryGet(saved => saved.Inputs == input && Covers(saved.Raster, visible)
                && saved.Raster.Width * visible.Bounds.Width / saved.Raster.Bounds.Width + 1 >= visible.Width
                && saved.Raster.Height * visible.Bounds.Height / saved.Raster.Bounds.Height + 1 >= visible.Height, out var cached)) return false;
            ShowPhotoDetail(cached.Photo, cached.Raster.Bounds, zoom);
            Reused("photo-history");
            return true;
        }

        private void ShowPhotoDetail(LunarAtlasRenderer.PhotoFrame photo, Rect bounds, double zoom) {
            detailPlacement = (bounds, zoom);
            Detail.Source = photo.Unlit;
            SlopeDetail.Source = photo.Lit;
            PlaceDetailCrop(bounds);
        }

        private static double GpuPadding(int memoryMiB) => memoryMiB >= 8192 ? .24 : memoryMiB >= 2048 ? .14 : 0;
        private static long PhotoCacheBytes(int memoryMiB) => memoryMiB <= 0 ? 0 : Math.Clamp(memoryMiB / 48, 48, 384) * MiB;
        private static long BitmapBytes(BitmapSource bitmap) => bitmap == null ? 0 : (long)bitmap.PixelWidth * bitmap.PixelHeight * 4;

        private static ViewportRaster RenderedRaster(ViewportRaster visible, (Rect Bounds, int Width, int Height) raster) =>
            new(new Rect(0, 0, visible.Display.Width * raster.Bounds.Width / visible.Bounds.Width,
                visible.Display.Height * raster.Bounds.Height / visible.Bounds.Height), raster.Bounds, raster.Width, raster.Height);

        private void PlaceDetailCrop(Rect crop) {
            double radius = FitDiameter * dock.AtlasZoom / 2;
            var bounds = new Rect(DiskPosition.X + (crop.X + 1) * radius, DiskPosition.Y + (crop.Y + 1) * radius,
                crop.Width * radius, crop.Height * radius);
            PlaceDetail(Detail, bounds);
            PlaceDetail(SlopeDetail, bounds);
            PlaceDetail(RingAnnotations, bounds);
        }

        private static void PlaceDetail(Image image, Rect bounds) {
            Canvas.SetLeft(image, bounds.X);
            Canvas.SetTop(image, bounds.Y);
            image.Width = bounds.Width;
            image.Height = bounds.Height;
        }

        private void OnViewportResized(object sender, SizeChangedEventArgs e) {
            if (!switchingBody && !changingCache && IsVisible)
                dock?.Observation?.Resize(pending != null && !mars && !mercury ? Scene() : null);
            Disk.Width = Disk.Height = FitDiameter;
            if (resizeTimer == null || dock == null) {
                UpdateViewport();
                return;
            }
            if (!mars && !mercury && !resizeTimer.IsEnabled) {
                ClearDetail();
                reliefTimer.Stop();
                shadowPending?.Cancel();
            }
            resizeTimer.Stop();
            resizeTimer.Start();
            UpdateViewport(resizing: true);
        }

        private void OnZoom(object sender, MouseWheelEventArgs e) {
            if (dock == null || !(mercury ? Detail.Source != null : projection.HasValue)) return;
            ZoomAt(e.GetPosition(Viewport), e.Delta);
            e.Handled = true;
        }

        internal void ZoomAt(Point position, int delta) {
            var cursor = position - ViewCenter;
            double zoom = dock.AtlasZoom;
            double next = dock.BoundAtlasZoom(zoom * Math.Pow(PlannerDockableVM.AtlasZoomStep, delta / 120.0));
            pan = cursor - (cursor - pan) * (next / zoom);
            dock.SetAtlasZoom(next);
        }

        private void OnPanStart(object sender, MouseButtonEventArgs e) {
            if (dock == null || !(mercury ? Detail.Source != null : projection.HasValue) || !Viewport.CaptureMouse()) return;
            BeginDrag(e.GetPosition(Viewport), !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            Viewport.Cursor = rotateDrag ? Cursors.Hand : Cursors.SizeAll;
            e.Handled = true;
        }

        private void OnPan(object sender, MouseEventArgs e) {
            var cursor = e.GetPosition(Viewport);
            if (mercury) {
                dock?.SetAtlasConsoleCursor(MercuryCoordinates(cursor));
                if (Viewport.IsMouseCaptured) MoveDrag(cursor);
                return;
            }
            var coordinates = Map.CoordinatesAt(cursor);
            dock?.SetAtlasConsoleCursor(coordinates is { } p ? LunarCoordinates(p.Latitude, p.Longitude) : string.Empty);
            if (Viewport.IsMouseCaptured) MoveDrag(cursor);
        }

        internal void BeginDrag(Point cursor, bool allowRotation) {
            dragStart = dragPosition = cursor;
            movedDuringDrag = false;
            rotateDrag = globe.HasValue && allowRotation && !(mercury && rasterId == "saturn" && SaturnSource.IsChecked == true);
        }

        // One in-flight globe preview per dock. Pointer input updates the camera
        // while it renders. Only the current job can schedule the next frame.
        private void FinishGlobeFrame(CancellationTokenSource job, LunarGlobeView? camera) {
            if (pending != job) return;
            pending = null;
            if (GlobePreview && globe != camera && !job.IsCancellationRequested) RequestFrame();
            CheckSettle();
        }

        private static double PlanetRasterScale(bool moving, int width, int height) =>
            Math.Min(1, (moving ? 384d : 2048d) / Math.Max(width, height));

        internal void MoveDrag(Point cursor) {
            if (!movedDuringDrag && (cursor - dragStart).LengthSquared < 16) return;
            movedDuringDrag = true;
            var delta = cursor - dragPosition;
            dragPosition = cursor;
            if (rotateDrag && globe is { } view) {
                globe = view.Drag(delta, FitDiameter * dock.AtlasZoom / 2);
                if (pending == null) RequestFrame();
                return;
            }
            pan += delta;
            UpdateViewport();
        }

        private void OnPanEnd(object sender, MouseButtonEventArgs e) {
            if (!Viewport.IsMouseCaptured) return;
            if (!movedDuringDrag) {
                var point = e.GetPosition(Viewport);
                if (mercury) {
                    dock?.SetAtlasConsoleTarget(MercuryCoordinates(point));
                    Viewport.ReleaseMouseCapture();
                    return;
                }
                var feature = Map.Select(point);
                if (mars && feature == null && Map.CoordinatesAt(point) is { } location)
                    dock?.SetAtlasConsoleTarget(LunarCoordinates(location.Latitude, location.Longitude));
                else ShowFeature(feature);
            }
            Viewport.ReleaseMouseCapture();
        }

        private void ShowFeature(LunarFeature feature) => dock?.SetAtlasConsoleTarget(feature == null
            ? "Click atlas to select"
            : $"{feature.Name} · {feature.Kind}\n{LunarCoordinates(feature.Latitude, feature.Longitude)}" +
              (feature.Diameter > 0 ? $" · {feature.Diameter:0.#} km" : string.Empty));

        private void OnPanCaptureLost(object sender, MouseEventArgs e) {
            Viewport.Cursor = null;
            EndDrag();
        }

        internal void EndDrag() {
            bool rotated = GlobePreview;
            rotateDrag = false;
            if (rotated) RequestFrame();
        }
        // No MouseLeave clear: the cursor readout keeps the last hovered point after the pointer
        // leaves, so the text can still be selected and copied.

        private static string LunarCoordinates(double latitude, double longitude) =>
            string.Create(CultureInfo.InvariantCulture,
                $"{Math.Abs(latitude):0.00}°{(latitude < 0 ? 'S' : 'N')}  {Math.Abs(longitude):0.00}°{(longitude < 0 ? 'W' : 'E')}");

    }
}
