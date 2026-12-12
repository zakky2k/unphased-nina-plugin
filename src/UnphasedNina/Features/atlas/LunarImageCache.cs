// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Text.Json;

namespace Zakfo.Unphased.Features.atlas;

internal sealed record LunarImageCache(int Version, string Label, LunarImageCache.Layer[] Layers) {
    internal const string FileName = "atlas-image-cache.json";
    internal const string SetManifestName = "atlas-cache-set.json";
    internal sealed record FileEntry(string Path, long Bytes);
    internal sealed record Layer(string Id, string Category, string Title, string Notes, FileEntry[] Files, int TileCount);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    internal static LunarImageCache ReadInstalled() {
        string folder = LunarAtlasAssets.FolderPath;
        try {
            if (ReadDescription(folder) is { } cache) return cache;
            if (LunarAtlasAssets.IsPackagedCache) {
                using var stream = File.OpenRead(Path.Combine(folder, SetManifestName));
                using var manifest = JsonDocument.Parse(stream);
                var root = manifest.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return null;
                if (root.TryGetProperty("imageCache", out var description)) {
                    var packaged = description.Deserialize<LunarImageCache>(Json);
                    if (packaged is { Version: 1, Layers: not null } && packaged.Layers.All(layer => ValidLayer(folder, layer)))
                        return packaged;
                }
                if (root.TryGetProperty("label", out var label) && label.ValueKind == JsonValueKind.String)
                    return new(1, label.GetString(), DescribeLegacy(LunarLayerRecipe.Active).ToArray());
            }
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) {
            LunarRasterDiagnostics.Error("Unphased could not read the deployed image cache description.", error);
        }
        return null;
    }

    internal static LunarImageCache ReadDescription(string folder) {
        string path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        var cache = JsonSerializer.Deserialize<LunarImageCache>(stream, Json);
        return cache is { Version: 1, Layers: not null } && cache.Layers.All(layer => ValidLayer(folder, layer)) ? cache : null;
    }

    private static bool ValidLayer(string folder, Layer layer) =>
        layer is { Files.Length: > 0, Category: "base" or "detail" or "elevation" }
        && !string.IsNullOrWhiteSpace(layer.Title) && layer.Files.All(file => {
            if (file?.Path is not { Length: > 0 } path || file.Bytes <= 0) return false;
            string name = path.StartsWith("kaguya-native/", StringComparison.Ordinal) ? path["kaguya-native/".Length..] : path;
            return name.Length > 0 && name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_')
                && name is not ("." or "..") && LunarAtlasAssets.CacheBytes(Path.Combine(folder, path)) == file.Bytes;
        });

    internal static IEnumerable<Layer> DescribeLegacy(LunarLayerRecipe recipe) {
        foreach (var asset in LunarAtlasAssets.PhotoOptions.Concat(LunarAtlasAssets.ElevationOptions)) {
            long bytes = LunarAtlasAssets.CacheBytes(asset.Path);
            if (bytes > 0) yield return new(asset.Cache, asset.Elevation ? "elevation" : "base",
                asset.Name, null, [new(asset.Cache, bytes)], 0);
        }
        foreach (var tier in LunarAtlasAssets.PolarTiers) {
            var files = tier.Caps.Select(cap => new FileEntry(cap.Cache, LunarAtlasAssets.CacheBytes(cap.Path)))
                .Where(file => file.Bytes > 0).ToArray();
            if (files.Length > 0) yield return new(tier.Key, "elevation", tier.Name, null, files, 0);
        }
        foreach (var group in LunarWacPhoto.Products.GroupBy(product => product.Pitch)) {
            var files = group.Select(product => new FileEntry(Path.GetFileName(product.InstalledPath), product.InstalledBytes))
                .Where(file => file.Bytes > 0).ToArray();
            if (files.Length > 0) yield return new($"wac-{group.Key}", "detail", LunarCatalogues.Wac(group.Key), null,
                files, files.Length);
        }
        if (LunarPolarPhoto.InstalledBytes > 0) yield return new("wac-152-north", "detail",
            LunarCatalogues.Wac(152) + " · North pole", null,
            [new(Path.GetFileName(LunarPolarPhoto.InstalledPath), LunarPolarPhoto.InstalledBytes)], 1);
        var kaguya = LunarRegionalPhoto.NativeKaguya;
        var loose = LunarKaguyaProduct.LooseInstalled("kaguya-source").ToHashSet();
        var containers = LunarKaguyaProduct.ContainedInstalled();
        var native = loose
            .Select(product => new FileEntry("kaguya-native/" + Path.GetFileName(product.InstalledPath),
                LunarAtlasAssets.CacheBytes(product.InstalledPath))).Where(file => file.Bytes > 0).ToList();
        int tileCount = native.Count + containers.Keys.Count(product => !loose.Contains(product));
        native.AddRange(containers.Values.Distinct().Select(source => new FileEntry(
            "kaguya-native/" + Path.GetFileName(source.Path), LunarAtlasAssets.CacheBytes(source.Path))));
        if (containers.Count > 0) native.Add(new("kaguya-native/" + LunarKaguyaContainer.IndexFile,
            LunarAtlasAssets.CacheBytes(Path.Combine(LunarKaguyaProduct.Folder, LunarKaguyaContainer.IndexFile))));
        if (kaguya.InstalledBytes > 0) native.Add(new(Path.GetFileName(kaguya.InstalledPath), kaguya.InstalledBytes));
        if (native.Count > 0) yield return new("kaguya-source", "detail", kaguya.Name, kaguya.Description,
            native.ToArray(), tileCount);
        foreach (string id in recipe?.ArchiveLayers ?? []) {
            var files = Directory.EnumerateFiles(LunarAtlasAssets.FolderPath, $"archive-{id}-*.tiles")
                .Select(path => new FileEntry(Path.GetFileName(path), LunarAtlasAssets.CacheBytes(path)))
                .Where(file => file.Bytes > 0).ToArray();
            bool elevation = LunarArchiveRasterSet.IsTerrain(id);
            if (files.Length > 0) yield return new(id, elevation ? "elevation" : "detail", LunarCatalogues.Name(id),
                null, files, elevation ? 0 : files.Length);
        }
    }
}
