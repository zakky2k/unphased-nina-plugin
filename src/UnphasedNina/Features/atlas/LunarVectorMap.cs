// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;
using Vector = System.Windows.Vector;

namespace Zakfo.Unphased.Features.atlas {
    internal sealed record LunarFeature(string Name, string Kind, double Latitude, double Longitude, double Diameter, bool Major) {
        internal Vector3 Direction { get; } = LunarProjection.Direction(Latitude, Longitude);
    }

    public sealed class LunarVectorMap : FrameworkElement {
        private static readonly Lazy<(LunarFeature[] Features, Vector3[][] Maria)> Data = new(Load);
        private static readonly Typeface LabelTypeface = new("Segoe UI");
        private readonly List<(LunarFeature Feature, Point Point, Rect Label)> hitTargets = new();
        private LunarProjection? projection;
        private Point center;
        private double radius;
        private bool atlas, night, labels = true, outlines = true, grid;
        private double shadowStrength = 1;
        private bool nightFeatures;
        private double nameLevel = .5, outlineLevel = .5;
        private LunarFeature selected;
        private Geometry shadow;
        private BitmapSource relief;

        internal LunarFeature Selected => selected;

        internal void SetFrame(LunarProjection? frame, bool atlas, bool night) {
            projection = frame;
            this.atlas = atlas;
            this.night = night;
            shadow = atlas && frame.HasValue ? Shadow(frame.Value) : null;
            InvalidateVisual();
        }

        internal void SetRelief(BitmapSource? layer) {
            relief = layer;
            InvalidateVisual();
        }

        internal void SetViewport(Point origin, double size) {
            center = origin;
            radius = size;
            InvalidateVisual();
        }

        internal void SetOverlays(bool grid, double shadowStrength, bool nightFeatures) {
            this.grid = grid;
            this.shadowStrength = Math.Clamp(shadowStrength, 0, 1);
            this.nightFeatures = nightFeatures;
            InvalidateVisual();
        }

        internal void SetLevels(double detail) {
            nameLevel = outlineLevel = Math.Clamp(detail, 0, 1);
            // The slider's far-left stop hides both layers completely,
            // which is what the old separate on/off checkboxes did.
            labels = outlines = nameLevel > 0;
            InvalidateVisual();
        }

        internal LunarFeature Select(Point point) {
            selected = hitTargets.Where(target => target.Label.Contains(point) || (target.Point - point).Length <= 10)
                .OrderBy(target => (target.Point - point).LengthSquared).FirstOrDefault().Feature;
            InvalidateVisual();
            return selected;
        }

        internal (double Latitude, double Longitude)? CoordinatesAt(Point point) {
            if (projection is not { } frame || radius <= 0 ||
                !frame.TryNormalAt((float)((point.X - center.X) / radius), (float)((point.Y - center.Y) / radius),
                    out var normal, out _)) return null;
            return (Math.Asin(Math.Clamp(normal.Z, -1, 1)) * 180 / Math.PI, Math.Atan2(normal.Y, normal.X) * 180 / Math.PI);
        }

