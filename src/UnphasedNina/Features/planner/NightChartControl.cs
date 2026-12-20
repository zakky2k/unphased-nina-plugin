// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NINA.Core.Utility;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Features.planner {
    /// <summary>
    /// Draws the night chart (sun curve, twilight bands, moon track) by code
    /// in a plain FrameworkElement. This keeps the plugin low-impact: no
    /// custom controls, no styles that could leak into other N.I.N.A. views.
    /// Colors come from PlannerPalette, asked by the active ChartScheme: the live
    /// N.I.N.A. theme by default, red night vision under NIGHT, and the plugin's own
    /// navy Enhanced chart - which changes the chart only, not the panel around it.
    /// </summary>
    public partial class NightChartControl : FrameworkElement {
        // The height the chart asks for. It matches the canvas in NightChartVM so the
        // vertical scale is 1:1: a 260 DIP element drawing a 320 unit canvas squeezed
        // everything by 0.81, and thirteen degrees of altitude - or seven of label -
        // in that little room turned the scale into a smear.
        private const double ChartHeight = 320;

        // Label sizes in device-independent pixels, sized for how wide the panel
        // actually gets on a modern screen: the previous 7-8 px was unreadable.
        private const double LabelFs = 10;    // altitude degrees, hour clock
        private const double MarkerFs = 11;   // sunset / sunrise / moonrise / moonset
        private const double NoteFs = 12;     // the scrub line's time / altitude / phase readout
        private const double LegendFs = 11;
        private const double TipFs = 13;

        // The two legend rows, pushed down from the very top so the altitude chips,
        // which now also run down the left edge, have their corner to themselves.
        private const double LegendRow1 = 30, LegendRow2 = 49;

        // The moon glyph rides the scrub line: it is the chart's only moon marker now
        // (the fixed one at the peak of the night is gone). The radius is deliberately
        // not scaled by the vertical stretch, or the moon turns into an ellipse, and
        // 9 px is the size at which the terminator still reads at panel height.
        private const double MoonGlyphRadius = 9.0;

        private const double ChipPadX = 3, ChipPadY = 2;

        // Larger lettering for a printout that asked for it; 1 while the chart is on screen.
        private double printLabelScale = 1;

        private readonly PlannerPalette palette = new();
        private readonly ResizePreview resizePreview = new();
        private readonly DispatcherTimer resizeTimer;
        private NightRowVM row;
        private ChartScheme scheme = ChartScheme.Default;
        private ChartElements chartElements = ChartElements.Default;

        private void SetChartElements(ChartElements elements) {
            chartElements = elements;
            RequestRerender();
        }

        private bool Shows(ChartElements element) => chartElements.HasFlag(element) &&
            (hookedPlanner?.MoonOverlayVisible != false ||
                element is not (ChartElements.MoonAltitude or ChartElements.MoonGlyph or ChartElements.MoonLabel
                    or ChartElements.Moonrise or ChartElements.Moonset));

        // Mirror of the planner's scrub position (minutes from frame noon, null = off).
        // The planner owns it, this is only what OnRender draws.
        private double? scrubMinutes;
        private bool printing;
        private DashStyle MoonDash => palette.Paper ? DashStyles.Dash : null;

        public NightChartControl() {
            resizeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ResizePreview.SettleDelay };
            resizeTimer.Tick += (_, _) => {
                resizeTimer.Stop();
                InvalidateVisual();
            };
            Unloaded += (_, _) => resizeTimer.Stop();
            // Focusable so the arrow keys can step the scrub hour by hour.
            Focusable = true;
            // WPF's tab-stop switch is the attached KeyboardNavigation.IsTabStop, and it
            // defaults to true - but say it here rather than rely on the default, because
            // Focusable alone is what a bare FrameworkElement gives you and the chart has
            // to be reachable from the keyboard once focus has walked away from it.
            KeyboardNavigation.SetIsTabStop(this, true);
            // Arrows are the scrub control here, not a way to walk out of it.
            KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.None);
            Loaded += (_, _) => RequestRerender();
            DataContextChanged += (_, _) => HookPlanner();
        }

        private NightPlannerVM hookedPlanner;

        private void HookPlanner() {
            CancelMouseScrub();
            occultationMarkers.Clear();
            ShowLunarOccultation(null);
            dragMetrics = null;
            if (hookedPlanner != null) hookedPlanner.PropertyChanged -= PlannerChanged;
            hookedPlanner = FindPlanner(DataContext);
            SetChartElements(hookedPlanner?.VisibleChartElements ?? ChartElements.Default);
            if (hookedPlanner != null) {
                hookedPlanner.PropertyChanged += PlannerChanged;
                SetScheme(hookedPlanner.Scheme);
                ApplyChartColors();
                SetScrub(hookedPlanner.ScrubMinutes);
            } else {
                // A chart rendered on its own (a test, a preview) has no planner to take
                // picked colours from, so it draws the scheme as configured.
                palette.SetOverrides(null, null, null);
                SetScrub(null);
            }
        }

        /// <summary>
        /// Take the three pickable chart colours from the planner, which mirrors the
        /// plugin options. Empty means "follow the scheme"; the palette sorts that out,
        /// including a colour that cannot be parsed.
        /// </summary>
        private void ApplyChartColors() {
            palette.SetOverrides(hookedPlanner?.SunColor, hookedPlanner?.MoonColor, hookedPlanner?.HorizonColor);
        }

        private static NightPlannerVM FindPlanner(object dc) => dc switch {
            NightPlannerVM p => p,
            Features.planner.PlannerDockableVM d => d.Planner,
            _ => null
        };

        private void PlannerChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e) {
            if (e.PropertyName == nameof(NightPlannerVM.SelectedDateLabel)) RequestRerender();
            if (e.PropertyName == nameof(NightPlannerVM.Scheme)) SetScheme(hookedPlanner.Scheme);
            if (e.PropertyName == nameof(NightPlannerVM.ScrubMinutes)) SetScrub(hookedPlanner.ScrubMinutes);
            if (e.PropertyName == nameof(NightPlannerVM.MeasureScrub) && !hookedPlanner.MeasureScrub) dragMetrics = null;
            if (e.PropertyName == nameof(NightPlannerVM.VisibleChartElements)) SetChartElements(hookedPlanner.VisibleChartElements);
            if (e.PropertyName is nameof(NightPlannerVM.OverlayTracks) or nameof(NightPlannerVM.GlyphStyle)) RequestRerender();
            if (e.PropertyName == nameof(NightPlannerVM.CustomHorizonSamples)) RequestRerender();
            if (e.PropertyName == nameof(NightPlannerVM.MoonOverlayVisible)) RequestRerender();
            if (e.PropertyName == nameof(NightPlannerVM.LunarOccultations)) {
                occultationMarkers.Clear();
                ShowLunarOccultation(null);
                RequestRerender();
            }
            if (e.PropertyName is nameof(NightPlannerVM.SunColor) or nameof(NightPlannerVM.MoonColor)
                or nameof(NightPlannerVM.HorizonColor)) {
                // All three are re-read together: the palette resolves every role against
                // the whole set, and one repaint is enough for a pick.
                ApplyChartColors();
                RequestRerender();
            }
        }

        /// <summary>Attach the row whose payload should be drawn.</summary>
        public void SetRow(NightRowVM row) {
            this.row = row;
            RequestRerender();
        }

        /// <summary>
        /// The row currently attached, null before the panel glue hands one over. Read-only
        /// on purpose: the glue is the only writer, and a test that loads the real panel needs
        /// to see the hand-over happened - the chart painting a blank panel is exactly the
        /// failure the calendar replacing the night list could have caused.
        /// </summary>
        public NightRowVM Row => row;

        /// <summary>
        /// Which palette to draw with. Under the panel this comes from the planner, which
        /// mirrors the plugin settings; setting it here is how a chart rendered on its own
        /// (a preview, a test) picks a scheme.
        /// </summary>
        public void SetScheme(ChartScheme chosen) {
            if (scheme == chosen) return;
            scheme = chosen;
            RequestRerender();
        }

        /// <summary>
        /// Move the scrub marker (null takes it off). The planner view model owns the
        /// value; setting it here lets the chart be rendered on its own in tests, and
        /// is how a planner change reaches the drawing.
        /// </summary>
        public void SetScrub(double? minutes) {
            if (Nullable.Equals(scrubMinutes, minutes)) return;
            scrubMinutes = minutes;
            resizePreview.Clear();
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size availableSize) =>
            new(double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width, ChartHeight);

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo) {
            base.OnRenderSizeChanged(sizeInfo);
            if (!IsLoaded || !IsVisible) return;
            resizeTimer.Stop();
            resizeTimer.Start();
        }

        protected override void OnRender(DrawingContext dc) {
            var bounds = new Rect(RenderSize);
            if (!IsMouseCaptured && resizeTimer.IsEnabled && resizePreview.TryDraw(dc, bounds)) return;
            var measurement = dragMetrics;
            long start = measurement != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            if (IsMouseCaptured) RenderChart(dc);
            else resizePreview.SaveAndDraw(dc, bounds, RenderChart);
            if (measurement != null) measurement.RecordRender(System.Diagnostics.Stopwatch.GetElapsedTime(start));
            if (row != null && ActualWidth > 10 && ActualHeight > 10 && DataContext is PlannerDockableVM panel)
                panel.Observation?.PlannerDrawn(this);
        }

        private void RenderChart(DrawingContext dc) => RenderChart(dc, ActualWidth, ActualHeight);

        private void RenderChart(DrawingContext dc, double w, double h) {
            occultationMarkers.Clear();
            if (w <= 10 || h <= 10) return;
            if (row == null) {
                DrawChartBackground(dc, w, h);
                var s = LabelSize("no night selected", TipFs);
                DrawChip(dc, "no night selected", TipFs, (w - s.Width) / 2, h / 2 - s.Height / 2,
                    palette.Ink(scheme), w, h);
                return;
            }

            // The row carries the frame: one night, or as many as the zoom reaches.
            // The canvas always spans exactly that frame, so the pixel scale is a
            // plain width ratio - the zoom changes the frame, not the mapping.
            double spanMinutes = row.Chart.FrameMinutes;
            double sx = w / NightChartVM.Width;
            double sy = h / NightChartVM.Height;

            if (IsMouseCaptured) {
                var size = (w, h, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                if (scrubBackground == null || scrubBackgroundSize != size) {
                    scrubBackground = new DrawingGroup();
                    scrubBackgroundSize = size;
                    using var background = scrubBackground.Open();
                    DrawChartLayers(background, w, h, sx, sy, spanMinutes);
                }
                dc.DrawDrawing(scrubBackground);
            } else {
                DrawChartLayers(dc, w, h, sx, sy, spanMinutes);
            }
            DrawScrub(dc, w, h, sx, sy, spanMinutes);
            DrawLunarOccultations(dc, w, h, sx, sy, spanMinutes);
            if (!printing) DrawLegend(dc);
        }

        private void DrawChartBackground(DrawingContext dc, double w, double h) =>
            dc.DrawRectangle(palette.ChartBackground(scheme), null, new Rect(0, 0, w, h));

        private void DrawChartLayers(DrawingContext dc, double w, double h, double sx, double sy, double spanMinutes) {
            DrawChartBackground(dc, w, h);
            eventChips.Clear();
            DrawTwilightShading(dc, h, sx);
            DrawCustomHorizon(dc, w, h, spanMinutes);
            DrawGrid(dc, w, h, sx, sy, spanMinutes);
            if (Shows(ChartElements.SunAltitude))
                DrawCurve(dc, row.Chart.SunPolyline, palette.SunTrack(scheme), 1.6, sx, sy);
            if (Shows(ChartElements.MoonAltitude))
                DrawCurve(dc, row.Chart.MoonPolyline, palette.MoonTrack(scheme), 1.2, sx, sy, MoonDash);
            foreach (var track in VisibleOverlays) {
                if (!Shows(track.Choice.Planet.HasValue ? ChartElements.PlanetAltitude : ChartElements.TargetAltitude)) continue;
                int style = track.Choice.StyleIndex;
                DrawCurve(dc, track.Polyline, OverlayStyle.BrushFor(style, scheme, palette.Paper), 1.4, sx, sy, OverlayStyle.DashFor(style));
            }
            if (Shows(ChartElements.Sunrise) || Shows(ChartElements.Sunset)) DrawSunMarkers(dc, w, h, sx, sy);
            if (Shows(ChartElements.Moonrise) || Shows(ChartElements.Moonset)) DrawMoonMarkers(dc, w, h, sx, sy);
        }

        private IReadOnlyList<OverlayTrack> VisibleOverlays =>
            hookedPlanner != null && ReferenceEquals(row, hookedPlanner.SelectedNight)
                ? hookedPlanner.OverlayTracks : Array.Empty<OverlayTrack>();

        private static readonly Brush CustomHorizonShade = (Brush)new SolidColorBrush(Color.FromArgb(44, 0, 0, 0)).GetAsFrozen();

        private void DrawCustomHorizon(DrawingContext dc, double width, double height, double spanMinutes) {
            if (hookedPlanner == null || !ReferenceEquals(row, hookedPlanner.SelectedNight)) return;
            var samples = hookedPlanner.CustomHorizonSamples;
            if (samples.Count < 2) return;
            var region = new StreamGeometry();
            using (var path = region.Open()) {
                path.BeginFigure(new Point(0, height), isFilled: true, isClosed: false);
                for (int i = 0; i < samples.Count; i++) {
                    var (minutes, altitude) = samples[i];
                    double y = NightChartVM.YSun(Math.Clamp(altitude, NightChartVM.BottomAltitude, NightChartVM.TopAltitude));
                    path.LineTo(new Point(width * minutes / spanMinutes, y * height / NightChartVM.Height),
                        isStroked: i != 0, isSmoothJoin: false);
                }
                path.LineTo(new Point(width, height), isStroked: false, isSmoothJoin: false);
            }
            region.Freeze();
            dc.DrawGeometry(CustomHorizonShade, null, region);
            dc.PushOpacity(.5);
            dc.DrawGeometry(null, new Pen(palette.Horizon(scheme), 0.9), region);
            dc.Pop();
        }

        /// <summary>
        /// Boxes the axis labels (hour clock, degrees) already occupy. They are drawn
        /// before the event chips, so the chips can step around them instead of
        /// overprinting a number the chart is read by.
        /// </summary>
        private readonly List<Rect> axisChips = new();
        private readonly List<Rect> eventChips = new();

        private void DrawGrid(DrawingContext dc, double w, double h, double sx, double sy, double spanMinutes) {
            var faint = new Pen(palette.Gridline(scheme), 0.6);
            var horizon = new Pen(palette.Horizon(scheme), 1.6);
            var ink = palette.Ink(scheme);
            axisChips.Clear();

            // The horizon is the reference line every altitude is read against, so it
            // gets a heavier pen and is drawn last, over the faint twilight lines.
            // Above the horizon the same faint pen is used: the rules are a scale, not
            // an event, and a heavier one up there would compete with the sun track.
            foreach (double alt in NightChartVM.GridAltitudes) {
                double y = NightChartVM.YSun(alt) * sy;
                dc.DrawLine(alt == 0.0 ? horizon : faint, new Point(0, y), new Point(w, y));
            }
            // Hour lines on the ladder from NightChartVM: 4 h over one or two nights,
            // sparser as the zoom widens, or the clock chips merge into a solid band.
            int step = (int)NightChartVM.HourGridMinutes(spanMinutes);
            for (int min = 0; min <= spanMinutes; min += step) {
                double x = min / spanMinutes * NightChartVM.Width * sx;
                dc.DrawLine(faint, new Point(x, 0), new Point(x, h));
            }
            // Every rule that carries a number prints it on both edges, boxed so the
            // band behind it cannot swallow the digit. A chart this wide has far more
            // sky than edges, and reading a height near the middle meant walking the
            // eye all the way right; now the number is never further away than the
            // nearer side. Walked top to bottom, a chip pushed down when the panel is
            // too short for the gap and dropped when there is none left, so the two
            // columns never pile into each other. The degrees are laid out before the
            // clock, because they own both side columns.
            double labelHeight = LabelSize("-18\u00b0", LabelFs).Height;
            double degreesLeft = w, clockStart = 0;
            foreach (var (alt, top) in NightChartVM.AltitudeChips(h, labelHeight)) {
                string degrees = $"{alt:F0}\u00b0";
                var s = LabelSize(degrees, LabelFs);
                var chipInk = alt == 0.0 ? palette.Horizon(scheme) : ink;
                degreesLeft = Math.Min(degreesLeft, w - s.Width - 3);
                // The clock labels belong to their own hour line, but the line at the
                // very start of the frame has no room between the edge and the left
                // column, so that column's width becomes the floor for the clock row.
                clockStart = Math.Max(clockStart, 3 + s.Width + 4);
                axisChips.Add(new Rect(3, top, s.Width, s.Height));
                axisChips.Add(new Rect(w - s.Width - 3, top, s.Width, s.Height));
                DrawChip(dc, degrees, LabelFs, 3, top, chipInk, w, h);
                DrawChip(dc, degrees, LabelFs, w - s.Width - 3, top, chipInk, w, h);
            }
            for (int min = 0; min < spanMinutes; min += step) {
                double x = min / spanMinutes * NightChartVM.Width * sx;
                string clock = row?.Chart.ScrubTime(min) ?? $"{(12 + min / 60) % 24:00}:00";
                var s = LabelSize(clock, LabelFs);
                // A clock label belongs to its gridline, so it is never slid sideways
                // past the column that owns the edge: where the line runs out of room
                // before a degrees column, the label is left out and the line still
                // says what it means.
                double left = Math.Max(x + 3, clockStart);
                if (left + s.Width > degreesLeft - 4) continue;
                double clockTop = Math.Clamp(h - s.Height - 3, 0, Math.Max(0, h - s.Height));
                var box = new Rect(left, clockTop, s.Width, s.Height);
                // A week on a narrow panel has more gridlines than room for their times:
                // every line stays, a time label only appears where there is space for
                // it, so the clock row never turns into one grey bar.
                if (axisChips.Any(taken => taken.IntersectsWith(box))) continue;
                axisChips.Add(box);
                DrawChip(dc, clock, LabelFs, left, clockTop, ink, w, h);
            }
        }

        /// <summary>
        /// Paint the day / civil / nautical / astronomical twilight transition as
        /// background colour over time, so sunset to sunrise reads at a glance
        /// instead of relying on the horizontal altitude gridlines alone. One
        /// rectangle per stretch of band (see NightChartVM.ShadingRuns), which is
        /// what keeps the band edges from looking like stray vertical lines.
        /// </summary>
        private void DrawTwilightShading(DrawingContext dc, double h, double sx) {
            foreach (var run in NightChartVM.ShadingRuns(row.Payload, row.Chart.FrameMinutes)) {
                var brush = palette.TwilightBandBrush(scheme, run.Band);
                if (brush == null) continue;
                double x0 = run.X0 * sx, x1 = run.X1 * sx;
                if (x1 <= x0) continue;
                dc.DrawRectangle(brush, null, new Rect(x0, 0, x1 - x0, h));
            }
        }

        /// <summary>
        /// Draw a curve. Its path data can carry several runs separated by " | ": a
        /// curve that leaves the altitude window stops dead at the edge and the next
        /// run starts where it comes back (see NightChartVM.TrimmedPolyline), so each
        /// run begins a fresh figure. Joined into one figure instead, the gap would be
        /// bridged by a line hugging the edge - the flat horizontal line that looked
        /// like a feature of the sky.
        /// </summary>
        private void DrawCurve(DrawingContext dc, string polyline, Brush brush, double thickness, double sx, double sy,
            DashStyle dash = null) {
            if (string.IsNullOrEmpty(polyline)) return;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open()) {
                foreach (var run in polyline.Split('|')) {
                    // A fresh figure per run, not per curve: with one figure the gap where
                    // the track is below the floor gets bridged by a straight LineTo
                    // hugging the bottom edge, which reads as the sun or moon sitting on
                    // the floor for hours. Regression-tested on pixels by
                    // PlannerChartPixelTests, which measures the widest flat run of sun
                    // colour along the bottom edge: 260 px with one figure, a handful now.
                    bool first = true;
                    foreach (var pair in run.Split(' ', StringSplitOptions.RemoveEmptyEntries)) {
                        var xy = pair.Split(',');
                        if (xy.Length != 2) continue;
                        var pt = new Point(
                            double.Parse(xy[0], CultureInfo.InvariantCulture) * sx,
                            double.Parse(xy[1], CultureInfo.InvariantCulture) * sy);
                        if (first) { ctx.BeginFigure(pt, false, false); first = false; }
                        else ctx.LineTo(pt, true, false);
                    }
                }
            }
            geo.Freeze();
            var pen = new Pen(brush, thickness);
            if (dash != null) pen.DashStyle = dash;
            dc.DrawGeometry(null, pen, geo);
        }

        /// <summary>
        /// Label sunset and sunrise where they happen, at the horizon, with the chip
        /// hung **under** the line so it does not collide with the moonrise/moonset
        /// chips, which hang above it. No full-height marker lines: they competed with
        /// the scrub line and read as verticals that mean nothing.
        /// </summary>
        private void DrawSunMarkers(DrawingContext dc, double w, double h, double sx, double sy) {
            var accent = !printing && scheme == ChartScheme.Default ? palette.SunTrack(scheme) : palette.Accent(scheme);
            double horizonY = NightChartVM.YSun(0) * sy;
            var taken = new List<Rect>(axisChips);
            // Every horizon crossing in the frame, not just the selected night's pair:
            // zoomed out, each night in the frame gets its own sunset and sunrise chip.
            // Read off the plotted sun curve itself, so the label always sits where the
            // curve it describes actually crosses.
            foreach (var crossing in row.Chart.SunCrossings()) {
                if (!Shows(crossing.Rising ? ChartElements.Sunrise : ChartElements.Sunset)) continue;
                double x = row.Chart.XAt(crossing.Time) * sx;
                if (x < 2 || x > w - 2) continue;
                string name = crossing.Rising ? "sunrise" : "sunset";
                var s = LabelSize(name, MarkerFs);
                double top = NightChartVM.ChipBelow(horizonY, s.Height, h);
                if (!Fits(taken, name, MarkerFs, BoxLeft(x, name, MarkerFs, w), top, w, h)) continue;
                eventChips.Add(taken[^1]);
                DrawChip(dc, name, MarkerFs, BoxLeft(x, name, MarkerFs, w), top, accent, w, h);
            }
        }

        /// <summary>
        /// Chips hung along one band - the sunset/sunrise row and the moonrise/moonset
        /// row - remember what is already there, and a chip that would land on top of
        /// another is left out. A week of nights on a narrow panel has room for about
        /// half of its labels; overlapping text reads as noise, while a missing label
        /// still leaves the curve and its crossing to point at.
        /// </summary>
        private bool Fits(List<Rect> taken, string text, double size, double x, double y, double w, double h) {
            var t = DrawText(text, size, Brushes.Black);
            double left = Math.Clamp(x, 0, Math.Max(0, w - t.Width - 2 * ChipPadX));
            double top = Math.Clamp(y, 0, Math.Max(0, h - t.Height - 2 * ChipPadY));
            var box = new Rect(left, top, t.Width + 2 * ChipPadX, t.Height + 2 * ChipPadY);
            if (taken.Any(taken0 => taken0.IntersectsWith(box))) return false;
            taken.Add(box);
            return true;
        }

        /// <summary>
        /// Left edge of a label box hung just to the right of a marker, flipped to the
        /// left of it when the box would otherwise run off the canvas.
        /// </summary>
        private double BoxLeft(double x, string text, double size, double w) {
            double left = x + 4;
            if (left + LabelSize(text, size).Width > w) left = x - 4 - LabelSize(text, size).Width;
            return Math.Clamp(left, 0, Math.Max(0, w - LabelSize(text, size).Width));
        }

        /// <summary>
        /// Make the moon readable: moonrise/moonset crossings within the visible
        /// window, labelled where the track meets the horizon. The phase glyph used to
        /// sit here too, welded to the moon's highest point of the night with a "NN%
        /// moon at NN deg" chip beside it; that has moved onto the scrub line, where it
        /// answers the question people actually ask ("what was the moon like at 02:00")
        /// instead of a question nobody asked. One glyph, and it moves.
        /// </summary>
        private void DrawMoonMarkers(DrawingContext dc, double w, double h, double sx, double sy) {
            var p = row.Payload;
            var moon = palette.MoonTrack(scheme);
            double horizonY = NightChartVM.YSun(0) * sy;
            var taken = new List<Rect>(axisChips);

            foreach (var ev in p.Moon.Rise.Select(t => (time: t, name: "moonrise", element: ChartElements.Moonrise))
                       .Concat(p.Moon.Set.Select(t => (time: t, name: "moonset", element: ChartElements.Moonset)))) {
                if (!Shows(ev.element)) continue;
                double x = row.Chart.XAt(ev.time) * sx;
                if (x < 2 || x > w - 2) continue;
                var s = LabelSize(ev.name, MarkerFs);
                // The word sits where the moon crosses the horizon, not in the clock
                // row, and no vertical is drawn through it: the crossing is the label's
                // own position, and a full-height dash was the stray line the scrub
                // line has now replaced.
                double top = NightChartVM.ChipAbove(horizonY, s.Height, h);
                if (!Fits(taken, ev.name, MarkerFs, BoxLeft(x, ev.name, MarkerFs, w), top, w, h)) continue;
                eventChips.Add(taken[^1]);
                DrawChip(dc, ev.name, MarkerFs, BoxLeft(x, ev.name, MarkerFs, w), top, moon, w, h);
            }
        }

        /// <summary>
        /// The scrub marker follows the mouse and steps by hours from the other controls.
        /// It carries a handle on the horizon so
        /// it looks like the control it is, puts a dot on each curve at that instant and
        /// prints where the sun and the moon actually are. That is the question the old
        /// fixed marker lines never answered.
        /// </summary>
        private void DrawScrub(DrawingContext dc, double w, double h, double sx, double sy, double spanMinutes) {
            if (scrubMinutes == null) return;
            double minutes = scrubMinutes.Value;
            if (minutes < 0 || minutes > spanMinutes) return;
            double x = NightChartVM.XAtMinutes(minutes, spanMinutes) * sx;
            var ink = palette.Scrub(scheme);
            var pen = new Pen(ink, 1.2) { DashStyle = new DashStyle(new double[] { 5, 3 }, 0) };
            dc.DrawLine(pen, new Point(x, 0), new Point(x, h));

            double horizonY = NightChartVM.YSun(0) * sy;
            dc.DrawEllipse(ink, new Pen(palette.ChipFill(scheme), 1.0), new Point(x, horizonY), 4.5, 4.5);

            var chart = row.Chart;
            var instant = chart.TimeAtMinutes(minutes);

            bool includeMoon = hookedPlanner?.MoonOverlayVisible != false;
            var moonPhase = includeMoon ? chart.MoonPhaseAt(minutes) : null;
            string readout = chart.ScrubReadout(minutes, moonPhase?.Fraction, includeMoon);
            var horizonReadout = hookedPlanner?.CustomHorizonReadout(minutes);
            if (!string.IsNullOrEmpty(horizonReadout)) readout += "\n" + horizonReadout;
            var s = LabelSize(readout, NoteFs, w);
            double left = x + 6;
            if (left + s.Width > w) left = x - 6 - s.Width;
            double top = 3;
            // The legend owns the top-left corner, so a scrub line parked at the start
            // of the frame hangs its readout under the legend rather than over it.
            var legend = printing ? Rect.Empty : AltitudeLegendBounds();
            if (!legend.IsEmpty && left < legend.Right && left + s.Width > legend.Left)
                top = legend.Bottom + 4;
            // The degrees now stand on the left edge as well as the right, and the legend
            // sits below the top of that column, so the readout steps down past whatever
            // it would otherwise paint across rather than doubling up a number.
            foreach (var taken in axisChips) {
                var box = new Rect(left, top, s.Width, s.Height);
                if (taken.IntersectsWith(box)) top = Math.Max(top, taken.Bottom + 2);
            }
            var readoutBox = new Rect(Math.Clamp(left, 0, Math.Max(0, w - s.Width)),
                Math.Clamp(top, 0, Math.Max(0, h - s.Height)), s.Width, s.Height);
            DrawScrubGlyphs(dc, w, h, sy, x, instant, legend, readoutBox, moonPhase);
            DrawChip(dc, readout, NoteFs, left, top, ink, w, h);
        }

        /// <summary>Where the scrubbed instant meets a curve; skipped when that body is off the plotted window.</summary>
        private static void DrawScrubDot(DrawingContext dc, double x, double y, Brush brush, double h) {
            if (double.IsNaN(y) || y < 0 || y > h) return;
            dc.DrawEllipse(brush, null, new Point(x, y), 3, 3);
        }

        // ---- Scrub interaction -------------------------------------------------------------

        /// <summary>The frame the chart is drawing: one night, or as many as the zoom reaches.</summary>
        private double SpanMinutes => row?.Chart.FrameMinutes ?? NightChartVM.OneNightMinutes;
        protected virtual Point ScrubPointerPosition(MouseEventArgs e) => e.GetPosition(this);

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) {
            base.OnMouseLeftButtonDown(e);
            if (row == null) return;
            Focus();
            var position = ScrubPointerPosition(e);
            if (OccultationAt(position) is { } occurrence) {
                ShowLunarOccultation(occurrence, activate: true);
                e.Handled = true;
                return;
            }
            dragMetrics = hookedPlanner?.MeasureScrub == true ? new DragMetrics() : null;
            CaptureMouse();
            MoveMouseScrub(position.X, immediately: true);
            if (!IsMouseCaptured) FinishMouseScrub();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if (IsMouseCaptured) MoveMouseScrub(ScrubPointerPosition(e).X);
            else ShowLunarOccultation(OccultationAt(e.GetPosition(this)));
        }

        protected override void OnMouseLeave(MouseEventArgs e) {
            base.OnMouseLeave(e);
            ShowLunarOccultation(null);
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) {
            base.OnLostKeyboardFocus(e);
            ShowLunarOccultation(null);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) {
            base.OnMouseLeftButtonUp(e);
            if (IsMouseCaptured) {
                CancelMouseScrub();
                MoveMouseScrub(ScrubPointerPosition(e).X, immediately: true);
                ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) {
            base.OnLostMouseCapture(e);
            FinishMouseScrub();
        }

        /// <summary>
        /// Shift + wheel over the chart: one hour at a time, the fastest way to walk a night.
        /// The bare wheel is left alone on purpose. The chart is the tallest thing in the panel,
        /// so a handler that took every wheel message meant the panel could not be scrolled
        /// from anywhere a user would naturally put the pointer - and scrubbing while trying to
        /// scroll is exactly the surprise round 8 flagged. Leaving the event unhandled hands it
        /// to N.I.N.A.'s scroll viewer, which is what moves the panel.
        /// </summary>
        protected override void OnMouseWheel(MouseWheelEventArgs e) {
            base.OnMouseWheel(e);
            if (!TakeWheelScrub(e.Delta, Keyboard.Modifiers)) return;
            e.Handled = true;
        }

        /// <summary>
        /// Whether this wheel message belongs to the scrub, and the scrub if it does. Split out
        /// because <see cref="Keyboard.Modifiers"/> reads the live keyboard and a test cannot
        /// hold Shift down for it, so the modifier rule is decided here from a value the caller
        /// supplies. Public for the same reason MoonPhaseGeometry is: the tests see no internals.
        /// </summary>
        /// <param name="delta">The wheel's delta; positive scrolls up the page.</param>
        /// <param name="modifiers">The modifier keys held with it.</param>
        /// <returns>true when the scrub moved, so the caller has to mark the event handled.</returns>
        public bool TakeWheelScrub(int delta, ModifierKeys modifiers) {
            if (row == null) return false;
            if ((modifiers & ModifierKeys.Shift) != ModifierKeys.Shift) return false;
            StepScrub(delta > 0 ? 1 : -1);
            return true;
        }

        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e);
            if (row == null) return;
            switch (e.Key) {
                case Key.Left: StepScrub(-1); e.Handled = true; break;
                case Key.Right: StepScrub(1); e.Handled = true; break;
                case Key.Up when hookedPlanner != null: hookedPlanner.NextNight(); e.Handled = true; break;
                case Key.Down when hookedPlanner != null: hookedPlanner.PrevNight(); e.Handled = true; break;
                case Key.Home: SetScrubDirect(0); e.Handled = true; break;
                case Key.End: SetScrubDirect(SpanMinutes); e.Handled = true; break;
                case Key.Enter: e.Handled = OpenNextLunarOccultation(); break;
                case Key.Escape:
                case Key.Delete: ShowLunarOccultation(null); ClearScrub(); e.Handled = true; break;
            }
        }

        private void SetScrubDirect(double minutes) {
            if (hookedPlanner != null) hookedPlanner.SetScrub(minutes);
            else SetScrub(System.Math.Clamp(minutes, 0, SpanMinutes));
        }

        private void StepScrub(int hours) {
            if (hookedPlanner != null) hookedPlanner.StepScrub(hours);
            else SetScrubDirect((scrubMinutes ?? (row.Payload.Sunset - row.Payload.FrameNoon).TotalMinutes) + hours * 60);
        }

        private void ClearScrub() {
            if (hookedPlanner != null) hookedPlanner.ClearScrub();
            else SetScrub(null);
        }

        /// <summary>
        /// The lit part of a phase disc, bounded by the outer semicircle and
        /// the elliptical terminator. The renderer rotates this geometry to
        /// the angle of the bright limb relative to the observer's horizon.
        /// </summary>
        public static Geometry MoonPhaseGeometry(double cx, double cy, double r, double illum, bool litOnRight) {
            double f = Math.Clamp(illum, 0.0, 1.0);
            if (f >= 0.999) return new EllipseGeometry(new Point(cx, cy), r, r);
            double halfWidth = r * Math.Abs(1 - 2 * f);
            var top = new Point(cx, cy - r);
            var bottom = new Point(cx, cy + r);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open()) {
                ctx.BeginFigure(top, true, true);
                ctx.ArcTo(bottom, new Size(r, r), 0, false, Sweep(litOnRight), true, false);
                bool gibbous = f > 0.5;
                ctx.ArcTo(top, new Size(halfWidth, r), 0, false, Sweep(gibbous ? litOnRight : !litOnRight), true, false);
            }
            geo.Freeze();
            return geo;
        }

        /// <summary>Clockwise in WPF's y-down space, which is what the screen shows.</summary>
        private static SweepDirection Sweep(bool clockwise) =>
            clockwise ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;

        /// <summary>Name the two curves; a bare arc is otherwise ambiguous.</summary>
        private void DrawLegend(DrawingContext dc) {
            if (Shows(ChartElements.SunAltitude)) DrawKey(dc, LegendRow1, palette.SunTrack(scheme), "sun altitude");
            if (Shows(ChartElements.MoonAltitude)) DrawKey(dc, MoonLegendRow, palette.MoonTrack(scheme), "moon altitude");
        }

        private double MoonLegendRow => Shows(ChartElements.SunAltitude) ? LegendRow2 : LegendRow1;

        private Rect AltitudeLegendBounds() {
            var bounds = Rect.Empty;
            if (Shows(ChartElements.SunAltitude)) bounds.Union(KeyBounds(LegendRow1, "sun altitude"));
            if (Shows(ChartElements.MoonAltitude)) bounds.Union(KeyBounds(MoonLegendRow, "moon altitude"));
            return bounds;
        }

        private Rect KeyBounds(double y, string text) {
            var size = LabelSize(text, LegendFs);
            return new Rect(8, y - size.Height / 2, 24 + size.Width, size.Height);
        }

        private void DrawKey(DrawingContext dc, double y, Brush brush, string text) {
            dc.DrawLine(new Pen(brush, 1.8), new Point(8, y), new Point(28, y));
            DrawChip(dc, text, LegendFs, 32, y - LabelSize(text, LegendFs).Height / 2,
                brush, ActualWidth, ActualHeight);
        }

        /// <summary>Box size a label will occupy, for centring and right-aligning it.</summary>
        private Size LabelSize(string text, double size, double maxWidth = double.PositiveInfinity) {
            var t = DrawText(text, size, Brushes.Black);
            if (t.Width + 2 * ChipPadX > maxWidth) t.MaxTextWidth = Math.Max(1, maxWidth - 2 * ChipPadX);
            return new Size(t.Width + 2 * ChipPadX, t.Height + 2 * ChipPadY);
        }

        /// <summary>
        /// Draw a label as a chip: the text on a tight, near-black box edged with a
        /// hairline in the label's own colour. Without the backing, labels vanish over
        /// the bright daylight band and over the twilight overlays. x,y is the box
        /// top-left; it is clamped so a chip can never hang off the chart.
        /// </summary>
        private void DrawChip(DrawingContext dc, string text, double size, double x, double y, Brush ink, double w, double h) {
            var t = DrawText(text, size, ink);
            if (t.Width + 2 * ChipPadX > w) t.MaxTextWidth = Math.Max(1, w - 2 * ChipPadX);
            x = Math.Clamp(x, 0, Math.Max(0, w - t.Width - 2 * ChipPadX));
            y = Math.Clamp(y, 0, Math.Max(0, h - t.Height - 2 * ChipPadY));
            var box = new Rect(x, y, t.Width + 2 * ChipPadX, t.Height + 2 * ChipPadY);
            dc.DrawRoundedRectangle(palette.ChipFill(scheme), new Pen(ink, 0.6), box, 2.5, 2.5);
            dc.DrawText(t, new Point(x + ChipPadX, y + ChipPadY));
        }

        private FormattedText DrawText(string text, double size, Brush brush) =>
            new(
                text,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                size * printLabelScale,
                brush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);

        public void RequestRerender() {
            scrubBackground = null;
            resizePreview.Clear();
            InvalidateVisual();
        }
    }
}
