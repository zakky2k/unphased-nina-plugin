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
        private (DateTimeOffset Instant, Site Site, bool Horizon, bool NightVision, bool Photo)? displayed;
        private LunarProjection? projection;
        private Vector pan;
        private Point dragPosition;
        private Point dragStart;
        private bool movedDuringDrag;
        private int craterCatalogRevision;
        private LunarCraterCatalog craterCatalog;
        private bool showRobbins = true;
        private bool horizonUp = true;

        private readonly record struct ViewportRaster(Rect Display, Rect Bounds, int Width, int Height);
        private readonly record struct ShadowRequest(int PreviewSize, ViewportRaster? Detail);

        private bool IsPhoto { get; set; }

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
            if (craterCatalogRevision == 0) RefreshCraterCatalog();
            dock.PropertyChanged += OnDockChanged;
            dock.AtlasFitRequested += OnFit;
            dock.AtlasSettings.PropertyChanged += OnSiteChanged;
            // The panel opens the way it was left. The three sliders and the shadow smoothing are
            // stored as they move, so reopening the dock does not quietly put the shipped numbers
            // back; only Reset All moves them, and then to the defaults on the Options page.
            FeatureDetail.Value = dock.AtlasSettings.AtlasOverlayDetail;
            ShadowLevel.Value = dock.AtlasSettings.AtlasShadowIntensity;
            ImageContrast.Value = dock.AtlasSettings.AtlasPhotoContrast;
            if (AtlasShadowSmoothing != null)
                AtlasShadowSmoothing.SelectedIndex = dock.AtlasSettings.AtlasShadowSmoothing;
            UpdateOverlays();
            ObserveAstrometry();
            UpdateZoomCap();
            UpdateViewport();
            RequestFrame();
        }

        private void Disconnect() {
            if (dock != null) {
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

        private void ObserveAstrometry() {
            var active = dock?.AtlasSettings.ActiveAstrometry;
            if (ReferenceEquals(astrometry, active)) return;
            if (astrometry != null) astrometry.PropertyChanged -= OnAstrometryChanged;
            astrometry = active;
            if (astrometry != null) astrometry.PropertyChanged += OnAstrometryChanged;
        }

        private void OnSiteChanged(object sender, PropertyChangedEventArgs e) {
            if (e.PropertyName == nameof(PluginSettings.Scheme)) {
                Dispatcher.InvokeAsync(RequestFrame);
                return;
            }
            // The Options toggles and Atlas Colours swatches bind directly to these settings.
            if (e.PropertyName is nameof(PluginSettings.AtlasOverlayColor) or nameof(PluginSettings.AtlasGridColor)
                or nameof(PluginSettings.AtlasSurfaceColor) or nameof(PluginSettings.AtlasMareColor)
                or nameof(PluginSettings.AtlasNightInvert) or nameof(PluginSettings.AtlasNightLabels)
                or nameof(PluginSettings.AtlasGrid) or nameof(PluginSettings.AtlasLandings)) {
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
            if (e.PropertyName == nameof(PlannerDockableVM.AtlasShadowSmoothing)) RefreshShadowQuality();
        }

        private void OnShadowSmoothingChanged(object sender, SelectionChangedEventArgs e) {
            // The combo is populated while the view is still being built, before the dock is
            // attached, so only a change the user can see is worth acting on.
            var box = AtlasShadowSmoothing;
            if (!IsInitialized || dock == null || box == null || box.SelectedIndex < 0) return;
            dock.AtlasShadowSmoothing = box.SelectedIndex;
        }

        // An opt-in "Smooth shadow relief" pass averaged the relief the shadow march samples,
        // which is the same neighbourhood average the pre-filtered grid bakes into its file. It
        // measurably calmed the ribbing inside long shadows, but it paid for that average on
        // every redraw: on a high-end machine a deep-zoom redraw went from seconds to close to a
        // minute with no visible improvement over the pre-filtered file, which costs nothing per
        // frame. The pass stays in the renderer and its tests; the option stays here, out of the
        // interface, so the measurement does not have to be repeated.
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
                NightVision: dock.AtlasSettings.Scheme == ChartScheme.Night, Photo: IsPhoto);
            if (site.HasValue && displayed == request) return;
            pending?.Cancel();
            pending = null;
            reliefTimer.Stop();
            shadowPending?.Cancel();
            contrastTimer.Stop();
            imagePending?.Cancel();
            displayed = null;
            projection = null;
            refinedShadow = null;
            shadowHistory.Clear();
            ClearDetail(keepImage: site.HasValue);
            Status.Text = site.HasValue ? "Rendering Moon…" : "Set an observer location in the N.I.N.A. profile or Unphased options.";
            if (!site.HasValue) {
                Map.SetShadowMask(null);
                Map.SetFrame(null, !request.Photo, request.NightVision);
                Surface.Source = SlopeSurface.Source = null;
                DiskLayer.Visibility = System.Windows.Visibility.Collapsed;
                dock.SetAtlasConsole(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
                return;
            }

            double contrast = ImageContrast.Value;
            using var job = new CancellationTokenSource();
            pending = job;
            try {
                await Task.Delay(90, job.Token).ConfigureAwait(false);
                var frame = await renders.RunAsync(() => {
                    var geometry = LunarAtlasGeometry.Calculate(request.Instant, request.Site);
                    var projection = new LunarProjection(geometry, request.Horizon);
                    var photo = request.Photo
                        ? LunarAtlasRenderer.RenderWithSlopeLighting(projection, new Rect(-1, -1, 2, 2),
                            LunarAtlasRenderer.FrameSize, LunarAtlasRenderer.FrameSize, job.Token, request.NightVision, contrast: contrast)
                        : default;
                    return (Projection: projection, Photo: photo,
                        Readout: ConsoleReadouts(request.Instant, request.Site, geometry));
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
                    Map.SetFrame(projection, !request.Photo, request.NightVision);
                    ShowFeature(Map.Selected);
                    dock.SetAtlasConsole(frame.Readout.Ra, frame.Readout.Dec, frame.Readout.Alt,
                        frame.Readout.Az, frame.Readout.Phase);
                    displayed = request;
                    DiskLayer.Visibility = request.Photo ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
                    Status.Text = string.Empty;
                    UpdateViewport();
                    if (ShadowLevel.Value > 0) {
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
                    if (pending == job) pending = null;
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
            menu.Items.Add(ModeOption("Atlas", "Draws the Moon as a vector map with separate surface and mare colours, feature outlines and labels.", !IsPhoto, () => SetPhotoMode(false)));
            menu.Items.Add(ModeOption("Photo", "Shows the selected NASA image beneath the lunar overlays. The Contrast slider adjusts the photograph.", IsPhoto, () => SetPhotoMode(true)));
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
            IsPhoto = photo;
            PhotoContrast.Visibility = photo ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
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
            if (AtlasShadowSmoothing != null) AtlasShadowSmoothing.SelectedIndex = settings.AtlasShadowSmoothing;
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
            const string robbinsDescription = "Adds unnamed crater outlines and catalogue IDs when zoomed in. Works in Atlas and Photo.";
            if (!File.Exists(LunarAtlasAssets.RobbinsCachePath)) {
                menu.Items.Add(MenuAction("Robbins crater overlay (available)",
                    $"{robbinsDescription} Requires a one-time 92 MiB USGS download and about 110 MiB of free space to install. Select to review and confirm.",
                    DownloadRobbins));
            } else {
                var active = showRobbins && craterCatalog != null && FeatureDetail.Value > 0;
                var robbins = MenuEntry(active ? "Robbins crater overlay (active)" : "Robbins crater overlay (installed)",
                    $"{robbinsDescription} The local cache works offline. Use the submenu to show, hide, or remove this layer.");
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
                    "Review how much disk space can be recovered and confirm removal of the Robbins cache. Built-in named features remain available.",
                    RemoveRobbins));
                menu.Items.Add(robbins);
            }
            OpenMenu(OverlayOptions, menu);
        }

        private void OpenNasaMenu(Button button, bool elevation) {
            if (downloadJob != null) { downloadJob.Cancel(); return; }
            var selected = LunarAtlasAssets.Selected(elevation);
            var menu = new ContextMenu();
            var bundled = elevation ? "Bundled elevation · 1,024 × 512" : "Bundled photo · 8,192 × 4,096";
            var bundledDescription = elevation
                ? "Built-in elevation grid for terrain slopes and shadows in Atlas and Photo."
                : "Built-in 2019 NASA mosaic for Photo mode.";
            var useBundled = MenuAction(selected == null ? "✓ " + bundled : "Use " + bundled,
                $"{(selected == null ? "Currently selected. " : "Switch to the built-in map. ")}{bundledDescription} Works offline without a download.",
                () => ApplyNasaSelection(elevation, null));
            useBundled.IsEnabled = selected != null;
            menu.Items.Add(useBundled);
            menu.Items.Add(new Separator());
            foreach (var asset in elevation ? LunarAtlasAssets.ElevationOptions : LunarAtlasAssets.PhotoOptions) {
                long installed = LunarAtlasAssets.CacheBytes(asset.Path);
                string description = DescribeNasaAsset(asset);
                if (installed == 0) {
                    if (asset.Derived) {
                        var build = MenuAction($"Build {asset.Name} locally",
                            "Built on this machine from the installed 64 ppd NASA cache, so there is nothing to download. "
                            + "Select to review and confirm.",
                            () => ConfirmNasaDownload(button, asset));
                        build.IsEnabled = File.Exists(LunarAtlasAssets.PrefilterSource.Path);
                        menu.Items.Add(build);
                        continue;
                    }
                    menu.Items.Add(MenuAction(asset.MenuText,
                        $"{description} Download size is {asset.Size}. Allow {FormatBytes(asset.MinimumFreeBytes)} of free space to install. Select to review and confirm.",
                        () => ConfirmNasaDownload(button, asset)));
                    continue;
                }
                var entry = MenuEntry(asset.MenuText + (asset == selected ? " (active)" : " (installed)"),
                    $"{description} {(asset == selected ? "Currently selected." : "Available to select.")} The offline cache uses {FormatBytes(installed)}.");
                var use = MenuAction("Use this map", asset == selected ? "This map is already selected."
                    : elevation ? "Use this elevation grid for terrain lighting and shadows in both display modes."
                    : "Use this image the next time you view the Moon in Photo mode.", () => ApplyNasaSelection(elevation, asset));
                use.IsEnabled = asset != selected;
                entry.Items.Add(use);
                if (asset.Derived) entry.Items.Add(MenuAction("Rebuild locally",
                    "Runs the pre-filter over the installed 64 ppd NASA cache again and replaces this copy. "
                    + "Nothing is downloaded, and the grid is only rebuilt if the source is installed.",
                    () => ConfirmNasaDownload(button, asset)));
                entry.Items.Add(MenuAction($"Remove cache ({FormatBytes(installed)})",
                    "Review and confirm deletion of this local cache. If it is selected, Atlas falls back to another installed map or the bundled map.",
                    () => ConfirmNasaRemoval(asset)));
                menu.Items.Add(entry);
            }
            OpenMenu(button, menu);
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

        private static string DescribeNasaAsset(LunarAtlasAssets.NasaAsset asset) {
            if (asset.Derived)
                return "A copy of the 64 ppd grid in which every height is replaced by the mean of its "
                    + "3 x 3 neighbourhood, a [1 2 1] / 4 average applied once, so relief finer than about "
                    + "one 0.47 km cell is gone. Measured on a window at Aristarchus the mean cell moved 3.6 m, "
                    + "the largest moved 122 m, and 60 per cent of cells moved by more than 1 m. Shadow masks "
                    + "built from it carry about a third less fine texture, at no cost per frame.";
            if (asset.Elevation)
                return asset.Tiled
                    ? "The 64-samples-per-degree elevation grid resolves finer shadows and slopes in both modes. Close zoom can take longer to render."
                    : "The 16-samples-per-degree elevation grid adds terrain detail over the bundled map with a smaller download than the 64 ppd grid.";
            if (asset.Source16Bit)
                return "The full-resolution 2025 RGB mosaic comes from a 16-bit-per-channel source and is tiled locally for close zoom in Photo mode.";
            return asset.Tiled
                ? "The full-resolution 2019 RGB mosaic comes from an 8-bit-per-channel source and is tiled locally for close zoom in Photo mode."
                : "The 16K 2019 NASA mosaic offers more image detail than the bundled photo and uses a smaller JPEG cache than the full-resolution maps.";
        }

        private void ConfirmNasaDownload(Button button, LunarAtlasAssets.NasaAsset asset) {
            const string credit = "NASA Scientific Visualization Studio, CGI Moon Kit (Ernie Wright and Noah Petro).";
            var usage = asset.Elevation
                ? "Used for terrain slopes and shadows in Atlas and Photo. The 64 ppd map may take longer to render at close zoom."
                : "Used in the Photo view for more detail at close zoom.";
            var storage = asset.Tiled
                ? "Converted locally to a tiled offline cache. The original TIFF is discarded after conversion."
                : "Converted locally to a compressed offline cache. The original TIFF is discarded after conversion.";
            var ask = asset.Derived
                ? $"Built on this machine from {System.IO.Path.GetFileName(LunarAtlasAssets.PrefilterSource.Path)}, which has to be "
                    + $"installed already. Nothing is downloaded. Allow at least {FormatBytes(asset.MinimumFreeBytes)} "
                    + $"free for the copy. {usage}\n\n{credit}"
                : $"{asset.MenuText}\n\nDownloads once from NASA and verifies the SHA-256. Allow at least "
                    + $"{FormatBytes(asset.MinimumFreeBytes)} free during installation. {storage} {usage}\n\n{credit}";
            var also = AlsoBuildCopy(asset);
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), asset.Name, ask,
                    asset.Derived ? "No download: the copy is built from the installed cache below." : asset.Url,
                    asset.Derived ? "Build locally" : $"Download {asset.Size}", also)) return;
            StartDownload(button, (progress, token) => LunarAtlasAssets.DownloadAsync(
                    asset, progress, token, also?.IsChecked != false),
                () => ApplyNasaSelection(asset.Elevation, asset));
        }

        /// <summary>
        /// The pre-filtered copy is offered while the fine grid is still on the mind, because it
        /// measurably calms the ribbing inside long shadows at deep zoom and costs no render time
        /// at all, only disk. It is offered ticked, and the entry stays in the map menu either way.
        /// </summary>
        private static CheckBox? AlsoBuildCopy(LunarAtlasAssets.NasaAsset asset) {
            if (asset.Derived || !asset.Elevation || !asset.Tiled) return null;
            return new CheckBox {
                IsChecked = true, Margin = new Thickness(0, 0, 0, 10),
                Content = new TextBlock {
                    MaxWidth = 400, TextWrapping = TextWrapping.Wrap,
                    Text = "Also build the pre-filtered elevation copy from it, about "
                        + $"{FormatBytes(LunarAtlasAssets.Prefiltered?.MinimumFreeBytes ?? 0)} more on disk. "
                        + "It calms the ribbing inside long shadows at deep zoom and adds no render cost. "
                        + "It can also be built later from the elevation map menu.",
                },
            };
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

        private void RefreshNasaMaps(bool elevation) {
            if (elevation) LunarElevation.Invalidate();
            else LunarAtlasRenderer.InvalidateColor();
            UpdateZoomCap();
            InvalidateScene();
        }

        // Deep zoom is only useful while a NASA map finer than the bundled ones is active.
        private void UpdateZoomCap() {
            if (dock == null) return;
            double factor = 1;
            if (LunarAtlasAssets.Selected(true) is { Tiled: true } elevationAsset)
                factor = Math.Max(factor, elevationAsset.Width / (double)LunarAtlasAssets.ElevationWidth);
            if (LunarAtlasAssets.Selected(false) is { } photoAsset)
                factor = Math.Max(factor, photoAsset.Width / 8192d);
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

        private async void StartDownload(Button active,
            Func<IProgress<double>, CancellationToken, Task> run, Action apply) {
            var label = (TextBlock)active.Content;
            var menuLabel = label.Text;
            using var job = new CancellationTokenSource();
            downloadJob = job;
            label.Text = "Cancel";
            Button[] others = [DownloadElevation, DownloadColor, OverlayOptions];
            foreach (var button in others)
                if (button != active) button.IsEnabled = false;
            var progress = new Progress<double>(p => {
                if (downloadJob == job && !job.IsCancellationRequested)
                    label.Text = p >= 1 ? "Converting… (click to cancel)" : $"{p * 100:F0}%";
            });
            try {
                await Task.Run(() => run(progress, job.Token));
                apply();
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
            } catch (Exception ex) {
                Status.Text = "Download failed";
                Logger.Error("Unphased could not download the optional lunar detail file.", ex);
            } finally {
                downloadJob = null;
                label.Text = menuLabel;
                foreach (var button in others)
                    if (button != active) button.IsEnabled = true;
            }
        }

        private void OnFit(object sender, EventArgs e) {
            pan = default;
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
            if (IsPhoto && projection.HasValue && radius > 0 && dock != null &&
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
            if (dock == null || !projection.HasValue || ShadowLevel.Value == 0) return null;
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
                var renderCrop = request.Detail is { } visible ? AtlasRenderCoordinator.ShadowCrop(visible.Bounds, visible.Width, visible.Height, fullResolution) : default;
                var mask = await renders.RunAsync(() => request.Detail.HasValue
                    ? LunarShadowRelief.Render(frame, renderCrop.Bounds, renderCrop.Width, renderCrop.Height, job.Token,
                        refineEdges: true, includeSlope: includeSlope, grazingSunlight: true,
                        smoothShadows: dock?.AtlasShadowSmoothing ?? 0)
                    : LunarShadowRelief.Render(frame, request.PreviewSize, job.Token,
                        includeSlope: includeSlope, grazingSunlight: true),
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
                var photo = await renders.RunAsync(() => LunarAtlasRenderer.RenderWithSlopeLighting(frame, new Rect(-1, -1, 2, 2),
                    LunarAtlasRenderer.FrameSize, LunarAtlasRenderer.FrameSize, job.Token, key.NightVision, contrast: contrast),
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
                var photo = await renders.RunAsync(() => LunarAtlasRenderer.RenderWithSlopeLighting(frame, crop.Bounds,
                    crop.Width, crop.Height, job.Token, key.NightVision, detail: true, contrast: contrast),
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
            if (!projection.HasValue || !Viewport.CaptureMouse()) return;
            dragStart = dragPosition = e.GetPosition(Viewport);
            movedDuringDrag = false;
            Viewport.Cursor = Cursors.SizeAll;
            e.Handled = true;
        }

        private void OnPan(object sender, MouseEventArgs e) {
            var cursor = e.GetPosition(Viewport);
            var coordinates = Map.CoordinatesAt(cursor);
            dock?.SetAtlasConsoleCursor(coordinates is { } p ? LunarCoordinates(p.Latitude, p.Longitude) : string.Empty);
            if (!Viewport.IsMouseCaptured ||
                (!movedDuringDrag && (cursor - dragStart).LengthSquared < 16)) return;
            movedDuringDrag = true;
            pan += cursor - dragPosition;
            dragPosition = cursor;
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

        private void OnPanCaptureLost(object sender, MouseEventArgs e) => Viewport.Cursor = null;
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
