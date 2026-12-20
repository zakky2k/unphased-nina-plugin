// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features.atlas {
    public partial class LunarAtlasView {
        // The page and the preview both draw from Reference, the patch of the map the view was showing
        // when the job was captured - in the map's own units, where the disc runs from -1 to 1.
        internal sealed record AtlasPrintJob(Rect Reference, Func<PrintOptions, ChartPrintPage> Page,
            Func<PrintOptions, CancellationToken, Task<BitmapSource>> Preview);

        private readonly record struct PrintRasters(BitmapSource Photo, BitmapSource Slopes, BitmapSource Shadows, bool VectorBase);

        internal bool PrintIsPhoto => mercury || displayed is { Photo: true };

        // A photograph prints darker than a glowing screen, so a photo opens on +12 %. The flat Atlas is
        // already the tone it prints in, so it opens on 0 % and goes to paper exactly as drawn.
        internal PrintOptions DefaultPrintOptions() =>
            new(PrintIsPhoto ? PrintBrighten.Light : PrintBrighten.None, false);

        /// <summary>
        /// The zoom group's Fit, offered to the print popup as "Fit full disk": zoom back to one and
        /// centring reset, then the print job captured again so the preview and the page follow the
        /// view. If the view cannot be captured at that moment the previous job comes back, which keeps
        /// the preview on an older crop instead of blanking the popup.
        /// </summary>
        internal AtlasPrintJob FitForPrint(AtlasPrintJob previous) {
            if (mercury || projection is { IsGlobe: true }) return CapturePrintJob(fullDisk: true) ?? previous;
            dock?.ResetZoomCommand.Execute(null);
            return CapturePrintJob() ?? previous;
        }

        internal ChartPrintPage CreatePrintPage() => CreatePrintPage(PrintOptions.AsSeen);

        internal ChartPrintPage CreatePrintPage(PrintOptions options) => CapturePrintJob()?.Page(options);

        private AtlasPrintJob CaptureMercuryPrint(bool fullDisk) {
            if (!mercurySettled || mercuryShown is not { } camera || mercuryCache == null ||
                Detail.Source is not BitmapSource image || detailPlacement is not { } placement) return null;
            var bounds = fullDisk ? new Rect(-1, -1, 2, 2) : placement.Item1;
            var display = MercuryOptions();
            var body = RasterBody;
            var folder = RasterFolder(body.Id);
            var id = mercuryCache.Id;
            bool bundled = mercuryCache.Bundled;
            var details = new[] { display.Band == null ? MercuryCredit.Text : BandTitle(display.Band) + " · " + MercuryCredit.Text,
                camera.Saturn != null ? $"{dock.AtlasInstant:u} · {SaturnDescription(camera.Saturn, display.Saturn)}" :
                camera.Photo.HasValue ?
                dock.AtlasInstant.ToUniversalTime().ToString("u") : display.Day ?? "Globe" };
            BitmapSource Picture(CancellationToken token) {
                if (!fullDisk) return image;
                // A failed tile can leave a valid-looking index. Print the visible fallback.
                using var cache = bundled ? MercuryCache.OpenBundled(body.Id) : MercuryCache.OpenViewer(folder, body.Id);
                if (cache.Id != id) throw new InvalidOperationException("The selected map changed.");
                return DrawMercury(cache, camera, 1200, 1200, bounds, display with { Saturn = display.Saturn with { Draft = false } }, token);
            }
            ChartPrintPage Page(PrintOptions options, BitmapSource source) =>
                new(body.Title, details, [], (dc, box) => {
                    double scale = Math.Min(box.Width / bounds.Width, box.Height / bounds.Height);
                    double w = bounds.Width * scale, h = bounds.Height * scale;
                    dc.DrawImage(PrintPicture.Lighten(source, options.Level),
                        new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
                });

            async Task<BitmapSource> Preview(PrintOptions options, CancellationToken token) {
                var source = fullDisk ? await Task.Run(() => Picture(token), token) : image;
                token.ThrowIfCancellationRequested();
                var visual = ChartPrint.DrawPage(Page(options, source), new Rect(options.Paper));
                return LunarAtlasPrintSurface.Rasterize(visual, options.Paper, .625);
            }
            return new(bounds, options => Page(options, Picture(CancellationToken.None)), Preview);
        }

        internal AtlasPrintJob CapturePrintJob(bool fullDisk = false) {
            if (mercury) return CaptureMercuryPrint(fullDisk);
            if (changingCache || dock == null || displayed is not { } frame || projection is not { } view ||
                VisibleRaster() is not { } visible) return null;

            var reference = fullDisk ? new Rect(-1, -1, 2, 2) : visible.Bounds;
            if (!fullDisk && dock.AtlasZoom > 1.05) {
                // Use the center of the whole viewport, including any sky at the limb.
                double radius = FitDiameter * dock.AtlasZoom / 2;
                reference = new Rect(-DiskPosition.X / radius - 1, -DiskPosition.Y / radius - 1,
                    Viewport.ActualWidth / radius, Viewport.ActualHeight / radius);
            }
            var printMap = Map.CopyForPrint();
            var display = CaptureDisplay();
            printMap.SetLabelStyle(mars ? dock.AtlasSettings.AtlasLabelSize : (int)display.Number("LabelSize"),
                mars ? dock.AtlasSettings.AtlasHighContrastLabels : display.Flag("HighContrastLabels"));
            double shadowStrength = display.Number("ShadowIntensity"), contrast = display.Number("Contrast");
            var displayGrade = display.MoonGrade;
            double zoom = fullDisk ? 1 : dock.AtlasZoom;
            var blend = mars ? default : display.Blend(zoom);
            var marsSettings = mars ? MarsOptions(zoom, display) : null;
            string title = dock.AtlasTitle;
            string folder = MarsFolder;
            float solar = solarRadius;
            bool fullShadows = display.FullShadows;
            string mode = view.IsGlobe ? "Globe" : frame.Photo ? "Photo" : "Atlas";
            string orientation = frame.Horizon && !view.IsGlobe ? "Horizon up" : mars ? "Mars north up" : "Lunar north up";
            var details = new List<string> {
                $"{dock.AtlasSettings.Display.Date(frame.Instant.UtcDateTime)} {dock.AtlasSettings.Display.Clock(frame.Instant, true, true)}  ·  " +
                    $"{mode}  ·  {orientation}  ·  {zoom:P0}",
                ChartPrint.SiteText(frame.Site),
                $"RA {dock.AtlasConsoleRa}  ·  Dec {dock.AtlasConsoleDec}  ·  Alt {dock.AtlasConsoleAlt}  ·  Az {dock.AtlasConsoleAz}",
                dock.AtlasConsolePhase.Replace("\n", "  ·  ")
            };
            if (Map.Selected != null) details.Add($"Target  {dock.AtlasConsoleTarget.Replace("\n", "  ·  ")}");
            if (frame.PolarPhoto || frame.WacPhoto) details.Add(LunarPolarPhoto.NorthCredit);
            if (frame.RegionalPhoto != null) details.Add(frame.RegionalPhoto.Credit);

            var legend = printMap.PrintLegend(shadowStrength > 0);
            ChartPrintPage Page(PrintOptions options) => new(title, details, legend, (dc, bounds) => {
                var crop = ExpandPrintBounds(reference, bounds.Size);
                double scale = Math.Min(2, 3200 / Math.Max(bounds.Width, bounds.Height));
                var rasters = RenderPrintRasters(view, crop, bounds.Size, scale, frame.Photo, frame.NightVision,
                    frame.PolarPhoto, frame.RegionalPhoto, frame.WacPhoto, contrast, blend, shadowStrength,
                    fullShadows, CancellationToken.None, zoom, displayGrade, marsSettings, folder, solar);
                var terrain = LunarAtlasPrintSurface.Ground(printMap, crop, bounds.Size, scale, rasters.Photo,
                    rasters.Slopes, rasters.VectorBase, shadowStrength);
                dc.DrawImage(LunarAtlasPrintSurface.Compose(printMap, terrain, rasters.Shadows, bounds.Size, scale,
                    shadowStrength, options.Level), bounds);
            });

            const double previewScale = .625;
            DrawingGroup pageLayout = null;
            Rect mapBounds = Rect.Empty;
            BitmapSource previewGround = null, previewShadows = null;
            Size laidOutOn = Size.Empty;
            async Task<BitmapSource> Preview(PrintOptions options, CancellationToken token) {
                token.ThrowIfCancellationRequested();
                var paper = new Rect(options.Paper);
                // Turning the paper changes the sheet, the map area inside it and every raster cut to
                // that area, so the whole preview cache goes with it and is rebuilt in the new shape.
                if (pageLayout == null || options.Paper != laidOutOn) {
                    laidOutOn = options.Paper;
                    previewGround = null;
                    previewShadows = null;
                    var layout = new ChartPrintPage(title, details, legend, (_, bounds) => mapBounds = bounds);
                    var printableArea = paper;
                    printableArea.Inflate(-8, -8);
                    pageLayout = ChartPrint.PageContent(layout, printableArea);
                }
                if (previewGround == null) {
                    var crop = ExpandPrintBounds(reference, mapBounds.Size);
                    var rasters = await Task.Run(() => RenderPrintRasters(view, crop, mapBounds.Size, previewScale,
                        frame.Photo, frame.NightVision, frame.PolarPhoto, frame.RegionalPhoto, frame.WacPhoto, contrast, blend,
                        shadowStrength, fullShadows,
                        token, zoom, displayGrade, marsSettings, folder, solar), token);
                    token.ThrowIfCancellationRequested();
                    previewGround = LunarAtlasPrintSurface.Ground(printMap, crop, mapBounds.Size, previewScale,
                        rasters.Photo, rasters.Slopes, rasters.VectorBase, shadowStrength);
                    previewShadows = rasters.Shadows;
                }
                var image = LunarAtlasPrintSurface.Compose(printMap, previewGround, previewShadows, mapBounds.Size, previewScale,
                    shadowStrength, options.Level);
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) {
                    dc.DrawRectangle(Brushes.White, null, paper);
                    dc.DrawDrawing(pageLayout);
                    dc.DrawImage(image, mapBounds);
                }
                return LunarAtlasPrintSurface.Rasterize(visual, paper.Size, previewScale);
            }

            return new AtlasPrintJob(reference, Page, Preview);
        }

        // Fit the reference view uniformly, then expand the shorter dimension around
        // the same lunar point until it reaches the edge of the page's map area.
        internal static Rect ExpandPrintBounds(Rect reference, Size paper) => LunarAtlasPrintSurface.ExpandBounds(reference, paper);

        private static PrintRasters RenderPrintRasters(LunarProjection view, Rect crop, Size paper, double scale,
            bool photo, bool nightVision, bool usePolarPhoto, LunarRegionalPhoto regionalPhoto, bool useWacPhoto,
            double contrast, LunarPhotoBlend blend, double shadowStrength,
            bool fullShadows, CancellationToken token, double recipeZoom, LunarPhotoTone.Grade? displayGrade,
            MarsRenderer.Options marsSettings, string folder, float solar) {
            int width = (int)Math.Ceiling(paper.Width * scale), height = (int)Math.Ceiling(paper.Height * scale);
            if (marsSettings != null) {
                using var session = new MarsRenderer(folder);
                var frame = session.Render(view, crop, width, height, solar, marsSettings, token);
                return new(frame.Image, null, null, false);
            }
            BitmapSource basePhoto = null, slopes = null, shadows = null;
            bool vectorBase = false;
            if (photo) {
                var scene = LunarAtlasScene.RenderPhoto(view, crop, width, height, token, nightVision, usePolarPhoto,
                    regionalPhoto, contrast, blend, detail: true, useWacPhoto: useWacPhoto, slopeLighting: shadowStrength > 0,
                    recipeZoom: recipeZoom, displayGrade: displayGrade);
                basePhoto = scene.Unlit;
                slopes = scene.Lit;
                vectorBase = scene.VectorBase;
            }
            if (shadowStrength > 0)
                shadows = LunarAtlasPrintSurface.RenderShadows(view, crop, paper, scale, photo, fullShadows, token);
            return new PrintRasters(basePhoto, slopes, shadows, vectorBase);
        }
    }
}
