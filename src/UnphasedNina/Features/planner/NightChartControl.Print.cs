// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, you can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Media;
using NINA.Astrometry;

namespace Zakfo.Unphased.Features.planner {
    public partial class NightChartControl {
        private static readonly Size PrintChartSize = new(1000, 400);
        private const double PrintPictureScale = 3;
        private const double PrintLabelEnlarge = 1.3;

        internal ChartPrintPage CreatePrintPage(bool paper) => CreatePrintPage(paper, PrintOptions.AsSeen);

        /// <summary>Where the print dialog starts: the chart prints as it looks.</summary>
        internal PrintOptions DefaultPrintOptions() => PrintOptions.AsSeen;

        internal ChartPrintPage CreatePrintPage(bool paper, PrintOptions options) {
            if (row == null) return null;
            // Draw the same frame and overlays at paper size. The detached control keeps
            // print hit boxes and label placement away from the interactive chart.
            var snapshot = new NightChartControl {
                row = row, scheme = paper ? ChartScheme.Default : scheme, chartElements = chartElements,
                hookedPlanner = hookedPlanner, scrubMinutes = scrubMinutes, printing = true,
                // A printed chart is fitted to the page, so lettering that reads well on a monitor is a
                // little small on paper. The label override asks for it slightly larger, everywhere.
                printLabelScale = options.LabelOverride ? PrintLabelEnlarge : 1
            };
            snapshot.palette.Paper = paper;
            if (!paper) snapshot.ApplyChartColors();
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
                snapshot.RenderChart(dc, PrintChartSize.Width, PrintChartSize.Height);
            // The chart crosses to the printer as one frozen picture, exactly as the atlas chart does.
            // It cannot cross as the drawing above: that drawing borrows the brushes the live chart is
            // painting with, and WPF will not freeze or share a brush that is in use on this thread -
            // the print queue reads the page back on its own thread, finds nothing it can use, and the
            // job arrives with nothing on it: a blank sheet, a zero-byte file, no error anywhere.
            // Rendering it here, at three times the chart size, puts it on paper near 300 dpi.
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)(PrintChartSize.Width * PrintPictureScale), (int)(PrintChartSize.Height * PrintPictureScale),
                96 * PrintPictureScale, 96 * PrintPictureScale, PixelFormats.Pbgra32);
            var frame = new DrawingVisual();
            using (var dc = frame.RenderOpen()) dc.DrawDrawing(drawing);
            picture.Render(frame);
            picture.Freeze();

            var payload = row.Payload;
            var start = payload.ClockTime(payload.FrameNoon);
            var end = payload.ClockTime(payload.FrameNoon.AddMinutes(row.Chart.FrameMinutes));
            var display = row.Chart.Display;
            string Stamp(DateTimeOffset t) => $"{display.Date(t.DateTime)} {display.Time(t.DateTime)} {t:zzz}";
            var details = new List<string> {
                $"Chart window  {Stamp(start)}  →  {Stamp(end)}",
                $"{ChartPrint.SiteText(payload.Location)}  ·  Times in {payload.TimeZone.Id}",
                $"Night of {row.DateLabel}  ·  " +
                    $"Sunset {display.Time(payload.ClockTime(payload.Sunset).DateTime)}  ·  Sunrise {display.Time(payload.ClockTime(payload.Sunrise).DateTime)}" +
                    $"  ·  {row.DarkChip}  ·  {row.MoonlessChip}  ·  Moon {payload.MidnightIllumFraction:P0} at midnight"
            };
            if (scrubMinutes is double minutes && minutes >= 0 && minutes <= row.Chart.FrameMinutes)
                details.Add($"Time marker  {Stamp(payload.ClockTime(row.Chart.TimeAtMinutes(minutes)))}");

