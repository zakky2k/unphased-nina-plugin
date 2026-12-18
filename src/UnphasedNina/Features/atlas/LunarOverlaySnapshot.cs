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
        var layers = AtlasOverlaySnapshot.Read(folder, "lunar");
        var features = layers.SelectMany(layer => layer.Features).Select(p =>
            new LunarFeature(p.Name, p.Kind, p.Latitude, p.Longitude, p.Diameter, p.Major)).ToArray();
        var maria = layers.SelectMany(layer => layer.Paths).Select(path =>
            path.Select(p => LunarProjection.Direction(p.Latitude, p.Longitude)).ToArray()).ToArray();
        return (features, maria);
    }
}

internal static class AtlasOverlaySnapshot {
    internal record Point(double Latitude, double Longitude);
    internal record Feature(string Name, string Kind, double Latitude, double Longitude, double Diameter, bool Major);
    internal record Layer(string Id, Feature[] Features, Point[][] Paths);

    internal static Layer[] Read(string folder, string body) {
        string path = Path.Combine(folder, LunarOverlaySnapshot.FileName);
        LunarCacheStorage.RejectLink(path);
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > LunarOverlaySnapshot.Limit) throw Invalid();
        try {
            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 12 });
            var data = document.RootElement;
            if (data.GetProperty("body").GetString() == "moon")
                throw new InvalidDataException("This overlay uses the retired 'moon' ID. Rebuild the Lunar cache from its original sources.");
            if (data.GetProperty("version").GetInt32() != LunarOverlaySnapshot.SupportedVersion ||
                data.GetProperty("body").GetString() != body ||
                data.GetProperty("coordinates").GetString() != "latitude-eastLongitude-degrees")
                throw Invalid();
            var layers = data.GetProperty("layers");
            var vectors = data.GetProperty("vectors");
            var allowed = body == "lunar"
                ? new HashSet<string> { "iau-features", "landing-sites", "lroc-maria" }
                : new HashSet<string> { "mars-landing-sites", "mars-iau-features", "mars-curiosity-track",
                    "mars-perseverance-track", "mars-opportunity-track", "mars-spirit-track" };
            if (layers.GetArrayLength() != vectors.EnumerateObject().Count()) throw Invalid();
            var result = new List<Layer>();
            foreach (var layer in layers.EnumerateArray()) {
                string key = layer.GetProperty("id").GetString();
                if (!allowed.Remove(key)) throw Invalid();
                var features = new List<Feature>();
                var paths = new List<Point[]>();
                var rows = vectors.GetProperty(key);
                if (rows.GetArrayLength() == 0 || rows.GetArrayLength() != layer.GetProperty("featureCount").GetInt32())
                    throw Invalid();
                foreach (var row in rows.EnumerateArray()) {
                    int length = row.GetArrayLength();
                    if (key == "lroc-maria" || key.EndsWith("-track", StringComparison.Ordinal)) {
                        if (length < (key == "lroc-maria" ? 6 : 4) || length % 2 != 0) throw Invalid();
                        var points = new Point[length / 2];
                        var numbers = row.EnumerateArray();
                        for (int i = 0; i < points.Length; i++) {
                            numbers.MoveNext();
                            double lat = Number(numbers.Current, 90);
                            numbers.MoveNext();
                            points[i] = new(lat, Number(numbers.Current, 180));
                        }
                        paths.Add(points);
                    } else {
                        if (length != 6) throw Invalid();
                        string name = row[0].GetString(), kind = row[1].GetString();
                        double diameter = Number(row[4], 50000);
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(kind) ||
                            name.Length > 512 || kind.Length > 512 || diameter < 0) throw Invalid();
                        features.Add(new(name, kind, Number(row[2], 90), Number(row[3], 180), diameter, row[5].GetBoolean()));
                    }
                }
                result.Add(new(key, features.ToArray(), paths.ToArray()));
            }
            if (body == "lunar" ? allowed.Count != 0 : allowed.Contains("mars-landing-sites")) throw Invalid();
            return result.ToArray();
        } catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) {
            throw new InvalidDataException("Invalid cache map overlay data.", ex);
        }
    }

    private static double Number(JsonElement item, double limit) {
        double value = item.GetDouble();
        return Math.Abs(value) <= limit ? value : throw Invalid();
    }

    private static InvalidDataException Invalid() => new("Invalid cache map overlay data.");
}
