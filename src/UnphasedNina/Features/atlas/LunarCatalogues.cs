// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zakfo.Unphased.Features.atlas {
    internal static class LunarCatalogues {
        internal sealed record Catalogue(
            [property: JsonPropertyName("name")] string[] NameParts,
            [property: JsonPropertyName("notes")] string Notes,
            [property: JsonPropertyName("sources")] Dictionary<string, string> Sources) {
            public string Title => string.Join(" · ", NameParts);
        }

        private static readonly Dictionary<string, Catalogue> Catalogues = Load();

        private static Dictionary<string, Catalogue> Load() {
            using var source = typeof(LunarCatalogues).Assembly.GetManifestResourceStream("LunarAtlas.Catalogues.json")
                ?? throw new InvalidDataException("Missing lunar catalogue metadata.");
            return JsonSerializer.Deserialize<Dictionary<string, Catalogue>>(source)
                ?? throw new InvalidDataException("Empty lunar catalogue metadata.");
        }

        internal static string Credit(string key) =>
            key != null && Catalogues.TryGetValue(key, out var info) ? info.Title : null;
        internal static Catalogue Get(string key) => Catalogues[key];
        internal static string Name(string key) => Get(key).Title;
        internal static string Wac(int pitch) => Name($"wac-{pitch}");
    }
}
