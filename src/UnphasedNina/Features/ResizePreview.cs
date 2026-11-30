// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features {
    /// <summary>Replays the last complete drawing while the viewport is changing size.</summary>
    internal sealed class ResizePreview {
        internal static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(120);
        private const int PreviewPixelBudget = 1024 * 1024;
        private DrawingGroup scene;
        private Rect sceneBounds;
        private Size captureSize;
        private BitmapSource snapshot;

        internal void Clear() {
            scene = null;
            snapshot = null;
        }

        internal bool TryDraw(DrawingContext target, Rect bounds) {
            if (scene == null || bounds.Width <= 0 || bounds.Height <= 0) return false;
            if (snapshot == null && captureSize.Width > 0 && captureSize.Height > 0)
                snapshot = CaptureScene();
            var transform = TransformTo(bounds);
            target.PushTransform(new MatrixTransform(transform));
            if (snapshot is { } image) target.DrawImage(image, new Rect(captureSize));
            else target.DrawDrawing(scene);
            target.Pop();
            return true;
        }

        internal void SaveAndDraw(DrawingContext target, Rect bounds, Action<DrawingContext> draw, Size capture = default) {
            var drawing = new DrawingGroup();
            using (var content = drawing.Open()) draw(content);
            if (bounds.Width > 0 && bounds.Height > 0) {
                scene = drawing;
                sceneBounds = bounds;
                captureSize = capture;
                snapshot = null;
            }
            target.DrawDrawing(drawing);
        }

        private BitmapSource CaptureScene() {
            double scale = Math.Min(1, Math.Sqrt(PreviewPixelBudget / (captureSize.Width * captureSize.Height)));
            int width = Math.Max(1, (int)Math.Ceiling(captureSize.Width * scale));
            int height = Math.Max(1, (int)Math.Ceiling(captureSize.Height * scale));
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen()) drawing.DrawDrawing(scene);
            var bitmap = new RenderTargetBitmap(width, height,
                96 * width / captureSize.Width, 96 * height / captureSize.Height, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        internal Point ToScenePoint(Point point, Rect bounds) {
            if (scene == null || bounds.Width <= 0 || bounds.Height <= 0) return point;
            var transform = TransformTo(bounds);
            transform.Invert();
            return transform.Transform(point);
        }

        private Matrix TransformTo(Rect bounds) {
            double scaleX = bounds.Width / sceneBounds.Width;
            double scaleY = bounds.Height / sceneBounds.Height;
            return new Matrix(scaleX, 0, 0, scaleY,
                bounds.X - sceneBounds.X * scaleX, bounds.Y - sceneBounds.Y * scaleY);
        }
    }
}
