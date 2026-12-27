// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Text.Json;

namespace Zakfo.Unphased.Features.atlas;

// Public catalogue facts, never derived from the archive being installed.
// Original product identity and processed file integrity are separate checks.
internal static class CacheSources {
    internal sealed record Product(string Credit, long Bytes, string Sha256);
    internal sealed record MarsProduct(string Credit, string Filename, int Resolution);
    private sealed record Index(Dictionary<string, Dictionary<string, Product>> Raster,
        Dictionary<string, MarsProduct> Mars);
    private static readonly Index Products = Load();

    private static Index Load() {
        using var stream = typeof(CacheSources).Assembly.GetManifestResourceStream("Atlas.CacheSources.json")
            ?? throw new InvalidDataException("Missing cache source catalogue.");
        return JsonSerializer.Deserialize<Index>(stream, MarsCache.Json)
            ?? throw new InvalidDataException("Empty cache source catalogue.");
    }

    internal static Product Lookup(string body, string id) {
        if (body == "venus" && id.StartsWith("sar", StringComparison.Ordinal)) id = "sar";
        return Products.Raster.GetValueOrDefault(body)?.GetValueOrDefault(id);
    }

    internal static string RasterCredit(string body, string id, string digest, long bytes) {
        var product = Lookup(body, id);
        if (product == null) return null;
        if (product.Sha256 != null && !product.Sha256.Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Unexpected source SHA-256 for {body} {id}.");
        if (bytes < 0) throw new InvalidDataException($"Invalid source size for {body} {id}.");
        if (bytes > 0 && product.Bytes > 0 && bytes != product.Bytes) {
            // Unpinned custom products can have different dimensions. Do not assign
            // the standard product's credit to a different source.
            if (product.Sha256 == null) return null;
            throw new InvalidDataException($"Unexpected source size for {body} {id}.");
        }
        return product.Credit;
    }

    internal static string MarsCredit(string catalogue) => Products.Mars[catalogue].Credit;

    internal static void CheckMars(AtlasLayer layer) {
        if (layer.Source is not { } source) return; // Older exports have no product metadata.
        var product = Products.Mars[layer.Catalogue];
        string filename = product.Filename.Replace("{tile}", layer.Key.Split(':')[1]);
        if (source.Sha256 != null && !IsDigest(source.Sha256) ||
            source.Filename != null && !filename.Equals(source.Filename, StringComparison.OrdinalIgnoreCase) ||
            source.NativeMetresPerPixel != null && source.NativeMetresPerPixel != product.Resolution ||
            source.Url != null && (!WebAddress(source.Url, out var uri) ||
                !filename.Equals(Path.GetFileName(uri.AbsolutePath), StringComparison.OrdinalIgnoreCase)) ||
            source.Publisher != null && !WebAddress(source.Publisher, out _))
            throw new InvalidDataException($"Inconsistent source metadata for {layer.Key}.");
    }

    private static bool WebAddress(string value, out Uri uri) =>
        Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme is "http" or "https";

    internal static bool IsDigest(string value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
