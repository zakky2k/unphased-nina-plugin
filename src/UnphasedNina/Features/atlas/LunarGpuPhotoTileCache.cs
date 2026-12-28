// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Numerics;
#if !VULKAN_TERRAIN
using static Zakfo.Unphased.Features.atlas.LunarD3D11;
#else
using Zakfo.Unphased.Core;
#endif

namespace Zakfo.Unphased.Features.atlas;

#if VULKAN_TERRAIN
internal sealed class LunarGpuPhotoTileCache(VulkanTerrain.PhotoSession session, ulong dedicatedBytes) : IDisposable {
    private readonly int maxDrawSlots = (int)Math.Clamp(dedicatedBytes / (4 * BytesPerTile), 128UL, 512UL);
    private nint Allocate(int slices) => session.Allocate(slices);
    private void Release(nint bank) => session.Release((int)bank);
    private void Copy(nint dst, int at, nint src, int from) => session.Copy((int)dst, at, (int)src, from);
    private void Upload(int slot, LunarGpuPhotoTile tile) =>
        session.Upload((int)drawTexture, slot, tile.Pixels, tile.Width, tile.Height);
#else
internal sealed unsafe class LunarGpuPhotoTileCache(nint device, nint context, ulong dedicatedBytes) : IDisposable {
    private readonly int maxDrawSlots = (int)Math.Clamp(dedicatedBytes / (4 * BytesPerTile), 128UL, 2048UL);
    private nint Allocate(int slices) => Texture(device, TileSide, TileSide, R32Uint, 0, slices: slices);
    private void Copy(nint dst, int at, nint src, int from) => CopyTile(context, dst, at, src, from);
    private void Upload(int slot, LunarGpuPhotoTile tile) =>
        UploadTile(context, drawTexture, slot, tile.Pixels, tile.Width, tile.Height);
#endif
    private const int TileSide = LunarGpuPhotoGrid.TextureTileSize;
    internal const ulong BytesPerTile = TileSide * TileSide * sizeof(uint);
    private const int BankSize = 64;

    private readonly Dictionary<TileKey, int> viewport = new();
    private readonly Dictionary<TileKey, (HistoryBank Bank, int Slot)> history = new();
    private readonly List<HistoryBank> banks = new();
    private nint drawTexture;
    private DrawSlot[] slots = [];
    private long frame;

    private readonly record struct TileKey(LunarPhotoSourceVersion Source, int X, int Y);
    private readonly record struct DrawSlot(TileKey? Key, long Used);
    private readonly record struct Load(int Slot, LunarGpuPhotoGrid Grid, TileKey Key);

    private sealed class HistoryBank(nint texture) {
        internal nint Texture { get; } = texture;
        internal TileKey[] Keys { get; } = new TileKey[BankSize];
        internal int Count { get; set; }
        internal long Used { get; set; }
    }

    internal nint DrawView { get; private set; }
    internal int AllocatedSlots => slots.Length + banks.Count * BankSize;

    internal static int BudgetSlots(ulong dedicated, ulong budget, ulong usage, int allocated) {
        // Re-add this cache's own allocations when finding room for the entire cache.
        // DXGI's remaining process budget then accounts for terrain and WPF as other usage.
        ulong otherUsage = usage - Math.Min(usage, (ulong)allocated * BytesPerTile);
        ulong localLimit = Math.Min(dedicated, budget);
        ulong room = localLimit - Math.Min(localLimit, otherUsage);
        // On roomier cards, lend more of the usable budget to retained source tiles.
        // Keep enough room for projected textures, the compositor, and shifting DXGI budgets.
        const ulong gib = 1UL << 30;
        ulong reserve = dedicated >= 8 * gib && room >= 4 * gib
            ? Math.Max(768UL * BytesPerTile, room / 20 * 3) : room - room / 4 * 3;
        return (int)Math.Min(int.MaxValue, (room - reserve) / BytesPerTile);
    }

    internal void Trim(int limit) {
        if (slots.Length > limit) ReleaseDrawTexture();
        TrimHistory((limit - slots.Length) / BankSize);
    }

    internal uint[] Populate(LunarGpuPhotoSources sources, uint[] requestedPages, int tableEntries, int limit,
        CancellationToken token, out LunarGpuPhotoStatistics stats) {
        int needed = 0;
        foreach (uint word in requestedPages) needed += BitOperations.PopCount(word);
        stats = new(needed, 0, MemoryLimitMiB: limit, AllocatedMiB: AllocatedSlots);
        if (needed > 0 && (limit < 2 || needed > Math.Min(maxDrawSlots, limit))) return null;
        EnsureDrawTexture(needed, limit);

        var pageSlots = new uint[tableEntries];
        var versions = new Dictionary<int, LunarPhotoSourceVersion>();
        var missing = new List<(int Page, LunarGpuPhotoGrid Grid, TileKey Key)>();
        int viewportHits = 0;
        long current = ++frame;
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
                var key = new TileKey(version, x, y);
                if (viewport.TryGetValue(key, out int slot)) {
                    viewportHits++;
                    slots[slot] = new(key, current);
                    pageSlots[page] = (uint)slot + 1;
                    if (history.TryGetValue(key, out var saved)) saved.Bank.Used = current;
                } else {
                    missing.Add((page, grid, key));
                }
            }
        }

