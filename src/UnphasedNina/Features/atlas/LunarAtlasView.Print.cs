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

        internal bool PrintIsPhoto => displayed is { Photo: true };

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
            if (projection is { IsGlobe: true }) return CapturePrintJob(fullDisk: true) ?? previous;
            dock?.ResetZoomCommand.Execute(null);
            return CapturePrintJob() ?? previous;
        }

        internal ChartPrintPage CreatePrintPage() => CreatePrintPage(PrintOptions.AsSeen);

        internal ChartPrintPage CreatePrintPage(PrintOptions options) => CapturePrintJob()?.Page(options);

        internal AtlasPrintJob CapturePrintJob(bool fullDisk = false) {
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
            printMap.SetLabelStyle(dock.AtlasSettings.AtlasLabelSize, dock.AtlasSettings.AtlasHighContrastLabels);
            double shadowStrength = ShadowLevel.Value, contrast = ImageContrast.Value;
            var displayGrade = DisplayPhotoGrade();
            double zoom = fullDisk ? 1 : dock.AtlasZoom;
            var blend = PhotoBlendAt(zoom);
            bool fullShadows = dock.AtlasFullShadowResolution;
            string mode = view.IsGlobe ? "Globe" : frame.Photo ? "Photo" : "Atlas";
            string orientation = frame.Horizon && !view.IsGlobe ? "Horizon up" : "Moon north up";
            var details = new List<string> {
                $"{frame.Instant.UtcDateTime:ddd d MMM yyyy HH:mm:ss 'UTC'}  ·  " +
                    $"{mode}  ·  {orientation}  ·  {zoom:P0}",
                ChartPrint.SiteText(frame.Site),
                $"RA {dock.AtlasConsoleRa}  ·  Dec {dock.AtlasConsoleDec}  ·  Alt {dock.AtlasConsoleAlt}  ·  Az {dock.AtlasConsoleAz}",
                dock.AtlasConsolePhase.Replace("\n", "  ·  ")
            };
            if (Map.Selected != null) details.Add($"Target  {dock.AtlasConsoleTarget.Replace("\n", "  ·  ")}");
            if (frame.PolarPhoto || frame.WacPhoto) details.Add(LunarPolarPhoto.NorthCredit);
            if (frame.RegionalPhoto != null) details.Add(frame.RegionalPhoto.Credit);

            var legend = printMap.PrintLegend(shadowStrength > 0);
            ChartPrintPage Page(PrintOptions options) => new("Lunar Atlas", details, legend, (dc, bounds) => {
                var crop = ExpandPrintBounds(reference, bounds.Size);
                double scale = Math.Min(2, 3200 / Math.Max(bounds.Width, bounds.Height));
                var rasters = RenderPrintRasters(view, crop, bounds.Size, scale, frame.Photo, frame.NightVision,
                    frame.PolarPhoto, frame.RegionalPhoto, frame.WacPhoto, contrast, blend, shadowStrength,
                    fullShadows, CancellationToken.None, zoom, displayGrade);
                var terrain = PrintGround(printMap, crop, bounds.Size, scale, rasters, shadowStrength);
                dc.DrawImage(ComposePrintSurface(printMap, terrain, rasters.Shadows, bounds.Size, scale,
                    shadowStrength, options), bounds);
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
                    var layout = new ChartPrintPage("Lunar Atlas", details, legend, (_, bounds) => mapBounds = bounds);
                    var printableArea = paper;
                    printableArea.Inflate(-8, -8);
                    pageLayout = ChartPrint.PageContent(layout, printableArea);
                }
                if (previewGround == null) {
                    var crop = ExpandPrintBounds(reference, mapBounds.Size);
                    var rasters = await Task.Run(() => RenderPrintRasters(view, crop, mapBounds.Size, previewScale,
                        frame.Photo, frame.NightVision, frame.PolarPhoto, frame.RegionalPhoto, frame.WacPhoto, contrast, blend,
                        shadowStrength, fullShadows,
                        token, zoom, displayGrade), token);
                    token.ThrowIfCancellationRequested();
                    previewGround = PrintGround(printMap, crop, mapBounds.Size, previewScale, rasters, shadowStrength);
                    previewShadows = rasters.Shadows;
                }
                var image = ComposePrintSurface(printMap, previewGround, previewShadows, mapBounds.Size, previewScale,
                    shadowStrength, options);
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) {
                    dc.DrawRectangle(Brushes.White, null, paper);
                    dc.DrawDrawing(pageLayout);
                    dc.DrawImage(image, mapBounds);
                }
                return Rasterize(visual, paper.Size, previewScale);
            }

            return new AtlasPrintJob(reference, Page, Preview);
        }

        // Fit the reference view uniformly, then expand the shorter dimension around
        // the same lunar point until it reaches the edge of the page's map area.
        internal static Rect ExpandPrintBounds(Rect reference, Size paper) {
            double scale = Math.Min(paper.Width / reference.Width, paper.Height / reference.Height);
            double width = paper.Width / scale, height = paper.Height / scale;
            return new Rect(reference.X + (reference.Width - width) / 2, reference.Y + (reference.Height - height) / 2,
                width, height);
        }

        private static PrintRasters RenderPrintRasters(LunarProjection view, Rect crop, Size paper, double scale,
            bool photo, bool nightVision, bool usePolarPhoto, LunarRegionalPhoto regionalPhoto, bool useWacPhoto,
            double contrast, LunarPhotoBlend blend, double shadowStrength,
            bool fullShadows, CancellationToken token, double recipeZoom, LunarPhotoTone.Grade? displayGrade) {
            int width = (int)Math.Ceiling(paper.Width * scale), height = (int)Math.Ceiling(paper.Height * scale);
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
            if (shadowStrength > 0) {
                double shadowLimit = view.IsGlobe ? GlobeShadowSize / Math.Max(paper.Width, paper.Height)
                    : fullShadows ? 3200 / Math.Max(paper.Width, paper.Height)
                    : Math.Sqrt(AtlasRenderCoordinator.BalancedShadowPixels / (paper.Width * paper.Height));
                double shadowScale = Math.Min(Math.Min(1, scale), shadowLimit);
                int shadowWidth = Math.Max(1, (int)(paper.Width * shadowScale));
                int shadowHeight = Math.Max(1, (int)(paper.Height * shadowScale));
                shadows = view.IsGlobe ? LunarShadowRelief.RenderGlobe(view, crop, shadowWidth, shadowHeight, token)
                    : LunarShadowRelief.Render(view, crop, shadowWidth, shadowHeight, token,
                        refineEdges: true, includeSlope: !photo, grazingSunlight: true, daySideDetail: true);
            }
            return new PrintRasters(basePhoto, slopes, shadows, vectorBase);
        }

        private static BitmapSource PrintGround(LunarVectorMap map, Rect crop, Size paper, double scale,
            PrintRasters rasters, double shadowStrength) {
            var target = new Rect(paper);
            double radius = paper.Width / crop.Width;
            map.Measure(paper);
            map.Arrange(target);
            map.SetViewport(new Point(-crop.X * radius, -crop.Y * radius), radius);
            var ground = new DrawingVisual();
            using (var dc = ground.RenderOpen()) {
                if (rasters.Photo == null) {
                    dc.DrawDrawing(map.CapturePrint(LunarVectorMap.PrintLayer.Terrain));
                } else {
                    if (rasters.VectorBase) dc.DrawDrawing(map.CaptureBackdrop());
                    dc.DrawImage(rasters.Photo, target);
                    if (rasters.Slopes != null) {
                        dc.PushOpacity(shadowStrength);
                        dc.DrawImage(rasters.Slopes, target);
                        dc.Pop();
                    }
                }
            }
            return Rasterize(ground, paper, scale);
        }

        private static BitmapSource ComposePrintSurface(LunarVectorMap map, BitmapSource terrain, BitmapSource shadows,
            Size paper, double scale, double shadowStrength, PrintOptions options) {
            var target = new Rect(paper);
            var printed = new DrawingVisual();
            using (var dc = printed.RenderOpen()) {
                dc.PushClip(new RectangleGeometry(target));
                dc.DrawImage(PrintPicture.Lighten(terrain, options.Level), target);
                if (shadows != null) {
                    // Brightened highlights can clip, while the night side and cast
                    // shadows still receive the same attenuation.
                    dc.PushOpacity(shadowStrength);
                    dc.DrawImage(shadows, target);
                    dc.Pop();
                }
                dc.DrawDrawing(map.CapturePrint(LunarVectorMap.PrintLayer.Ink));
                dc.Pop();
            }
            return Rasterize(printed, paper, scale);
        }

        private static BitmapSource Rasterize(DrawingVisual visual, Size paper, double scale) {
            var result = new RenderTargetBitmap((int)Math.Ceiling(paper.Width * scale), (int)Math.Ceiling(paper.Height * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            result.Render(visual);
            result.Freeze();
            return result;
        }
    }
}
