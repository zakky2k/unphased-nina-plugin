// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features.atlas {
    public partial class LunarAtlasView {
        internal ChartPrintPage CreatePrintPage() {
            if (dock == null || displayed is not { } frame || VisibleRaster() is not { } viewport) return null;

            var crop = viewport.Display;
            var size = new Size(MapSurface.ActualWidth, MapSurface.ActualHeight);
            if (size.Width <= 0 || size.Height <= 0) return null;
            // Capture the composed layers, including the current pan and zoom. At fit,
            // trim the empty space outside the disc's bounds and leave the page white.
            double scale = Math.Min(2, 4096 / Math.Max(size.Width, size.Height));
            int width = (int)Math.Ceiling(size.Width * scale), height = (int)Math.Ceiling(size.Height * scale);
            var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(MapSurface);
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
    }
}