        int copies = 0;
        var loads = new List<Load>();
        if (missing.Count > 0) {
            var available = Enumerable.Range(0, slots.Length).Where(slot => slots[slot].Used != current)
                .OrderBy(slot => slots[slot].Used).Take(missing.Count).ToArray();
            var placed = new Dictionary<TileKey, int>();
            foreach (var request in missing) {
                if (!placed.TryGetValue(request.Key, out int slot)) {
                    token.ThrowIfCancellationRequested();
                    slot = available[placed.Count];
                    placed.Add(request.Key, slot);
                    if (history.TryGetValue(request.Key, out var saved)) {
                        Copy(drawTexture, slot, saved.Bank.Texture, saved.Slot);
                        CommitDrawSlot(slot, request.Key, current);
                        saved.Bank.Used = current;
                        copies++;
                    } else {
                        loads.Add(new(slot, request.Grid, request.Key));
                    }
                }
                pageSlots[request.Page] = (uint)slot + 1;
            }
        }

        int historyLimit = (limit - slots.Length) / BankSize;
        ulong uploadBytes = 0;
        foreach (var load in loads) {
            token.ThrowIfCancellationRequested();
            var tile = load.Grid.ReadTile(load.Key.X, load.Key.Y);
            if (tile.Width is <= 0 or > TileSide || tile.Height is <= 0 or > TileSide || tile.Pixels.Length != tile.Width * tile.Height)
                throw new InvalidDataException("A GPU photo tile has unexpected dimensions.");
            Upload(load.Slot, tile);
            uploadBytes += (ulong)tile.Pixels.Length * sizeof(uint);
            CommitDrawSlot(load.Slot, load.Key, current);
            if (historyLimit > 0) SaveTile(load, historyLimit, current);
        }
        stats = new(needed, loads.Count, HistoryHits: copies, MemoryLimitMiB: limit, AllocatedMiB: AllocatedSlots,
            ViewportHits: viewportHits, UploadBytes: uploadBytes);
        return pageSlots;
    }

    private void EnsureDrawTexture(int needed, int limit) {
        if (slots.Length >= needed) return;
        int size = Math.Min(Math.Min(limit, maxDrawSlots), ((needed + BankSize - 1) / BankSize) * BankSize);
        ReleaseDrawTexture();
        TrimHistory((limit - size) / BankSize);
#if VULKAN_TERRAIN
        DrawView = drawTexture = Allocate(size);
#else
        drawTexture = Texture(device, TileSide, TileSide, R32Uint, ShaderResource, slices: size);
        DrawView = View(device, drawTexture);
#endif
        slots = new DrawSlot[size];
    }

    private void CommitDrawSlot(int slot, TileKey key, long used) {
        if (slots[slot].Key is { } old) viewport.Remove(old);
        slots[slot] = new(key, used);
        viewport.Add(key, slot);
    }

    private void SaveTile(Load load, int historyLimit, long used) {
        // A history bank has no shader view. It only supplies GPU-to-GPU copies into the viewport bank.
        var bank = banks.LastOrDefault(existing => existing.Count < BankSize);
        if (bank == null && banks.Count < historyLimit) {
            bank = new(Allocate(BankSize));
            banks.Add(bank);
        }
        if (bank == null) {
            bank = banks.MinBy(existing => existing.Used);
            Forget(bank);
        }
        int slot = bank.Count++;
        bank.Keys[slot] = load.Key;
        bank.Used = used;
        Copy(bank.Texture, slot, drawTexture, load.Slot);
        history.Add(load.Key, (bank, slot));
    }

    private void TrimHistory(int maxBanks) {
        while (banks.Count > maxBanks) {
            var bank = banks.MinBy(existing => existing.Used);
            Forget(bank);
            banks.Remove(bank);
            Release(bank.Texture);
        }
    }

    private void Forget(HistoryBank bank) {
        for (int i = 0; i < bank.Count; i++) history.Remove(bank.Keys[i]);
        Array.Clear(bank.Keys, 0, bank.Count);
        bank.Count = 0;
    }

    private void ReleaseDrawTexture() {
#if !VULKAN_TERRAIN
        Release(DrawView);
#endif
        DrawView = 0;
        Release(drawTexture); drawTexture = 0;
        slots = [];
        viewport.Clear();
    }

    public void Dispose() => Trim(0);
}
