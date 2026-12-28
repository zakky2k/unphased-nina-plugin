// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

/// <summary>Versioned, installed composition policy shared by Atlas and the preview helper.</summary>
internal sealed record LunarLayerRecipe(int Version, LunarLayerBand[] Photos, LunarLayerBand[] Terrain,
    string BrightnessReference, LunarZoomBand Wac, LunarZoomBand KaguyaDetail, LunarZoomBand KaguyaLight,
    LunarZoomBand Polar, string[] ArchiveLayers = null, LunarZoomBand ArchivePhoto = default,
    LunarZoomBand ArchiveTerrain = default, LunarPhotoTone Tone = null, Dictionary<string, LunarLayerTone> LayerTones = null) {
    internal const string FileName = "atlas-layer-recipe.json";
    internal const int SupportedVersion = 6;
    // Final texture, grading and blend eligibility is checked by the renderer.
    internal bool CanTryDockPhotoGpu => Photos is [{ Start: 0, End: 0 }]
        && ArchiveLayers?.Any(LunarArchiveRasterSet.IsPhoto) != true
        && (BrightnessReference == null || BrightnessReference == Photos[0].File)
        && GradeFor(Photos[0].File) == null;

    // A fixed elevation band has the same overview at every zoom. Blended
    // terrain and polar or archive transitions must still invalidate the mask.
    internal bool HasFixedTerrain => Terrain is [{ Start: 0, End: 0 }]
        && Polar is { Start: 0, End: 0 }
        && ArchiveLayers?.Any(LunarArchiveRasterSet.IsTerrain) != true;

    internal bool VectorBase => Photos is { Length: 0 };
    internal bool UsesSphericalTerrain => Version >= 6 && Terrain is { Length: 0 };
    internal LunarPhotoTone.Grade? GradeFor(string layer) =>
        LayerTones != null && LayerTones.TryGetValue(layer, out var tone) ? tone.CreateGrade() : null;
    private static readonly object Gate = new();
    private static string cachedPath;
    private static LunarLayerRecipe cached;

    internal static LunarLayerRecipe Active {
        get {
            string path = Path.Combine(LunarAtlasAssets.FolderPath, FileName);
            lock (Gate) {
                if (path == cachedPath) return cached;
                try {
                    cached = File.Exists(path) ? Read(path) : null;
                } catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) {
                    LunarRasterDiagnostics.Error("Unphased could not load the Atlas layer recipe.", error);
                    cached = null;
                }
                cachedPath = path;
                return cached;
            }
        }
    }

    internal static LunarLayerRecipe Read(string path, string folder = null) {
        folder ??= LunarAtlasAssets.FolderPath;
        using var stream = File.OpenRead(path);
        var recipe = JsonSerializer.Deserialize<LunarLayerRecipe>(stream,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        if (recipe == null || recipe.Version is < 1 or > SupportedVersion
            || (recipe.Version < 4 && recipe.Tone != null) || (recipe.Version == 4 && recipe.Tone == null)
            || recipe.Tone is { Valid: false }
            || !(recipe.Version >= 3 && recipe.VectorBase || ValidLayers(recipe.Photos, LunarAtlasAssets.PhotoOptions))
            || !(recipe.Version >= 5 && recipe.Terrain is { Length: 0 } || ValidLayers(recipe.Terrain, LunarAtlasAssets.ElevationOptions))
            || (recipe.UsesSphericalTerrain && recipe.ArchiveLayers?.Any(LunarArchiveRasterSet.IsTerrain) == true)
            || !recipe.Wac.Valid || !recipe.KaguyaDetail.Valid || !recipe.KaguyaLight.Valid || !recipe.Polar.Valid
            || (recipe.BrightnessReference != null &&
                !recipe.Photos.Any(layer => layer.File == recipe.BrightnessReference))
            || (recipe.Version == 1 && recipe.ArchiveLayers is { Length: > 0 })
            || (recipe.Version == 2 && recipe.ArchiveLayers is not { Length: > 0 })
            || (recipe.ArchiveLayers is { Length: > 0 } && (!recipe.ArchivePhoto.Valid || !recipe.ArchiveTerrain.Valid
                || !ValidArchiveLayers(recipe.ArchiveLayers)))
            || (recipe.LayerTones != null && (recipe.Version < 5 || !recipe.LayerTones.All(entry =>
                entry.Value is { Valid: true } && (entry.Key is "wac-152" or "wac-304" or "kaguya-source"
                || recipe.Photos.Any(layer => layer.File == entry.Key)
                || recipe.ArchiveLayers?.Contains(entry.Key) == true && LunarArchiveRasterSet.IsPhoto(entry.Key))))))
            throw new InvalidDataException("The saved Atlas layer recipe uses an unsupported policy or missing cache files.");
        return recipe;

        bool ValidLayers(LunarLayerBand[] layers, LunarAtlasAssets.NasaAsset[] supported) =>
            layers is { Length: > 0 } && layers[0] is { Start: 0, End: 0 }
            && layers.All(layer => layer != null && layer.Range.Valid &&
                supported.Any(asset => asset.Cache == layer.File && File.Exists(Path.Combine(folder, asset.Cache))))
            && layers.Select(layer => layer.File).Distinct().Count() == layers.Length;

        bool ValidArchiveLayers(string[] layers) => layers is { Length: > 0 and <= 64 }
            && layers.Distinct().Count() == layers.Length
            && layers.All(id => id is { Length: > 0 and <= 64 }
                && id.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
                && (LunarArchiveRasterSet.IsPhoto(id) || LunarArchiveRasterSet.IsTerrain(id))
                && Directory.EnumerateFiles(folder, $"archive-{id}-*.tiles").Any());
    }

    internal static void Invalidate() => UsePreviewRecipe(null, null);

    internal static void UsePreviewRecipe(string path, LunarLayerRecipe recipe) {
        lock (Gate) {
            cachedPath = path;
            cached = recipe;
        }
    }

    internal static IReadOnlyList<(LunarAtlasAssets.NasaAsset Asset, float Weight)> Layers(LunarLayerBand[] bands,
        LunarAtlasAssets.NasaAsset[] assets, double zoom) {
        var result = new List<(LunarAtlasAssets.NasaAsset, float)>();
        float remaining = 1;
        // Each incoming layer covers the preceding composition. Stop once an opaque
        // layer takes all the remaining weight so wide views only open the assets they use.
        for (int i = bands.Length - 1; i >= 0 && remaining > 0; i--) {
            float opacity = i == 0 ? 1 : bands[i].Range.Weight(zoom);
            if (opacity <= 0) continue;
            result.Add((assets.First(asset => asset.Cache == bands[i].File), remaining * opacity));
            remaining *= 1 - opacity;
        }
        return result;
    }
}

internal sealed record LunarLayerBand(string File, double Start, double End) {
    [JsonIgnore]
    internal LunarZoomBand Range => new(Start, End);
}

internal readonly record struct LunarZoomBand(double Start, double End) {
    internal bool Valid => double.IsFinite(Start) && double.IsFinite(End) && Start >= 0 && End >= Start;

    // Recipe boundaries use the displayed percent of the fitted lunar disc.
    internal float Weight(double zoom) => ViewerBlendPolicy.Weight(100 * zoom, Start, End);
}
