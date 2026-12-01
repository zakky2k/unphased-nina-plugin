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
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Features.atlas {
    internal sealed record LunarFeature(string Name, string Kind, double Latitude, double Longitude, double Diameter, bool Major) {
        internal Vector3 Direction { get; } = LunarProjection.Direction(Latitude, Longitude);
    }

    public sealed class LunarVectorMap : FrameworkElement {
        private const string RobbinsKind = "Catalogued crater";
        private static readonly string[] HumanSiteKinds = ["Landing site", "Impact site", "Crash site"];
        private static bool IsHumanSite(string kind) => Array.IndexOf(HumanSiteKinds, kind) >= 0;
        private static readonly Lazy<(LunarFeature[] Features, Vector3[][] Maria)> Data = new(Load);
        private static readonly Typeface LabelTypeface = new("Segoe UI");
        private readonly List<(LunarFeature Feature, Point Point, Rect Label)> hitTargets = new();
        private readonly ResizePreview resizePreview = new();
        private bool resizing;
        private LunarProjection? projection;
        private Point center;
        private double radius;
        private bool atlas, night, labels = true, outlines = true, grid, landings = true;
        private double shadowStrength = 1;
        private bool nightFeatures;
        private Color overlayColour = PlannerPalette.AtlasOverlayDefault.Color, gridColour = PlannerPalette.AtlasGridDefault.Color;
        private Brush surfaceFill, mareFill;
        private bool invertNight = true;
        private double nameLevel = .5, outlineLevel = .5;
        private LunarFeature selected;
        private LunarCraterCatalog? robbins;
        private RobbinsDrawing? robbinsDrawing;
        private sealed record RobbinsDrawing(double Radius, Point Origin, Rect Coverage,
            Rect Destination, BitmapSource Image, List<(LunarFeature Feature, Point Point, bool Night)> Hits);
        internal BitmapSource? ShadowMask { get; private set; }
        internal (Rect Bounds, BitmapSource Mask)? ShadowDetail { get; private set; }

        internal LunarFeature Selected => selected;

        /// <summary>
        /// What the last on-screen render placed where a click can reach it, with the box of each label
        /// it managed to fit. The print pass leaves this alone.
        /// </summary>
        internal IReadOnlyList<(LunarFeature Feature, Point Point, Rect Label)> Targets => hitTargets;

        internal IReadOnlyList<PrintLegendItem> PrintLegend() {
            var key = new List<PrintLegendItem>();
            if (outlines) key.Add(PrintLegendItem.Symbol("Crater rim", "◯"));
            if (landings) key.Add(PrintLegendItem.Symbol("Landing or impact site", "•"));
            if (selected != null) key.Add(PrintLegendItem.Symbol("Selected feature", "◎"));
            if (grid) key.Add(PrintLegendItem.Symbol("Latitude and longitude", "┼"));
            if (atlas) key.Add(PrintLegendItem.Patch("Lunar mare", mareFill ?? PlannerPalette.AtlasMareDefault(night)));
            else if (outlines) key.Add(PrintLegendItem.Line("Mare outline", Brushes.Gray));
            if (shadowStrength > 0 && ShadowMask != null)
                key.Add(PrintLegendItem.Patch("Night side and terrain shadow", Brushes.DimGray));
            return key;
        }

        internal void SetCraterCatalog(LunarCraterCatalog? catalog) {
            robbins = catalog;
            resizePreview.Clear();
            robbinsDrawing = null;
            if (selected?.Kind == RobbinsKind) selected = null;
            hitTargets.RemoveAll(target => target.Feature.Kind == RobbinsKind);
            InvalidateVisual();
        }

        internal void SetFrame(LunarProjection? frame, bool atlas, bool night) {
            projection = frame;
            resizePreview.Clear();
            robbinsDrawing = null;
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

        internal void SetViewport(Point origin, double size, bool resizing = false) {
            if (center == origin && radius == size && this.resizing == resizing) return;
            center = origin;
            radius = size;
            this.resizing = resizing;
            InvalidateVisual();
        }

        private Rect DiskBounds => new(center.X - radius, center.Y - radius, radius * 2, radius * 2);

        internal void SetOverlays(bool grid, double shadowStrength, bool nightFeatures) =>
            SetOverlays(grid, shadowStrength, nightFeatures, PlannerPalette.AtlasOverlayDefault.Color,
                PlannerPalette.AtlasGridDefault.Color, true, true);

        /// <summary>
        /// The picked annotation colours. The overlay colour covers names, feature
        /// outlines and markers; the grid colour covers the latitude and longitude
        /// lines. Both draw as picked on the lit side and, while inversion is on,
        /// as its complement on the lunar night side. Surface and mare fills apply
        /// to the vector Atlas. Landings covers the human footprint layer: crewed and robotic
        /// landing sites plus recorded crash and impact points.
        /// </summary>
        internal void SetOverlays(bool grid, double shadowStrength, bool nightFeatures,
            Color overlayColour, Color gridColour, bool invertNight, bool landings,
            Brush surfaceFill = null, Brush mareFill = null) {
            this.grid = grid;
            this.landings = landings;
            if (!landings) {
                if (selected is { } choice && IsHumanSite(choice.Kind)) selected = null;
                hitTargets.RemoveAll(target => IsHumanSite(target.Feature.Kind));
            }
            this.shadowStrength = Math.Clamp(shadowStrength, 0, 1);
            if (this.nightFeatures != nightFeatures || this.invertNight != invertNight || this.overlayColour != overlayColour)
                robbinsDrawing = null;
            this.nightFeatures = nightFeatures;
            this.overlayColour = overlayColour;
            this.gridColour = gridColour;
            this.invertNight = invertNight;
            this.surfaceFill = surfaceFill;
            this.mareFill = mareFill;
            resizePreview.Clear();
            InvalidateVisual();
        }

        internal void SetLevels(double detail) {
            robbinsDrawing = null;
            resizePreview.Clear();
            nameLevel = outlineLevel = Math.Clamp(detail, 0, 1);
            // The slider's far-left stop hides both layers completely,
            // which is what the old separate on/off checkboxes did.
            labels = outlines = nameLevel > 0;
            InvalidateVisual();
        }

        /// <summary>
        /// Where the overlay-detail slider puts the two floors and the label allowance, in pixels on
        /// screen. A name is the scarce thing on a crowded view, so for the first seven stops the
        /// outline floor follows the label floor exactly: every crater the slider lets in also gets its
        /// name, and the slider is seen to add both at once. Only past 70 % does the outline floor fall
        /// away below it, filling in rims that stay unnamed, and 100 % takes all of them. The label
        /// allowance climbs with the slider too - it used to reach its ceiling at the middle stop,
        /// which is why the later stops seemed to add outlines only.
        /// </summary>
        internal static (double LabelFloor, double RingFloor, int LabelBudget) OverlayFloors(
            double detail, double minorFloor) {
            double label = minorFloor * Math.Max(.35, 1.85 - 1.5 * detail);
            // Past 70 % the outline floor walks down from the label floor to the smallest rim the map
            // will draw at all, reaching it only at the very last stop, so 80, 90 and 100 % each add
            // their own share of the nameless rims.
            double ring = detail <= .7 ? label
                : label * (1 - (detail - .7) / .3) + 2 * ((detail - .7) / .3);
            int budget = (int)(18 + 72 * Math.Min(1, detail / .7) + 40 * Math.Max(0, detail - .7) / .3);
            return (label, ring, budget);
        }

        /// <summary>The unnamed rims, and with them the Robbins catalogue, join only at the last three stops.</summary>
        internal static bool CatalogueAtDetail(double detail) => detail > .7;

        internal LunarFeature Select(Point point) {
            if (resizing) point = resizePreview.ToScenePoint(point, DiskBounds);
            double nearest = double.PositiveInfinity;
            selected = null;
            foreach (var target in hitTargets) {
                double distance = (target.Point - point).LengthSquared;
                if (distance >= nearest || (distance > 100 && !target.Label.Contains(point))) continue;
                selected = target.Feature;
                nearest = distance;
            }
            resizePreview.Clear();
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
            if (resizing && resizePreview.TryDraw(drawing, DiskBounds)) return;
            resizePreview.SaveAndDraw(drawing, DiskBounds, DrawMap, RenderSize);
        }

        // A printed picture is scaled down to fit the page, and whatever that squeeze is is exactly what
        // makes lettering sized for a monitor come out too small to read, so the override scales the
        // labels by it. One and a half to two times is the useful range; past that the chips would
        // cover the features they name.
        internal const double MaxPrintLabelScale = 1.8;

        /// <summary>
        /// The map again, as its own drawing, with print labels: the printed page composes this over its
        /// own brightened copy of the ground the map stands on, which is why it must not disturb the live
        /// map's hit targets or its cached render. A labelScale of one keeps the lettering the size it is
        /// on screen. The layer picks which half to draw: <see cref="Terrain"/> is the disc, the mare fills
        /// and the terminator shading - the tones a brightened page lifts together, so their relationship
        /// survives - and <see cref="Ink"/> is the rims, grid, markers and names, which print as drawn.
        /// </summary>
        internal enum PrintLayer { All, Terrain, Ink }

        internal DrawingGroup CapturePrint(double labelScale, PrintLayer layer = PrintLayer.All) {
            var group = new DrawingGroup();
            using (var dc = group.Open()) DrawMap(dc, true, labelScale > 1 ? labelScale : 1, layer);
            return group;
        }

        private static Brush SolidPill(Brush pill) => pill is not SolidColorBrush fill ? pill
            : new SolidColorBrush(Color.FromArgb(0xf5, fill.Color.R, fill.Color.G, fill.Color.B));

        private void DrawMap(DrawingContext drawing) => DrawMap(drawing, false, 1);

        // print: this copy is for the printer, so it leaves the live map's hit targets alone.
        // labelScale: the label override, a print choice that never changes the screen; one leaves the
        // lettering the size it is on screen.
        // layer: which half of the map this copy is - see PrintLayer.
        private void DrawMap(DrawingContext drawing, bool print, double labelScale,
            PrintLayer layer = PrintLayer.All) {
            if (!print) hitTargets.Clear();
            if (projection is not { } frame || radius <= 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
            var land = surfaceFill ?? PlannerPalette.AtlasSurfaceDefault(night);
            var mare = mareFill ?? PlannerPalette.AtlasMareDefault(night);
            var line = new Pen(Brush(night ? 0xff9a4242 : 0xff687d8d), .8);
            // Names, outlines, markers and grid follow the picked colours: the base
            // colour on the lit side, its complement on the lunar night side while
            // inversion is on.
            var ink = night ? NightPensFor(overlayColour) : PensFor(overlayColour);
            var nightInk = invertNight ? PensFor(Invert(overlayColour)) : ink;
            var gridDay = new Pen(Brush(gridColour), .8);
            var gridNight = invertNight ? new Pen(Brush(Invert(gridColour)), .8) : null;
            drawing.DrawEllipse(atlas && layer != PrintLayer.Ink ? land : null, null, center, radius, radius);
            if (atlas || outlines) {
                foreach (var polygon in Data.Value.Maria) {
                    // The mare fill is ground and takes the brightness; its rim is ink and does not.
                    if (layer != PrintLayer.Ink)
                        DrawPolygon(drawing, frame, polygon, atlas ? mare : null, null, null);
                    if (layer != PrintLayer.Terrain)
                        DrawPolygon(drawing, frame, polygon, null,
                            !atlas || outlines ? ink.Rim : null, nightInk.Rim);
                }
            }
            // The shading is part of the ground, so a brightened page lifts it along with the terrain it
            // sits on: the day/night difference keeps the proportion the shadow slider set. What flattened
            // the terminator on paper was lifting the ground with a curve, which raises that dark side far
            // more than the lit ground next to it.
            if (layer != PrintLayer.Ink && shadowStrength > 0 && ShadowMask is { } mask) {
                var disk = DiskBounds;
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
            if (layer != PrintLayer.Terrain) drawing.DrawEllipse(null, line, center, radius, radius);

            if (grid && layer != PrintLayer.Terrain) DrawGrid(drawing, frame, gridDay, gridNight);
            var visible = new Rect(0, 0, ActualWidth, ActualHeight);
            var padded = visible;
            padded.Inflate(20, 20);
            double fitRadiusPixels = Math.Min(ActualWidth, ActualHeight) / 2;
            if (layer != PrintLayer.Terrain) {
                var namedOverlay = new DrawingGroup();
                using (var overlay = namedOverlay.Open())
                    DrawNamedFeatures(overlay, frame, ink, nightInk, visible, padded, print, labelScale);
                // The Robbins catalogue is the last thing to arrive: it is hundreds of rims with no names
                // attached, so it joins only at the last three stops of the slider, and 100 % takes all of
                // them. Its own size floor relaxes across those stops.
                if (outlines && robbins is { } catalog && radius >= fitRadiusPixels * 2 && CatalogueAtDetail(outlineLevel))
                    DrawCatalog(drawing, catalog, frame, ink, nightInk, padded, fitRadiusPixels);
                drawing.DrawDrawing(namedOverlay);
            }
        }

        private void DrawNamedFeatures(DrawingContext drawing, LunarProjection frame, OverlayPens ink,
            OverlayPens nightInk, Rect visible, Rect padded, bool print, double labelScale) {
            var occupied = new List<Rect>();
            double fitRadiusPixels = Math.Min(visible.Width, visible.Height) / 2;
            double minorFloor = radius <= fitRadiusPixels * 1.2 ? 26 : 12;
            // Two floors, because the two layers have to arrive in an order that is useful. A name is
            // the scarce thing on a crowded view, so for the first seven stops of the slider the outline
            // floor follows the label floor exactly: every crater the slider lets in also gets its name,
            // and the change is visible in both layers at once. Only from 80 % does the outline floor
            // fall away below it, filling in rims that stay unnamed, and 100 % takes all of them.
            var (nameMin, ringMin, labelBudget) = OverlayFloors(nameLevel, minorFloor);
            bool unnamedRims = CatalogueAtDetail(outlineLevel);
            // The inclusion gate is the outline floor, which the schedule below keeps falling as the
            // slider rises: a crater the slider once let in must not disappear at the next stop.
            double gate = ringMin;
            double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            // Printed labels follow the night chart's chips: larger letters, padding on all four
            // sides, a hair-thin border and a more solid background. The printed picture is scaled
            // down to the page, and letters sized for a monitor come out too small to read.
            bool bigger = labelScale > 1;
            double scale = bigger ? labelScale : 1;
            double padX = 3 * scale, padY = bigger ? 2.5 * scale : 0;
            var marked = new List<(LunarFeature Feature, Point Point, OverlayPens Side, bool Ring,
                bool Landing, FormattedText Text, Rect Chip)>();
            foreach (var feature in Data.Value.Features) {
                bool isHumanSite = IsHumanSite(feature.Kind);
                if (isHumanSite && !landings) continue;
                bool showLandingSite = isHumanSite;
                if (!labels && !outlines && !showLandingSite && feature != selected) continue;
                double diameter = radius * feature.Diameter / LunarAtlasGeometry.RadiusKm;
                // The landing layer follows its own toggle instead of a zoom floor,
                // so the human footprint stays visible on the whole-disc view.
                if (!feature.Major && !showLandingSite && feature != selected && diameter < gate) continue;
                if (!nightFeatures && feature != selected && Vector3.Dot(feature.Direction, frame.Geometry.Sun) < 0) continue;
                if (!frame.TryProject(feature.Direction, out var projected)) continue;
                var point = Map(projected);
                if (!padded.Contains(point)) continue;
                bool hasRing = outlines && feature.Kind == "Crater" && (diameter >= ringMin || (feature.Major && diameter >= 2));
                var side = IsNightSide(feature.Direction, frame) ? nightInk : ink;
                FormattedText text = null;
                var chip = Rect.Empty;
                if (((labels && (feature.Major || diameter >= nameMin)) || showLandingSite || feature == selected)
                    && occupied.Count < labelBudget) {
                    text = new FormattedText(feature.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                        LabelTypeface, (feature == selected ? 13 : 11) * scale, side.Ink, pixelsPerDip);
                    chip = FindLabel(point, text.Width + 2 * padX, text.Height + 2 * padY,
                        visible, occupied, feature == selected);
                    if (chip.IsEmpty) text = null;
                    else occupied.Add(chip);
                }
                // Up to 70 % a crater arrives with its name or not at all. A rim you cannot identify is
                // clutter, and it is these unnamed rims that end up painted across somebody else's label.
                if (!unnamedRims && chip.IsEmpty &&
                    !(feature.Major || showLandingSite || feature == selected)) hasRing = false;
                marked.Add((feature, point, side, hasRing, showLandingSite, text, chip));
            }
            // Outlines and markers first, lettering last. Drawing each crater complete in catalogue
            // order let a rim drawn later sit on top of the label drawn earlier, which reads as the
            // text being crossed out.
            foreach (var mark in marked) {
                if (mark.Ring)
                    DrawSplitLine(drawing, frame, CraterRing(mark.Feature.Direction, mark.Feature.Diameter, 36),
                        ink.Rim, nightInk.Rim);
                if (mark.Landing) drawing.DrawEllipse(mark.Side.Ink, null, mark.Point, 2, 2);
                if (mark.Feature == selected)
                    drawing.DrawEllipse(null, new Pen(mark.Side.Ink, 1.4), mark.Point, 6, 6);
            }
            foreach (var mark in marked) {
                if (mark.Chip.IsEmpty) continue;
                drawing.DrawRoundedRectangle(bigger ? SolidPill(mark.Side.Pill) : mark.Side.Pill,
                    bigger ? new Pen(mark.Side.Ink, .6) : null, mark.Chip, bigger ? 2.5 : 2, bigger ? 2.5 : 2);
                drawing.DrawText(mark.Text, new Point(mark.Chip.X + padX, mark.Chip.Y + padY));
            }
            if (!print) foreach (var mark in marked)
                if (mark.Ring || !mark.Chip.IsEmpty || mark.Landing || mark.Feature == selected)
                    hitTargets.Add((mark.Feature, mark.Point, mark.Chip));
        }

        private void DrawCatalog(DrawingContext drawing, LunarCraterCatalog catalog, LunarProjection frame,
            OverlayPens ink, OverlayPens nightInk, Rect viewport, double fitRadiusPixels) {
            var normalized = new Rect((viewport.X - center.X) / radius, (viewport.Y - center.Y) / radius,
                viewport.Width / radius, viewport.Height / radius);
            if (robbinsDrawing is not { } cached || cached.Radius != radius || !cached.Coverage.Contains(normalized)) {
                normalized.Inflate(64 / radius, 64 / radius);
                cached = BuildCatalogDrawing(catalog, frame, normalized, fitRadiusPixels, ink.Rim, nightInk.Rim);
                robbinsDrawing = cached;
            }
            var shift = center - cached.Origin;
            var destination = cached.Destination;
            destination.Offset(shift.X, shift.Y);
            drawing.DrawImage(cached.Image, destination);
            foreach (var hit in cached.Hits) {
                var point = hit.Point + shift;
                if (!viewport.Contains(point)) continue;
                hitTargets.Add((hit.Feature, point, Rect.Empty));
                if (hit.Feature == selected)
                    drawing.DrawEllipse(null, new Pen(hit.Night ? nightInk.Ink : ink.Ink, 1.4), point, 6, 6);
            }
        }

        private RobbinsDrawing BuildCatalogDrawing(LunarCraterCatalog catalog, LunarProjection frame,
            Rect bounds, double fitRadiusPixels, Pen dayRim, Pen nightRim) {
            double minDiameter = (3 + (1 - outlineLevel) * 22) * LunarAtlasGeometry.RadiusKm / radius;
            double scale = Math.Max(.15, 2 - 2 * outlineLevel);
            double namedFloor = Math.Max(Math.Max(2, 8 * scale), (radius <= fitRadiusPixels * 1.2 ? 26 : 12) * scale);
            var namedRings = Data.Value.Features.Where(named => named.Kind == "Crater" &&
                named.Diameter * radius / LunarAtlasGeometry.RadiusKm >= (named.Major ? 2 : namedFloor) &&
                (nightFeatures || !IsNightSide(named.Direction, frame)) &&
                frame.TryProject(named.Direction, out var projected) && bounds.Contains(projected)).ToArray();

            var onDay = new StreamGeometry();
            var onNight = invertNight ? new StreamGeometry() : null;
            var hits = new List<(LunarFeature Feature, Point Point, bool Night)>();
            void AppendCatalogCraters(StreamGeometryContext dayPath, StreamGeometryContext nightPath) {
                foreach (var crater in catalog.Candidates(frame, bounds, minDiameter)) {
                    bool shaded = IsNightSide(crater.Direction, frame);
                    if (!nightFeatures && shaded) continue;
                    if (!frame.TryProject(crater.Direction, out var projected) || !bounds.Contains(projected)) continue;
                    if (Array.Exists(namedRings, named => Matches(named, crater))) continue;
                    int vertices = Math.Clamp((int)(crater.Diameter * radius / LunarAtlasGeometry.RadiusKm), 12, 36);
                    AppendLine(shaded ? nightPath : dayPath, frame, CraterRing(crater.Direction, crater.Diameter, vertices));
                    hits.Add((new LunarFeature(crater.Name, RobbinsKind, crater.Latitude, crater.Longitude, crater.Diameter, false),
                        Map(projected), shaded));
                }
            }
            using (var day = onDay.Open()) {
                if (onNight != null)
                    using (var night = onNight.Open())
                        AppendCatalogCraters(day, night);
                else AppendCatalogCraters(day, day);
            }
            // Rasterize the dense crater overlay once at this zoom. Pan within the
            // overscan only translates this layer. Labels and selections remain separate.
            var destination = new Rect(Map(bounds.TopLeft), Map(bounds.BottomRight));
            var dpi = VisualTreeHelper.GetDpi(this);
            double nativeWidth = destination.Width * dpi.DpiScaleX;
            double nativeHeight = destination.Height * dpi.DpiScaleY;
            const double pixelBudget = 3_000_000;
            double rasterScale = Math.Min(1, Math.Sqrt(pixelBudget / (nativeWidth * nativeHeight)));
            int width = Math.Max(1, (int)Math.Floor(nativeWidth * rasterScale));
            int height = Math.Max(1, (int)Math.Floor(nativeHeight * rasterScale));
            var layer = new DrawingVisual();
            using (var dc = layer.RenderOpen()) {
                dc.PushTransform(new TranslateTransform(-destination.X, -destination.Y));
                dc.DrawGeometry(null, dayRim, onDay);
                if (onNight != null) dc.DrawGeometry(null, nightRim, onNight);
                dc.Pop();
            }
            var image = new RenderTargetBitmap(width, height, 96 * width / destination.Width,
                96 * height / destination.Height, PixelFormats.Pbgra32);
            image.Render(layer);
            image.Freeze();
            return new(radius, center, bounds, destination, image, hits);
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

        private void DrawGrid(DrawingContext drawing, LunarProjection frame, Pen day, Pen nightSide) {
            int interval = radius > Math.Min(ActualWidth, ActualHeight) * 1.25 ? 10 : 30;
            for (int lat = -90 + interval; lat < 90; lat += interval)
                DrawSplitLine(drawing, frame, Enumerable.Range(0, 181).Select(i => LunarProjection.Direction(lat, i * 2 - 180)), day, nightSide);
            for (int lon = -180; lon < 180; lon += interval)
                DrawSplitLine(drawing, frame, Enumerable.Range(0, 91).Select(i => LunarProjection.Direction(i * 2 - 90, lon)), day, nightSide);
        }

        private Point Map(Point point) => new(center.X + point.X * radius, center.Y + point.Y * radius);

        private void DrawLine(DrawingContext drawing, LunarProjection frame, IEnumerable<Vector3> points, Pen pen) {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open()) AppendLine(path, frame, points);
            drawing.DrawGeometry(null, pen, geometry);
        }

        // Grid lines, maria outlines and crater rings cross the terminator, so every
        // segment is drawn on the side its midpoint falls on.
        private void DrawSplitLine(DrawingContext drawing, LunarProjection frame, IEnumerable<Vector3> points,
            Pen day, Pen nightSide) {
            if (nightSide == null) {
                DrawLine(drawing, frame, points, day);
                return;
            }
            var onDay = new StreamGeometry();
            var onNight = new StreamGeometry();
            using (var dayPath = onDay.Open())
            using (var nightPath = onNight.Open()) {
                Point? from = null;
                Vector3 previous = default;
                foreach (var direction in points) {
                    if (!frame.TryProject(direction, out var projected)) {
                        from = null;
                        continue;
                    }
                    var point = Map(projected);
                    if (from is { } start) {
                        var path = Vector3.Dot(Vector3.Normalize(previous + direction), frame.Geometry.Sun) < 0
                            ? nightPath : dayPath;
                        path.BeginFigure(start, false, false);
                        path.LineTo(point, true, false);
                    }
                    from = point;
                    previous = direction;
                }
            }
            drawing.DrawGeometry(null, day, onDay);
            drawing.DrawGeometry(null, nightSide, onNight);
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

        private void DrawPolygon(DrawingContext drawing, LunarProjection frame, Vector3[] ring, Brush fill,
            Pen stroke, Pen nightStroke) {
            if (fill == null) {
                if (stroke != null) DrawSplitLine(drawing, frame, ring.Append(ring[0]), stroke, nightStroke);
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
            if (stroke != null) DrawSplitLine(drawing, frame, ring.Append(ring[0]), stroke, nightStroke);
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

        private static SolidColorBrush Brush(Color colour) => new(colour);

        // One pen/brush set per lit side: the picked colour, its complement for the
        // label backing, and a rim pen. The backing stays the opposite of the text
        // even when night-side inversion is switched off, so labels never vanish.
        // Internal like Invert: the two factories are the whole label-chip grammar,
        // and the night atlas test asserts the swap rather than trusting a picture.
        internal sealed record OverlayPens(Pen Rim, Brush Ink, Brush Pill);

        internal static OverlayPens PensFor(Color colour) =>
            new(new Pen(Brush(colour), .75), Brush(colour), Brush(0xe0000000u | ToArgb(Invert(colour))));

        /// <summary>
        /// The night-vision atlas swaps the chip grammar: the picked colour becomes the
        /// dark chip itself, and the letters take the pale red-white that a light chip
        /// used to composite to over the red disk - the same tone the labels already had,
        /// just moved from the backing onto the text. The blend is that composite exactly:
        /// the complement over the land red (0xff4c1818) at the 0xe0 alpha the pill carries.
        /// </summary>
        internal static OverlayPens NightPensFor(Color colour) {
            var pale = Blend(Invert(colour), Color.FromRgb(0x4c, 0x18, 0x18), .875);
            return new(new Pen(Brush(colour), .75), Brush(pale), Brush(0xe0000000u | ToArgb(colour)));
        }

        private static Color Blend(Color over, Color under, double alpha) => Color.FromRgb(
            (byte)(over.R * alpha + under.R * (1 - alpha)),
            (byte)(over.G * alpha + under.G * (1 - alpha)),
            (byte)(over.B * alpha + under.B * (1 - alpha)));

        internal static Color Invert(Color colour) =>
            Color.FromRgb((byte)(255 - colour.R), (byte)(255 - colour.G), (byte)(255 - colour.B));

        private static uint ToArgb(Color colour) => (uint)colour.R << 16 | (uint)colour.G << 8 | colour.B;

        private bool IsNightSide(Vector3 direction, LunarProjection frame) =>
            invertNight && Vector3.Dot(direction, frame.Geometry.Sun) < 0;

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
