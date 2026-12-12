// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Zakfo.Unphased.Features.atlas;

internal sealed record LunarKaguyaContainer(string Path, string[] Products) {
    internal const int SupportedVersion = 1;
    internal const string IndexFile = "containers.json";
    private const string IndexFormat = "unphased-kaguya-container-index-v1";
    private const string ArchiveFormat = "unphased-kaguya-container-v1";
    private const int ProductLimit = 32;
    private const int IndexBytes = 1 << 20;
    private const long ArchiveBytes = (2L << 30) - 1;
    private static readonly Regex FileName = new(@"\Agroup-[0-9]{4}\.tiles\z", RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed record Index(string Format, Item[] Containers);
    private sealed record Item(string File, string[] Products);
    private sealed record Manifest(string Format, string[] Products);

    internal static bool IsArchiveName(string name) => FileName.IsMatch(name);

    internal static Dictionary<LunarKaguyaProduct, LunarKaguyaContainer> Read(string folder, bool allowMissingArchives = false) {
        var indexPath = System.IO.Path.Combine(folder, IndexFile);
        if (!File.Exists(indexPath)) return [];
        using var stream = File.Open(indexPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length is <= 0 or > IndexBytes) throw new InvalidDataException("Unexpected Kaguya container index size.");
        var index = JsonSerializer.Deserialize<Index>(stream, Json);
        if (index is not { Format: IndexFormat, Containers.Length: > 0 and <= 7200 })
            throw new InvalidDataException("Invalid Kaguya container index.");
        var result = new Dictionary<LunarKaguyaProduct, LunarKaguyaContainer>();
        var filenames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in index.Containers) {
            if (item?.File == null || !FileName.IsMatch(item.File) || !filenames.Add(item.File)
                    || item.Products is not { Length: > 0 and <= ProductLimit })
                throw new InvalidDataException("Invalid Kaguya container entry.");
            var container = new LunarKaguyaContainer(System.IO.Path.Combine(folder, item.File), item.Products);
            foreach (string key in item.Products) {
                if (key == null || !LunarKaguyaProduct.TryParse(key, out var product) || product.Catalogue != "kaguya-source"
                        || !result.TryAdd(product, container))
                    throw new InvalidDataException("Invalid or duplicate native Kaguya source in the container index.");
            }
        }
        if (allowMissingArchives) {
            foreach (var missing in result.Values.Distinct().Where(item => !File.Exists(item.Path)).ToArray())
                foreach (string key in missing.Products)
                    if (LunarKaguyaProduct.TryParse(key, out var product)) result.Remove(product);
        }
        return result;
    }

    internal static void VerifySet(string folder, IEnumerable<string> expectedFiles) {
        var containers = Read(folder).Values.Distinct().ToArray();
        if (!expectedFiles.ToHashSet(StringComparer.Ordinal).SetEquals(containers.Select(item => System.IO.Path.GetFileName(item.Path))))
            throw new InvalidDataException("The saved Kaguya containers differ from their index.");
        foreach (var container in containers)
            using (container.Open()) { }
    }

    internal ZipArchive Open() {
        int maxEntries = 1 + Products.Length * LunarKaguyaProduct.Entries * 2;
        var archive = LunarPhotoArchive.Open(Path, ArchiveBytes, maxEntries);
        try {
            byte[] data = LunarPhotoArchive.ReadEntry(archive, "manifest.json", LunarPhotoArchive.ManifestLimit);
            var manifest = JsonSerializer.Deserialize<Manifest>(data, Json);
            if (manifest is not { Format: ArchiveFormat, Products: { } products }
                    || !products.SequenceEqual(Products, StringComparer.Ordinal))
                throw new InvalidDataException("The Kaguya container manifest differs from its index.");
            return archive;
        } catch {
            archive.Dispose();
            throw;
        }
    }
}
