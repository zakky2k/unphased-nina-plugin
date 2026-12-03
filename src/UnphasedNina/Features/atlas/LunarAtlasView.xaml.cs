// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CosineKitty;
using NINA.Core.Utility;
using NINA.Profile.Interfaces;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
        private const int ReliefSize = 768;
        private const int MaxReliefSize = 1536;
        internal const int GlobePreviewSize = 512;
        internal const int GlobePhotoSize = 1024;
        private bool globePhoto;
        private readonly AtlasRenderCoordinator renders = new();
        private PlannerDockableVM dock;
        private IAstrometrySettings astrometry;
        private CancellationTokenSource pending;
        private CancellationTokenSource detailPending;
        private CancellationTokenSource shadowPending;
        private ShadowRequest? pendingShadow;
        private ViewportRaster? refinedShadow;
        private readonly LinkedList<(ViewportRaster Raster, System.Windows.Media.Imaging.BitmapSource Mask)> shadowHistory = new();
        private readonly DispatcherTimer detailTimer;
        private readonly DispatcherTimer reliefTimer;
        private readonly DispatcherTimer contrastTimer;
        private readonly DispatcherTimer resizeTimer;
        private DispatcherOperation overlayUpdate;
        private CancellationTokenSource imagePending;
        private (DateTimeOffset Instant, Site Site, bool Horizon, bool NightVision, bool Photo, bool PolarPhoto,
            LunarRegionalPhoto RegionalPhoto, bool WacPhoto, LunarGlobeView? Globe, bool Preview)? displayed;
        private LunarProjection? projection;
        private LunarGlobeView? globe;
        private Vector pan;
        private Point dragPosition;
        private Point dragStart;
        private bool movedDuringDrag;
        private bool rotateDrag;
        private int craterCatalogRevision;
        private LunarCraterCatalog craterCatalog;
        private bool showRobbins = true;
        private int cacheSelectionRevision;
        private bool horizonUp = true;

        private readonly record struct ViewportRaster(Rect Display, Rect Bounds, int Width, int Height);
        private readonly record struct ShadowRequest(int PreviewSize, ViewportRaster? Detail);

        private bool photoMode;
        private bool IsPhoto => globe.HasValue ? globePhoto : photoMode;
        private bool GlobePreview => rotateDrag && movedDuringDrag && globe.HasValue;

        // The dock hosts these controls in its wrapping header. The Atlas view still
        // owns their namescope and rendering handlers.
        public ControlGroup Options => OptionsGroup;

        public LunarAtlasView() {
            InitializeComponent();
            // ElementName bindings inside the Options group follow its new parent.
            // Keep a local scope for the width and readout bindings when it's hosted there.
            var optionsScope = new NameScope();
            NameScope.SetNameScope(OptionsGroup, optionsScope);
            optionsScope.RegisterName(nameof(Toolbar), Toolbar);
            optionsScope.RegisterName(nameof(FeatureDetail), FeatureDetail);
            optionsScope.RegisterName(nameof(ShadowLevel), ShadowLevel);
            optionsScope.RegisterName(nameof(ImageContrast), ImageContrast);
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
            resizeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ResizePreview.SettleDelay };
            resizeTimer.Tick += (_, _) => {
                resizeTimer.Stop();
                if (IsVisible) UpdateViewport();
            };
            Loaded += (_, _) => Connect();
            Unloaded += (_, _) => Disconnect();
            DataContextChanged += (_, _) => Connect();
            IsVisibleChanged += (_, _) => Connect();
        }

        private void Connect() {
            var visibleDock = IsLoaded && IsVisible ? DataContext as PlannerDockableVM : null;
            if (ReferenceEquals(dock, visibleDock)) return;
            Disconnect();
            dock = visibleDock;
            if (dock == null) return;
            bool cacheChanged = ReadCacheSelectionRevision();
            if (craterCatalogRevision == 0 || cacheChanged) RefreshCraterCatalog();
            dock.PropertyChanged += OnDockChanged;
            LunarAtlasAssets.CacheSelectionChanged += OnCacheSelectionChanged;
            dock.AtlasFitRequested += OnFit;
            dock.AtlasSettings.PropertyChanged += OnSiteChanged;
            // The panel opens the way it was left. The three sliders and the shadow smoothing are
            // stored as they move, so reopening the dock does not quietly put the shipped numbers
            // back; only Reset All moves them, and then to the defaults on the Options page.
            FeatureDetail.Value = dock.AtlasSettings.AtlasOverlayDetail;
            ShadowLevel.Value = dock.AtlasSettings.AtlasShadowIntensity;
            ImageContrast.Value = dock.AtlasSettings.AtlasPhotoContrast;
            UpdateOverlays();
            ObserveAstrometry();
            UpdateZoomCap();
            UpdateViewport();
            RequestFrame();
        }

        private void Disconnect() {
            if (dock != null) {
                LunarAtlasAssets.CacheSelectionChanged -= OnCacheSelectionChanged;
                dock.PropertyChanged -= OnDockChanged;
                dock.AtlasFitRequested -= OnFit;
                dock.AtlasSettings.PropertyChanged -= OnSiteChanged;
                dock = null;
            }
            ObserveAstrometry();
            pending?.Cancel();
            pending = null;
            detailTimer?.Stop();
            detailPending?.Cancel();
            reliefTimer?.Stop();
            shadowPending?.Cancel();
            contrastTimer?.Stop();
            resizeTimer?.Stop();
            imagePending?.Cancel();
            if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
        }

        private void OnCacheSelectionChanged() {
            Dispatcher.InvokeAsync(() => {
                if (dock == null || !ReadCacheSelectionRevision()) return;
                RefreshCraterCatalog();
                UpdateZoomCap();
                InvalidateScene();
            });
        }

        private bool ReadCacheSelectionRevision() {
            if (cacheSelectionRevision == LunarAtlasAssets.CacheSelectionRevision) return false;
            cacheSelectionRevision = LunarAtlasAssets.CacheSelectionRevision;
            showRobbins = true;
            displayed = null;
            return true;
        }

        private void ObserveAstrometry() {
            var active = dock?.AtlasSettings.ActiveAstrometry;
            if (ReferenceEquals(astrometry, active)) return;
            if (astrometry != null) astrometry.PropertyChanged -= OnAstrometryChanged;
            astrometry = active;
            if (astrometry != null) astrometry.PropertyChanged += OnAstrometryChanged;
        }

        private void OnSiteChanged(object sender, PropertyChangedEventArgs e) {
            if (e.PropertyName == nameof(PluginSettings.AtlasGpuPhoto)) {
                Dispatcher.InvokeAsync(async () => {
                    if (dock?.AtlasSettings.AtlasGpuPhoto == true && displayed is { Photo: true, Globe: null }) {
                        await LunarGpuPhoto.Warm();
                        if (dock?.AtlasSettings.AtlasGpuPhoto == true) RequestDetail();
                    } else {
                        _ = Task.Run(LunarGpuPhoto.Clear);
                        RequestDetail();
                    }
                });
                return;
            }
            if (e.PropertyName == nameof(PluginSettings.AtlasGpuRelief)) {
                if (dock?.AtlasSettings.AtlasGpuRelief != true) _ = Task.Run(LunarGpuRelief.Clear);
                Dispatcher.InvokeAsync(() => {
                    if (dock?.AtlasSettings.AtlasGpuRelief == true && displayed is { Photo: true, Globe: null })
                        _ = Task.Run(LunarGpuRelief.Warm);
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
            if (e.PropertyName == nameof(PlannerDockableVM.AtlasInstant)) RequestFrame();
            if (e.PropertyName == nameof(PlannerDockableVM.AtlasZoom)) UpdateViewport();
            if (e.PropertyName == nameof(PlannerDockableVM.AtlasFullShadowResolution)) RefreshShadowQuality();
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
        private int ReliefPixels {
            get {
                if (dock?.AtlasFullShadowResolution != true) return ReliefSize;
                double pixels = FitDiameter * (dock?.AtlasZoom ?? 1) * VisualTreeHelper.GetDpi(Viewport).DpiScaleX;
                return (int)Math.Clamp(Math.Round(pixels / 256) * 256, ReliefSize, MaxReliefSize);
            }
        }

        private async void RequestFrame() {
            if (dock == null) return;
            var site = dock.AtlasSettings.EffectiveAtlasSite();
            var request = (Instant: dock.AtlasInstant, Site: site.GetValueOrDefault(), Horizon: horizonUp,
                NightVision: dock.AtlasSettings.Scheme == ChartScheme.Night, Photo: IsPhoto,
                PolarPhoto: IsPhoto && LunarPolarPhoto.Enabled, RegionalPhoto: IsPhoto ? LunarRegionalPhoto.Selected() : null,
                WacPhoto: IsPhoto && LunarWacPhoto.Enabled, Globe: globe, Preview: GlobePreview);
            if (site.HasValue && displayed == request) return;
            bool globeTransition = request.Globe.HasValue || projection is { IsGlobe: true };
            var previewGeometry = request.Preview && displayed is { } previous &&
                previous.Instant == request.Instant && previous.Site == request.Site ? projection?.Geometry : null;
            pending?.Cancel();
            pending = null;
            reliefTimer.Stop();
            shadowPending?.Cancel();
            contrastTimer.Stop();
            imagePending?.Cancel();
            displayed = null;
            if (!request.Preview) projection = null;
            refinedShadow = null;
            shadowHistory.Clear();
            ClearDetail(keepImage: site.HasValue && !globeTransition);
            Status.Text = !site.HasValue ? "Set an observer location in the N.I.N.A. profile or Unphased options."
                : request.Preview ? string.Empty : "Rendering Moon…";
            if (!site.HasValue) {
                Map.SetShadowMask(null);
                Map.SetFrame(null, !request.Photo, request.NightVision);
                Surface.Source = SlopeSurface.Source = null;
                DiskLayer.Visibility = System.Windows.Visibility.Collapsed;
                dock.SetAtlasConsole(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
                return;
            }

            double contrast = ImageContrast.Value;
            bool warmGpu = request.Photo && !request.Globe.HasValue && !request.Preview
                && dock?.AtlasSettings.AtlasGpuRelief == true;
            if (request.Photo && !request.Globe.HasValue && !request.Preview && dock?.AtlasSettings.AtlasGpuPhoto == true)
                _ = LunarGpuPhoto.Warm();
            using var job = new CancellationTokenSource();
            pending = job;
            try {
                if (!request.Preview) await Task.Delay(90, job.Token).ConfigureAwait(false);
                var frame = await renders.RunAsync(() => {
                    if (warmGpu) LunarGpuRelief.Warm();
                    var geometry = previewGeometry ?? LunarAtlasGeometry.Calculate(request.Instant, request.Site);
                    var projection = new LunarProjection(geometry, request.Horizon, request.Globe);
                    int size = request.Preview ? GlobePreviewSize
                        : projection.IsGlobe ? GlobePhotoSize : LunarAtlasRenderer.FrameSize;
                    var photo = request.Photo
                        ? RenderViewPhoto(projection, new Rect(-1, -1, 2, 2), size, size, job.Token,
                            request.NightVision, request.PolarPhoto && !request.Preview,
                            request.Preview ? null : request.RegionalPhoto, contrast)
                        : default;
                    return (Projection: projection, Photo: photo,
                        Readout: request.Preview ? default : ConsoleReadouts(request.Instant, request.Site, geometry));
                }, job.Token).ConfigureAwait(false);
                await PublishOnUi(() => {
                    if (pending != job || job.IsCancellationRequested) return;
                    // Site and palette notifications can race the render worker.
                    if (dock.AtlasSettings.EffectiveAtlasSite() != request.Site ||
                        (dock.AtlasSettings.Scheme == ChartScheme.Night) != request.NightVision) {
                        RequestFrame();
                        return;
                    }
                    Surface.Source = frame.Photo.Unlit;
                    SlopeSurface.Source = frame.Photo.Lit;
                    projection = frame.Projection;
                    Map.SetShadowMask(null);
                    Map.SetFrame(projection, !request.Photo, request.NightVision, movingGlobe: request.Preview);
                    if (!request.Preview) {
                        ShowFeature(Map.Selected);
                        dock.SetAtlasConsole(frame.Readout.Ra, frame.Readout.Dec, frame.Readout.Alt,
                            frame.Readout.Az, frame.Readout.Phase);
                    }
                    displayed = request;
                    DiskLayer.Visibility = request.Photo ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
                    Status.Text = string.Empty;
                    UpdateViewport();
                    if (ShadowLevel.Value > 0 && !frame.Projection.IsGlobe) {
                        reliefTimer.Stop();
                        RefreshShadowMask();
                    }
                    if (request.Photo && ImageContrast.Value != contrast) {
                        contrastTimer.Stop();
                        contrastTimer.Start();
                    }
                });
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
            } catch (Exception ex) {
                await PublishOnUi(() => {
                    if (pending != job) return;
                    Status.Text = "Unable to render the lunar atlas.";
                    Logger.Error("Unphased could not render the lunar atlas.", ex);
                });
            } finally {
                await PublishOnUi(() => {
                    if (pending != job) return;
                    pending = null;
                    // Coalesce mouse motion while the preview renderer is busy.
                    if (GlobePreview && globe != request.Globe) RequestFrame();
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
            menu.Items.Add(ModeOption("Moon North Up", "Keeps the Moon’s north pole at the top for comparing features with lunar maps.", !horizonUp, () => horizonUp = false));
            OpenMenu(Orientation, menu);
        }

        private void OnDisplayMode(object sender, RoutedEventArgs e) {
            var menu = new ContextMenu();
            menu.Items.Add(ModeOption("Atlas", "Draws Earth's view with surface and mare colours, feature outlines and labels.", !photoMode && !globe.HasValue, () => SetPhotoMode(false)));
            menu.Items.Add(ModeOption("Photo", "Shows Earth's view with the selected photo and lunar overlays.", photoMode && !globe.HasValue, () => SetPhotoMode(true)));
            menu.Items.Add(ModeOption("Globe view", "Rotate the vector globe. Shift-drag to pan. Fit restores Earth's view.",
                globe.HasValue && !globePhoto, () => OpenGlobe(false)));
            menu.Items.Add(ModeOption("Globe photo", "Rotate the photographic globe. Fine imagery returns when you release the mouse.",
                globe.HasValue && globePhoto, () => OpenGlobe(true)));
            OpenMenu(DisplayMode, menu);
        }

        private MenuItem ModeOption(string label, string description, bool selected, Action select) {
            var item = MenuEntry(label, selected ? $"Currently selected. {description}" : description);
            item.IsCheckable = true;
            item.IsChecked = selected;
            item.IsEnabled = !selected;
            item.Click += (_, _) => {
                if (selected) return;
                select();
                RequestFrame();
            };
            return item;
        }

        private void SetPhotoMode(bool photo) {
            photoMode = photo;
            SetGlobe(null);
        }

        private void OpenGlobe(bool photo) {
            globePhoto = photo;
            SetGlobe(globe ?? (projection is { } frame
                ? LunarGlobeView.FromObserver(frame.Geometry.Observer) : default(LunarGlobeView)));
        }

        private void SetGlobe(LunarGlobeView? view) {
            globe = view;
            ((TextBlock)DisplayMode.Content).Text = view.HasValue ? (globePhoto ? "Globe photo ▾" : "Globe ▾") : "Display mode ▾";
            Orientation.IsEnabled = !view.HasValue;
            ShadowLevel.IsEnabled = !view.HasValue;
            PhotoContrast.Visibility = IsPhoto ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            UpdateZoomCap();
        }

        private void OnResetOptions(object sender, RoutedEventArgs e) {
            if (dock == null) return;
            // The button returns the Atlas to the values recorded as defaults on the Options
            // page, which start out as the shipped ones. What it does not touch is the mode, the
            // orientation and the chosen maps: those are how the view was left, not a default.
            var settings = dock.AtlasSettings;
            settings.ResetAtlasDefaults(resetBehaviour: true);
            FeatureDetail.Value = settings.AtlasOverlayDetail;
            ShadowLevel.Value = settings.AtlasShadowIntensity;
            ImageContrast.Value = settings.AtlasPhotoContrast;
            // The Robbins overlay layer is a data choice like the map selection, not a behaviour
            // default, so someone who turned it off stays with it off.
            RequestFrame();
        }

        private void InvalidateScene() {
            displayed = null;
            RequestFrame();
        }

        private void UpdateOverlays() {
            var settings = dock?.AtlasSettings;
            Map.SetOverlays(settings?.AtlasGrid == true, ShadowLevel.Value,
                settings?.AtlasNightLabels == true,
                (settings?.AtlasOverlayColorBrush ?? PlannerPalette.AtlasOverlayDefault).Color,
                (settings?.AtlasGridColorBrush ?? PlannerPalette.AtlasGridDefault).Color,
                settings?.AtlasNightInvert != false, settings?.AtlasLandings != false,
                PlannerPalette.ParseHex(settings?.AtlasSurfaceColor), PlannerPalette.ParseHex(settings?.AtlasMareColor));
            Map.SetLabelStyle(settings?.AtlasLabelSize ?? 0, settings?.AtlasHighContrastLabels == true);
            ShowFeature(Map.Selected);
        }

        private void OnShadowStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            // The initial XAML value fires this handler before the rest of the view exists.
            if (Map == null || ShadowLevel == null) return;
            if (dock != null) dock.AtlasSettings.AtlasShadowIntensity = ShadowLevel.Value;
            UpdateOverlays();
            if (ShadowLevel.Value == 0) shadowPending?.Cancel();
            ScheduleShadowRefresh();
        }

        private void OnDetailLevelChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            // The initial XAML value fires this handler before the rest of the view exists.
            if (Map == null || FeatureDetail == null) return;
            if (dock != null) dock.AtlasSettings.AtlasOverlayDetail = FeatureDetail.Value;
            Map.SetLevels(FeatureDetail.Value);
        }

        private CancellationTokenSource downloadJob;

        private void OnDownloadElevation(object sender, RoutedEventArgs e) => OpenNasaMenu(DownloadElevation, true);

        private void OnDownloadColor(object sender, RoutedEventArgs e) => OpenNasaMenu(DownloadColor, false);

        private void OnOverlayOptions(object sender, RoutedEventArgs e) {
            if (downloadJob != null) { downloadJob.Cancel(); return; }
            var menu = new ContextMenu();
            var namedFeatures = MenuEntry(FeatureDetail.Value > 0 ? "IAU named features (active)" : "IAU named features (bundled)",
                "The built-in catalogue of named lunar features. Use Overlay Details to change which names and outlines appear. Off hides this layer.");
            namedFeatures.IsEnabled = false;
            menu.Items.Add(namedFeatures);
            if (dock is { } owner) {
                var settings = owner.AtlasSettings;
                menu.Items.Add(MenuAction(settings.AtlasLandings ? "Landing and impact sites (active)" : "Landing and impact sites (bundled)",
                    $"Shows crewed and robotic landings, crash sites and planned impacts. Select to {(settings.AtlasLandings ? "hide" : "show")} this layer.",
                    () => settings.AtlasLandings = !settings.AtlasLandings));
            }
            menu.Items.Add(new Separator());
            const string robbinsDescription = "Adds unnamed crater outlines and catalogue IDs at close zoom.";
            if (!File.Exists(LunarAtlasAssets.RobbinsCachePath)) {
                menu.Items.Add(MenuAction("Robbins crater overlay (available)",
                    $"{robbinsDescription} One-time 92 MiB USGS download.",
                    DownloadRobbins));
            } else {
                var active = showRobbins && craterCatalog != null && FeatureDetail.Value > 0;
                var robbins = MenuEntry(active ? "Robbins crater overlay (active)" : "Robbins crater overlay (installed)",
                    $"{robbinsDescription} The cache works offline.");
                var toggleDescription = craterCatalog == null ? "Available once the installed cache has loaded."
                    : showRobbins ? "Hide the Robbins layer and keep its cache for offline use."
                    : "Show the Robbins layer at close zoom when Overlay Details is above Off.";
                var toggle = MenuAction(showRobbins ? "Hide overlay" : "Show overlay", toggleDescription, () => {
                    showRobbins = !showRobbins;
                    ApplyCraterCatalog();
                });
                toggle.IsEnabled = craterCatalog != null;
                robbins.Items.Add(toggle);
                robbins.Items.Add(MenuAction("Remove cache",
                    "Frees the crater cache. Select to review.",
                    RemoveRobbins));
                menu.Items.Add(robbins);
            }
            OpenMenu(OverlayOptions, menu);
        }

        private void OpenNasaMenu(Button button, bool elevation) {
            if (downloadJob != null) { downloadJob.Cancel(); return; }
            var selected = LunarAtlasAssets.Selected(elevation);
            var menu = new ContextMenu();
            // The photo size comes from the code that loads the texture, because a hand-written number
            // here went stale when the bundled map became the 4K derivative and made the 8K download look
            // redundant. The bundled elevation row stays literal until something else owns that number.
            var bundled = elevation ? "Bundled elevation · 1,024 × 512"
                : $"Bundled photo · {LunarAtlasRenderer.BundledColorWidth:N0} × {LunarAtlasRenderer.BundledColorWidth / 2:N0}";
            // Tooltips say only what the header cannot: the header already carries the name, the size and
            // the download size. Source, free space and what a map is used for live in the confirm dialog,
            // which is where the decision is actually made.
            var useBundled = MenuAction(selected == null ? "✓ " + bundled : "Use " + bundled,
                selected == null ? "Currently selected. Built in, no download."
                    : "Switch to the built-in map, no download.",
                () => ApplyNasaSelection(elevation, null));
            useBundled.IsEnabled = selected != null;
            menu.Items.Add(useBundled);
            menu.Items.Add(new Separator());
            foreach (var asset in elevation ? LunarAtlasAssets.ElevationOptions : LunarAtlasAssets.PhotoOptions) {
                long installed = LunarAtlasAssets.CacheBytes(asset.Path);
                if (installed == 0) {
                    if (LunarAtlasAssets.SourcePresent(asset)) {
                        menu.Items.Add(MenuAction(asset.MenuText,
                            "A copy of this file is already in the Unphased folder. Click to verify and install, no download.",
                            () => ConfirmNasaLocal(button, asset)));
                        continue;
                    }
                    menu.Items.Add(MenuAction(asset.MenuText,
                        "Downloads once from NASA. Select to see the source, free space and what it is used for.",
                        () => ConfirmNasaDownload(button, asset)));
                    continue;
                }
                var entry = MenuEntry(asset.MenuText + (asset == selected ? " (active)" : " (installed)"),
                    $"Offline cache · {FormatBytes(installed)}.");
                var use = MenuAction("Use this map", asset == selected ? "Already selected."
                    : elevation ? "Terrain lighting and shadows use this grid in both modes."
                    : "Photo mode draws the Moon with this map.", () => ApplyNasaSelection(elevation, asset));
                use.IsEnabled = asset != selected;
                entry.Items.Add(use);
                entry.Items.Add(MenuAction($"Remove cache ({FormatBytes(installed)})",
                    "Delete this cache. Select to see what falls back.",
                    () => ConfirmNasaRemoval(asset)));
                menu.Items.Add(entry);
            }
            // Polar terrain is its own group rather than another row in the elevation list, because it is
            // not an alternative to the elevation grid: it replaces the coarse rows the grid has between
            // 75 and 90 degrees, and stays chosen independently of which grid is active everywhere else.
            if (elevation) AddPolarRows(menu, button);
            else {
                AddPolarPhotoRow(menu, button);
                AddWacPhotoRows(menu, button);
                AddRegionalPhotoRows(menu, button);
            }
            OpenMenu(button, menu);
        }

        private void AddPolarPhotoRow(ContextMenu menu, Button button) {
            menu.Items.Add(new Separator());
            bool enabled = LunarPolarPhoto.Enabled;
            long bytes = LunarPolarPhoto.InstalledBytes;
            var entry = MenuEntry("WAC_EMP north polar colour · 200 m/pixel"
                + (enabled ? " (active)" : bytes > 0 ? " (installed)" : ""),
                "Uses WAC colour north of 68° where valid. The selected base photo fills gaps.");
            if (bytes == 0) {
                bool local = LunarPolarPhoto.LocalNorthSourcesPresent;
                entry.Items.Add(MenuAction(local ? "Verify and install local IMG files…" : "Download north polar colour…",
                    "Review the source, size and free space before installing.", () => DownloadPolarPhoto(button, local)));
            }
            entry.Items.Add(MenuAction(bytes > 0 ? "Replace local cache…" : "Import local cache…",
                "Select the .tiles archive prepared from the published WAC_EMP bands.",
                () => ImportPolarPhoto(button)));
            if (bytes > 0) {
                entry.Items.Add(MenuAction(enabled ? "Turn off" : "Use north polar colour",
                    "The Atlas remembers this choice.", () => ApplyPolarPhoto(!enabled)));
                entry.Items.Add(MenuAction($"Remove cache ({FormatBytes(bytes)})",
                    "Free the installed copy and return to the selected base photo.",
                    () => RemovePolarPhoto(bytes)));
            }
            menu.Items.Add(entry);
        }

        private void DownloadPolarPhoto(Button button, bool local) {
            string transfer = local ? "Uses the three original IMG files in the Atlas cache folder and keeps them there."
                : "Downloads the original 643, 566 and 415 nm north bands from LROC PDS (about 993 MiB total). "
                  + "The source page lists each filename for manual downloading.";
            string free = local ? "160 MiB" : FormatBytes(LunarPolarPhoto.NorthFreeBytes);
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), "WAC_EMP north polar colour",
                    $"{transfer}\n\nAllow {free} of free space. The offline cache is about 90 MiB. "
                    + "Colour blends in from 68° to 72° north and uses the selected base photo where data is missing. "
                    + "Conversion may take longer on slower PCs. You can turn the layer off at any time.\n\n"
                    + LunarPolarPhoto.NorthCredit, LunarPolarPhoto.NorthSource, local ? "Verify and install" : "Download")) return;
            StartDownload(button, (progress, token) => LunarPolarPhoto.DownloadNorthAsync(local, progress, token),
                () => ApplyPolarPhoto(true), "Could not install WAC_EMP north polar colour.");
        }

        private void ImportPolarPhoto(Button button) {
            var picker = new Microsoft.Win32.OpenFileDialog {
                Title = "Choose the prepared WAC_EMP north colour cache",
                Filter = "Lunar polar colour cache (*.tiles)|*.tiles",
                CheckFileExists = true,
                FileName = LunarPolarPhoto.NorthPilotKey + ".tiles",
            };
            var owner = Window.GetWindow(this);
            if (picker.ShowDialog(owner) != true) return;
            if (!LunarAtlasDetailDialog.Confirm(owner, "WAC_EMP north polar colour",
                    "Verify and install this local cache? The Atlas keeps the original file and enables "
                    + "the installed copy in Photo mode.\n\n" + LunarPolarPhoto.NorthCredit,
                    LunarPolarPhoto.NorthSource, "Verify and install")) return;
            StartDownload(button, (progress, token) => LunarPolarPhoto.ImportNorthAsync(picker.FileName, progress, token),
                () => ApplyPolarPhoto(true), "Could not import the WAC_EMP north cache.");
        }

        private void RemovePolarPhoto(long bytes) {
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), "WAC_EMP north polar colour",
                    $"Remove the installed {FormatBytes(bytes)} cache? Photo mode will use the selected base image.",
                    LunarPolarPhoto.NorthSource, "Remove")) return;
            LunarPolarPhoto.RemoveInstalled();
            ApplyPolarPhoto(false);
        }

        private void ApplyPolarPhoto(bool enabled) {
            LunarPolarPhoto.SelectInstalled(enabled);
            UpdateZoomCap();
            if (IsPhoto) InvalidateScene();
        }

        private void AddRegionalPhotoRows(ContextMenu menu, Button button) {
            var selected = LunarRegionalPhoto.Selected();
            var section = MenuEntry("Regional photos", "Optional local imagery for deep zoom.");
            foreach (var option in LunarRegionalPhoto.Options) {
                long bytes = option.InstalledBytes;
                var row = MenuEntry(option.Name + (option == selected ? " (active)" : option.IsInstalled ? " (installed)" : ""),
                    option.Description);
                row.Items.Add(MenuAction(bytes > 0 ? "Replace local cache…" : "Import local cache…",
                    "Choose the matching prepared regional .tiles package.", () => ImportRegionalPhoto(button, option)));
                if (option.IsInstalled && option != selected)
                    row.Items.Add(MenuAction("Use this regional photo", "The Atlas remembers which regional photo you select.",
                        () => ApplyRegionalPhoto(option)));
                if (bytes > 0)
                    row.Items.Add(MenuAction(option.IsNativeKaguya
                            ? $"Remove Copernicus package ({FormatBytes(bytes)})" : $"Remove cache ({FormatBytes(bytes)})",
                        "Remove the installed copy.",
                        () => RemoveRegionalPhoto(option, bytes)));
                section.Items.Add(row);
            }
            if (selected != null) {
                var centre = MenuAction("Centre on Copernicus", "Centre the current view at 9.62°N, 20.08°W.",
                    CentreOnCopernicus);
                centre.IsEnabled = IsPhoto && projection.HasValue;
                section.Items.Add(centre);
                section.Items.Add(MenuAction("Turn off regional photo", "Keep the regional caches for later use.",
                    () => ApplyRegionalPhoto(null)));
            }
            menu.Items.Add(section);
        }

        private void AddWacPhotoRows(ContextMenu menu, Button button) {
            bool enabled = LunarWacPhoto.Enabled;
            var group = MenuEntry("WAC_EMP sector photos" + (enabled ? " (active)" : ""),
                "Optional deep-zoom colour by area. The selected base photo fills gaps.");
            var toggle = MenuAction(enabled ? "Turn off WAC sectors" : "Use installed WAC sectors",
                "Keep installed caches available for later use.", () => ApplyWacPhoto(!enabled));
            toggle.IsEnabled = enabled || LunarWacPhoto.HasInstalled;
            group.Items.Add(toggle);
            var full = MenuEntry("Full set", "Build all eight sectors and both polar caps in one job.");
            foreach (int pitch in new[] { 304, 152 }) {
                var plan = new LunarWacBatch(pitch);
                string title = pitch == 304 ? "304 ppd · colour + brightness detail" : "152 ppd · colour";
                var tier = MenuEntry(title + (plan.Pending == 0 ? " (covered)" : ""),
                    plan.Pending == 0 ? "All ten zones are already covered by installed caches."
                        : "Completed sectors are kept and skipped on the next run.");
                if (plan.Pending > 0) {
                    if (plan.DownloadBytes > 0)
                        tier.Items.Add(MenuAction("Download and build full set…", "Fetch the missing LROC bands and build the remaining caches.",
                            () => InstallWacFullSet(button, pitch, import: false)));
                    else
                        tier.Items.Add(MenuAction("Build from local files…", "Use the originals already in the standard local folders.",
                            () => InstallWacFullSet(button, pitch, import: false)));
                    tier.Items.Add(MenuAction("Build full set from downloaded files…", "Choose the WAC_EMP folder created by the download script.",
                        () => InstallWacFullSet(button, pitch, import: true)));
                }
                full.Items.Add(tier);
            }
            group.Items.Add(full);
            group.Items.Add(new Separator());
            foreach (var sector in LunarWacPhoto.Products.GroupBy(product => product.Code)) {
                var area = MenuEntry(sector.First().Name, "Choose a WAC_EMP photo tier for this area.");
                var active = enabled ? sector.FirstOrDefault(product => product.InstalledBytes > 0) : null;
                foreach (var product in sector) {
                    long bytes = product.InstalledBytes;
                    if (bytes == 0 && LunarWacPhoto.IncludedWithDetail(product)) continue;
                    var plan = new LunarWacInstallation(product);
                    var row = MenuEntry((product.Pitch == 304 ? "304 ppd · colour + brightness detail" : "152 ppd · colour")
                        + (product == active ? " (active)" : bytes > 0 ? " (installed)" : ""), bytes > 0 ? $"Offline cache · {FormatBytes(bytes)}."
                            : plan.DownloadBytes == 0 ? "All original IMG files are available locally."
                            : $"LROC originals still needed · {FormatBytes(plan.DownloadBytes)}.");
                    string buildText = plan.DownloadBytes > 0 ? "Download and build cache…"
                        : bytes > 0 ? "Verify and rebuild cache…" : "Verify and build cache…";
                    if (bytes == 0 || plan.DownloadBytes == 0)
                        row.Items.Add(MenuAction(buildText, "Review the LROC files and available storage before installing.",
                            () => InstallWacPhoto(button, product)));
                    if (bytes > 0)
                        row.Items.Add(MenuAction($"Remove cache ({FormatBytes(bytes)})", "Delete the installed copy.", () => {
                            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), product.Name,
                                    $"Remove the installed {product.Pitch} ppd cache ({FormatBytes(bytes)})?",
                                    LunarPolarPhoto.NorthSource, "Remove")) return;
                            product.Remove();
                            ApplyWacPhoto(LunarWacPhoto.Enabled);
                        }));
                    area.Items.Add(row);
                }
                group.Items.Add(area);
            }
            UseWacMenuForeground(group);
            menu.Items.Add(group);
        }

        private static void UseWacMenuForeground(MenuItem item) {
            if (item.IsEnabled) item.SetResourceReference(ForegroundProperty, "PrimaryBrush");
            foreach (var child in item.Items.OfType<MenuItem>()) UseWacMenuForeground(child);
        }

        private void InstallWacFullSet(Button button, int pitch, bool import) {
            var owner = Window.GetWindow(this);
            string archive = null;
            if (import) {
                var picker = new Microsoft.Win32.OpenFolderDialog {
                    Title = "Choose the WAC_EMP folder created by the downloader",
                    InitialDirectory = Directory.Exists(LunarWacInstallation.DefaultArchive) ? LunarWacInstallation.DefaultArchive
                        : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                };
                if (picker.ShowDialog(owner) != true) return;
                archive = picker.FolderName;
            }

            var plan = new LunarWacBatch(pitch, archive);
            if (plan.Pending == 0) {
                ActivateFullWacSet();
                return;
            }
            var problems = plan.ArchiveProblems();
            if (problems.Length > 0) {
                string rest = problems.Length > 4 ? $"\n… plus {problems.Length - 4} more" : "";
                System.Windows.MessageBox.Show("Select the WAC_EMP folder containing equatorial and the polar folders.\n\n"
                    + string.Join("\n", problems.Take(4)) + rest + "\n\nRerun the downloader for this folder to finish the set.",
                    "Incomplete WAC_EMP archive", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string input = import ? $"Use the IMG originals in\n{archive}\n\n"
                : plan.DownloadBytes > 0 ? $"Download {FormatBytes(plan.DownloadBytes)} of missing LROC originals.\n\n"
                : "Use the local IMG originals.\n\n";
            string detail = pitch == 304 ? " These caches include 152 ppd colour. Polar fine detail uses the measured registration." : "";
            string message = input + $"Build {plan.Pending} sector caches. {plan.AlreadyInstalled} already installed will be skipped."
                + detail + $"\n\nAllow up to {FormatBytes(plan.MaximumFreeBytes)} of free space based on the cache limits. "
                + "The Atlas builds one sector at a time. Click Base photo again to cancel and keep completed caches. "
                + "Existing originals stay in place.";
            if (!LunarAtlasDetailDialog.Confirm(owner, $"WAC_EMP full set · {pitch} ppd", message,
                    LunarPolarPhoto.NorthSource, plan.DownloadBytes > 0 ? "Download and build" : "Verify and build",
                    showSource: plan.DownloadBytes > 0)) return;
            StartDownload<LunarWacBatchProgress>(button, plan.InstallAsync, ActivateFullWacSet,
                "WAC_EMP full-set installation stopped. Completed sectors are available in Base photo.",
                step => step.Fraction >= 1 ? $"WAC {step.Current}/{step.Total} · Building…"
                    : $"WAC {step.Current}/{step.Total} · {step.Sector} {step.Fraction:P0}", showDetails: true);
        }

        private void ActivateFullWacSet() {
            LunarWacPhoto.Select(true);
            LunarAtlasAssets.PreferWacAtCopernicus();
            RefreshRegionalPhoto();
        }

        private void InstallWacPhoto(Button button, LunarWacProduct product) {
            var plan = new LunarWacInstallation(product);
            bool download = plan.DownloadBytes > 0;
            var local = plan.LocalPaths.ToArray();
            var missing = plan.Missing.ToArray();
            string transfer = download ? $"Download {FormatBytes(plan.DownloadBytes)} from LROC PDS.\n"
                + string.Join("\n", missing.Select(source => source.FileName)) + "\n\n" : "";
            string existing = local.Length == 0 ? "" : "Use these local originals\n" + string.Join("\n", local) + "\n\n";
            string detail = product is { Polar: true, Pitch: 304 }
                ? " Polar brightness detail is used where registration passed, with 152 ppd colour elsewhere."
                : "";
            string storage = $"Allow at least {FormatBytes(plan.FreeBytes)} free for installation. The Atlas verifies each IMG's SHA-256 "
                + "and builds an offline cache. Existing originals stay in place. Atlas downloads are temporary."
                + detail + "\n\n" + LunarPolarPhoto.NorthCredit;
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), $"WAC_EMP {product.Pitch} ppd · {product.Name}",
                    transfer + existing + storage, missing.Length == 1 ? missing[0].Url : LunarPolarPhoto.NorthSource,
                    download ? "Download and build" : "Verify and build cache", showSource: download,
                    folderLabel: "Manual download folder. Place the listed IMG files here, then reopen the sector menu.")) return;
            StartDownload(button, plan.InstallAsync, () => ApplyWacPhoto(true), "Could not verify or install the WAC_EMP sector.");
        }

        private void ApplyWacPhoto(bool enabled) {
            LunarWacPhoto.Select(enabled);
            RefreshRegionalPhoto();
        }

        private void ImportRegionalPhoto(Button button, LunarRegionalPhoto option) {
            var owner = Window.GetWindow(this);
            var picker = new Microsoft.Win32.OpenFileDialog {
                Title = "Choose the prepared Copernicus photo cache",
                Filter = "Lunar regional photo cache (*.tiles)|*.tiles",
                CheckFileExists = true,
                FileName = option.Key + ".tiles",
            };
            if (picker.ShowDialog(owner) != true) return;
            string size = FormatBytes(new FileInfo(picker.FileName).Length);
            if (!LunarAtlasDetailDialog.Confirm(owner, option.Name,
                    option.Description + $"\n\nThe {size} local package is verified and copied for offline use. "
                    + "The selected base photo fills gaps. At the highest zoom, full-resolution shadows may take longer."
                    + "\n\n" + option.Credit, option.Source, "Verify and install")) return;
            StartDownload(button, (progress, token) => option.ImportAsync(picker.FileName, progress, token),
                () => ApplyRegionalPhoto(option), "Could not import the Copernicus photo cache.");
        }

        private void RemoveRegionalPhoto(LunarRegionalPhoto option, long bytes) {
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), option.Name,
                    $"Remove the installed {FormatBytes(bytes)} regional photo?", option.Source, "Remove")) return;
            option.Remove();
            RefreshRegionalPhoto();
        }

        private void ApplyRegionalPhoto(LunarRegionalPhoto option) {
            LunarRegionalPhoto.Select(option);
            RefreshRegionalPhoto();
        }

        private void RefreshRegionalPhoto() {
            LunarGpuPhoto.InvalidateSourceFiles();
            UpdateZoomCap();
            if (IsPhoto) InvalidateScene();
        }

        private void CentreOnCopernicus() {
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

        private void AddPolarRows(ContextMenu menu, Button button) {
            menu.Items.Add(new Separator());
            var heading = MenuEntry("Polar terrain",
                "LOLA grids for 75 to 90 degrees at both poles, chosen separately from the elevation grid.");
            heading.IsEnabled = false;
            menu.Items.Add(heading);
            var selected = LunarAtlasAssets.SelectedPolar();
            foreach (var tier in LunarAtlasAssets.PolarTiers) {
                if (!tier.Installed) {
                    if (tier.SourcesPresent) {
                        menu.Items.Add(MenuAction(tier.MenuText,
                            "Copies of both cap files are already in the Unphased folder. Click to verify and install, no download.",
                            () => ConfirmPolarLocal(button, tier)));
                        continue;
                    }
                    menu.Items.Add(MenuAction(tier.MenuText,
                        "Downloads both caps once from NASA. Select to see the source, free space and what they are used for.",
                        () => ConfirmPolarDownload(button, tier)));
                    continue;
                }
                var entry = MenuEntry(tier.MenuText + (Equals(tier, selected) ? " (active)" : " (installed)"),
                    $"Offline caches, both caps · {FormatBytes(tier.CacheBytes)}.");
                var use = MenuAction("Use at the poles", Equals(tier, selected) ? "Already selected."
                    : "Terrain shading uses these caps between 75 and 90 degrees, and the selected grid elsewhere.",
                    () => ApplyPolarSelection(tier));
                use.IsEnabled = !Equals(tier, selected);
                entry.Items.Add(use);
                if (selected != null) entry.Items.Add(MenuAction("Use the elevation grid at the poles too",
                    "Turn the polar caps off and keep their caches for offline use.",
                    () => ApplyPolarSelection(null)));
                entry.Items.Add(MenuAction($"Remove caches ({FormatBytes(tier.CacheBytes)})",
                    "Delete both cap caches. Select to review.",
                    () => ConfirmPolarRemoval(tier)));
                menu.Items.Add(entry);
            }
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

        // One line per map, now shown in the confirm dialog rather than the menu tooltip. The 8K sentence
        // matters most: it used to claim the same thing as the 16K row and once carried the bundled map's
        // resolution, which made the 8K download look pointless when it is not. The two full-size rows used
        // to be told apart by their bit depth alone, which left the actual difference - one is measurably
        // crisper, the other holds more colour - unstated.
        internal static string DescribeNasaAsset(LunarAtlasAssets.NasaAsset asset) {
            if (asset.Elevation)
                return asset.Tiled
                    ? "The 64-samples-per-degree elevation grid resolves finer shadows and slopes in both modes. Close zoom can take longer to render."
                    : "The 16-samples-per-degree elevation grid adds terrain detail over the bundled map with a smaller download than the 64 ppd grid.";
            if (asset.Source16Bit)
                return "The 2025 mosaic is that same map rebuilt in 16-bit colour: more colour and a wider tonal "
                    + "range, but measurably softer than the 2019 map wherever the source has data.";
            if (asset.Tiled)
                return "The 2019 mosaic is the same map in 8-bit colour: measurably crisper than the 2025 map, "
                    + "with subtler colour that a stretch brings out.";
            return asset.Width == LunarAtlasAssets.Color8kWidth
                ? "The 8K 2019 NASA mosaic holds twice the detail of the bundled photo; the gain shows in deep zoom on paper rather than on screen."
                : "The 16K 2019 NASA mosaic offers more image detail than the bundled photo and uses a smaller JPEG cache than the full-resolution maps.";
        }

        // Every colour map here is one rendering or another of the same LROC mosaic, and that mosaic stops
        // at ±70°. An observer comparing the two full-size maps near a pole is comparing two albedo fills,
        // which is not a difference anyone would guess from a menu, so it goes in the popup once.
        internal const string ColourSourceNote =
            "All four colour maps are renderings of the same LROC mosaic, 399 m per pixel at the equator. "
            + "That mosaic stops at ±70° latitude, so near either pole every one of them shows a low-resolution "
            + "albedo fill rather than surface detail.";

        private const string NasaCredit =
            "NASA Scientific Visualization Studio, CGI Moon Kit (Ernie Wright and Noah Petro).";

        // The cache folder only appears when the first map is installed, so an observer following the
        // manual route is handed a path that does not exist yet. Saying so above the path is the
        // difference between a folder they can paste into and a dead end in File Explorer.
        internal const string ManualFolderNote =
            "Local folder (create it yourself if it does not exist). Used for manual installation: place "
            + "the downloaded file here, then cancel this window and choose this map again to process it:";

        private void ConfirmNasaDownload(Button button, LunarAtlasAssets.NasaAsset asset) {
            var storage = asset.Tiled
                ? "Converted locally to a tiled offline cache. The original TIFF is discarded after conversion."
                : "Converted locally to a compressed offline cache. The original TIFF is discarded after conversion.";
            var note = asset.Elevation ? string.Empty : $"\n\n{ColourSourceNote}";
            var ask = $"{asset.MenuText}\n\n{DescribeNasaAsset(asset)}\n\n"
                + "Downloads once from NASA and verifies the SHA-256. Allow at least "
                + $"{FormatBytes(asset.MinimumFreeBytes)} free during installation. {storage}"
                + $"{note}\n\n{NasaCredit}";
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), asset.Name, ask,
                    asset.Url, $"Download {asset.Size}", true, ManualFolderNote)) return;
            StartDownload(button, (progress, token) => LunarAtlasAssets.DownloadAsync(asset, progress, token),
                () => ApplyNasaSelection(asset.Elevation, asset));
        }

        /// <summary>
        /// The second half of the manual route: the file is already in the folder, so this popup speaks
        /// only to someone who followed the instructions. No source link, no folder box, no restating
        /// what the map is - the body names the exact file that will be read, and the one question left
        /// is whether the observer has to clean up afterwards, which the text answers directly.
        /// </summary>
        private void ConfirmNasaLocal(Button button, LunarAtlasAssets.NasaAsset asset) {
            var source = LunarAtlasAssets.SourcePath(asset);
            var ask = $"{asset.MenuText}\n\nA file named {asset.File} is already in this folder:\n{source}\n\n"
                + "Unphased reads that file instead of downloading. The conversion writes a "
                + $"{FormatBytes(asset.ConvertedBytes)} offline cache beside it, so allow at least "
                + $"{FormatBytes(asset.LocalFreeBytes)} free on this drive. The source file is already "
                + "counted, so it is not asked for again. It checks the SHA-256 against NASA's before "
                + "converting, then deletes that file itself once the conversion succeeds, so there is "
                + "nothing to remove by hand. If the check fails, nothing is installed and the file stays "
                + $"where it is.\n\n{NasaCredit}";
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), asset.Name, ask,
                    asset.Url, "Verify and install", showSource: false)) return;
            StartDownload(button, (progress, token) => LunarAtlasAssets.InstallLocalAsync(asset, progress, token),
                () => ApplyNasaSelection(asset.Elevation, asset), "That file did not match");
        }

        private void ConfirmNasaRemoval(LunarAtlasAssets.NasaAsset asset) {
            var size = FormatBytes(LunarAtlasAssets.CacheBytes(asset.Path));
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), asset.Name,
                    $"Remove this map's {size} local cache? If it is active, the atlas will fall back to another installed map or the bundled map.",
                    asset.Url, "Remove")) return;
            File.Delete(asset.Path);
            RefreshNasaMaps(asset.Elevation);
        }

        private void ApplyNasaSelection(bool elevation, LunarAtlasAssets.NasaAsset asset) {
            LunarAtlasAssets.Select(elevation, asset);
            RefreshNasaMaps(elevation);
        }

        // The LOLA credit is deliberately not the SVS one: these grids are the LOLA team's own gridded
        // altimetry through the PDS Geosciences Node, not a NASA render of somebody else's mosaic.
        private const string LolaCredit =
            "NASA/GSFC and the LRO LOLA team (PI David E. Smith). Lunar Orbiter Laser Altimeter "
            + "Data Record, PDS Geosciences Node.";

        // One popup for both caps, because that is the decision being made: a machine with one cap
        // installed shades one pole in fine detail and the other in coarse, which reads as a rendering
        // fault rather than a half-finished install.
        private void ConfirmPolarDownload(Button button, LunarAtlasAssets.PolarTier tier) {
            var ask = $"{tier.MenuText}\n\n{DescribePolarTier(tier)}\n\n"
                + "Downloads both caps once from NASA and verifies each SHA-256. Allow at least "
                + $"{FormatBytes(tier.DownloadFreeBytes)} free during installation. Converted locally to tiled "
                + "offline caches; the original grids are discarded after conversion.\n\n{LolaCredit}";
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), tier.Name, ask,
                    LunarAtlasAssets.PolarDirectoryUrl, $"Download {tier.Size}", true, ManualFolderNote)) return;
            StartDownload(button, (progress, token) => LunarAtlasAssets.DownloadPolarAsync(tier, progress, token),
                () => ApplyPolarSelection(tier));
        }

        private void ConfirmPolarLocal(Button button, LunarAtlasAssets.PolarTier tier) {
            var ask = $"{tier.MenuText}\n\nCopies of both cap files are already in this folder:\n"
                + $"{LunarAtlasAssets.SourcePath(tier.North)}\n{LunarAtlasAssets.SourcePath(tier.South)}\n\n"
                + "Unphased reads those files instead of downloading. The conversion writes a "
                + $"{FormatBytes(tier.ConvertedBytes)} cache between them, so allow at least "
                + $"{FormatBytes(tier.LocalFreeBytes)} free on this drive. The source files are already "
                + "counted, so they are not asked for again. It checks the SHA-256 of each file against "
                + "NASA's before converting, then deletes both itself once both conversions succeed, so "
                + "there is nothing to remove by hand.\n\n{LolaCredit}";
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), tier.Name, ask,
                    LunarAtlasAssets.PolarDirectoryUrl, "Verify and install", showSource: false)) return;
            StartDownload(button, (progress, token) => LunarAtlasAssets.InstallLocalPolarAsync(tier, progress, token),
                () => ApplyPolarSelection(tier), "Those files did not match");
        }

        // The comparison the row is actually offering: the elevation grid in use is coarse near the poles
        // because an equirectangular grid spends most of its samples on the equator.
        internal static string DescribePolarTier(LunarAtlasAssets.PolarTier tier) {
            double gridMetres = LunarAtlasGeometry.RadiusKm * Math.PI / 180
                / LunarAtlasAssets.ElevationWidth * 1000;
            return $"LOLA's polar grids sample the surface every {tier.PixelMetres} m between 75 and 90 degrees, "
                + $"against about {gridMetres:F0} m where the 64 ppd elevation grid reaches the same latitude. "
                + "They sharpen terrain shading and slope light near the poles; they do not change the photo.";
        }

        private void ApplyPolarSelection(LunarAtlasAssets.PolarTier tier) {
            LunarAtlasAssets.SelectPolar(tier);
            RefreshNasaMaps(true);
        }

        private void ConfirmPolarRemoval(LunarAtlasAssets.PolarTier tier) {
            var size = FormatBytes(tier.CacheBytes);
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), tier.Name,
                    $"Remove both cap caches ({size})? Terrain between 75 and 90 degrees falls back to the "
                    + "selected elevation grid.", LunarAtlasAssets.PolarDirectoryUrl, "Remove")) return;
            foreach (var cap in tier.Caps) File.Delete(cap.Path);
            if (Equals(LunarAtlasAssets.SelectedPolar(), tier)) LunarAtlasAssets.SelectPolar(null);
            RefreshNasaMaps(true);
        }

        private void RefreshNasaMaps(bool elevation) {
            if (elevation) LunarElevation.Invalidate();
            else LunarAtlasRenderer.InvalidateColor();
            UpdateZoomCap();
            InvalidateScene();
        }

        // Deep zoom is only useful while a NASA map finer than the bundled ones is active.
        private void UpdateZoomCap() {
            if (dock == null) return;
            if (globe.HasValue) {
                dock.SetAtlasZoomCap(globePhoto ? 24 : 12);
                return;
            }
            if (IsPhoto && (LunarRegionalPhoto.Selected() != null || LunarWacPhoto.Enabled)) {
                dock.SetAtlasZoomCap(192, regionalPhoto: true);
                return;
            }
            double factor = 1;
            if (LunarAtlasAssets.Selected(true) is { Tiled: true } elevationAsset)
                factor = Math.Max(factor, elevationAsset.Width / (double)LunarAtlasAssets.ElevationWidth);
            if (LunarAtlasAssets.Selected(false) is { } photoAsset)
                factor = Math.Max(factor, photoAsset.Width / 8192d);
            if (IsPhoto && LunarPolarPhoto.Enabled)
                factor = 4;
            dock.SetAtlasZoomCap(12 * Math.Min(4, factor));
        }
        private const string RobbinsCredit = "Stuart J. Robbins (Southwest Research Institute), Moon Crater Database v1 (2018), published by the USGS Astrogeology Science Center for NASA's Planetary Data System Annex. DOI 10.1029/2018JE005592.";

        private void RemoveRobbins() {
            var cache = LunarAtlasAssets.RobbinsCachePath;
            var freed = $"{LunarAtlasAssets.CacheBytes(cache) / 1048576.0:F1} MiB";
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), "Robbins crater overlay",
                    $"The Robbins catalog is installed ({freed} on disk). Removing it frees this space. The bundled IAU named features remain available.\n\n{RobbinsCredit}",
                    LunarAtlasAssets.RobbinsUrl, "Remove")) return;
            File.Delete(cache);
            RefreshCraterCatalog();
        }

        private void DownloadRobbins() {
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), "Optional Robbins crater overlay",
                    $"Downloads a 92 MiB archive once from USGS and verifies its SHA-256. Allow about 110 MiB of free space during installation. The local cache uses about 16.5 MiB. It adds circular crater outlines when zoomed in, works offline in Atlas and Photo, and shows catalog IDs when you click an unnamed crater.\n\n{RobbinsCredit}",
                    LunarAtlasAssets.RobbinsUrl, "Download 92 MiB")) return;
            StartDownload(OverlayOptions, LunarAtlasAssets.DownloadRobbinsAsync, () => {
                showRobbins = true;
                RefreshCraterCatalog();
            });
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
            Map.SetCraterCatalog(showRobbins ? craterCatalog : null);
            ShowFeature(Map.Selected);
        }

        private static string FormatBytes(long bytes) =>
            bytes >= 1L << 30 ? $"{bytes / 1073741824.0:F1} GiB" : $"{bytes / 1048576.0:F0} MiB";

        private void StartDownload(Button active,
            Func<IProgress<double>, CancellationToken, Task> run, Action apply,
            string failure = "Download failed") => StartDownload<double>(active, run, apply, failure,
                fraction => fraction >= 1 ? "Converting… (click to cancel)" : $"{fraction * 100:F0}%");

        private async void StartDownload<T>(Button active,
            Func<IProgress<T>, CancellationToken, Task> run, Action apply, string failure, Func<T, string> describe,
            bool showDetails = false) {
            var label = (TextBlock)active.Content;
            var menuLabel = label.Text;
            using var job = new CancellationTokenSource();
            downloadJob = job;
            label.Text = "Cancel";
            Button[] others = [DownloadElevation, DownloadColor, OverlayOptions];
            foreach (var button in others)
                if (button != active) button.IsEnabled = false;
            var progress = new Progress<T>(p => {
                if (downloadJob == job && !job.IsCancellationRequested)
                    label.Text = describe(p);
            });
            try {
                await Task.Run(() => run(progress, job.Token));
                apply();
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
            } catch (Exception ex) {
                Status.Text = failure;
                Logger.Error("Unphased could not install the optional lunar detail file.", ex);
                if (showDetails)
                    System.Windows.MessageBox.Show(ex.Message, failure, MessageBoxButton.OK, MessageBoxImage.Information);
            } finally {
                downloadJob = null;
                label.Text = menuLabel;
                foreach (var button in others)
                    if (button != active) button.IsEnabled = true;
            }
        }

        private void OnFit(object sender, EventArgs e) {
            pan = default;
            if (globe.HasValue) {
                SetGlobe(null);
                if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
                RequestFrame();
            }
            UpdateViewport();
        }

        private double FitDiameter => Math.Max(0, Math.Min(Viewport.ActualWidth, Viewport.ActualHeight) - 16);
        private Point ViewCenter => new(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);

        private void UpdateViewport(bool resizing = false) {
            double zoom = dock?.AtlasZoom ?? 1;
            double diameter = FitDiameter * zoom;
            var center = ViewCenter;
            double radius = diameter / 2;
            double maxX = radius + Math.Max(0, center.X - 32);
            double maxY = radius + Math.Max(0, center.Y - 32);
            pan = new Vector(Math.Clamp(pan.X, -maxX, maxX), Math.Clamp(pan.Y, -maxY, maxY));
            DiskScale.ScaleX = DiskScale.ScaleY = zoom;
            DiskPosition.X = center.X + pan.X - radius;
            DiskPosition.Y = center.Y + pan.Y - radius;
            Map.SetViewport(center + pan, radius, resizing);
            if (resizing) return;
            ScheduleShadowRefresh();
            ClearDetail();
            if (IsPhoto && !GlobePreview && projection.HasValue && radius > 0 && dock != null &&
                (zoom > 1.05 || diameter * VisualTreeHelper.GetDpi(Viewport).DpiScaleX > LunarAtlasRenderer.FrameSize))
                detailTimer.Start();
        }

        private void ScheduleShadowRefresh() {
            if (reliefTimer == null) return;
            reliefTimer.Stop();
            var crop = ShadowViewport();
            if (crop.HasValue && !Covers(refinedShadow, crop.Value)) {
                refinedShadow = null;
                Map.SetShadowDetail(null);
                foreach (var saved in shadowHistory) {
                    if (!Covers(saved.Raster, crop.Value)) continue;
                    refinedShadow = saved.Raster;
                    Map.SetShadowDetail((saved.Raster.Bounds, saved.Mask));
                    break;
                }
            } else if (!crop.HasValue && refinedShadow.HasValue) {
                refinedShadow = null;
                Map.SetShadowDetail(null);
            }
            var request = NeededShadow();
            if (pendingShadow.HasValue && pendingShadow != request) shadowPending?.Cancel();
            if (request.HasValue && !(pendingShadow == request && shadowPending is { IsCancellationRequested: false }))
                reliefTimer.Start();
        }

        private ViewportRaster? ShadowViewport() => dock != null && (dock.AtlasZoom > 1.05 ||
            FitDiameter * VisualTreeHelper.GetDpi(Viewport).DpiScaleX > MaxReliefSize) ? VisibleRaster() : null;

        private ShadowRequest? NeededShadow() {
            if (dock == null || projection is not { IsGlobe: false } || ShadowLevel.Value == 0) return null;
            var detail = ShadowViewport();
            if (Map.ShadowMask == null || (detail == null && Map.ShadowMask.PixelWidth != ReliefPixels))
                return new(ReliefPixels, null);
            return detail.HasValue && !Covers(refinedShadow, detail.Value) ? new(0, detail) : null;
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
            refinedShadow = null;
            shadowHistory.Clear();
            shadowPending?.Cancel();
            Map?.SetShadowDetail(null);
            ScheduleShadowRefresh();
        }

        private async void RefreshShadowMask() {
            if (projection is not { } frame || NeededShadow() is not { } request) return;
            if (pendingShadow == request && shadowPending is { IsCancellationRequested: false }) return;
            shadowPending?.Cancel();
            using var job = new CancellationTokenSource();
            shadowPending = job;
            pendingShadow = request;
            bool includeSlope = !IsPhoto;
            try {
                bool fullResolution = dock?.AtlasFullShadowResolution == true;
                bool gpu = fullResolution && !includeSlope && dock?.AtlasSettings.AtlasGpuRelief == true;
                var renderCrop = request.Detail is { } visible ? AtlasRenderCoordinator.ShadowCrop(visible.Bounds, visible.Width, visible.Height, fullResolution) : default;
                var mask = await renders.RunAsync(() => request.Detail.HasValue
                    ? (gpu ? LunarGpuRelief.TryRender(frame, renderCrop.Bounds, renderCrop.Width, renderCrop.Height, job.Token) : null)
                        ?? LunarShadowRelief.Render(frame, renderCrop.Bounds, renderCrop.Width, renderCrop.Height, job.Token,
                        refineEdges: true, includeSlope: includeSlope, grazingSunlight: true, daySideDetail: true)
                    : LunarShadowRelief.Render(frame, request.PreviewSize, job.Token,
                        includeSlope: includeSlope, grazingSunlight: true, daySideDetail: true),
                    job.Token).ConfigureAwait(false);
                await PublishOnUi(() => {
                    if (shadowPending != job || job.IsCancellationRequested || NeededShadow() != request) return;
                    pendingShadow = null;
                    if (request.Detail is { } detail) {
                        refinedShadow = detail with { Bounds = renderCrop.Bounds,
                            Display = new Rect(0, 0, detail.Display.Width * renderCrop.Bounds.Width / detail.Bounds.Width,
                                detail.Display.Height * renderCrop.Bounds.Height / detail.Bounds.Height) };
                        if (!fullResolution) {
                            shadowHistory.AddFirst((refinedShadow.Value, mask));
                            if (shadowHistory.Count > 3) shadowHistory.RemoveLast();
                        }
                        Map.SetShadowDetail((renderCrop.Bounds, mask));
                    } else {
                        refinedShadow = null;
                        Map.SetShadowMask(mask);
                    }
                    ScheduleShadowRefresh();
                });
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
            } catch (Exception ex) {
                Logger.Error("Unphased could not resize the lunar shadow mask.", ex);
            } finally {
                await PublishOnUi(() => {
                    if (shadowPending == job) {
                        shadowPending = null;
                        pendingShadow = null;
                    }
                });
            }
        }

        private void OnContrastChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            if (dock != null) dock.AtlasSettings.AtlasPhotoContrast = ImageContrast.Value;
            if (dock == null || !IsPhoto || displayed is not { Photo: true } || projection == null) return;
            imagePending?.Cancel();
            detailPending?.Cancel();
            contrastTimer.Stop();
            contrastTimer.Start();
        }

        // Recolor the photo layers with the current tone curve without touching the shadow mask.
        private async void RefreshImage() {
            if (displayed is not { Photo: true } key || projection is not { } frame) return;
            imagePending?.Cancel();
            using var job = new CancellationTokenSource();
            imagePending = job;
            try {
                double contrast = ImageContrast.Value;
                var photo = await renders.RunAsync(() => RenderViewPhoto(frame, new Rect(-1, -1, 2, 2),
                    LunarAtlasRenderer.FrameSize, LunarAtlasRenderer.FrameSize, job.Token, key.NightVision,
                    key.PolarPhoto, key.RegionalPhoto, contrast),
                    job.Token).ConfigureAwait(false);
                await PublishOnUi(() => {
                    if (imagePending != job || job.IsCancellationRequested || displayed != key) return;
                    Surface.Source = photo.Unlit;
                    SlopeSurface.Source = photo.Lit;
                    RequestDetail();
                });
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
            } catch (Exception ex) {
                Logger.Error("Unphased could not recolor the lunar photo.", ex);
            } finally {
                await PublishOnUi(() => {
                    if (imagePending == job) imagePending = null;
                });
            }
        }

        private void ClearDetail(bool keepImage = false) {
            detailTimer?.Stop();
            detailPending?.Cancel();
            if (!keepImage) Detail.Source = SlopeDetail.Source = null;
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
            if (projection is not { } frame || displayed is not { Photo: true } key ||
                VisibleRaster() is not { } crop) return;
            detailPending?.Cancel();
            using var job = new CancellationTokenSource();
            detailPending = job;
            try {
                double contrast = ImageContrast.Value;
                bool gpuRelief = dock?.AtlasSettings.AtlasGpuRelief == true;
                bool gpuPhoto = dock?.AtlasSettings.AtlasGpuPhoto == true;
                var photo = await renders.RunAsync(() => RenderViewPhoto(frame, crop.Bounds, crop.Width,
                    crop.Height, job.Token, key.NightVision, key.PolarPhoto, key.RegionalPhoto, contrast, detail: true,
                    useWacPhoto: key.WacPhoto, gpuRelief: gpuRelief, gpuPhoto: gpuPhoto),
                    job.Token).ConfigureAwait(false);
                await PublishOnUi(() => {
                    if (detailPending != job || job.IsCancellationRequested || displayed != key) return;
                    PlaceDetail(Detail, photo.Unlit, crop.Display);
                    PlaceDetail(SlopeDetail, photo.Lit, crop.Display);
                });
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
            } catch (Exception ex) {
                Logger.Error("Unphased could not redraw the zoomed lunar photo.", ex);
            } finally {
                await PublishOnUi(() => {
                    if (detailPending == job) detailPending = null;
                });
            }
        }

        private static LunarAtlasRenderer.PhotoFrame RenderViewPhoto(LunarProjection frame, Rect bounds,
            int width, int height, CancellationToken token, bool nightVision, bool usePolarPhoto,
            LunarRegionalPhoto regionalPhoto, double contrast, bool detail = false, bool useWacPhoto = false,
            bool slopeLighting = true, bool gpuRelief = false, bool gpuPhoto = false) {
            bool includeDetail = frame.MayContainDaylight(bounds);
            using var polar = includeDetail && usePolarPhoto ? LunarPolarPhoto.TryOpenInstalled() : null;
            using var regional = includeDetail ? regionalPhoto?.OpenLayer(detail) : null;
            using var wac = includeDetail && useWacPhoto ? LunarWacPhoto.OpenInstalled() : null;
            if (frame.IsGlobe || !slopeLighting || !includeDetail)
                return new(LunarAtlasRenderer.Render(frame, bounds, width, height, token, nightVision,
                    detail: detail && includeDetail, contrast: contrast, polarPhoto: polar, regionalPhoto: regional,
                    wacPhoto: wac, daySideDetail: !frame.IsGlobe && includeDetail, gpuPhoto: gpuPhoto), null);
            return LunarAtlasRenderer.RenderWithSlopeLighting(frame, bounds, width, height, token, nightVision,
                detail: detail, contrast: contrast, polarPhoto: polar, regionalPhoto: regional, wacPhoto: wac,
                daySideDetail: true, gpuRelief: gpuRelief, gpuPhoto: gpuPhoto);
        }

        private static void PlaceDetail(Image image, System.Windows.Media.Imaging.BitmapSource source, Rect bounds) {
            Canvas.SetLeft(image, bounds.X);
            Canvas.SetTop(image, bounds.Y);
            image.Width = bounds.Width;
            image.Height = bounds.Height;
            image.Source = source;
        }

        private void OnViewportResized(object sender, SizeChangedEventArgs e) {
            Disk.Width = Disk.Height = FitDiameter;
            if (resizeTimer == null || dock == null) {
                UpdateViewport();
                return;
            }
            if (!resizeTimer.IsEnabled) {
                ClearDetail();
                reliefTimer.Stop();
                shadowPending?.Cancel();
            }
            resizeTimer.Stop();
            resizeTimer.Start();
            UpdateViewport(resizing: true);
        }

        private void OnZoom(object sender, MouseWheelEventArgs e) {
            if (dock == null || !projection.HasValue) return;
            var cursor = e.GetPosition(Viewport) - ViewCenter;
            double zoom = dock.AtlasZoom;
            double next = dock.BoundAtlasZoom(zoom * Math.Pow(PlannerDockableVM.AtlasZoomStep, e.Delta / 120.0));
            pan = cursor - (cursor - pan) * (next / zoom);
            dock.SetAtlasZoom(next);
            e.Handled = true;
        }

        private void OnPanStart(object sender, MouseButtonEventArgs e) {
            if (dock == null || !projection.HasValue || !Viewport.CaptureMouse()) return;
            dragStart = dragPosition = e.GetPosition(Viewport);
            movedDuringDrag = false;
            rotateDrag = globe.HasValue && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            Viewport.Cursor = rotateDrag ? Cursors.Hand : Cursors.SizeAll;
            e.Handled = true;
        }

        private void OnPan(object sender, MouseEventArgs e) {
            var cursor = e.GetPosition(Viewport);
            var coordinates = Map.CoordinatesAt(cursor);
            dock?.SetAtlasConsoleCursor(coordinates is { } p ? LunarCoordinates(p.Latitude, p.Longitude) : string.Empty);
            if (!Viewport.IsMouseCaptured ||
                (!movedDuringDrag && (cursor - dragStart).LengthSquared < 16)) return;
            movedDuringDrag = true;
            var delta = cursor - dragPosition;
            dragPosition = cursor;
            if (rotateDrag && globe is { } view) {
                globe = view.Drag(delta, FitDiameter * dock.AtlasZoom / 2);
                if (!globePhoto && projection is { } frame) {
                    projection = new LunarProjection(frame.Geometry, horizonUp, globe);
                    displayed = null;
                    Map.SetFrame(projection, atlas: true, dock.AtlasSettings.Scheme == ChartScheme.Night, movingGlobe: true);
                } else if (pending == null) RequestFrame();
                return;
            }
            pan += delta;
            UpdateViewport();
        }

        private void OnPanEnd(object sender, MouseButtonEventArgs e) {
            if (!Viewport.IsMouseCaptured) return;
            if (!movedDuringDrag) ShowFeature(Map.Select(e.GetPosition(Viewport)));
            Viewport.ReleaseMouseCapture();
        }

        private void ShowFeature(LunarFeature feature) => dock?.SetAtlasConsoleTarget(feature == null
            ? "Click atlas to select"
            : $"{feature.Name} · {feature.Kind}\n{LunarCoordinates(feature.Latitude, feature.Longitude)}" +
              (feature.Diameter > 0 ? $" · {feature.Diameter:0.#} km" : string.Empty));

        private void OnPanCaptureLost(object sender, MouseEventArgs e) {
            bool rotated = GlobePreview;
            rotateDrag = false;
            Viewport.Cursor = null;
            if (rotated) RequestFrame();
        }
        // No MouseLeave clear: the cursor readout keeps the last hovered point after the pointer
        // leaves, so the text can still be selected and copied.

        private static string LunarCoordinates(double latitude, double longitude) =>
            string.Create(CultureInfo.InvariantCulture,
                $"{Math.Abs(latitude):0.00}°{(latitude < 0 ? 'S' : 'N')}  {Math.Abs(longitude):0.00}°{(longitude < 0 ? 'W' : 'E')}");

        // The data cells of the header console, computed on the render worker alongside the
        // geometry: the Moon's place in the sky as four separately aligned cells (RA, Dec, Alt,
        // Az - the labels live in the XAML grid), and the state of the lunar cycle.
        private static (string Ra, string Dec, string Alt, string Az, string Phase)
            ConsoleReadouts(DateTimeOffset instant, Site site, LunarAtlasGeometry geometry) {
            var at = new AstroTime(instant.UtcDateTime);
            var observer = new Observer(site.Lat, site.Lon, site.Elev);
            var equator = Astronomy.Equator(Body.Moon, at, observer, EquatorEpoch.OfDate, Aberration.Corrected);
            var horizon = Astronomy.Horizon(at, observer, equator.ra, equator.dec, Refraction.None);
            int ra = (int)Math.Round(equator.ra * 3600) % 86400;
            int dec = (int)Math.Round(Math.Abs(equator.dec) * 3600);
            return (
                string.Create(CultureInfo.InvariantCulture, $"{ra / 3600:00}h {ra / 60 % 60:00}m {ra % 60:00}s"),
                string.Create(CultureInfo.InvariantCulture,
                    $"{(equator.dec < 0 ? "−" : "+")}{dec / 3600:00}° {dec / 60 % 60:00}′ {dec % 60:00}″"),
                string.Create(CultureInfo.InvariantCulture, $"{horizon.altitude:0.0}°"),
                string.Create(CultureInfo.InvariantCulture, $"{horizon.azimuth:0.0}°"),
                string.Create(CultureInfo.InvariantCulture,
                    $"{geometry.IlluminatedFraction:P1} lit · {geometry.PhaseName}\n" +
                    $"{geometry.PhaseAgeDays:0.0} d old · {geometry.ObserverDistanceKm:N0} km · ⌀ {geometry.AngularDiameterArcMinutes:0.0}′"));
        }
    }
}
