// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

internal readonly record struct LunarGpuPhotoStatistics(int RequestedTiles, int UploadedTiles,
    double VisibilityMs = 0, double PageLoadMs = 0, double DrawMs = 0,
    int HistoryHits = 0, int MemoryLimitMiB = 0, int AllocatedMiB = 0, int ViewportHits = 0,
    ulong UploadBytes = 0, ulong ReadbackBytes = 0, ulong AdapterUsageBytes = 0, ulong AdapterBudgetBytes = 0);

internal sealed class LunarGpuPhotoDevice : IDisposable {
    private readonly VulkanTerrain.PhotoSession session;
    private readonly LunarGpuPhotoTileCache cache;
    private readonly int tileLimitMiB;
    private int memoryLimitMiB;
    internal string Adapter => session.Adapter;
    internal int MemoryLimitMiB => Volatile.Read(ref memoryLimitMiB);
    internal LunarGpuPhotoStatistics LastFrame { get; private set; }

    internal LunarGpuPhotoDevice(int tileLimitMiB = int.MaxValue, uint? vendor = null) {
        this.tileLimitMiB = tileLimitMiB;
        session = new(vendor);
        try {
            cache = new(session, session.Memory().Budget);
            TrimCache();
        } catch {
            session.Dispose();
            throw;
        }
    }

    internal int TrimCache() {
        var (budget, usage) = session.Memory();
        int limit = Math.Min(tileLimitMiB, Math.Min(1024,
            LunarGpuPhotoTileCache.BudgetSlots(budget, budget, usage, cache.AllocatedSlots)));
        Volatile.Write(ref memoryLimitMiB, limit);
        cache.Trim(limit);
        return limit;
    }

    internal void ReleaseTiles() => cache.Trim(0);

    internal uint[] Render(LunarGpuPhotoSources sources, ReadOnlySpan<float> constants, int width, int height,
        CancellationToken token) {
        LastFrame = default;
        if (TrimCache() == 0) return null;
        var maps = sources.Description();
        var clock = Stopwatch.StartNew();
        var pages = session.Dispatch(constants, maps, sources.Lookup, width, height, sources.PageCount);
        double visibilityMs = clock.Elapsed.TotalMilliseconds;
        token.ThrowIfCancellationRequested();
        clock.Restart();
        var slots = cache.Populate(sources, pages, sources.PageCount, TrimCache(), token, out var stats);
        LastFrame = stats with { VisibilityMs = visibilityMs, PageLoadMs = clock.Elapsed.TotalMilliseconds,
            ReadbackBytes = (ulong)pages.Length * 4, UploadBytes = (ulong)stats.UploadedTiles * LunarGpuPhotoTileCache.BytesPerTile };
        if (slots == null) return null;
        token.ThrowIfCancellationRequested();
        clock.Restart();
        var result = session.Dispatch(constants, maps, sources.Lookup, width, height, sources.PageCount,
            cache.DrawBank, slots);
        var (budget, usage) = session.Memory();
        LastFrame = LastFrame with { DrawMs = clock.Elapsed.TotalMilliseconds,
            ReadbackBytes = LastFrame.ReadbackBytes + (ulong)result.Length * 4,
            AdapterUsageBytes = usage, AdapterBudgetBytes = budget };
        return result;
    }

    public void Dispose() {
        try { cache.Dispose(); }
        finally { session.Dispose(); }
    }
}