        protected override void OnRender(DrawingContext drawing) {
            hitTargets.Clear();
            if (projection is not { } frame || radius <= 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
            var land = Brush(night ? 0xff4c1818 : 0xffb9b8b0);
            var mare = Brush(night ? 0xff291010 : 0xff777f82);
            var ink = Brush(night ? 0xffec6565 : 0xffedf6fb);
            var line = new Pen(Brush(night ? 0xff9a4242 : 0xff687d8d), .8);
            var rim = new Pen(Brush(night ? 0xffa25454 : atlas ? 0xff687176 : 0xffa9c9d5), .75);
            drawing.DrawEllipse(atlas ? land : null, null, center, radius, radius);
            if (atlas || outlines) {
                foreach (var polygon in Data.Value.Maria)
                    DrawPolygon(drawing, frame, polygon, atlas ? mare : null, !atlas || outlines ? line : null);
            }
            // The night polygon only paints the dark side when the shared shadow overlay is
            // absent (a frame is re-rendering); the overlay's own phase ramp already reaches
            // full night coverage at the terminator, and drawing both would stack their
            // opacities into a step exactly where the gradient should be smoothest.
            if (atlas && shadow != null && shadowStrength > 0 && relief == null) {
                byte nightAlpha = (byte)Math.Round(232 * shadowStrength);
                drawing.PushTransform(new MatrixTransform(radius, 0, 0, radius, center.X, center.Y));
                drawing.DrawGeometry(Brush(((uint)nightAlpha << 24) | (night ? 0x00000000u : 0x0b111au)), null, shadow);
                drawing.Pop();
            }
            if (shadowStrength > 0 && relief != null)
                drawing.DrawImage(relief, new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2));
            drawing.DrawEllipse(null, line, center, radius, radius);

            if (grid) DrawGrid(drawing, frame, line);
            var visible = new Rect(0, 0, ActualWidth, ActualHeight);
            var padded = visible;
            padded.Inflate(20, 20);
            var occupied = new List<Rect>();
            double fitRadiusPixels = Math.Min(ActualWidth, ActualHeight) / 2;
            var sun = frame.Geometry.Sun;
            // Density sliders move the pixel floor for minor features and the label budget;
            // at their middle position the thresholds match the previous fixed floors exactly.
            double minorFloor = radius <= fitRadiusPixels * 1.2 ? 26 : 12;
            double nameMin = minorFloor * Math.Max(.15, 2 - 2 * nameLevel);
            double ringMin = Math.Max(2, 8 * Math.Max(.15, 2 - 2 * outlineLevel));
            double gate = Math.Min(nameMin, minorFloor * Math.Max(.15, 2 - 2 * outlineLevel));
            int labelBudget = (int)(36 * (1 + Math.Max(0, nameLevel - .5) * 6.4));
            foreach (var feature in Data.Value.Features) {
                if (!labels && !outlines && feature != selected) continue;
                if (!nightFeatures && feature != selected && Vector3.Dot(feature.Direction, sun) < 0) continue;
                if (!frame.TryProject(feature.Direction, out var projected)) continue;
                var point = Map(projected);
                double diameter = radius * feature.Diameter / LunarAtlasGeometry.RadiusKm;
                bool isLandingSite = feature.Kind == "Landing site";
                bool showLandingSite = isLandingSite && radius >= fitRadiusPixels * 1.45;
                if (!padded.Contains(point) || (!feature.Major && !showLandingSite && feature != selected &&
                    diameter < gate))
                    continue;
                bool hasRing = outlines && feature.Kind == "Crater" && diameter >= ringMin;
                if (hasRing) {
                    if (atlas && shadowStrength > 0) DrawCraterShadow(drawing, frame, feature, diameter);
                    DrawPolygon(drawing, frame, CraterRing(feature), null, rim);
                }
                if (showLandingSite && labels) drawing.DrawEllipse(ink, null, point, 2, 2);
                if (feature == selected) drawing.DrawEllipse(null, new Pen(ink, 1.4), point, 6, 6);
                var labelBounds = Rect.Empty;
                if (((labels && (feature.Major || showLandingSite || diameter >= nameMin)) || feature == selected)
                    && occupied.Count < labelBudget) {
                    var text = new FormattedText(feature.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                        LabelTypeface, feature == selected ? 13 : 11, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                    labelBounds = FindLabel(point, text.Width + 6, text.Height, visible, occupied, feature == selected);
                    if (!labelBounds.IsEmpty) {
                        drawing.DrawRoundedRectangle(Brush(night ? 0xe0210808 : 0xe0131e27), null, labelBounds, 2, 2);
                        drawing.DrawText(text, new Point(labelBounds.X + 3, labelBounds.Y));
                        occupied.Add(labelBounds);
                    }
                }
                if (hasRing || !labelBounds.IsEmpty || (showLandingSite && labels) || feature == selected)
                    hitTargets.Add((feature, point, labelBounds));
            }
        }

        private static Rect FindLabel(Point point, double width, double height, Rect viewport, List<Rect> occupied, bool selected) {
            ReadOnlySpan<Rect> candidates = [
                new(point.X + 5, point.Y - height / 2, width, height),
                new(point.X - width - 5, point.Y - height / 2, width, height),
                new(point.X - width / 2, point.Y + 5, width, height),
                new(point.X - width / 2, point.Y - height - 5, width, height)
            ];
            foreach (var candidate in candidates)
                if (viewport.Contains(candidate) && (selected || !occupied.Any(box => box.IntersectsWith(candidate))))
                    return candidate;
            return Rect.Empty;
        }

        private void DrawGrid(DrawingContext drawing, LunarProjection frame, Pen pen) {
            int interval = radius > Math.Min(ActualWidth, ActualHeight) * 1.25 ? 10 : 30;
            for (int lat = -90 + interval; lat < 90; lat += interval)
                DrawLine(drawing, frame, Enumerable.Range(0, 181).Select(i => LunarProjection.Direction(lat, i * 2 - 180)), pen);
            for (int lon = -180; lon < 180; lon += interval)
                DrawLine(drawing, frame, Enumerable.Range(0, 91).Select(i => LunarProjection.Direction(i * 2 - 90, lon)), pen);
        }

        private Point Map(Point point) => new(center.X + point.X * radius, center.Y + point.Y * radius);

        private void DrawLine(DrawingContext drawing, LunarProjection frame, IEnumerable<Vector3> points, Pen pen) {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open()) {
                bool started = false;
                foreach (var v in points) {
                    if (!frame.TryProject(v, out var normalized)) {
                        started = false;
                        continue;
                    }
                    var point = Map(normalized);
                    if (started) path.LineTo(point, true, false);
                    else path.BeginFigure(point, false, false);
                    started = true;
                }
            }
            drawing.DrawGeometry(null, pen, geometry);
        }

