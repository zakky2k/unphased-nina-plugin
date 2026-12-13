// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Numerics;
using System.Text.Json;

namespace Zakfo.Unphased.Features.atlas;

internal static class LunarOverlaySnapshot {
    internal const int SupportedVersion = 1;
    internal const int Limit = 32 << 20;
    internal const string FileName = "atlas-overlays.json";

    internal static (LunarFeature[] Features, Vector3[][] Maria) Read(string folder) {
        string path = Path.Combine(folder, FileName);
        LunarCacheStorage.RejectLink(path);
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > Limit) throw Invalid();
        try {
            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 12 });
            var data = document.RootElement;
            if (data.GetProperty("version").GetInt32() != SupportedVersion ||
                data.GetProperty("body").GetString() != "moon" ||
                data.GetProperty("coordinates").GetString() != "latitude-eastLongitude-degrees")
                throw Invalid();
            var layers = data.GetProperty("layers");
            var vectors = data.GetProperty("vectors");
            var required = new HashSet<string> { "iau-features", "landing-sites", "lroc-maria" };
            if (layers.GetArrayLength() != required.Count || vectors.EnumerateObject().Count() != required.Count)
                throw Invalid();
            var features = new List<LunarFeature>();
            var maria = new List<Vector3[]>();
            foreach (var layer in layers.EnumerateArray()) {
                string key = layer.GetProperty("id").GetString();
                if (!required.Remove(key)) throw Invalid();
                var rows = vectors.GetProperty(key);
                if (rows.GetArrayLength() == 0 || rows.GetArrayLength() != layer.GetProperty("featureCount").GetInt32())
                    throw Invalid();
                foreach (var row in rows.EnumerateArray()) {
                    int length = row.GetArrayLength();
                    if (key == "lroc-maria") {
                        if (length < 6 || length % 2 != 0) throw Invalid();
                        var points = new Vector3[length / 2];
                        for (int i = 0; i < points.Length; i++)
                            points[i] = LunarProjection.Direction(Number(row[i * 2], 90), Number(row[i * 2 + 1], 180));
                        maria.Add(points);
                    } else {
                        if (length != 6) throw Invalid();
                        string name = row[0].GetString(), kind = row[1].GetString();
                        double diameter = Number(row[4], 50000);
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(kind) ||
                            name.Length > 512 || kind.Length > 512 || diameter < 0) throw Invalid();
                        features.Add(new(name, kind, Number(row[2], 90), Number(row[3], 180), diameter, row[5].GetBoolean()));
                    }
                }
            }
            return (features.ToArray(), maria.ToArray());
        } catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) {
            throw new InvalidDataException("Invalid Moon map overlay data.", ex);
        }
    }

    private static double Number(JsonElement item, double limit) {
        double value = item.GetDouble();
        return Math.Abs(value) <= limit ? value : throw Invalid();
    }

    private static InvalidDataException Invalid() => new("Invalid Moon map overlay data.");
}
