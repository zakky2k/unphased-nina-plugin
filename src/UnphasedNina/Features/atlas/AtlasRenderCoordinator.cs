// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Features.atlas {
    internal sealed class AtlasRenderCoordinator {
        internal const int BalancedShadowPixels = 600 * 600;
        private readonly SemaphoreSlim worker = new(1);

        // Each render lane cancels its previous request before enqueueing a new one.
        // Canceled waiters leave the queue without consuming a worker.
        internal async Task<T> RunAsync<T>(Func<T> render, CancellationToken token, DockRequest trace = null) {
            trace?.Mark("queued");
            await worker.WaitAsync(token).ConfigureAwait(false);
            try {
                return await Task.Run(trace == null ? render : Observe(render, trace), token).ConfigureAwait(false);
            } finally {
                worker.Release();
            }
        }

        private static Func<T> Observe<T>(Func<T> render, DockRequest trace) => () => {
            trace.Mark("worker-start");
            var result = render();
            trace.Mark("renderer-complete");
            return result;
        };

        internal Task RunAsync(Action action) => RunAsync(() => {
            action();
            return true;
        }, CancellationToken.None);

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

        internal static (Rect Bounds, int Width, int Height) GpuCrop(Rect bounds, int width, int height, double padding) {
            if (padding <= 0) return (bounds, width, height);
            const int maximum = 4096;
            double xMargin = bounds.Width * Math.Min(padding, (maximum / (double)width - 1) / 2);
            double yMargin = bounds.Height * Math.Min(padding, (maximum / (double)height - 1) / 2);
            var padded = bounds;
            padded.Inflate(xMargin, yMargin);
            padded.Intersect(new Rect(-1, -1, 2, 2));
            return (padded, Math.Clamp((int)Math.Ceiling(width * padded.Width / bounds.Width - 1e-8), width, maximum),
                Math.Clamp((int)Math.Ceiling(height * padded.Height / bounds.Height - 1e-8), height, maximum));
        }
    }

    /// <summary>Completed viewports, most recently displayed first.</summary>
    internal sealed class AtlasViewportHistory<T> {
        private readonly LinkedList<(T View, long Bytes)> views = new();
        private long bytes;

        internal bool TryGet(Predicate<T> matches, out T view) {
            for (var entry = views.First; entry != null; entry = entry.Next) {
                if (!matches(entry.Value.View)) continue;
                view = entry.Value.View;
                views.Remove(entry);
                views.AddFirst(entry);
                return true;
            }
            view = default;
            return false;
        }

        internal void Save(T view, long size, long limit, int capacity) {
            if (size <= limit) {
                views.AddFirst((view, size));
                bytes += size;
            }
            Trim(limit, capacity);
        }

        internal void Trim(long limit, int capacity) {
            while (views.Count > capacity || bytes > limit) {
                bytes -= views.Last.Value.Bytes;
                views.RemoveLast();
            }
        }

        internal void Clear() {
            views.Clear();
            bytes = 0;
        }
    }
}