        private void DrawPolygon(DrawingContext drawing, LunarProjection frame, Vector3[] ring, Brush fill, Pen stroke) {
            if (fill == null) {
                DrawLine(drawing, frame, ring.Append(ring[0]), stroke);
                return;
            }
            var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var path = geometry.Open()) {
                bool started = false;
                var previous = ring[^1];
                bool wasVisible = frame.TryProject(previous, out _);
                void Add(Point point) {
                    if (started) path.LineTo(Map(point), true, false);
                    else path.BeginFigure(Map(point), true, true);
                    started = true;
                }
                foreach (var direction in ring) {
                    bool visible = frame.TryProject(direction, out var point);
                    if (wasVisible != visible) {
                        var inside = wasVisible ? previous : direction;
                        var outside = wasVisible ? direction : previous;
                        for (int i = 0; i < 12; i++) {
                            var mid = Vector3.Normalize(inside + outside);
                            if (frame.TryProject(mid, out _)) inside = mid;
                            else outside = mid;
                        }
                        frame.TryProject(inside, out var edge);
                        Add(edge);
                    }
                    if (visible) Add(point);
                    previous = direction;
                    wasVisible = visible;
                }
            }
            drawing.DrawGeometry(fill, null, geometry);
            if (stroke != null) DrawLine(drawing, frame, ring.Append(ring[0]), stroke);
        }

