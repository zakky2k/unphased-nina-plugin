// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;

namespace Zakfo.Unphased.Features.atlas {
    internal sealed class AtlasRenderCoordinator {
        internal const int BalancedShadowPixels = 600 * 600;
        private readonly SemaphoreSlim worker = new(1);

        // Each render lane cancels its previous request before enqueueing a new one.
        // Canceled waiters leave the queue without consuming a worker.
        internal async Task<T> RunAsync<T>(Func<T> render, CancellationToken token) {
            await worker.WaitAsync(token).ConfigureAwait(false);
            try {
                return await Task.Run(render, token).ConfigureAwait(false);
            } finally {
                worker.Release();
            }
        }

        internal static (Rect Bounds, int Width, int Height) ShadowCrop(Rect bounds, int width, int height, bool fullResolution) {
            if (fullResolution) return (bounds, width, height);

            // Snap the overscan to a grid anchored on the disc so nearby pan positions
            // can share rendered pixels. Keep that overscan inside the total budget.
            const double blocks = 8;
            double step = bounds.Width / blocks;
            double yStep = bounds.Height / blocks;
            var left = Math.Floor(bounds.Left / step - 1) * step;
            var top = Math.Floor(bounds.Top / yStep - 1) * yStep;
            var right = Math.Ceiling(bounds.Right / step + 1) * step;
            var bottom = Math.Ceiling(bounds.Bottom / yStep + 1) * yStep;
            var padded = Rect.Intersect(new Rect(left, top, right - left, bottom - top), new Rect(-1, -1, 2, 2));
            double nativeWidth = width * padded.Width / bounds.Width;
            double nativeHeight = height * padded.Height / bounds.Height;
            var scale = Math.Min(1, Math.Sqrt(BalancedShadowPixels / (nativeWidth * nativeHeight)));
            int columns = Math.Clamp((int)(nativeWidth * scale), 1, BalancedShadowPixels);
            int rows = Math.Clamp((int)(nativeHeight * scale), 1, BalancedShadowPixels / columns);
            return (padded, columns, rows);
        }
    }
}
