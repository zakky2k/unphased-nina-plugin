// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CosineKitty;
using NINA.Core.Utility;
using NINA.Profile.Interfaces;
using System.ComponentModel;
using System.Globalization;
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
        private PlannerDockableVM dock;
        private IAstrometrySettings astrometry;
        private CancellationTokenSource pending;
        private CancellationTokenSource detailPending;
        private readonly DispatcherTimer detailTimer;
        private readonly DispatcherTimer reliefTimer;
        private (DateTimeOffset Instant, Site Site, bool Horizon, bool NightVision, bool Photo, int Strength, int ReliefPixels)? displayed;
        private LunarProjection? projection;
        private Vector pan;
        private Point dragPosition;
        private Point dragStart;
        private bool movedDuringDrag;

        private bool IsPhoto => Presentation?.SelectedIndex == 1;

        public LunarAtlasView() {
            InitializeComponent();
            Loaded += (_, _) => RefreshDetailButtons();
            detailTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            detailTimer.Tick += (_, _) => {
                detailTimer.Stop();
                RequestDetail();
            };
            // After a zoom gesture settles, re-march the relief overlay at the new
            // on-screen disk size so its terminator gradient keeps its fidelity.
            reliefTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            reliefTimer.Tick += (_, _) => {
                reliefTimer.Stop();
                RequestFrame();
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
            dock.PropertyChanged += OnDockChanged;
            dock.AtlasFitRequested += OnFit;
            dock.AtlasSettings.PropertyChanged += OnSiteChanged;
            ObserveAstrometry();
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

        // The shadow slider's 10% stop as an integer bucket; zero means the whole shading
        // model is off and no relief pass runs at all.
        private int ShadowBucket => ShadowLevel == null || ShadowLevel.Value <= 0 ? 0 : (int)Math.Round(ShadowLevel.Value * 10);

        // March the relief at the on-screen disk size, quantized to 256 px buckets so
        // small zoom gestures do not each trigger a re-march; zero when shadows are off.
        private int ReliefPixels => ShadowBucket == 0 ? 0
            : (int)Math.Clamp(Math.Round(FitDiameter * (dock?.AtlasZoom ?? 1) / 256) * 256, ReliefSize, MaxReliefSize);

        private async void RequestFrame() {
            if (dock == null) return;
            var site = dock.AtlasSettings.EffectiveAtlasSite();
            var request = (Instant: dock.AtlasInstant, Site: site.GetValueOrDefault(), Horizon: Orientation.SelectedIndex == 1,
                NightVision: dock.AtlasSettings.Scheme == ChartScheme.Night, Photo: IsPhoto,
                Strength: ShadowBucket, ReliefPixels: ReliefPixels);
            if (site.HasValue && displayed == request) return;
            pending?.Cancel();
            pending = null;
            displayed = null;
            projection = null;
            Map.SetRelief(null);
            Map.SetFrame(null, !request.Photo, request.NightVision);
            Surface.Source = null;
            DiskLayer.Visibility = System.Windows.Visibility.Collapsed;
            ClearDetail();
            SkyReadout.Text = PointerReadout.Text = FeatureReadout.Text = string.Empty;
            Status.Text = site.HasValue ? "Rendering Moon…" : "Set an observer location in the N.I.N.A. profile or Unphased options.";
            if (!site.HasValue) return;

            using var job = new CancellationTokenSource();
            pending = job;
            try {
                await Task.Delay(90, job.Token).ConfigureAwait(false);
                var frame = await Task.Run(() => {
                    var geometry = LunarAtlasGeometry.Calculate(request.Instant, request.Site);
                    var projection = new LunarProjection(geometry, request.Horizon);
                    var bitmap = request.Photo ? LunarAtlasRenderer.Render(geometry, request.Horizon, job.Token,
                        relief: request.Strength > 0, nightVision: request.NightVision,
                        shadowStrength: request.Strength / 10f) : null;
                    var relief = request.Strength > 0
                        ? LunarShadowRelief.Render(projection, request.ReliefPixels, job.Token, request.Strength / 10f)
                        : null;
                    return (Projection: projection, Bitmap: bitmap, Relief: relief,
                        Readout: SkyPosition(request.Instant, request.Site, geometry.IlluminatedFraction));
                }, job.Token).ConfigureAwait(false);
                await PublishOnUi(() => {
                    if (pending != job || job.IsCancellationRequested) return;
                    // Site and palette notifications can race the render worker.
                    if (dock.AtlasSettings.EffectiveAtlasSite() != request.Site ||
                        (dock.AtlasSettings.Scheme == ChartScheme.Night) != request.NightVision) {
                        RequestFrame();
                        return;
                    }
                    Surface.Source = frame.Bitmap;
                    projection = frame.Projection;
                    Map.SetRelief(frame.Relief);
                    Map.SetFrame(projection, !request.Photo, request.NightVision);
                    ShowFeature(Map.Selected);
                    SkyReadout.Text = frame.Readout;
                    displayed = request;
                    DiskLayer.Visibility = request.Photo ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
                    Status.Text = string.Empty;
                    UpdateViewport();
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

        private void OnOverlaysChanged(object sender, RoutedEventArgs e) {
            Map.SetOverlays(ShowGrid.IsChecked == true, ShadowLevel?.Value ?? 1, NightLabels.IsChecked == true);
            if (displayed is not { } shown || shown.Strength != ShadowBucket) RequestFrame();
        }

        private void OnShadowStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            // The initial XAML value fires this handler before the rest of the view exists.
            if (Map == null || ShadowLevel == null) return;
            Map.SetOverlays(ShowGrid.IsChecked == true, ShadowLevel.Value, NightLabels.IsChecked == true);
            if (displayed is not { } shown || shown.Strength != ShadowBucket) RequestFrame();
        }

        private void OnDetailLevelChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            // The initial XAML value fires this handler before the rest of the view exists.
            if (Map == null || FeatureDetail == null) return;
            Map.SetLevels(FeatureDetail.Value);
        }

        private CancellationTokenSource downloadJob;

        private void OnDownloadElevation(object sender, RoutedEventArgs e) {
            if (downloadJob != null) { downloadJob.Cancel(); return; }
            if (LunarAtlasAssets.ElevationInstalled) {
                var freed = FormatBytes(LunarAtlasAssets.ElevationCacheBytes);
                if (LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), "NASA elevation detail",
                        $"The high-resolution elevation map is installed ({freed} on disk) and its sharper terrain shadows are active in both views.\n\nRemove it? This frees {freed} of disk space and the display reverts to the built-in default elevation grid.",
                        LunarAtlasAssets.ElevationUrl, "Remove")) {
                    LunarAtlasAssets.RemoveElevationCache();
                    LunarElevation.Invalidate();
                    RequestFrame();
                    RefreshDetailButtons();
                }
                return;
            }
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), "Optional NASA elevation detail",
                    "Downloads NASA's 5760x2880 elevation map once. The download is verified against a pinned SHA-256, converted into an optimized compressed elevation file, and the original downloaded file is deleted. Terrain shadows become sharper in both Photo and Atlas views.",
                    LunarAtlasAssets.ElevationUrl, "Download ~33 MB")) return;
            StartDownload(DownloadElevation, DownloadColor,
                (progress, token) => LunarAtlasAssets.DownloadElevationAsync(progress, token),
                () => { LunarElevation.Invalidate(); RequestFrame(); });
        }

        private void OnDownloadColor(object sender, RoutedEventArgs e) {
            if (downloadJob != null) { downloadJob.Cancel(); return; }
            if (LunarAtlasAssets.ColorInstalled) {
                var freed = FormatBytes(LunarAtlasAssets.ColorCacheBytes);
                if (LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), "NASA 16K photo detail",
                        $"The 16K photo map is installed ({freed} on disk, stored as an optimized JPEG).\n\nRemove it? This frees {freed} of disk space and the Photo view reverts to the built-in default photo map.",
                        LunarAtlasAssets.ColorUrl, "Remove")) {
                    LunarAtlasAssets.RemoveColorCache();
                    LunarAtlasRenderer.InvalidateColor();
                    RequestFrame();
                    RefreshDetailButtons();
                }
                return;
            }
            if (!LunarAtlasDetailDialog.Confirm(Window.GetWindow(this), "Optional NASA 16K photo detail",
                    "Downloads NASA's 16384x8192 photo map once. The download is verified against a pinned SHA-256, re-encoded into an optimized JPEG-compressed cache, and the original downloaded file is deleted. Zoomed Photo-view detail becomes much sharper.",
                    LunarAtlasAssets.ColorUrl, "Download ~178 MB")) return;
            StartDownload(DownloadColor, DownloadElevation,
                (progress, token) => LunarAtlasAssets.DownloadColorAsync(progress, token),
                () => { LunarAtlasRenderer.InvalidateColor(); RequestFrame(); });
        }

        private static string FormatBytes(long bytes) =>
            bytes >= 1L << 30 ? $"{bytes / 1073741824.0:F1} GB" : $"{bytes / 1048576.0:F0} MB";

        private async void StartDownload(Button active, Button other,
            Func<IProgress<double>, CancellationToken, Task> run, Action apply) {
            var job = downloadJob = new CancellationTokenSource();
            active.Content = "Cancel";
            other.IsEnabled = false;
            var progress = new Progress<double>(p => active.Content = $"{p * 100:F0}%");
            try {
                await Task.Run(() => run(progress, job.Token));
                apply();
                RefreshDetailButtons();
            } catch (OperationCanceledException) {
                active.Content = (string)active.Tag;
            } catch (Exception ex) {
                active.Content = "Download failed";
                Logger.Error("Unphased could not download the optional lunar detail file.", ex);
            } finally {
                downloadJob = null;
                other.IsEnabled = true;
            }
        }

        private void RefreshDetailButtons() {
            DownloadElevation.Content = LunarAtlasAssets.ElevationInstalled ? "\u2713 elev" : (string)DownloadElevation.Tag;
            DownloadColor.Content = LunarAtlasAssets.ColorInstalled ? "\u2713 16K" : (string)DownloadColor.Tag;
        }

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
            ClearDetail();
            if (IsPhoto && projection.HasValue && radius > 0 && dock != null &&
                (zoom > 1.05 || diameter * VisualTreeHelper.GetDpi(Viewport).DpiScaleX > LunarAtlasRenderer.FrameSize))
                detailTimer.Start();
        }

        private void ClearDetail() {
            detailTimer?.Stop();
            detailPending?.Cancel();
            Detail.Source = null;
        }

        private async void RequestDetail() {
            if (projection is not { } frame || displayed is not { Photo: true } key || dock == null) return;
            double diameter = FitDiameter * dock.AtlasZoom;
            double radius = diameter / 2;
            var crop = Rect.Intersect(new Rect(DiskPosition.X, DiskPosition.Y, diameter, diameter),
                new Rect(0, 0, Viewport.ActualWidth, Viewport.ActualHeight));
            if (crop.IsEmpty || crop.Width < 1 || crop.Height < 1) return;
            var rect = new Rect((crop.X - DiskPosition.X) / radius - 1, (crop.Y - DiskPosition.Y) / radius - 1,
                crop.Width / radius, crop.Height / radius);
            var dpi = VisualTreeHelper.GetDpi(Viewport);
            int width = Math.Clamp((int)Math.Ceiling(crop.Width * dpi.DpiScaleX), 1, 4096);
            int height = Math.Clamp((int)Math.Ceiling(crop.Height * dpi.DpiScaleY), 1, 4096);
            using var job = new CancellationTokenSource();
            detailPending = job;
            try {
                var bitmap = await Task.Run(() => LunarAtlasRenderer.Render(frame, rect, width, height, job.Token,
                    relief: key.Strength > 0, nightVision: key.NightVision, shadowStrength: key.Strength / 10f),
                    job.Token).ConfigureAwait(false);
                await PublishOnUi(() => {
                    if (detailPending != job || job.IsCancellationRequested || displayed != key) return;
                    Canvas.SetLeft(Detail, crop.X);
                    Canvas.SetTop(Detail, crop.Y);
                    Detail.Width = crop.Width;
                    Detail.Height = crop.Height;
                    Detail.Source = bitmap;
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
            reliefTimer.Stop();
            reliefTimer.Start();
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
            PointerReadout.Text = coordinates is { } p ? $"Cursor  {LunarCoordinates(p.Latitude, p.Longitude)}" : string.Empty;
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

        private void ShowFeature(LunarFeature feature) {
            FeatureReadout.Text = feature == null ? string.Empty :
                $"{feature.Name} · {feature.Kind} · {LunarCoordinates(feature.Latitude, feature.Longitude)}" +
                (feature.Diameter > 0 ? $" · {feature.Diameter:0.#} km" : string.Empty);
        }

        private void OnPanCaptureLost(object sender, MouseEventArgs e) => Viewport.Cursor = null;
        private void OnPointerLeave(object sender, MouseEventArgs e) => PointerReadout.Text = string.Empty;

        private static string LunarCoordinates(double latitude, double longitude) =>
            string.Create(CultureInfo.InvariantCulture,
                $"{Math.Abs(latitude):0.00}°{(latitude < 0 ? 'S' : 'N')}  {Math.Abs(longitude):0.00}°{(longitude < 0 ? 'W' : 'E')}");

        private static string SkyPosition(DateTimeOffset instant, Site site, double illuminated) {
            var at = new AstroTime(instant.UtcDateTime);
            var equator = Astronomy.Equator(Body.Moon, at, new Observer(site.Lat, site.Lon, site.Elev),
                EquatorEpoch.OfDate, Aberration.Corrected);
            int ra = (int)Math.Round(equator.ra * 3600) % 86400;
            int dec = (int)Math.Round(Math.Abs(equator.dec) * 3600);
            return string.Create(CultureInfo.InvariantCulture,
                $"Moon  RA {ra / 3600:00}h {ra / 60 % 60:00}m {ra % 60:00}s  Dec {(equator.dec < 0 ? "−" : "+")}{dec / 3600:00}° {dec / 60 % 60:00}′ {dec % 60:00}″  ·  {illuminated:P1} lit");
        }
    }
}
