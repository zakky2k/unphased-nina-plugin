// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Threading;

namespace Zakfo.Unphased.Features.atlas;

internal sealed class AtlasRasterTrace : IDisposable {
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("UNPHASED_TILE_TRACE") == "1";
    private static readonly AsyncLocal<AtlasRasterTrace> Current = new();
    private readonly AtlasRasterTrace previous;
    private readonly HashSet<string> levels = new(StringComparer.Ordinal);
    private readonly List<TileRead> tiles = [];
    private int opened;
    private long bytes;
    private const int MaxReportedTiles = 4096;

    private AtlasRasterTrace() {
        previous = Current.Value;
        Current.Value = this;
    }

    internal static AtlasRasterTrace Begin() => Enabled ? new() : null;

    internal static void Selected(string layer, string level) {
        if (Enabled && Current.Value is { } trace) {
            lock (trace) trace.levels.Add($"{layer}/{level}");
        }
    }

    internal static void Opened(string layer, string level, string member) {
        if (Enabled && Current.Value is { } trace) {
            lock (trace) {
                trace.opened++;
                if (trace.tiles.Count < MaxReportedTiles) trace.tiles.Add(new(layer, level, member));
            }
        }
    }

    internal static void Read(string member, long length) {
        if (Enabled && !member.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && Current.Value is { } trace)
            Interlocked.Add(ref trace.bytes, length);
    }

    internal object Snapshot() => new {
        levels = levels.Order(StringComparer.Ordinal).ToArray(),
        tiles = tiles.OrderBy(t => t.Layer, StringComparer.Ordinal).ThenBy(t => t.Level, StringComparer.Ordinal)
            .ThenBy(t => t.Member, StringComparer.Ordinal)
            .Select(t => new { layer = t.Layer, level = t.Level, member = t.Member }).ToArray(),
        opened, bytesRead = bytes
    };

    public void Dispose() => Current.Value = previous;

    private sealed record TileRead(string Layer, string Level, string Member);
}