        private static Vector3[] CraterRing(LunarFeature feature) {
            var east = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, feature.Direction));
            if (!float.IsFinite(east.X)) east = Vector3.UnitX;
            var north = Vector3.Cross(feature.Direction, east);
            float angle = (float)(feature.Diameter / (2 * LunarAtlasGeometry.RadiusKm));
            return Enumerable.Range(0, 36).Select(i => {
                float t = i * MathF.Tau / 36;
                return feature.Direction * MathF.Cos(angle) + (east * MathF.Cos(t) + north * MathF.Sin(t)) * MathF.Sin(angle);
            }).ToArray();
        }

        // Parametric accent cast shadow, only for craters the shared ray-marched overlay cannot
        // resolve itself: the elevation grid sees relief at roughly its cell size (about 11 km
        // without the optional NASA download, under 2 km with it), so larger craters already get
        // their real shadows from the march and drawing an accent on top double-darkens them into
        // solid crescents. The accent fills a parametric crater of depth 0.08 * diameter
        // (clamped to 0.2-4 km) with a floor crescent and an anti-sunward tail. Limited to major,
        // comfortably visible craters so dense fields near the terminator do not smear into blobs.
        // Fades out between 10 and 4 degrees of sun elevation, and the tail never reaches into night.
        private void DrawCraterShadow(DrawingContext drawing, LunarProjection frame, LunarFeature feature, double ringPixels) {
            if (!feature.Major || ringPixels < 16) return;
            if (feature.Diameter >= 3 * LunarElevation.Current.CellKm) return;
            var n = feature.Direction;
            var sun = frame.Geometry.Sun;
            float sinElev = Vector3.Dot(n, sun);
            if (sinElev <= 0) return;
            double limit = 10 * Math.PI / 180, dusk = 4 * Math.PI / 180, elevation = Math.Asin(sinElev);
            if (elevation >= limit) return;
            var towards = sun - n * sinElev;
            if (towards.LengthSquared() < 1e-8f) return;
            towards = Vector3.Normalize(towards);
            var lateral = Vector3.Cross(n, towards);
            double a = feature.Diameter / (2 * LunarAtlasGeometry.RadiusKm);
            double height = Math.Clamp(feature.Diameter * .08, .2, 4) / LunarAtlasGeometry.RadiusKm;
            // The floor darkens by depth / tan(elevation), but the tail past the rim ends where the
            // Sun would dip below that point's horizon, so no shadow reaches into lunar night.
            double floor = height / Math.Tan(elevation);
            double w = Math.Min(1.98 * a, floor);
            double length = Math.Min(Math.Min(floor, a * 6), Math.Max(0, elevation - a * 1.05));
            if (w < .02 * a) return;
            var loops = new List<List<Vector3>>();
            static Vector3 Surface(Vector3 up, Vector3 x, Vector3 y, double dx, double dy) =>
                Vector3.Normalize(up + x * (float)dx + y * (float)dy);
            // Floor crescent: crater disk minus the same disk slid sunward by the shadow width.
            double theta = Math.Acos(w / (2 * a)), phi = Math.Acos(-w / (2 * a));
            var crescent = new List<Vector3>();
            for (int i = 0; i <= 24; i++) {
                double t = theta + (Math.Tau - 2 * theta) * i / 24.0;
                crescent.Add(Surface(n, towards, lateral, a * Math.Cos(t), a * Math.Sin(t)));
            }
            for (int i = 24; i >= 0; i--) {
                double t = phi + (Math.Tau - 2 * phi) * i / 24.0;
                crescent.Add(Surface(n, towards, lateral, w + a * Math.Cos(t), a * Math.Sin(t)));
            }
            loops.Add(crescent);
            // Cast blob: an elongated tail pouring over the far rim away from the Sun, never past
            // the crater centre, cut where the floor crescent already covers the same ground.
            double cx = -(a * .75 + length / 2), rx = length / 2 + a * .1, ry = a * .8;
            double cut = Math.Clamp((Math.Min(-w / 2, -a * .55) - cx) / rx, -1.01, 1.01);
            if (cut > -1 && length > .05 * a) {
                double start = Math.Acos(Math.Min(cut, 1));
                var blob = new List<Vector3>();
                for (int i = 0; i <= 32; i++) {
                    double t = start + (Math.Tau - 2 * start) * i / 32.0;
                    blob.Add(Surface(n, towards, lateral, cx + rx * Math.Cos(t), ry * Math.Sin(t)));
                }
                loops.Add(blob);
            }
            var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var path = geometry.Open()) {
                foreach (var loop in loops) {
                    var points = new List<Point>(loop.Count);
                    foreach (var direction in loop) {
                        if (!frame.TryProject(direction, out var normalized)) return;
                        points.Add(Map(normalized));
                    }
                    path.BeginFigure(points[0], true, true);
                    path.PolyLineTo(points.Skip(1).ToArray(), true, false);
                }
            }
            byte alpha = (byte)(255 * Math.Clamp((limit - elevation) / (limit - dusk), 0, 1) * (night ? .7 : .42));
            drawing.DrawGeometry(Brush((uint)(alpha << 24 | (night ? 0 : 0x0b111a))), null, geometry);
        }

        private static Geometry Shadow(LunarProjection frame) {
            var sun = frame.Geometry.Sun;
            var bright = new Vector(Vector3.Dot(sun, frame.Right), -Vector3.Dot(sun, frame.Up));
            if (bright.LengthSquared < 1e-10)
                return frame.Geometry.IlluminatedFraction > .5 ? Geometry.Empty : new EllipseGeometry(new Point(), 1, 1);
            bright.Normalize();
            var across = new Vector(-bright.Y, bright.X);
            var leftSide = new List<Point>();
            var terminator = new List<Point>();
            for (int i = 0; i <= 180; i++) {
                double angle = i * Math.PI / 180, y = -Math.Cos(angle), edge = Math.Sin(angle) * .999999;
                Point At(double x) => (Point)(bright * x + across * y);
                bool IsDark(double x) {
                    var point = At(x);
                    frame.TryNormalAt((float)point.X, (float)point.Y, out var normal, out _);
                    return Vector3.Dot(normal, sun) < 0;
                }
                leftSide.Add(At(-edge));
                if (!IsDark(-edge)) terminator.Add(At(-edge));
                else if (IsDark(edge)) terminator.Add(At(edge));
                else {
                    double low = -edge, high = edge;
                    for (int n = 0; n < 14; n++) {
                        double mid = (low + high) / 2;
                        if (IsDark(mid)) low = mid;
                        else high = mid;
                    }
                    terminator.Add(At((low + high) / 2));
                }
            }
            var result = new StreamGeometry();
            using (var path = result.Open()) {
                path.BeginFigure(leftSide[0], true, true);
                path.PolyLineTo(leftSide.Skip(1).Concat(terminator.AsEnumerable().Reverse()).ToArray(), true, false);
            }
            result.Freeze();
            return result;
        }

        private static SolidColorBrush Brush(uint argb) => new(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16),
            (byte)(argb >> 8), (byte)argb));

        private static (LunarFeature[], Vector3[][]) Load() {
            using var stream = typeof(LunarVectorMap).Assembly.GetManifestResourceStream("LunarAtlas.Map.gz");
            using var zip = new GZipStream(stream, CompressionMode.Decompress);
            using var reader = new StreamReader(zip);
            var features = new List<LunarFeature>();
            var maria = new List<Vector3[]>();
            string line;
            static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);
            while ((line = reader.ReadLine()) != null) {
                var fields = line.Split('\t');
                if (fields[0] == "M") {
                    var points = new Vector3[(fields.Length - 1) / 2];
                    for (int i = 0; i < points.Length; i++)
                        points[i] = LunarProjection.Direction(Number(fields[2 * i + 1]), Number(fields[2 * i + 2]));
                    maria.Add(points);
                } else {
                    features.Add(new(fields[0], fields[1], Number(fields[2]), Number(fields[3]), Number(fields[4]), fields[5] == "1"));
                }
            }
            return (features.ToArray(), maria.ToArray());
        }
    }
}
