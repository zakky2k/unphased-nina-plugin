// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features.atlas;

/// <summary>Paper crop and terrain, shadow, and ink composition shared by both Atlas hosts.</summary>
internal static class LunarAtlasPrintSurface {
    internal static Rect ExpandBounds(Rect reference, Size paper) {
        double scale = Math.Min(paper.Width / reference.Width, paper.Height / reference.Height);
        double width = paper.Width / scale, height = paper.Height / scale;
        return new Rect(reference.X + (reference.Width - width) / 2, reference.Y + (reference.Height - height) / 2,
            width, height);
    }

    internal static BitmapSource RenderShadows(LunarProjection view, Rect crop, Size paper, double scale, bool photo,
        bool fullResolution, CancellationToken token) {
        double limit = view.IsGlobe ? LunarAtlasScene.GlobeShadowSize / Math.Max(paper.Width, paper.Height)
            : fullResolution ? 3200 / Math.Max(paper.Width, paper.Height)
            : Math.Sqrt(AtlasRenderCoordinator.BalancedShadowPixels / (paper.Width * paper.Height));
        double shadowScale = Math.Min(Math.Min(1, scale), limit);
        int width = Math.Max(1, (int)(paper.Width * shadowScale));
        int height = Math.Max(1, (int)(paper.Height * shadowScale));
        return view.IsGlobe ? LunarShadowRelief.RenderGlobe(view, crop, width, height, token)
            : LunarShadowRelief.Render(view, crop, width, height, token,
                refineEdges: true, includeSlope: !photo, grazingSunlight: true, daySideDetail: true);
    }

    internal static BitmapSource Ground(LunarVectorMap map, Rect crop, Size paper, double scale,
        BitmapSource photo, BitmapSource slopes, bool vectorBase, double shadowStrength, int? pixelWidth = null, int? pixelHeight = null) {
        var target = new Rect(paper);
        double radius = paper.Width / crop.Width;
        map.Measure(paper);
        map.Arrange(target);
        map.SetViewport(new Point(-crop.X * radius, -crop.Y * radius), radius);
        var ground = new DrawingVisual();
        using (var dc = ground.RenderOpen()) {
            if (photo == null) {
                dc.DrawDrawing(map.CapturePrint(LunarVectorMap.PrintLayer.Terrain));
            } else {
                if (vectorBase) dc.DrawDrawing(map.CaptureBackdrop());
                dc.DrawImage(photo, target);
                if (slopes != null) {
                    dc.PushOpacity(shadowStrength);
                    dc.DrawImage(slopes, target);
                    dc.Pop();
                }
            }
        }
        return Rasterize(ground, paper, scale, pixelWidth, pixelHeight);
    }

    internal static BitmapSource Compose(LunarVectorMap map, BitmapSource terrain, BitmapSource shadows,
        Size paper, double scale, double shadowStrength, double lightening, Brush background = null,
        int? pixelWidth = null, int? pixelHeight = null) {
        var target = new Rect(paper);
        var printed = new DrawingVisual();
        using (var dc = printed.RenderOpen()) {
            dc.PushClip(new RectangleGeometry(target));
            if (background != null) dc.DrawRectangle(background, null, target);
            dc.DrawImage(PrintPicture.Lighten(terrain, lightening), target);
            if (shadows != null) {
                // Apply the original attenuation to the lifted ground before drawing any ink.
                dc.PushOpacity(shadowStrength);
                dc.DrawImage(shadows, target);
                dc.Pop();
            }
            dc.DrawDrawing(map.CapturePrint(LunarVectorMap.PrintLayer.Ink));
            dc.Pop();
        }
        return Rasterize(printed, paper, scale, pixelWidth, pixelHeight);
    }

    internal static BitmapSource Rasterize(DrawingVisual visual, Size paper, double scale, int? pixelWidth = null, int? pixelHeight = null) {
        var result = new RenderTargetBitmap(pixelWidth ?? (int)Math.Ceiling(paper.Width * scale),
            pixelHeight ?? (int)Math.Ceiling(paper.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }
}
