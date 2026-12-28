// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Features.atlas {
    internal sealed partial class AtlasRenderCoordinator {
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
    }
}
