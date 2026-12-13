// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Tests.Features.planner;

public partial class PlannerPanelWiringTests {
    // Test-only observation of the published scene. The requested VM values alone
    // cannot distinguish a pending request from an already displayed frame.
    private sealed class WpfEvidence {
        private readonly string folder;
        private readonly NightChartControl chart;
        private readonly LunarAtlasView atlas;
        private readonly PlannerDockableVM panel;
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        private object Field(string name) => typeof(LunarAtlasView).GetField(name, Private)!.GetValue(atlas);

        public bool Resized(bool photo) =>
            !((DispatcherTimer)Field("resizeTimer")).IsEnabled &&
            !((DispatcherTimer)Field("reliefTimer")).IsEnabled && Field("shadowPending") == null &&
            typeof(LunarAtlasView).GetMethod("NeededShadow", Private)!.Invoke(atlas, null) == null &&
            (!photo || atlas.IsPhotoViewportSettled);

        public void CheckCentre() {
            var projection = (LunarProjection)Field("projection");
            Assert.That(projection.TryProject(LunarProjection.Direction(9.62, -20.08), out var target));
            var pan = (Vector)Field("pan");
            var radius = atlas.Disk.Width * panel.AtlasZoom / 2;
            Log(new { kind = "centre", x = -pan.X / radius, y = -pan.Y / radius,
                expectedX = target.X, expectedY = target.Y, radius });
        }

        public static WpfEvidence Start(PlannerDockableVM panel, FrameworkElement root, LunarAtlasView atlas,
                                        HwndTarget target, bool planner) =>
            Environment.GetEnvironmentVariable("UNPHASED_WPF_EVIDENCE") == "1"
                ? new WpfEvidence(panel, root, atlas, target, planner) : null;

        private WpfEvidence(PlannerDockableVM panel, FrameworkElement root, LunarAtlasView atlas,
                            HwndTarget target, bool planner) {
            folder = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_ACCEL_OUTPUT")!;
            this.panel = panel;
            this.atlas = atlas;
            chart = planner ? Only<NightChartControl>(root) : null;
            var dpi = VisualTreeHelper.GetDpi(root);
            var assemblies = new[] { typeof(PlannerPanelWiringTests), typeof(LunarAtlasView), typeof(Core.Site) }
                .Select(t => t.Assembly).ToDictionary(a => a.GetName().Name, a => new {
                    version = a.GetName().Version.ToString(),
                    build = a.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration,
                    source = a.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion });
            Log(new { kind = "host", version = 1, assemblies, offscreen = Window.GetWindow(root).Opacity == 0,
                tier = RenderCapability.Tier >> 16, dpiX = dpi.PixelsPerInchX, dpiY = dpi.PixelsPerInchY,
                mode = target.RenderMode.ToString(), photo = LunarAtlasAssets.Selected(false)?.Cache,
                elevation = LunarAtlasAssets.Selected(true)?.Cache, polar = LunarAtlasAssets.SelectedPolar()?.Key,
                regional = LunarRegionalPhoto.Selected()?.Key, wac = LunarWacPhoto.Enabled,
                noon = planner ? panel.Planner.SelectedNight.Payload.FrameNoon : (DateTimeOffset?)null,
                minutes = planner ? panel.Planner.SelectedNight.Chart.FrameMinutes : 0 });
        }

        private void Log(object value) => File.AppendAllText(Path.Combine(folder, "actions.jsonl"),
            JsonSerializer.Serialize(value) + "\n");

        private void Save(string name, BitmapSource image) {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(file);
        }

        private static IEnumerable<LineGeometry> Markers(Drawing drawing) {
            if (drawing is GeometryDrawing { Geometry: LineGeometry line, Pen: { } pen } &&
                pen.DashStyle?.Dashes.Count == 2 && pen.DashStyle.Dashes[0] == 5 &&
                line.StartPoint.X == line.EndPoint.X && line.StartPoint.Y == 0)
                yield return line;
            if (drawing is DrawingGroup group)
                foreach (Drawing item in group.Children)
                    foreach (var marker in Markers(item)) yield return marker;
        }

        public void Scrub(int index, double layoutMs, double elapsedMs, BitmapSource image) {
            var night = panel.Planner.SelectedNight;
            var line = Markers(VisualTreeHelper.GetDrawing(chart))
                .SingleOrDefault(l => Math.Abs(l.EndPoint.Y - chart.ActualHeight) < 1);
            string shot = index % 41 is 0 or 20 or 40 ? $"chart-{index}" : null;
            Log(new { kind = "scrub", index, layoutMs, elapsedMs, minute = panel.Planner.ScrubMinutes,
                noon = night.Payload.FrameNoon, tracks = panel.Planner.OverlayTracks.Count,
                visible = chart.IsVisible && !panel.IsAtlasActive, width = chart.ActualWidth,
                marker = line?.StartPoint.X, shot });
            if (shot != null) Save(shot, image);
        }

        public void Frame(string kind, string expected, double elapsedMs, double? layoutMs = null,
                          bool reused = false, string shot = null) {
            var scene = Field("displayed") as ITuple;
            var dpi = VisualTreeHelper.GetDpi(atlas.Viewport);
            int width = (int)Math.Round(atlas.Viewport.ActualWidth * dpi.DpiScaleX);
            int height = (int)Math.Round(atlas.Viewport.ActualHeight * dpi.DpiScaleY);
            var pan = (Vector)Field("pan");
            var radius = atlas.Disk.Width * panel.AtlasZoom / 2;
            var rendered = scene == null ? null : ((bool)scene[4]
                ? (scene[8] == null ? "Photo" : "Globe photo") : (scene[8] == null ? "Atlas" : "Globe view"));
            Log(new { kind, expected, rendered, elapsedMs, layoutMs, reused, shot, width, height,
                body = panel.AtlasTitle, active = panel.IsAtlasActive && atlas.IsVisible && atlas.Viewport.IsVisible,
                requested = panel.AtlasInstant, instant = scene?[0], preview = scene?[9],
                zoom = panel.AtlasZoom, maximum = panel.BoundAtlasZoom(double.MaxValue),
                disk = atlas.Disk.Width * dpi.DpiScaleX,
                centreX = -pan.X / radius, centreY = -pan.Y / radius,
                shadowWidth = atlas.Map.ShadowDetail?.Mask.PixelWidth,
                shadowHeight = atlas.Map.ShadowDetail?.Mask.PixelHeight,
                photoWidth = (atlas.Detail.Source as BitmapSource)?.PixelWidth,
                photoHeight = (atlas.Detail.Source as BitmapSource)?.PixelHeight,
                high = panel.AtlasFullShadowResolution, mask = atlas.Map.ShadowMask?.PixelWidth,
                mode = HwndSource.FromVisual(atlas) is HwndSource source ? source.CompositionTarget.RenderMode.ToString() : null });
            if (shot == null) return;
            // RenderTargetBitmap includes the visual's layout offset in its parent.
            // Keep the entire viewport even when the smaller size is centred.
            var origin = VisualTreeHelper.GetOffset(atlas.Viewport);
            int left = (int)Math.Round(origin.X * dpi.DpiScaleX);
            int top = (int)Math.Round(origin.Y * dpi.DpiScaleY);
            Assert.That(Math.Min(left, top), Is.GreaterThanOrEqualTo(0), "Viewport outside the host");
            var capture = new RenderTargetBitmap(width + left, height + top, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            capture.Render(atlas.Viewport);
            Save(shot, new CroppedBitmap(capture, new Int32Rect(left, top, width, height)));
        }
    }
}