            return new ChartPrintPage("Night Planner", details, snapshot.PrintLegend(), (dc, bounds) => {
                var chart = ChartPrint.Fit(PrintChartSize, bounds);
                dc.DrawImage(picture, chart);
                dc.DrawRectangle(null, new Pen(Brushes.Gray, .7), chart);
            });
        }

        private List<PrintLegendItem> PrintLegend() {
            var key = new List<PrintLegendItem>();
            var background = palette.ChartBackground(scheme);
            key.Add(PrintLegendItem.Line("0° horizon", palette.Horizon(scheme), background: background));
            if (Shows(ChartElements.SunAltitude))
                key.Add(PrintLegendItem.Line("Sun altitude", palette.SunTrack(scheme), background: background));
            if (Shows(ChartElements.MoonAltitude))
                key.Add(PrintLegendItem.Line("Moon altitude", palette.MoonTrack(scheme), MoonDash, background));
            foreach (var track in VisibleOverlays) {
                var choice = track.Choice;
                if (!Shows(choice.Planet.HasValue ? ChartElements.PlanetAltitude : ChartElements.TargetAltitude)) continue;
                key.Add(PrintLegendItem.Line(choice.Name, OverlayStyle.BrushFor(choice.StyleIndex, scheme, palette.Paper),
                    OverlayStyle.DashFor(choice.StyleIndex), background));
            }
            if (hookedPlanner?.CustomHorizonSamples.Count >= 2)
                key.Add(PrintLegendItem.Patch("Below custom horizon", CustomHorizonShade, background));
            if (occultationMarkers.Count > 0) key.Add(PrintLegendItem.Symbol("Lunar occultation", "!"));

            if (scrubMinutes is double minutes && minutes >= 0 && minutes <= row.Chart.FrameMinutes) {
                key.Add(PrintLegendItem.Line("Time marker", palette.Scrub(scheme), new DashStyle(new double[] { 5, 3 }, 0), background));
                var instant = row.Chart.TimeAtMinutes(minutes);
                var style = hookedPlanner?.GlyphStyle ?? PlanetGlyphStyle.Phase;
                void AddBody(string name, NOVAS.Body body, Brush ink, BodyIllumination? phase = null) =>
                    key.Add(new(name, (dc, p) => DrawBodyGlyph(dc, body, p, 6, ink, style, phase)));
                if (Shows(ChartElements.SunGlyph) && InChart(NightChartVM.YSun(row.Chart.SunAltitudeAt(instant)), NightChartVM.Height))
                    AddBody("Sun symbol", NOVAS.Body.Sun, palette.SunTrack(scheme));
                if (Shows(ChartElements.MoonGlyph) && InChart(NightChartVM.YMoon(row.Chart.MoonAltitudeAt(instant)), NightChartVM.Height))
                    AddBody("Moon phase", NOVAS.Body.Moon, palette.MoonTrack(scheme), row.Chart.MoonPhaseAt(minutes));
                foreach (var track in VisibleOverlays) {
                    var choice = track.Choice;
                    if (!Shows(choice.Planet.HasValue ? ChartElements.PlanetGlyph : ChartElements.TargetGlyph)
                        || !InChart(NightChartVM.YSun(NightChartVM.AltitudeAt(track.Samples, instant)), NightChartVM.Height))
                        continue;
                    var ink = OverlayStyle.BrushFor(choice.StyleIndex, scheme, palette.Paper);
                    if (choice.Planet is { } planet) AddBody($"{choice.Name} symbol", planet, ink, track.PhaseAt(instant));
                    else key.Add(new($"{choice.Name} symbol", (dc, p) =>
                        DrawTargetGlyph(dc, choice.Target?.ObjectType, p, 6, ink, palette.ChipFill(scheme), style, scheme)));
                }
            }

            string[] bands = ["Daylight", "Civil twilight", "Nautical twilight", "Astronomical twilight"];
            for (int i = 0; i < bands.Length; i++)
                key.Add(PrintLegendItem.Patch(bands[i], palette.TwilightBandBrush(scheme, i), background));
            key.Add(PrintLegendItem.Patch("Astronomical night", background));
            return key;
        }
    }
}
