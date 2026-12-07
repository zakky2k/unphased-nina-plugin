// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;

namespace Zakfo.Unphased.Features.atlas {
    internal sealed record LunarRegionalPhoto(string Key, string Name, string Source, string Credit,
        string Description, double PixelsPerDegree) {
        internal static readonly LunarRegionalPhoto Wac = new("copernicus-wac-304",
            "Copernicus WAC colour + 304 ppd detail", LunarPolarPhoto.NorthSource,
            LunarPolarPhoto.NorthCredit,
            "Combines WAC colour at about 200 m/pixel with 100 m/pixel brightness detail around Copernicus.", 304);
        internal static readonly LunarRegionalPhoto Kaguya = new("copernicus-kaguya",
            "Copernicus Kaguya photo",
            "https://trek.nasa.gov/moon/TrekWS/rest/cat/abstract?label=Kaguya_TCortho_Mosaic_Global_4096ppd",
            "ISAS/JAXA SELENE Terrain Camera Ortho mosaic via NASA/JPL Moon Trek. Cropped and contrast adjusted.",
            "Blends grayscale imagery at about 21 m/pixel near Copernicus. "
            + "Kaguya brightness fades in after 2000%. Source shadows remain visible.",
            524288d / 360);
        internal static readonly LunarRegionalPhoto NativeKaguya = new("copernicus-kaguya-native",
            LunarCatalogues.Name("kaguya-source"),
            "https://data.darts.isas.jaxa.jp/pub/pds3/sln-l-tc-5-ortho-map-v2.0/",
            "ISAS/JAXA SELENE Terrain Camera Ortho Map v2.0. Native sampling and display tone adjusted.",
            "Blends fine detail from installed Kaguya regions. "
            + "Kaguya brightness fades in after 2000%. Source shadows remain visible.", 4096);
        internal const int NativeSize = 12 * 4096, NativeTileSize = 512;
        internal const int NativeMidReduction = 8, NativeOverviewReduction = 32;
        internal const int NativeTileColumns = NativeSize / NativeTileSize, NativeMidColumns = NativeTileColumns / NativeMidReduction;
        internal const int NativeEntries = NativeTileColumns * NativeTileColumns + NativeMidColumns * NativeMidColumns + 2;
        internal const long NativeFileLimit = 3L << 30;
        internal static readonly LunarRegionalPhoto[] Options = [NativeKaguya];
        internal static bool IsRetiredCache(string name) =>
            name == Wac.Key + "-installed.tiles" || name == Kaguya.Key + "-installed.tiles";
        private static string SelectionPath => Path.Combine(LunarAtlasAssets.FolderPath, "regional-photo-selected.txt");
        internal string InstalledPath => LunarPolarPhoto.CachePath(Key + "-installed");
        internal long InstalledBytes => LunarAtlasAssets.CacheBytes(InstalledPath);
        internal bool IsNativeKaguya => Key == NativeKaguya.Key;
        internal bool IsKaguya => IsNativeKaguya || Key == Kaguya.Key;
        internal bool IsInstalled => InstalledBytes > 0 || (IsNativeKaguya && LunarKaguyaProduct.HasInstalled());
        internal long FileLimit => IsNativeKaguya ? NativeFileLimit : LunarPhotoArchive.RegionalFileLimit;
        internal int? EntryLimit => IsNativeKaguya ? NativeEntries : null;

        internal static LunarRegionalPhoto Selected() {
            try {
                string key = File.ReadAllText(SelectionPath).Trim();
                return Options.SingleOrDefault(option => option.Key == key && option.IsInstalled);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return null;
            }
        }

        internal static void Select(LunarRegionalPhoto option) {
            if (option == null) {
                if (File.Exists(SelectionPath)) File.Delete(SelectionPath);
                return;
            }
            if (option != NativeKaguya) throw new ArgumentException("Only native Kaguya is available in the Atlas.", nameof(option));
            if (!option.IsInstalled) throw new FileNotFoundException("The selected regional photo cache is missing.");
            string staging = SelectionPath + "." + Guid.NewGuid().ToString("N") + ".part";
            try {
                File.WriteAllText(staging, option.Key);
                File.Move(staging, SelectionPath, overwrite: true);
            } finally {
                File.Delete(staging);
            }
        }

        internal Task ImportAsync(string source, IProgress<double> progress, CancellationToken token) =>
            LunarPolarPhoto.ImportRegionalAsync(source, InstalledPath, this, progress, token);

        internal void Remove() {
            bool selected = Equals(this, Selected());
            File.Delete(InstalledPath);
            if (selected) Select(null);
        }

        internal LunarPolarPhoto TryOpen() => LunarPolarPhoto.TryOpenRegional(InstalledPath, this);

        internal ILunarRegionalPhoto OpenLayer(bool detail) {
            LunarPolarPhoto photo = InstalledBytes > 0 ? TryOpen() : null;
            return detail && IsNativeKaguya ? new LunarKaguyaPhoto(photo) : photo;
        }
    }
}
