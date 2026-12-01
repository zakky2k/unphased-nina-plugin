// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features.atlas {
    public partial class LunarAtlasView {
        /// <summary>The mode the print dialog describes in its brightness hint.</summary>
        internal bool PrintIsPhoto => displayed is { Photo: true };

        /// <summary>
        /// Where the print dialog starts for this view. Both atlas modes print darker than they look on
        /// screen - a photograph because the paper drinks it, the flat map because its grey fills are
        /// mid-tones on white paper - so the dialog opens one notch lighter in either case.
        /// </summary>
        internal PrintOptions DefaultPrintOptions() => new(PrintBrighten.Light, false);

        internal ChartPrintPage CreatePrintPage() => CreatePrintPage(PrintOptions.AsSeen);

        internal ChartPrintPage CreatePrintPage(PrintOptions options) {
            if (dock == null || displayed is not { } frame || VisibleRaster() is not { } viewport) return null;

            var crop = viewport.Display;
            var size = new Size(MapSurface.ActualWidth, MapSurface.ActualHeight);
            if (size.Width <= 0 || size.Height <= 0) return null;
            // Capture the composed layers, including the current pan and zoom. At fit,
            // trim the empty space outside the disc's bounds and leave the page white.
            double scale = Math.Min(2, 4096 / Math.Max(size.Width, size.Height));
            int width = (int)Math.Ceiling(size.Width * scale), height = (int)Math.Ceiling(size.Height * scale);
            var surface = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            BitmapSource bitmap = surface;
            if (!options.ChangesAnything) surface.Render(MapSurface);
            else bitmap = PrintedSurface(options, size, crop.Width, width, height, scale);
            bitmap.Freeze();
            int left = (int)Math.Floor(crop.Left * scale), top = (int)Math.Floor(crop.Top * scale);
            int right = Math.Min(width, (int)Math.Ceiling(crop.Right * scale));
            int bottom = Math.Min(height, (int)Math.Ceiling(crop.Bottom * scale));
            var image = new CroppedBitmap(bitmap, new Int32Rect(left, top, right - left, bottom - top));
            image.Freeze();

            var details = new List<string> {
                $"{frame.Instant.UtcDateTime:ddd d MMM yyyy HH:mm:ss 'UTC'}  ·  " +
                    $"{(frame.Photo ? "Photo" : "Atlas")}  ·  {(frame.Horizon ? "Horizon up" : "Moon north up")}  ·  {dock.AtlasZoom:P0}",
                ChartPrint.SiteText(frame.Site),
                $"RA {dock.AtlasConsoleRa}  ·  Dec {dock.AtlasConsoleDec}  ·  Alt {dock.AtlasConsoleAlt}  ·  Az {dock.AtlasConsoleAz}",
                dock.AtlasConsolePhase.Replace("\n", "  ·  ")
            };
            if (Map.Selected != null) details.Add($"Target  {dock.AtlasConsoleTarget.Replace("\n", "  ·  ")}");

            return new ChartPrintPage("Lunar Atlas", details, Map.PrintLegend(), (dc, bounds) =>
                dc.DrawImage(image, ChartPrint.Fit(new Size(image.PixelWidth, image.PixelHeight), bounds)));
        }

        // The print choices redraw the picture instead of the screen. Lightening belongs to the ground -
        // the photograph in Photo mode, the disc fills and shadow in Atlas mode - because a lightened
        // line or label is a worse line or label. So the ground is captured on its own, lightened, and
        // the map's ink is drawn afresh on top with print-sized labels. Everything still becomes one
        // frozen bitmap before the printer sees it.
        private BitmapSource PrintedSurface(PrintOptions options, Size size, double cropWidth,
            int width, int height, double scale) {
            var ground = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            if (DiskLayer.Visibility == Visibility.Visible) ground.Render(DiskLayer);
            ground.Render(DetailLayer);
            if (DiskLayer.Visibility != Visibility.Visible) {
                // The flat atlas has no photograph to lighten: its ground is the part of the map that is
                // tone rather than line, drawn into the ground bitmap and lightened with it.
                var terrain = new DrawingVisual();
                using (var dc = terrain.RenderOpen())
                    dc.DrawDrawing(Map.CapturePrint(1, LunarVectorMap.PrintLayer.Terrain));
                ground.Render(terrain);
            }
            ground.Freeze();
            var page = new DrawingVisual();
            using (var dc = page.RenderOpen()) {
                dc.DrawImage(PrintPicture.Lighten(ground, options.Level), new Rect(0, 0, size.Width, size.Height));
                // The ink comes back on top whether or not the labels were asked for: it is the outlines,
                // grid, markers and lettering, and lightening it along with the ground it stands on is
                // what made the labels muddy. Drawn again, it keeps its full contrast.
                dc.DrawDrawing(Map.CapturePrint(options.LabelOverride ? PrintLabelScale(cropWidth) : 1,
                    LunarVectorMap.PrintLayer.Ink));
            }
            var printed = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            printed.Render(page);
            return printed;
        }

        // Roughly how wide the picture gets once the page has taken its title, readout lines and legend -
        // measured from printed pages rather than calculated. The squeeze from the screen down to that
        // width is what shrinks the lettering, so it is also the correction: a zoomed-in crop spans the
        // whole viewport and needs larger labels, while a fit view already prints larger than the page
        // asks for and needs none.
        private const double PrintedPictureWidth = 600;

        internal static double PrintLabelScale(double cropWidth) =>
            Math.Clamp(cropWidth / PrintedPictureWidth, 1, LunarVectorMap.MaxPrintLabelScale);
    }
}
