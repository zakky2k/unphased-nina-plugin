// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, you can obtain one at https://mozilla.org/MPL/2.0/.

using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NINA.Core.Utility;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features {
    internal sealed record PrintLegendItem(string Label, Action<DrawingContext, Point> DrawMark) {
        internal static PrintLegendItem Line(string label, Brush ink, DashStyle dash = null, Brush background = null) =>
            new(label, (dc, p) => {
                if (background != null)
                    dc.DrawRoundedRectangle(background, null, new Rect(p.X - 14, p.Y - 6, 28, 12), 2, 2);
                dc.DrawLine(new Pen(ink, 1.6) { DashStyle = dash ?? DashStyles.Solid },
                    new Point(p.X - 12, p.Y), new Point(p.X + 12, p.Y));
            });

        internal static PrintLegendItem Patch(string label, Brush ink, Brush background = null) =>
            new(label, (dc, p) => {
                var sample = new Rect(p.X - 9, p.Y - 5, 18, 10);
                dc.DrawRectangle(background, null, sample);
                dc.DrawRectangle(ink, new Pen(Brushes.Gray, .7), sample);
            });

        internal static PrintLegendItem Symbol(string label, string symbol) =>
            new(label, (dc, p) => {
                var text = ChartPrint.Text(symbol, 14);
                dc.DrawText(text, new Point(p.X - text.Width / 2, p.Y - text.Height / 2));
            });
    }

    internal sealed record ChartPrintPage(string Title, IReadOnlyList<string> Details,
        IReadOnlyList<PrintLegendItem> Legend, Action<DrawingContext, Rect> DrawChart);

    internal static class ChartPrint {
        private static readonly Typeface Body = new("Segoe UI");
        private static readonly Typeface Heading = new(new FontFamily("Segoe UI"), FontStyles.Normal,
            FontWeights.SemiBold, FontStretches.Normal);

        internal static string SiteText(Site site) =>
            $"Observatory  {Math.Abs(site.Lat):0.000}° {(site.Lat < 0 ? "S" : "N")}  " +
            $"{Math.Abs(site.Lon):0.000}° {(site.Lon < 0 ? "W" : "E")}  ·  {site.Elev:0} m";

        internal static void Show(Window owner, Func<ChartPrintPage> capture,
            PrintOrientation orientation = PrintOrientation.Landscape) {
            try {
                var page = capture();
                if (page == null) return;
                var dialog = new PrintDialog();
                // Ask for the shape before the dialog opens, so the printer's own paper list arrives in
                // that shape and the page below is laid out to the area the printer actually hands back.
                dialog.PrintTicket.PageOrientation = orientation == PrintOrientation.Portrait
                    ? PageOrientation.Portrait : PageOrientation.Landscape;
                if (dialog.ShowDialog() != true) return;
                var area = dialog.PrintQueue?.GetPrintCapabilities(dialog.PrintTicket)?.PageImageableArea;
                var bounds = area is { ExtentWidth: > 0, ExtentHeight: > 0 }
                    ? new Rect(area.OriginWidth, area.OriginHeight, area.ExtentWidth, area.ExtentHeight)
                    : new Rect(0, 0, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
                dialog.PrintVisual(DrawPage(page, bounds), $"Unphased Nights — {page.Title}");
            } catch (Exception ex) when (ex is PrintSystemException or Win32Exception or InvalidOperationException
                or IOException or System.Runtime.InteropServices.COMException or NullReferenceException) {
                Logger.Error("Unphased could not print the chart.", ex);
                // Two of these reasons are the drawing saying the page is too small, which is worth
                // repeating as written: the fix there is other paper, not another printer.
                string message = ex is InvalidOperationException ? ex.Message
                    : "Could not print the chart. Check the selected printer and paper size.";
                if (owner == null) MessageBox.Show(message, "Print chart", MessageBoxButton.OK, MessageBoxImage.Warning);
                else MessageBox.Show(owner, message, "Print chart", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        internal static DrawingVisual DrawPage(ChartPrintPage page, Rect printableArea) {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) dc.DrawDrawing(PageContent(page, printableArea));
            return visual;
        }

        // The page - title, readouts, legend and the picture each view supplies - is drawn here, on
        // the UI thread, and the print queue reads it back on its own worker thread. Whatever the
        // views hand in has to survive that trip, which is why both of them hand over a frozen bitmap
        // for the picture itself rather than a live drawing (see NightChartControl.CreatePrintPage and
        // LunarAtlasView.CreatePrintPage).
        internal static DrawingGroup PageContent(ChartPrintPage page, Rect printableArea) {
            if (printableArea.Width < 280 || printableArea.Height < 240)
                throw new InvalidOperationException("The selected paper is too small for a chart.");

            var inner = printableArea;
            inner.Inflate(-18, -18);
            var content = new DrawingGroup();
            using var dc = content.Open();
            dc.PushClip(new RectangleGeometry(printableArea));
            var title = Text(page.Title, 23, heading: true);
            dc.DrawText(title, inner.TopLeft);
            double y = inner.Top + title.Height + 7;
            foreach (var line in page.Details) {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var text = Text(line, 12);
                text.MaxTextWidth = inner.Width;
                dc.DrawText(text, new Point(inner.Left, y));
                y += text.Height + 3;
            }
            y += 9;

            const double rowHeight = 19, markWidth = 32, legendTitleHeight = 21;
            var legend = new List<(PrintLegendItem Item, FormattedText Text, double X, int Row)>();
            int row = 0;
            double x = 0;
            foreach (var item in page.Legend) {
                var text = Text(item.Label, 11);
                text.MaxTextWidth = inner.Width - markWidth;
                text.MaxLineCount = 1;
                text.Trimming = TextTrimming.CharacterEllipsis;
                double width = markWidth + text.Width + 16;
                if (x > 0 && x + width > inner.Width) {
                    row++;
                    x = 0;
                }
                legend.Add((item, text, x, row));
                x += width;
            }
            double legendHeight = legend.Count == 0 ? 0 : legendTitleHeight + (row + 1) * rowHeight;
            double legendTop = inner.Bottom - legendHeight;
            double chartHeight = legendTop - y - (legend.Count == 0 ? 0 : 14);
            if (chartHeight < 70) throw new InvalidOperationException("The chart and legend do not fit on the selected paper.");
            var chart = new Rect(inner.Left, y, inner.Width, chartHeight);
            dc.PushClip(new RectangleGeometry(chart));
            page.DrawChart(dc, chart);
            dc.Pop();

            if (legend.Count > 0) {
                dc.DrawLine(new Pen(Brushes.LightGray, .8), new Point(inner.Left, legendTop),
                    new Point(inner.Right, legendTop));
                dc.DrawText(Text("Legend", 12, heading: true), new Point(inner.Left, legendTop + 4));
                foreach (var entry in legend) {
                    var left = inner.Left + entry.X;
                    var center = legendTop + legendTitleHeight + (entry.Row + .5) * rowHeight;
                    entry.Item.DrawMark(dc, new Point(left + 14, center));
                    dc.DrawText(entry.Text, new Point(left + markWidth, center - entry.Text.Height / 2));
                }
            }
            dc.Pop();
            return content;
        }

        internal static FormattedText Text(string text, double size, bool heading = false) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                heading ? Heading : Body, size, Brushes.Black, 1);

        internal static Rect Fit(Size source, Rect within) {
            double scale = Math.Min(within.Width / source.Width, within.Height / source.Height);
            double width = source.Width * scale, height = source.Height * scale;
            return new Rect(within.Left + (within.Width - width) / 2, within.Top + (within.Height - height) / 2,
                width, height);
        }
    }
}
