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
        private CancellationTokenSource imagePending;
        private (DateTimeOffset Instant, Site Site, bool Horizon, bool NightVision, bool Photo)? displayed;
        private LunarProjection? projection;
        private Vector pan;
        private Point dragPosition;
        private Point dragStart;
        private bool movedDuringDrag;
        private int craterCatalogRevision;

        private readonly record struct ViewportRaster(Rect Display, Rect Bounds, int Width, int Height);
        private readonly record struct ShadowRequest(int PreviewSize, ViewportRaster? Detail);

        private bool IsPhoto => Presentation?.SelectedIndex == 1;

        public LunarAtlasView() {
            InitializeComponent();
            Map.SetLevels(FeatureDetail.Value);
            UpdateOverlays();
            Loaded += (_, _) => RefreshDetailButtons();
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
            // The overlay toggles and swatches now live in the header console, bound straight to
            // these settings, so a change here just needs the map redrawn with the new values.
            if (e.PropertyName is nameof(PluginSettings.AtlasOverlayColor) or nameof(PluginSettings.AtlasGridColor)
                or nameof(PluginSettings.AtlasNightInvert) or nameof(PluginSettings.AtlasNightLabels)
                or nameof(PluginSettings.AtlasGrid) or nameof(PluginSettings.AtlasLandings)) {
                Dispatcher.InvokeAsync(UpdateOverlays);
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
        }

        // March the relief at the on-screen disk size, quantized to 256 px buckets so
        // small zoom gestures do not each trigger a re-march.
        private int ReliefPixels {
            get {
                if (FullShadowResolution?.IsChecked != true) return ReliefSize;
                double pixels = FitDiameter * (dock?.AtlasZoom ?? 1) * VisualTreeHelper.GetDpi(Viewport).DpiScaleX;
                return (int)Math.Clamp(Math.Round(pixels / 256) * 256, ReliefSize, MaxReliefSize);
            }
        }

        private async void RequestFrame() {
            if (dock == null) return;
            var site = dock.AtlasSettings.EffectiveAtlasSite();
            var request = (Instant: dock.AtlasInstant, Site: site.GetValueOrDefault(), Horizon: Orientation.SelectedIndex == 1,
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

        private void OnOrientationChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => RequestFrame();

        private void OnPresentationChanged(object sender, SelectionChangedEventArgs e) => RequestFrame();

        private void InvalidateScene() {
            displayed = null;
            RequestFrame();
        }

        private void UpdateOverlays() {
            // The grid and night-side toggles live in the header console, bound to these settings,
            // so the map reads its overlay state from the settings rather than from view controls.
            var settings = dock?.AtlasSettings;
            Map.SetOverlays(settings?.AtlasGrid == true, ShadowLevel.Value,
                settings?.AtlasNightLabels == true,
                AtlasColour(settings?.AtlasOverlayColor), AtlasColour(settings?.AtlasGridColor),
                settings?.AtlasNightInvert != false, settings?.AtlasLandings != false);
            ShowFeature(Map.Selected);
        }

        private static Color AtlasColour(string hex) => PlannerPalette.ParseHex(hex)?.Color ?? Colors.Black;

        private void OnShadowStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            // The initial XAML value fires this handler before the rest of the view exists.
            if (Map == null || ShadowLevel == null) return;
            UpdateOverlays();
            if (ShadowLevel.Value == 0) shadowPending?.Cancel();
            ScheduleShadowRefresh();
        }

        private void OnDetailLevelChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            // The initial XAML value fires this handler before the rest of the view exists.
            if (Map == null || FeatureDetail == null) return;
            Map.SetLevels(FeatureDetail.Value);
        }

        private CancellationTokenSource downloadJob;

        private void OnDownloadElevation(object sender, RoutedEventArgs e) => OpenNasaMenu(DownloadElevation, true);

        private void OnDownloadColor(object sender, RoutedEventArgs e) => OpenNasaMenu(DownloadColor, false);

        private void OpenNasaMenu(Button button, bool elevation) {
            if (downloadJob != null) { downloadJob.Cancel(); return; }
            var selected = LunarAtlasAssets.Selected(elevation);
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var bundled = elevation ? "Bundled elevation · 1,024 × 512" : "Bundled photo · 8,192 × 4,096";
            var useBundled = MenuAction(selected == null ? "✓ " + bundled : "Use " + bundled,
                () => ApplyNasaSelection(elevation, null));
            useBundled.IsEnabled = selected != null;
            menu.Items.Add(useBundled);
            menu.Items.Add(new Separator());
            foreach (var asset in elevation ? LunarAtlasAssets.ElevationOptions : LunarAtlasAssets.PhotoOptions) {
                long installed = LunarAtlasAssets.CacheBytes(asset.Path);
                if (installed == 0) {
                    menu.Items.Add(MenuAction(asset.MenuText, () => ConfirmNasaDownload(button, asset)));
                    continue;
                }
                var entry = new MenuItem { Header = asset.MenuText + (asset == selected ? " (active)" : " (installed)") };
                var use = MenuAction("Use this map", () => ApplyNasaSelection(elevation, asset));
                use.IsEnabled = asset != selected;
                entry.Items.Add(use);
                entry.Items.Add(MenuAction($"Remove cache ({FormatBytes(installed)})", () => ConfirmNasaRemoval(asset)));
                menu.Items.Add(entry);
            }
            button.ContextMenu = menu;
            menu.IsOpen = true;
        }

        private MenuItem MenuAction(string header, Action action) {
            var entry = new MenuItem { Header = header };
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

        private void ConfirmNasaDownload(Button button, LunarAtlasAssets.NasaAsset asset) {
            const string credit = "NASA Scientific Visualization Studio, CGI Moon Kit (Ernie Wright and Noah Petro).";
            var usage = asset.Elevation
                ? "Used for terrain slopes and shadows in Atlas and Photo. The 64 ppd map may take longer to render at close zoom."
                : "Used in the Photo view for more detail at close zoom.";
            var storage = asset.Tiled
                ? "Converted locally to a tiled offline cache. The original TIFF is discarded after conversion."
                : "Converted locally to a compressed offline cache. The original TIFF is discarded after conversion.";
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), asset.Name,
                    $"{asset.MenuText}\n\nDownloads once from NASA and verifies the SHA-256. Allow at least {FormatBytes(asset.MinimumFreeBytes)} free during installation. {storage} {usage}\n\n{credit}",
                    asset.Url, $"Download {asset.Size}")) return;
            StartDownload(button, (progress, token) => LunarAtlasAssets.DownloadAsync(asset, progress, token),
                () => ApplyNasaSelection(asset.Elevation, asset));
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
            RefreshDetailButtons();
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
        private void OnDownloadRobbins(object sender, RoutedEventArgs e) {
            if (downloadJob != null) { downloadJob.Cancel(); return; }
            const string credit = "Stuart J. Robbins (Southwest Research Institute), Moon Crater Database v1 (2018), published by the USGS Astrogeology Science Center for NASA's Planetary Data System Annex. DOI 10.1029/2018JE005592.";
            var cache = LunarAtlasAssets.RobbinsCachePath;
            if (File.Exists(cache)) {
                var freed = $"{LunarAtlasAssets.CacheBytes(cache) / 1048576.0:F1} MiB";
                if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), "Robbins crater overlay",
                        $"The Robbins catalog is installed ({freed} on disk). Removing it frees this space. The bundled IAU named features remain available.\n\n{credit}",
                        LunarAtlasAssets.RobbinsUrl, "Remove")) return;
                try {
                    File.Delete(cache);
                    RefreshCraterCatalog();
                    RefreshDetailButtons();
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    DownloadRobbins.Content = "Removal failed";
                    Logger.Error("Unphased could not remove the Robbins crater cache.", ex);
                }
                return;
            }
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), "Optional Robbins crater overlay",
                    $"Downloads a 92 MiB archive once from USGS and verifies its SHA-256. Allow about 110 MiB of free space during installation. The local cache uses about 16.5 MiB. It adds circular crater outlines when zoomed in, works offline in Atlas and Photo, and shows catalog IDs when you click an unnamed crater.\n\n{credit}",
                    LunarAtlasAssets.RobbinsUrl, "Download 92 MiB")) return;
            StartDownload(DownloadRobbins, LunarAtlasAssets.DownloadRobbinsAsync, RefreshCraterCatalog);
        }

        private async void RefreshCraterCatalog() {
            int revision = ++craterCatalogRevision;
            string path = LunarAtlasAssets.RobbinsCachePath;
            if (!File.Exists(path)) {
                Map.SetCraterCatalog(null);
                ShowFeature(Map.Selected);
                return;
            }
            try {
                var catalog = await Task.Run(() => LunarCraterCatalog.Load(path));
                if (revision != craterCatalogRevision) return;
                Map.SetCraterCatalog(catalog);
                ShowFeature(Map.Selected);
            } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) {
                if (revision != craterCatalogRevision) return;
                DownloadRobbins.Content = "Crater cache unreadable";
                Logger.Error("Unphased could not load the Robbins crater cache.", ex);
            }
        }

        private static string FormatBytes(long bytes) =>
            bytes >= 1L << 30 ? $"{bytes / 1073741824.0:F1} GiB" : $"{bytes / 1048576.0:F0} MiB";

        private async void StartDownload(Button active,
            Func<IProgress<double>, CancellationToken, Task> run, Action apply) {
            using var job = new CancellationTokenSource();
            downloadJob = job;
            active.Content = "Cancel";
            Button[] others = [DownloadElevation, DownloadColor, DownloadRobbins];
            foreach (var button in others)
                if (button != active) button.IsEnabled = false;
            var progress = new Progress<double>(p => {
                if (downloadJob == job && !job.IsCancellationRequested)
                    active.Content = p >= 1 ? "Converting… (click to cancel)" : $"{p * 100:F0}%";
            });
            try {
                await Task.Run(() => run(progress, job.Token));
                apply();
                RefreshDetailButtons();
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
                RefreshDetailButtons();
            } catch (Exception ex) {
                active.Content = "Download failed";
                Logger.Error("Unphased could not download the optional lunar detail file.", ex);
            } finally {
                downloadJob = null;
                foreach (var button in others)
                    if (button != active) button.IsEnabled = true;
            }
        }

        private void RefreshDetailButtons() {
            DownloadElevation.Content = DownloadElevation.Tag;
            DownloadColor.Content = DownloadColor.Tag;
            DownloadRobbins.Content = DetailButtonLabel(DownloadRobbins, File.Exists(LunarAtlasAssets.RobbinsCachePath));
        }

        private static string DetailButtonLabel(Button button, bool installed) =>
            $"{(installed ? "\u2713" : "\u2193")} {button.Tag}";

        private void OnFit(object sender, EventArgs e) {
            pan = default;
            UpdateViewport();
        }

        private double FitDiameter => Math.Max(0, Math.Min(Viewport.ActualWidth, Viewport.ActualHeight) - 16);
        private Point ViewCenter => new(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);

        private void UpdateViewport() {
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
            Map.SetViewport(center + pan, radius);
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

        private void OnShadowQualityChanged(object sender, RoutedEventArgs e) {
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
                bool fullResolution = FullShadowResolution.IsChecked == true;
                var renderCrop = request.Detail is { } visible ? AtlasRenderCoordinator.ShadowCrop(visible.Bounds, visible.Width, visible.Height, fullResolution) : default;
                var mask = await renders.RunAsync(() => request.Detail.HasValue
                    ? LunarShadowRelief.Render(frame, renderCrop.Bounds, renderCrop.Width, renderCrop.Height, job.Token,
                        refineEdges: true, includeSlope: includeSlope)
                    : LunarShadowRelief.Render(frame, request.PreviewSize, job.Token, includeSlope: includeSlope),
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
            if (dock == null || displayed is not { Photo: true } || projection == null) return;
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
            UpdateViewport();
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
