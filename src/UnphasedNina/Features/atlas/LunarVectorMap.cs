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

namespace Zakfo.Unphased.Features.atlas {
    internal sealed record LunarFeature(string Name, string Kind, double Latitude, double Longitude, double Diameter, bool Major) {
        internal Vector3 Direction { get; } = LunarProjection.Direction(Latitude, Longitude);
    }

    public sealed class LunarVectorMap : FrameworkElement {
        private const string RobbinsKind = "Catalogued crater";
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
        private LunarCraterCatalog? robbins;
        internal BitmapSource? ShadowMask { get; private set; }
        internal (Rect Bounds, BitmapSource Mask)? ShadowDetail { get; private set; }

        internal LunarFeature Selected => selected;

        internal void SetCraterCatalog(LunarCraterCatalog? catalog) {
            robbins = catalog;
            if (selected?.Kind == RobbinsKind) selected = null;
            hitTargets.RemoveAll(target => target.Feature.Kind == RobbinsKind);
            InvalidateVisual();
        }

        internal void SetFrame(LunarProjection? frame, bool atlas, bool night) {
            projection = frame;
            this.atlas = atlas;
            this.night = night;
            InvalidateVisual();
        }

        internal void SetShadowMask(BitmapSource? mask) {
            ShadowMask = mask;
            ShadowDetail = null;
            InvalidateVisual();
        }

