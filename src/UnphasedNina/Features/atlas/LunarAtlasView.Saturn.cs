// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    // The usual Atlas extent of +/-1 includes the F ring. Camera rays use equatorial radii.
    private const float SaturnFit = 2.36f;

    private sealed record SaturnPreset(string Label, DateTimeOffset Utc, bool Globe = false);

    private void OpenSaturnControls() {
        SaturnControls.Visibility = Visibility.Visible;
        SaturnGap.Visibility = mercuryCache.Bundled ? Visibility.Collapsed : Visibility.Visible;
        if (SaturnViews.Items.Count > 0) return;
        using var stream = typeof(SaturnGrid).Assembly.GetManifestResourceStream("SaturnViews.json");
        var views = System.Text.Json.JsonSerializer.Deserialize<SaturnPreset[]>(stream);
        SaturnViews.Items.Add("Viewing presets…");
        foreach (var item in views)
            SaturnViews.Items.Add(new System.Windows.Controls.ComboBoxItem {
                Content = $"{item.Label} · {item.Utc:yyyy-MM-dd} UTC", Tag = item
            });
        SaturnViews.SelectedIndex = 0;
    }

    private void OnSaturnPreset(object sender, System.Windows.Controls.SelectionChangedEventArgs e) {
        if (SaturnViews.SelectedItem is not System.Windows.Controls.ComboBoxItem { Tag: SaturnPreset preset }) return;
        SaturnViews.SelectedIndex = 0;
        SetSaturnOptions(fill: SaturnFill.IsChecked == true);
        dock.AtlasInstant = preset.Utc;
        if (!preset.Globe) horizonUp = false;
        SetDisplayMode(preset.Globe ? new LunarGlobeView(11,54) : null, !preset.Globe);
        SavePlanetDisplay();
        FitSaturn(1);
    }

    private void SetSaturnOptions(bool rings = true, bool ring = true, bool planet = true,
        bool fill = true, bool source = false, bool labels = false) {
        SaturnLabels.IsChecked = labels;
        SaturnRings.IsChecked = rings;
        SaturnRingShadow.IsChecked = ring;
        SaturnPlanetShadow.IsChecked = planet;
        SaturnFill.IsChecked = fill;
        SaturnSource.IsChecked = source;
        UpdateSaturnOptions();
    }

    private void UpdateSaturnOptions() {
        bool model = SaturnSource.IsChecked != true;
        SaturnRings.IsEnabled = SaturnRingShadow.IsEnabled = SaturnFill.IsEnabled = SaturnDisc.IsEnabled = model;
        SaturnPlanetShadow.IsEnabled = model && SaturnRings.IsChecked == true;
        SaturnLabels.IsEnabled = SaturnCassini.IsEnabled = SaturnEncke.IsEnabled = SaturnPlanetShadow.IsEnabled;
        MercuryGrid.IsEnabled = model;
    }

    private void OnSaturnOption(object sender, RoutedEventArgs e) {
        UpdateSaturnOptions();
        SavePlanetDisplay();
        if (sender == SaturnSource) FitSaturn(1);
        else RequestMercury();
    }

    private void OnFitRings(object sender, RoutedEventArgs e) => FitSaturn(1);
    private void OnFitDisc(object sender, RoutedEventArgs e) => FitSaturn(SaturnFit);
    private void OnSaturnRegion(object sender, RoutedEventArgs e) {
        if (sender == SaturnCassini) FitSaturn(12, 119815);
        else FitSaturn(48, 133584);
    }
    private void FitSaturn(double zoom, int km = 0) {
        dock.SetAtlasZoom(zoom);
        double r = -km * FitDiameter * dock.AtlasZoom / (2 * SaturnFit * SaturnGrid.Radius);
        pan = mercuryShown?.Saturn is { } camera
            ? new System.Windows.Vector(r*camera.AxisX, r*camera.AxisY) : default;
        UpdateViewport();
    }

    private string SaturnDescription(SaturnCamera camera, SaturnOptions options) {
        if (options.Source) return mercuryCache.Bundled ? "Bundled source map" : "Source map · original gaps and shadows";
        string view = options.Rings ? "Simulated rings" : "Rings hidden";
        string shade = (options.RingShadow, options.Rings && options.PlanetShadow) switch {
            (true,true) => "mutual shadows", (true,false) => "ring shadow",
            (false,true) => "planet shadow", _ => "no shadows"
        };
        string gap = mercuryCache.Bundled ? "" : options.Fill ? " · estimated equator" : " · masked equator";
        return $"{view} · {shade}{gap}" +
            $" · View {SaturnGrid.Opening(camera.View):+0.00;-0.00;0}° · Sun {SaturnGrid.Opening(camera.Geometry.Sun):+0.00;-0.00;0}°";
    }

    private static MercuryView SaturnView(ViewerRenderRequest request, LunarGlobeView? center, SaturnOptions options, double radius) {
        var geometry = LunarAtlasGeometry.CalculateSaturn(request.Instant, center.HasValue ? null : request.Site, out var solar);
        MercuryView camera;
        if (center is { } globe) {
            double earth = LunarGlobeView.FromObserver(geometry.Observer).Longitude;
            camera = MercuryView.From(globe with { Longitude = globe.Longitude + earth });
        } else {
            var frame = new LunarProjection(geometry with { North = geometry.EquatorialNorth }, request.HorizonUp, null, radius);
            camera = new(frame.ViewDirection, frame.Up, frame.Right, frame);
        }
        return camera with {
            Saturn = new SaturnCamera(geometry, (float)solar, camera.Axis, camera.Up),
            Source = options.Source, Rings = options.Rings
        };
    }

    private static string SaturnCoordinates(MercuryView frame, double x, double y) {
        if (frame.Source) return Math.Abs(x) >= 1 || Math.Abs(y) >= .5 ? "" :
            $"{-180*y:0.000}°  {180*(1-x):0.000}°W (III)";
        var camera = frame.Saturn;
        var offset = (camera.Right * (float)x - camera.Up * (float)y) * SaturnFit;
        bool disc = SaturnGrid.Intersect(camera.View, offset, out _, out var normal);
        if (frame.Rings && (!disc || offset.Z * camera.View.Z < 0)) {
            float km = SaturnGrid.PlaneRadius(offset, camera.View, false);
            if (SaturnGrid.Region(km) is string region) return $"{region} · {km:N0} km";
        }
        return disc ? $"{SaturnGrid.Opening(normal):0.000}°  {SaturnGrid.West(normal):0.000}°W (III)" : "";
    }

    // Project the ring plane through the published camera. Use display units so
    // annotations remain legible across render resolutions and DPI settings.
    internal static DrawingImage RingDrawing(SaturnCamera camera, Rect crop, double width, double height, bool night) {
        var group = new DrawingGroup();
        using var dc = group.Open();
        var viewport = new Rect(0, 0, width, height);
        dc.DrawRectangle(Brushes.Transparent, null, viewport);
        float tilt = Math.Abs(camera.View.Z);
        if (tilt < .01f) return new DrawingImage(group);
        var axis = Vector3.Cross(camera.View, Vector3.UnitZ);
        axis = axis.LengthSquared() < 1e-8f ? Vector3.UnitX : Vector3.Normalize(axis);
        var across = Vector3.Cross(Vector3.UnitZ, axis);
        var ink = night ? Brushes.Red : Brushes.White;
        var line = new Pen(ink, 1);
        var occupied = new List<Rect>();
        double scale = width / (crop.Width * SaturnFit * SaturnGrid.Radius);
        foreach (var (km, span) in new[] { (105000, 25580), (129000, 14720), (83000, 17342),
            (119815, 4470), (140200, 786), (133584, 322), (136504, 35) }) {
            if (span * scale < 2 || SaturnGrid.Region(km) is not string label) continue;
            var text = new FormattedText(label, System.Globalization.CultureInfo.InvariantCulture,
                System.Windows.FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, ink, 1);
            // Try both ansae and the near/far arcs, including partial views.
            for (int i = 0; i < 48; i++) {
                double angle = (i / 2 * 7 % 24) * Math.PI / 24 + i % 2 * Math.PI;
                var point = (axis * (float)Math.Cos(angle) + across * (float)Math.Sin(angle)) * (km / SaturnGrid.Radius);
                var offset = point - Vector3.Dot(point, camera.View) * camera.View;
                if (offset.Z * camera.View.Z >= 0 && SaturnGrid.Intersect(camera.View, offset, out _, out _)) continue;
                var pin = new Point((Vector3.Dot(offset, camera.Right) / SaturnFit - crop.X) * width / crop.Width,
                    (-Vector3.Dot(offset, camera.Up) / SaturnFit - crop.Y) * height / crop.Height);
                if (!viewport.Contains(pin)) continue;
                double direction = pin.Y > height / 2 ? -1 : 1;
                var box = new Rect(pin.X - text.Width / 2 - 4, pin.Y + direction * 34 - text.Height / 2 - 2,
                    text.Width + 8, text.Height + 4);
                var footprint = Rect.Union(box, pin);
                footprint.Inflate(3, 3);
                if (!viewport.Contains(footprint) || occupied.Any(r => r.IntersectsWith(footprint))) continue;
                occupied.Add(footprint);
                dc.DrawLine(line, pin, pin + new System.Windows.Vector(0, direction * 34));
                dc.DrawEllipse(ink, null, pin, 2, 2);
                dc.DrawRoundedRectangle(Brushes.Black, null, box, 3, 3);
                dc.DrawText(text, box.TopLeft + new System.Windows.Vector(4, 2));
                break;
            }
        }
        return new DrawingImage(group);
    }

    private static BitmapSource DrawSaturn(MercuryCache cache, SaturnCamera camera, int width, int height,
        Rect crop, MercuryDisplay display, CancellationToken token) {
        var sampler = new MercuryCache.Sampler(cache, 0, false, null, display.Band);
        Vector4 Read(int x, int y) {
            var s = sampler.Read(90 - (y + .5)/5, (x + .5)/5);
            return new(s.Intensity, s.Green, s.Blue, !s.Valid ? 0 : !cache.Bundled && SaturnMaterial.Suspect(display.Band, x, y) ? 2 : 255);
        }
        var (visible, solar) = cache.Rings.Profiles(camera);
        float fit = display.Saturn.Source ? 1 : SaturnFit;
        var options = display.Saturn with { Radius = (float)(width / (crop.Width * fit)) };
        var projection = new SaturnProjection(options, camera, Read, visible, solar);
        var pixels = new uint[width * height];
        static uint Channel(float x) => (uint)Math.Clamp(MathF.Round(x), 0, 255);
        for (int y = 0; y < height; y++) {
            token.ThrowIfCancellationRequested();
            float dy = (float)((crop.Y + (y + .5) * crop.Height/height)*fit);
            for (int x = 0; x < width; x++) {
                float dx = (float)((crop.X + (x + .5) * crop.Width/width)*fit);
                var rgb = projection.Pixel(dx, dy);
                var bgr = display.Grade.Apply(new Vector3(SaturnProjection.Encode(rgb.Z),
                    SaturnProjection.Encode(rgb.Y), SaturnProjection.Encode(rgb.X)));
                pixels[y*width+x] = 0xff000000u | (Channel(bgr.Z) << 16) |
                    (display.Night ? 0u : (Channel(bgr.Y) << 8) | Channel(bgr.X));
            }
        }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width*4);
        image.Freeze();
        return image;
    }
}
