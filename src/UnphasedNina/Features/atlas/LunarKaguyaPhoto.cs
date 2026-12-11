// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Zakfo.Unphased.Features.atlas;

internal interface ILunarRegionalPhoto : IDisposable {
    bool IsKaguya { get; }
    int RegionalReduction(double projectedPixelRadians);
    bool TrySample(double latitude, double longitude, out float red, out float green, out float blue,
        out float weight, int reduction = 1);
    LunarPhotoLayer SampleLayer(double latitude, double longitude, float filterDegrees, int reduction);
}

internal readonly record struct LunarKaguyaProduct(int West, int North, string Catalogue = "kaguya-source") {
    internal const int SupportedVersion = 2;
    internal const int SupportedEditionVersion = 1;
    internal const string Format = "unphased-kaguya-source-v1";
    internal const string EncodedFormat = "unphased-kaguya-source-v2";
    internal const int Size = 3 * 4096;
    internal const int Columns = Size / LunarRegionalPhoto.NativeTileSize;
    internal const int MidColumns = Columns / LunarRegionalPhoto.NativeMidReduction;
    internal const int Entries = Columns * Columns + MidColumns * MidColumns + 2;
    internal const long FileLimit = 384L << 20;
    private static readonly Regex NamePattern = new(@"^TCO_MAP(?:_02|m04|e04)_([NS])(\d{2})E(\d{3})[NS]\d{2}E\d{3}SC$",
        RegexOptions.CultureInvariant);
    internal static bool IsVariant(string catalogue) => catalogue is "kaguya-morning" or "kaguya-evening";
    internal static string Folder => Path.Combine(LunarAtlasAssets.FolderPath, "kaguya-native");
    internal string Key {
        get {
            int eastPositive = (West + 360) % 360;
            string prefix = Catalogue switch { "kaguya-morning" => "TCO_MAPm04", "kaguya-evening" => "TCO_MAPe04", _ => "TCO_MAP_02" };
            return FormattableString.Invariant($"{prefix}_{Latitude(North)}E{eastPositive:000}{Latitude(North - 3)}E{eastPositive + 3:000}SC");
        }
    }

    internal bool InCopernicus => West is >= -27 and < -15 && North is > 3 and <= 15;
    internal string InstalledPath => IsVariant(Catalogue)
        ? Path.Combine(LunarAtlasAssets.FolderPath, $"archive-{Catalogue}-{Key}.tiles")
        : Path.Combine(Folder, Key + ".tiles");

    internal static IEnumerable<LunarKaguyaProduct> Installed(string catalogue = "kaguya-source") {
        string prefix = IsVariant(catalogue) ? $"archive-{catalogue}-" : "";
        string folder = prefix.Length == 0 ? Folder : LunarAtlasAssets.FolderPath;
        if (!Directory.Exists(folder)) yield break;
        foreach (string path in Directory.EnumerateFiles(folder, prefix + "*.tiles"))
            if (TryParse(Path.GetFileNameWithoutExtension(path)[prefix.Length..], out var product)
                && product.Catalogue == catalogue) yield return product;
    }

    internal static bool HasInstalled() {
        try {
            return Installed().Any();
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    internal static LunarKaguyaProduct At(double latitude, double longitude, string catalogue = "kaguya-source") =>
        new((int)Math.Floor((longitude + 180) / 3) * 3 - 180, (int)Math.Ceiling(latitude / 3) * 3, catalogue);

    internal static bool TryParse(string name, out LunarKaguyaProduct product) {
        product = default;
        var match = NamePattern.Match(name);
        if (!match.Success) return false;
        int latitude = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        int longitude = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        int north = match.Groups[1].Value == "N" ? latitude : -latitude;
        if (north is <= -90 or > 90 || longitude >= 360 || north % 3 != 0 || longitude % 3 != 0) return false;
        string catalogue = name.StartsWith("TCO_MAPm04", StringComparison.Ordinal) ? "kaguya-morning"
            : name.StartsWith("TCO_MAPe04", StringComparison.Ordinal) ? "kaguya-evening" : "kaguya-source";
        product = new((longitude + 180) % 360 - 180, north, catalogue);
        return product.Key == name;
    }

    private static string Latitude(int degrees) => FormattableString.Invariant($"{(degrees >= 0 ? 'N' : 'S')}{Math.Abs(degrees):00}");
}

/// <summary>One reader per visible source, with a bounded decoded working set per viewport.</summary>
internal sealed class LunarKaguyaPhoto : ILunarRegionalPhoto {
    private const int ReaderLimit = 32;
    private readonly LunarPolarPhoto pilot;
    private readonly string catalogue;
    private readonly HashSet<LunarKaguyaProduct> available = new();
    private readonly Dictionary<LunarKaguyaProduct, LunarPolarPhoto> readers = new();
    private readonly Queue<LunarKaguyaProduct> order = new();
    internal LunarPolarPhoto Pilot => pilot;
    internal IEnumerable<LunarKaguyaProduct> Available => available;

    internal LunarKaguyaPhoto(LunarPolarPhoto pilot, string catalogue = "kaguya-source") {
        this.pilot = pilot;
        this.catalogue = catalogue;
        try {
            available.UnionWith(LunarKaguyaProduct.Installed(catalogue));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            LunarRasterDiagnostics.Error("Unphased could not enumerate the installed Kaguya source tiles.", ex);
        }
    }

    public bool IsKaguya => true;
    public int RegionalReduction(double projectedPixelRadians) => LunarPolarPhoto.KaguyaReduction(projectedPixelRadians);

    public bool TrySample(double latitude, double longitude, out float red, out float green, out float blue,
        out float weight, int reduction = 1) {
        var sample = SampleLayer(latitude, longitude, 0, reduction);
        sample.Unpack(out red, out green, out blue, out weight);
        return weight > 0;
    }

    public LunarPhotoLayer SampleLayer(double latitude, double longitude, float filterDegrees, int reduction) {
        longitude = (longitude + 540) % 360 - 180;
        var product = LunarKaguyaProduct.At(latitude, longitude, catalogue);
        var photo = product.InCopernicus && pilot != null ? pilot : OpenProduct(product);
        if (photo == null) return default;
        var sample = photo.SampleLayer(latitude, longitude, filterDegrees, reduction, feather: false);
        if (sample.Weight <= 0) return default;

        const double feather = .02;
        double fromWest = longitude - product.West, fromNorth = product.North - latitude;
        double edge = feather;
        if (fromWest < feather && !Covered(product.West - 3, product.North)) edge = Math.Min(edge, fromWest);
        if (3 - fromWest < feather && !Covered(product.West + 3, product.North)) edge = Math.Min(edge, 3 - fromWest);
        if (fromNorth < feather && !Covered(product.West, product.North + 3)) edge = Math.Min(edge, fromNorth);
        if (3 - fromNorth < feather && !Covered(product.West, product.North - 3)) edge = Math.Min(edge, 3 - fromNorth);
        return sample with { Weight = sample.Weight * LunarShadowRelief.SmoothStep((float)(edge / feather)) };
    }

    internal LunarPolarPhoto OpenProduct(LunarKaguyaProduct product) {
        if (!available.Contains(product)) return null;
        if (!readers.TryGetValue(product, out var photo)) {
            if (readers.Count == ReaderLimit) {
                var previous = order.Dequeue();
                readers.Remove(previous, out var retired);
                retired?.Dispose();
            }
            photo = LunarPolarPhoto.TryOpenKaguya(product);
            readers.Add(product, photo);
            order.Enqueue(product);
        }
        return photo;
    }

    private bool Covered(int west, int north) {
        var neighbour = new LunarKaguyaProduct((west + 540) % 360 - 180, north, catalogue);
        return pilot != null && neighbour.InCopernicus || available.Contains(neighbour);
    }

    public void Dispose() {
        pilot?.Dispose();
        foreach (var reader in readers.Values) reader?.Dispose();
    }
}