        internal void SetShadowDetail((Rect Bounds, BitmapSource Mask)? detail) {
            ShadowDetail = detail;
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
            if (shadowStrength > 0 && ShadowMask is { } mask) {
                var disk = new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2);
                drawing.PushOpacity(shadowStrength);
                if (ShadowDetail is { } detail) {
                    var bounds = new Rect(center.X + detail.Bounds.X * radius, center.Y + detail.Bounds.Y * radius,
                        detail.Bounds.Width * radius, detail.Bounds.Height * radius);
                    // Refined pixels replace the preview in their rectangle so the
                    // two masks never stack opacity at intermediate slider values.
                    drawing.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude,
                        new RectangleGeometry(disk), new RectangleGeometry(bounds)));
                    drawing.DrawImage(mask, disk);
                    drawing.Pop();
                    drawing.DrawImage(detail.Mask, bounds);
                } else {
                    drawing.DrawImage(mask, disk);
                }
                drawing.Pop();
            }
            drawing.DrawEllipse(null, line, center, radius, radius);

            if (grid) DrawGrid(drawing, frame, line);
            var visible = new Rect(0, 0, ActualWidth, ActualHeight);
            var padded = visible;
            padded.Inflate(20, 20);
            double fitRadiusPixels = Math.Min(ActualWidth, ActualHeight) / 2;
            var namedOverlay = new DrawingGroup();
            var namedRings = new List<LunarFeature>();
            using (var overlay = namedOverlay.Open())
                DrawNamedFeatures(overlay, frame, rim, ink, visible, padded, namedRings);
            if (outlines && robbins is { } catalog && radius >= fitRadiusPixels * 2)
                DrawCatalog(drawing, catalog, frame, rim, ink, padded, namedRings);
            drawing.DrawDrawing(namedOverlay);
        }

        private void DrawNamedFeatures(DrawingContext drawing, LunarProjection frame, Pen rim, Brush ink,
            Rect visible, Rect padded, List<LunarFeature> namedRings) {
            var occupied = new List<Rect>();
            double fitRadiusPixels = Math.Min(visible.Width, visible.Height) / 2;
            // Density sliders move the pixel floor for minor features and the label budget;
            // at their middle position the thresholds match the previous fixed floors exactly.
            double minorFloor = radius <= fitRadiusPixels * 1.2 ? 26 : 12;
            double nameMin = minorFloor * Math.Max(.15, 2 - 2 * nameLevel);
            double ringMin = Math.Max(2, 8 * Math.Max(.15, 2 - 2 * outlineLevel));
            double gate = Math.Min(nameMin, minorFloor * Math.Max(.15, 2 - 2 * outlineLevel));
            int labelBudget = (int)(36 * (1 + Math.Max(0, nameLevel - .5) * 6.4));
            foreach (var feature in Data.Value.Features) {
                if (!labels && !outlines && feature != selected) continue;
                double diameter = radius * feature.Diameter / LunarAtlasGeometry.RadiusKm;
                bool isLandingSite = feature.Kind == "Landing site";
                bool showLandingSite = isLandingSite && radius >= fitRadiusPixels * 1.45;
                if (!feature.Major && !showLandingSite && feature != selected && diameter < gate) continue;
                if (!nightFeatures && feature != selected && Vector3.Dot(feature.Direction, frame.Geometry.Sun) < 0) continue;
                if (!frame.TryProject(feature.Direction, out var projected)) continue;
                var point = Map(projected);
                if (!padded.Contains(point)) continue;
                bool hasRing = outlines && feature.Kind == "Crater" && diameter >= ringMin;
                if (hasRing) {
                    DrawLine(drawing, frame, CraterRing(feature.Direction, feature.Diameter, 36), rim);
                    namedRings.Add(feature);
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

        private void DrawCatalog(DrawingContext drawing, LunarCraterCatalog catalog, LunarProjection frame,
            Pen rim, Brush ink, Rect viewport, List<LunarFeature> namedRings) {
            // Give named features priority and reserve the extra layer for close inspection.
            double minPixels = 3 + (1 - outlineLevel) * 22;
            double minDiameter = minPixels * LunarAtlasGeometry.RadiusKm / radius;
            var normalized = new Rect((viewport.X - center.X) / radius, (viewport.Y - center.Y) / radius,
                viewport.Width / radius, viewport.Height / radius);
            var geometry = new StreamGeometry();
            Point? marker = null;
            using (var path = geometry.Open()) {
                foreach (var crater in catalog.Candidates(frame, normalized, minDiameter)) {
                    if (!nightFeatures && Vector3.Dot(crater.Direction, frame.Geometry.Sun) < 0) continue;
                    if (!frame.TryProject(crater.Direction, out var projected) || !normalized.Contains(projected)) continue;
                    if (namedRings.Any(named => Matches(named, crater))) continue;
                    int vertices = Math.Clamp((int)(crater.Diameter * radius / LunarAtlasGeometry.RadiusKm), 12, 36);
                    AppendLine(path, frame, CraterRing(crater.Direction, crater.Diameter, vertices));
                    var point = Map(projected);
                    var feature = new LunarFeature(crater.Name, RobbinsKind, crater.Latitude, crater.Longitude, crater.Diameter, false);
                    hitTargets.Add((feature, point, Rect.Empty));
                    if (feature == selected) marker = point;
                }
            }
            drawing.DrawGeometry(null, rim, geometry);
            if (marker is { } at) drawing.DrawEllipse(null, new Pen(ink, 1.4), at, 6, 6);
        }

        private static bool Matches(LunarFeature named, LunarCraterCatalog.Crater crater) {
            if (crater.Diameter < named.Diameter * .65 || crater.Diameter > named.Diameter * 1.5) return false;
            double tolerance = named.Diameter * .3 / LunarAtlasGeometry.RadiusKm;
            return Vector3.DistanceSquared(named.Direction, crater.Direction) <= tolerance * tolerance;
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
            using (var path = geometry.Open()) AppendLine(path, frame, points);
            drawing.DrawGeometry(null, pen, geometry);
        }

        private void AppendLine(StreamGeometryContext path, LunarProjection frame, IEnumerable<Vector3> points) {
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

        private static IEnumerable<Vector3> CraterRing(Vector3 direction, double diameter, int vertices) {
            var east = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, direction));
            if (!float.IsFinite(east.X)) east = Vector3.UnitX;
            var north = Vector3.Cross(direction, east);
            float angle = (float)(diameter / (2 * LunarAtlasGeometry.RadiusKm));
            var basePoint = direction * MathF.Cos(angle);
            east *= MathF.Sin(angle);
            north *= MathF.Sin(angle);
            for (int i = 0; i <= vertices; i++) {
                float t = i % vertices * MathF.Tau / vertices;
                yield return basePoint + east * MathF.Cos(t) + north * MathF.Sin(t);
            }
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
