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
            "Displays grayscale imagery at about 21 m/pixel near Copernicus. "
            + "Source shadows remain visible. Set Shadow intensity to 0% to see the source lighting alone.",
            524288d / 360);
        internal static readonly LunarRegionalPhoto[] Options = [Wac, Kaguya];
        private static string SelectionPath => Path.Combine(LunarAtlasAssets.FolderPath, "regional-photo-selected.txt");
        private string InstalledPath => LunarPolarPhoto.CachePath(Key + "-installed");
        internal long InstalledBytes => LunarAtlasAssets.CacheBytes(InstalledPath);

        internal static LunarRegionalPhoto Selected() {
            try {
                string key = File.ReadAllText(SelectionPath).Trim();
                return Options.SingleOrDefault(option => option.Key == key && option.InstalledBytes > 0);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return null;
            }
        }

        internal static void Select(LunarRegionalPhoto option) {
            if (option == null) {
                if (File.Exists(SelectionPath)) File.Delete(SelectionPath);
                return;
            }
            if (option.InstalledBytes == 0) throw new FileNotFoundException("The selected Copernicus cache is missing.");
            string staging = SelectionPath + "." + Guid.NewGuid().ToString("N") + ".part";
            try {
                File.WriteAllText(staging, option.Key);
                File.Move(staging, SelectionPath, overwrite: true);
            } finally {
                File.Delete(staging);
            }
        }

        internal async Task ImportAsync(string source, IProgress<double> progress, CancellationToken token) {
            Directory.CreateDirectory(LunarAtlasAssets.FolderPath);
            string staging = InstalledPath + "." + Guid.NewGuid().ToString("N") + ".part";
            try {
                await using (var input = File.OpenRead(source)) {
                    if (input.Length is <= 0 or > 32L * 1024 * 1024)
                        throw new InvalidDataException("The Copernicus test cache has an unexpected file size.");
                    await using var output = File.Create(staging);
                    await input.CopyToAsync(output, token).ConfigureAwait(false);
                }
                using (var photo = LunarPolarPhoto.OpenRegional(staging, this))
                    photo.ValidateTiles(progress, token);
                token.ThrowIfCancellationRequested();
                File.Move(staging, InstalledPath, overwrite: true);
            } finally {
                File.Delete(staging);
            }
        }

        internal void Remove() {
            bool selected = Equals(this, Selected());
            File.Delete(InstalledPath);
            if (selected) Select(null);
        }

        internal LunarPolarPhoto TryOpen() => LunarPolarPhoto.TryOpenRegional(InstalledPath, this);
    }
}
