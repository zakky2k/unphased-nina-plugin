// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NINA.Astrometry;
using Body = CosineKitty.Body;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Zakfo.Unphased.Features.planner {
    public partial class NightChartControl {
        private readonly record struct ScrubMarker(NOVAS.Body? Body, double Y, Brush Ink, bool ShowGlyph,
            string Label, BodyIllumination? Phase = null, DashStyle Dash = null, string ObjectType = null,
            double Altitude = double.PositiveInfinity);

        private void DrawScrubGlyphs(DrawingContext dc, double width, double height, double sy,
            double x, DateTimeOffset instant, Rect legend, Rect readout, BodyIllumination? moonPhase) {
            var markers = new List<ScrubMarker>();
            bool moonGlyph = Shows(ChartElements.MoonGlyph), moonLabel = Shows(ChartElements.MoonLabel);
            if (moonGlyph || moonLabel) {
                double altitude = row.Chart.MoonAltitudeAt(instant);
                double moonY = NightChartVM.YMoon(altitude) * sy;
                if (InChart(moonY, height)) {
                    markers.Add(new ScrubMarker(NOVAS.Body.Moon, moonY, palette.MoonTrack(scheme),
                        moonGlyph, moonLabel ? "Lunar" : null, moonPhase, Altitude: altitude));
                }
            }
            bool sunGlyph = Shows(ChartElements.SunGlyph), sunLabel = Shows(ChartElements.SunLabel);
            if (sunGlyph || sunLabel) {
                double sunY = NightChartVM.YSun(row.Chart.SunAltitudeAt(instant)) * sy;
                if (InChart(sunY, height))
                    markers.Add(new ScrubMarker(NOVAS.Body.Sun, sunY, palette.SunTrack(scheme), sunGlyph, sunLabel ? "Sun" : null));
            }
            foreach (var overlay in VisibleOverlays) {
                var choice = overlay.Choice;
                bool planet = choice.Planet.HasValue;
                bool glyph = Shows(planet ? ChartElements.PlanetGlyph : ChartElements.TargetGlyph);
                bool label = Shows(planet ? ChartElements.PlanetLabel : ChartElements.TargetLabel);
                if (!glyph && !label) continue;
                double y = NightChartVM.YSun(NightChartVM.AltitudeAt(overlay.Samples, instant)) * sy;
                if (!InChart(y, height)) continue;
                var ink = OverlayStyle.BrushFor(choice.StyleIndex, scheme, palette.Paper);
                markers.Add(new ScrubMarker(choice.Planet, y, ink, glyph, label ? choice.Name : null,
                    glyph ? overlay.PhaseAt(instant) : null, OverlayStyle.DashFor(choice.StyleIndex), choice.Target?.ObjectType));
            }
            if (markers.Count == 0) return;
            var style = hookedPlanner?.GlyphStyle ?? PlanetGlyphStyle.Phase;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
            for (int i = markers.Count - 1; i >= 0; i--) {
                var marker = markers[i];
                if (!marker.ShowGlyph) continue;
                double nominal = marker.Body is { } body ? GlyphRadius(style, body) : TargetGlyphRadius(style);
                double separation = double.PositiveInfinity;
                for (int j = 0; j < markers.Count; j++)
                    if (j != i && markers[j].ShowGlyph) separation = Math.Min(separation, Math.Abs(marker.Y - markers[j].Y));
                // The Moon draws last when two centres nearly coincide. All values remain in the scrub legend.
                double radius = Math.Clamp(separation / 2 - 1, 2.4, nominal);
                var centre = new Point(x, marker.Y);
                if (radius <= 3) DrawScrubDot(dc, x, marker.Y, marker.Ink, height);
                else if (marker.Body is { } solarBody)
                    DrawBodyGlyph(dc, solarBody, centre, radius, marker.Ink, style, marker.Phase, marker.Altitude);
                else DrawTargetGlyph(dc, marker.ObjectType, centre, radius, marker.Ink, palette.ChipFill(scheme), style, scheme);
            }
            dc.Pop();
            DrawScrubNames(dc, markers, x, width, height, legend, readout);
        }

        private void DrawScrubNames(DrawingContext dc, List<ScrubMarker> markers, double x, double width,
            double height, Rect legend, Rect readout) {
            if (!markers.Any(marker => marker.Label != null)) return;
            const double gap = 17;
            double maxText = Math.Min(150, Math.Max(x, width - x) - gap - 2 * ChipPadX - 2);
            if (maxText < 16) return;
            var taken = new List<Rect>(axisChips.Count + eventChips.Count + markers.Count + 2);
            taken.AddRange(axisChips);
            taken.AddRange(eventChips);
            if (!legend.IsEmpty) taken.Add(legend);
            taken.Add(readout);
            foreach (var marker in markers) {
                if (marker.Label == null) continue;
                var trackLabel = !printing && scheme == ChartScheme.Default &&
                    marker.Body is NOVAS.Body.Sun or NOVAS.Body.Moon;
                var text = DrawText(marker.Label, MarkerFs, trackLabel ? marker.Ink : palette.Ink(scheme));
                text.MaxTextWidth = maxText;
                text.MaxLineCount = 1;
                text.Trimming = TextTrimming.CharacterEllipsis;
                double chipWidth = text.Width + 2 * ChipPadX;
                double chipHeight = text.Height + 2 * ChipPadY;
                var box = PlaceScrubName(taken, x, marker.Y, width, height, chipWidth, chipHeight, gap);
                if (box.IsEmpty) continue;

                var pen = new Pen(marker.Ink, 1.4) { DashStyle = marker.Dash ?? DashStyles.Solid };
                var fill = palette.ChipFill(scheme);
                // Separate the background from the pen so gaps in the border stay visible.
                dc.DrawRoundedRectangle(fill, null, box, 3, 3);
                dc.DrawRoundedRectangle(null, pen, box, 3, 3);
                dc.DrawText(text, new Point(box.X + ChipPadX, box.Y + ChipPadY));
                box.Inflate(1, 1);
                taken.Add(box);
            }
        }

        internal static Rect PlaceScrubName(IReadOnlyList<Rect> taken, double x, double y, double width,
            double height, double chipWidth, double chipHeight, double gap) {
            if (chipHeight + 2 > height) return Rect.Empty;
            double centred = Math.Clamp(y - chipHeight / 2, 1, height - chipHeight - 1);
            double right = x + gap;
            double left = x - gap - chipWidth;
            if (right + chipWidth > width - 1 && left < 1) return Rect.Empty;
            double step = chipHeight + 2;
            for (double offset = 0; offset < height; offset += step) {
                var below = TryAt(centred + offset);
                if (!below.IsEmpty) return below;
                if (offset == 0) continue;
                var above = TryAt(centred - offset);
                if (!above.IsEmpty) return above;
            }
            return Rect.Empty;

            Rect TryAt(double top) {
                if (top < 1 || top + chipHeight > height - 1) return Rect.Empty;
                var box = new Rect(right, top, chipWidth, chipHeight);
                if (box.Right <= width - 1 && !taken.Any(box.IntersectsWith)) return box;
                box.X = left;
                return box.Left >= 1 && !taken.Any(box.IntersectsWith) ? box : Rect.Empty;
            }
        }

        private static bool InChart(double y, double height) => double.IsFinite(y) && y >= 0 && y <= height;

        internal static double GlyphRadius(PlanetGlyphStyle style, NOVAS.Body body) => style switch {
            PlanetGlyphStyle.Basic => 6.5,
            PlanetGlyphStyle.Detailed when body == NOVAS.Body.Saturn => 10,
            PlanetGlyphStyle.Detailed or PlanetGlyphStyle.Photorealistic => 11.5,
            _ => MoonGlyphRadius
        };

        internal static double TargetGlyphRadius(PlanetGlyphStyle style) =>
            style == PlanetGlyphStyle.Photorealistic ? 11.5 : DeepSkyGlyph.Radius;

        internal static void DrawTargetGlyph(DrawingContext dc, string type, Point centre, double radius,
            Brush ink, Brush background, PlanetGlyphStyle style, ChartScheme scheme) {
            if (style == PlanetGlyphStyle.Photorealistic && radius >= 6 &&
                PhotorealisticGlyphs.DrawTarget(dc, type, centre, radius, scheme == ChartScheme.Night)) return;
            DeepSkyGlyph.Draw(dc, type, centre, radius, ink, background);
        }

        internal void DrawBodyGlyph(DrawingContext dc, NOVAS.Body body, Point centre, double radius,
            Brush ink, PlanetGlyphStyle style, BodyIllumination? phase, double altitude = double.PositiveInfinity) {
            var background = palette.ChipFill(scheme);
            if (style == PlanetGlyphStyle.Phase && body == NOVAS.Body.Moon && phase is { } lunar) {
                dc.DrawEllipse(background, new Pen(ink, 0.8), centre, radius + 2, radius + 2);
                var outline = new Pen(ink, 1);
                var lit = IlluminatedDisc(centre, radius, lunar);
                if (lit == null) dc.DrawEllipse(null, outline, centre, radius, radius);
                else dc.DrawGeometry(ink, outline, lit);
                return;
            }
            DrawPlanetGlyph(dc, body, centre, radius, ink, background, style, phase, scheme == ChartScheme.Night,
                VisualTreeHelper.GetDpi(this).PixelsPerDip, altitude);
        }

        internal static void DrawPlanetGlyph(DrawingContext dc, NOVAS.Body body, Point centre, double radius,
            Brush ink, Brush background, PlanetGlyphStyle style, BodyIllumination? phase, bool night, double pixelsPerDip,
            double altitude = double.PositiveInfinity) {
            PlanetArtwork.Draw(dc, SolarBody(body), centre, radius, ink, background, style, phase, night, pixelsPerDip, altitude);
        }

        internal static Body SolarBody(NOVAS.Body body) => body switch {
            NOVAS.Body.Sun => Body.Sun,
            NOVAS.Body.Moon => Body.Moon,
            NOVAS.Body.Mercury => Body.Mercury,
            NOVAS.Body.Venus => Body.Venus,
            NOVAS.Body.Mars => Body.Mars,
            NOVAS.Body.Jupiter => Body.Jupiter,
            NOVAS.Body.Saturn => Body.Saturn,
            NOVAS.Body.Uranus => Body.Uranus,
            NOVAS.Body.Neptune => Body.Neptune,
            _ => Body.Invalid
        };

        internal static Geometry IlluminatedDisc(Point centre, double radius, BodyIllumination? phase) =>
            PlanetArtwork.IlluminatedDisc(centre, radius, phase);
    }
}
