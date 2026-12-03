// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using System.IO;
using System.Diagnostics;
using static Zakfo.Unphased.Features.atlas.LunarD3D11;

namespace Zakfo.Unphased.Features.atlas;

internal readonly record struct LunarGpuPhotoStatistics(int RequestedTiles, int UploadedTiles,
    double VisibilityMs = 0, double PageLoadMs = 0, double DrawMs = 0);

internal sealed unsafe class LunarGpuPhotoDevice : IDisposable {
    // At most 384 MiB of photo tiles on the adapter. A crop that needs more uses the CPU reader.
    internal const int TileCapacity = 384;
    private const int TableSide = 1024;
    private nint device, context, discoverShader, renderShader, bank, bankView;
    private readonly Dictionary<PhotoTileId, int> resident = new();
    private readonly PhotoTileId?[] slotKeys = new PhotoTileId?[TileCapacity];
    private readonly long[] usedOn = new long[TileCapacity];
    private long frameNumber;

    private readonly record struct PhotoTileId(LunarPhotoSourceVersion Version, int X, int Y);
    private readonly record struct TileRequest(int Page, LunarGpuPhotoGrid Grid, PhotoTileId Id);

    internal LunarGpuPhotoDevice(string shader) {
        try {
            Adapter = CreateDevice(out device, out context);
            discoverShader = Compile(device, shader, "discover");
            renderShader = Compile(device, shader, "render");
            const int tileSize = LunarGpuPhotoGrid.TextureTileSize;
            bank = Texture(device, tileSize, tileSize, R32Uint, ShaderResource, slices: TileCapacity);
            bankView = View(device, bank);
        } catch {
            Dispose();
            throw;
        }
    }

    internal string Adapter { get; }
    internal LunarGpuPhotoStatistics LastFrame { get; private set; }

    internal uint[] Render(LunarGpuPhotoSources sources, ReadOnlySpan<float> constants, int width, int height,
        CancellationToken token) {
        LastFrame = default;
        Vector4[] maps = sources.Description();
        int mapRows = maps.Length / LunarGpuPhotoSources.MapColumns;
        int slotRows = (sources.PageCount + TableSide - 1) / TableSide;
        int requestRows = (sources.PageCount + TableSide * 32 - 1) / (TableSide * 32);
        if (mapRows > 16384 || slotRows > 16384) return null;

        nint mapTexture = 0, lookupTexture = 0, slotTexture = 0, uav = 0, staging = 0, buffer = 0, target = 0;
        Span<nint> inputs = stackalloc nint[4] { bankView, 0, 0, 0 };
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
            var pageSlots = PopulateBank(sources, pages, slotRows, token);
            double pageLoadMs = watch.Elapsed.TotalMilliseconds;
            if (pageSlots == null) return null;
            watch.Restart();
            fixed (uint* data = pageSlots)
                slotTexture = Texture(device, TableSide, slotRows, R32Uint, ShaderResource, usage: 1,
                    data: data, pitch: TableSide * sizeof(uint));
            inputs[2] = View(device, slotTexture);
            target = Texture(device, width, height, R32Uint, UnorderedAccess);
            uav = View(device, target, unordered: true);
            staging = Texture(device, width, height, R32Uint, 0, usage: 3, cpu: CpuRead);
            Run(renderShader, inputs, uav, 0, width, height);
            var result = Read(context, target, staging, width, height);
            LastFrame = LastFrame with { VisibilityMs = visibilityMs, PageLoadMs = pageLoadMs,
                DrawMs = watch.Elapsed.TotalMilliseconds };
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

    private uint[] PopulateBank(LunarGpuPhotoSources sources, uint[] requestedPages, int rows, CancellationToken token) {
        int needed = 0;
        foreach (uint word in requestedPages) needed += BitOperations.PopCount(word);
        if (needed > TileCapacity) return null;

        var pageSlots = new uint[checked(rows * TableSide)];
        var versions = new Dictionary<int, LunarPhotoSourceVersion>();
        var missing = new List<TileRequest>();
        long current = ++frameNumber;
        for (int i = 0; i < requestedPages.Length; i++) {
            uint remaining = requestedPages[i];
            while (remaining != 0) {
                int page = i * 32 + BitOperations.TrailingZeroCount(remaining);
                remaining &= remaining - 1;
                var (grid, source, x, y) = sources.Page(page);
                if (!versions.TryGetValue(source, out var version)) {
                    version = grid.Version();
                    if (version.Path != null) version = version with { CacheRevision = sources.CacheRevision };
                    versions.Add(source, version);
                }
                var id = new PhotoTileId(version, x, y);
                if (!resident.TryGetValue(id, out int slot)) {
                    missing.Add(new(page, grid, id));
                    continue;
                }
                usedOn[slot] = current;
                pageSlots[page] = (uint)slot + 1;
            }
        }

        if (missing.Count > 0) {
            var free = Enumerable.Range(0, TileCapacity).Where(slot => usedOn[slot] != current)
                .OrderBy(slot => usedOn[slot]).Take(missing.Count).ToArray();
            for (int i = 0; i < missing.Count; i++) {
                token.ThrowIfCancellationRequested();
                var request = missing[i];
                int slot = free[i];
                var tile = request.Grid.ReadTile(request.Id.X, request.Id.Y);
                if (tile.Width is <= 0 or > LunarGpuPhotoGrid.TextureTileSize
                    || tile.Height is <= 0 or > LunarGpuPhotoGrid.TextureTileSize
                    || tile.Pixels.Length != tile.Width * tile.Height)
                    throw new InvalidDataException("A GPU photo tile has unexpected dimensions.");
                if (slotKeys[slot] is { } old) resident.Remove(old);
                slotKeys[slot] = null;
                UploadTile(context, bank, slot, tile.Pixels, tile.Width, tile.Height);
                resident.Add(request.Id, slot);
                slotKeys[slot] = request.Id;
                pageSlots[request.Page] = (uint)slot + 1;
                usedOn[slot] = current;
            }
        }
        LastFrame = new(needed, missing.Count);
        return pageSlots;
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
        Release(bankView); bankView = 0;
        Release(bank); bank = 0;
        Release(discoverShader); discoverShader = 0;
        Release(renderShader); renderShader = 0;
        Release(context); context = 0;
        Release(device); device = 0;
    }
}
