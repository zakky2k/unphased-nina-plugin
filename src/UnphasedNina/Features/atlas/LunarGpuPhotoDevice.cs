// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using System.Diagnostics;
using static Zakfo.Unphased.Features.atlas.LunarD3D11;

namespace Zakfo.Unphased.Features.atlas;

internal readonly record struct LunarGpuPhotoStatistics(int RequestedTiles, int UploadedTiles,
    double VisibilityMs = 0, double PageLoadMs = 0, double DrawMs = 0,
    int HistoryHits = 0, int MemoryLimitMiB = 0, int AllocatedMiB = 0, int ViewportHits = 0,
    ulong UploadBytes = 0, ulong ReadbackBytes = 0, ulong AdapterUsageBytes = 0, ulong AdapterBudgetBytes = 0);

internal sealed unsafe class LunarGpuPhotoDevice : IDisposable {
    private const int TableSide = 1024;
    private nint device, context, memoryAdapter, discoverShader, renderShader;
    private readonly ulong dedicatedBytes;
    private int memoryLimitMiB;
    private LunarGpuPhotoTileCache cache;

    private readonly int tileLimitMiB;

    internal LunarGpuPhotoDevice(string shader, uint? vendor = null, bool requireDedicated = true,
        int tileLimitMiB = int.MaxValue) {
        this.tileLimitMiB = tileLimitMiB;
        try {
            Adapter = CreateDevice(out device, out context, out memoryAdapter, out dedicatedBytes, vendor, requireDedicated);
            discoverShader = Compile(device, shader, "discover");
            renderShader = Compile(device, shader, "render");
            cache = new(device, context, dedicatedBytes);
            TrimCache();
        } catch {
            Dispose();
            throw;
        }
    }

    internal string Adapter { get; }
    internal int MemoryLimitMiB => Volatile.Read(ref memoryLimitMiB);
    internal LunarGpuPhotoStatistics LastFrame { get; private set; }

    internal int TrimCache() {
        int limit = TryQueryMemory(memoryAdapter, out var memory)
            ? LunarGpuPhotoTileCache.BudgetSlots(dedicatedBytes, memory.Budget, memory.CurrentUsage, cache.AllocatedSlots)
            : 0;
        limit = Math.Min(limit, tileLimitMiB);
        Volatile.Write(ref memoryLimitMiB, limit);
        TrimTiles(limit);
        return limit;
    }

    internal void ReleaseTiles() => TrimTiles(0);

    private void TrimTiles(int limit) {
        if (cache.AllocatedSlots <= limit) return;
        cache.Trim(limit);
        Flush(context);
    }

    internal uint[] Render(LunarGpuPhotoSources sources, ReadOnlySpan<float> constants, int width, int height,
        CancellationToken token) {
        LastFrame = default;
        if (TrimCache() == 0) return null;
        Vector4[] maps = sources.Description();
        int mapRows = maps.Length / LunarGpuPhotoSources.MapColumns;
        int slotRows = (sources.PageCount + TableSide - 1) / TableSide;
        int requestRows = (sources.PageCount + TableSide * 32 - 1) / (TableSide * 32);
        if (mapRows > 16384 || slotRows > 16384) return null;

        nint mapTexture = 0, lookupTexture = 0, slotTexture = 0, uav = 0, staging = 0, buffer = 0, target = 0;
        Span<nint> inputs = stackalloc nint[4] { 0, 0, 0, 0 };
        try {
            fixed (Vector4* data = maps)
                mapTexture = Texture(device, LunarGpuPhotoSources.MapColumns, mapRows, Rgba32Float, ShaderResource,
                    usage: 1, data: data, pitch: LunarGpuPhotoSources.MapColumns * sizeof(Vector4));
            inputs[1] = View(device, mapTexture);
            fixed (uint* data = sources.Lookup)
                lookupTexture = Texture(device, LunarGpuPhotoSources.LookupWidth, LunarGpuPhotoSources.LookupRows,
                    R32Uint, ShaderResource, usage: 1, data: data, pitch: LunarGpuPhotoSources.LookupWidth * sizeof(uint));
            inputs[3] = View(device, lookupTexture);
            buffer = Constants(device, constants);
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(context, 71))(context, 0, 1, &buffer);

            var watch = Stopwatch.StartNew();
            var pages = Discover(inputs, width, height, requestRows);
            double visibilityMs = watch.Elapsed.TotalMilliseconds;
            token.ThrowIfCancellationRequested();
            watch.Restart();
            int limit = TrimCache();
            var pageSlots = cache.Populate(sources, pages, checked(slotRows * TableSide), limit, token, out var stats);
            double pageLoadMs = watch.Elapsed.TotalMilliseconds;
            LastFrame = stats with { VisibilityMs = visibilityMs, PageLoadMs = pageLoadMs,
                ReadbackBytes = (ulong)TableSide * (ulong)requestRows * sizeof(uint) };
            if (pageSlots == null) return null;
            watch.Restart();
            inputs[0] = cache.DrawView;
            fixed (uint* data = pageSlots)
                slotTexture = Texture(device, TableSide, slotRows, R32Uint, ShaderResource, usage: 1,
                    data: data, pitch: TableSide * sizeof(uint));
            inputs[2] = View(device, slotTexture);
            target = Texture(device, width, height, R32Uint, UnorderedAccess);
            uav = View(device, target, unordered: true);
            staging = Texture(device, width, height, R32Uint, 0, usage: 3, cpu: CpuRead);
            Run(renderShader, inputs, uav, 0, width, height);
            var result = Read(context, target, staging, width, height);
            double drawMs = watch.Elapsed.TotalMilliseconds;
            TryQueryMemory(memoryAdapter, out var memory);
            LastFrame = LastFrame with { DrawMs = drawMs,
                ReadbackBytes = LastFrame.ReadbackBytes + (ulong)width * (ulong)height * sizeof(uint),
                AdapterUsageBytes = memory.CurrentUsage, AdapterBudgetBytes = memory.Budget };
            return result;
        } finally {
            nint empty = 0;
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(context, 71))(context, 0, 1, &empty);
            Release(inputs[3]);
            Release(inputs[2]);
            Release(inputs[1]);
            Release(mapTexture);
            Release(lookupTexture);
            Release(slotTexture);
            Release(uav);
            Release(staging);
            Release(buffer);
            Release(target);
        }
    }

    private uint[] Discover(ReadOnlySpan<nint> inputs, int width, int height, int rows) {
        nint target = 0, view = 0, staging = 0;
        try {
            target = Texture(device, TableSide, rows, R32Uint, UnorderedAccess);
            view = View(device, target, unordered: true);
            staging = Texture(device, TableSide, rows, R32Uint, 0, usage: 3, cpu: CpuRead);
            ClearUint(context, view);
            Run(discoverShader, inputs, 0, view, width, height);
            return Read(context, target, staging, TableSide, rows);
        } finally {
            Release(staging);
            Release(view);
            Release(target);
        }
    }

    private void Run(nint shader, ReadOnlySpan<nint> inputs, nint output, nint feedback, int width, int height) {
        Span<nint> outputs = stackalloc nint[2] { output, feedback };
        fixed (nint* views = inputs, uavs = outputs) {
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(context, 67))(context, 0, 4, views);
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void*, void>)Slot(context, 68))(context, 0, 2, uavs, null);
            ((delegate* unmanaged[Stdcall]<nint, nint, void*, uint, void>)Slot(context, 69))(context, shader, null, 0);
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, void>)Slot(context, 41))(
                context, (uint)(width + 7) / 8, (uint)(height + 7) / 8, 1);
            outputs.Clear();
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void*, void>)Slot(context, 68))(context, 0, 2, uavs, null);
        }
        nint* none = stackalloc nint[4] { 0, 0, 0, 0 };
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(context, 67))(context, 0, 4, none);
    }

    public void Dispose() {
        cache?.Dispose(); cache = null;
        Release(discoverShader); discoverShader = 0;
        Release(renderShader); renderShader = 0;
        Release(context); context = 0;
        Release(device); device = 0;
        Release(memoryAdapter); memoryAdapter = 0;
    }
}
