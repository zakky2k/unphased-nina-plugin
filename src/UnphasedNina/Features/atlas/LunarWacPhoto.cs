// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;

namespace Zakfo.Unphased.Features.atlas {
    internal sealed record LunarWacProduct(string Code, int? West, bool North, int Pitch) {
        internal const int TileSize = 512;
        internal const string Format = "unphased-wac-sector-v1";
        internal bool Polar => !West.HasValue;
        internal string Key => $"wac-emp-{Code.ToLowerInvariant()}-{Pitch}";
        internal string Name => Polar ? (North ? "North polar cap" : "South polar cap")
            : $"0–60°{(North ? 'N' : 'S')}, {West}–{West + 90}°E";
        internal int Width => Polar ? (Pitch == 152 ? 9312 : 18669) : 90 * Pitch;
        internal int Height => Polar ? Width : 60 * Pitch;
        internal int EntryLimit => ((Width + TileSize - 1) / TileSize) * ((Height + TileSize - 1) / TileSize) + 1;
        internal long FileLimit => (long)Width * Height * 5 + EntryLimit * (65536L + 256) + (1L << 20);
        internal double NorthEdge => North ? 60 : 0;
        internal double ScaleKm => Pitch == 152 ? .2 : .099747863237334;
        internal double Centre => Pitch == 152 ? 4655 : 9335;
        internal string InstalledPath => LunarPolarPhoto.CachePath(Key + "-installed");
        internal long InstalledBytes => LunarAtlasAssets.CacheBytes(InstalledPath);

        internal Task ImportAsync(string source, IProgress<double> progress, CancellationToken token) =>
            LunarPolarPhoto.ImportWacAsync(source, InstalledPath, this, progress, token);
        internal LunarPolarPhoto TryOpen() => LunarPolarPhoto.TryOpenWac(InstalledPath, this);
        internal void Remove() => File.Delete(InstalledPath);
    }

    /// <summary>Open each installed projection on first use and keep only its visible decoded tiles.</summary>
    internal sealed class LunarWacPhoto : IDisposable {
        internal static readonly LunarWacProduct[] Products = (
            from north in new[] { true, false }
            from west in new int?[] { 0, 90, 180, 270, null }
            from pitch in new[] { 304, 152 }
            let hemisphere = north ? 'N' : 'S'
            let code = west.HasValue ? $"E300{hemisphere}{(west + 45) * 10:0000}" : $"P900{hemisphere}0000"
            select new LunarWacProduct(code, west, north, pitch)).ToArray();

        private static string SelectionPath => Path.Combine(LunarAtlasAssets.FolderPath, "wac-photo.enabled");
        internal static bool Enabled => File.Exists(SelectionPath) && HasInstalled;
        internal static bool HasInstalled => Products.Any(product => product.InstalledBytes > 0);
        internal static bool IncludedWithDetail(LunarWacProduct product) => product.Pitch == 152
            && Products.Any(detail => detail.Pitch == 304 && detail.Code == product.Code && detail.InstalledBytes > 0);
        private readonly LunarWacProduct[] products;
        private readonly LunarPolarPhoto[] photos = new LunarPolarPhoto[Products.Length];
        private readonly bool[] opened = new bool[Products.Length];

        private LunarWacPhoto(LunarWacProduct[] products) => this.products = products;

        internal static void Select(bool enabled) {
            if (!enabled) {
                File.Delete(SelectionPath);
                return;
            }
            Directory.CreateDirectory(LunarAtlasAssets.FolderPath);
            using var marker = File.Open(SelectionPath, FileMode.OpenOrCreate, FileAccess.Write);
        }

        internal static LunarWacPhoto OpenInstalled(bool colourOnly = false) => new(Products.Select(product =>
            (!colourOnly || product.Pitch == 152) && product.InstalledBytes > 0 ? product : null).ToArray());

        internal LunarWacProduct ProductAt(int index) => products[index];

        internal LunarPolarPhoto OpenProduct(int index) {
            if (!opened[index]) {
                photos[index] = products[index]?.TryOpen();
                opened[index] = true;
            }
            return photos[index];
        }

        internal bool TrySample(double latitude, double longitude, out float red, out float green,
            out float blue, out float weight) {
            var sample = SampleLayer(latitude, longitude, 0);
            sample.Unpack(out red, out green, out blue, out weight);
            return weight > 0;
        }

        internal LunarPhotoLayer SampleLayer(double latitude, double longitude, float filterDegrees) {
            longitude %= 360;
            if (longitude < 0) longitude += 360;
            double absolute = Math.Abs(latitude);
            int quarter = (int)(longitude / 90);
            int hemisphere = latitude >= 0 ? 0 : 5;
            bool polar = absolute >= 60;
            int sector = hemisphere + (polar ? 4 : quarter);
            var sample = SampleSector(sector, latitude, longitude, filterDegrees);
            if (sample.Weight <= 0) return default;
            return sample with { Weight = sample.Weight * EdgeWeight(absolute, longitude, quarter, hemisphere, polar) };
        }

        private LunarPhotoLayer SampleSector(int sector, double latitude, double longitude, float filterDegrees) {
            int first = sector * 2;
            for (int i = first; i < first + 2; i++) {
                var photo = OpenProduct(i);
                if (photo == null) continue;
                var sample = photo.SampleLayer(latitude, longitude, filterDegrees);
                if (sample.Weight > 0) return sample;
            }
            return default;
        }

        private float EdgeWeight(double latitude, double longitude, int quarter, int hemisphere, bool polar) {
            // Feather only at the edge of coverage. Two installed sectors meet without fading to NASA.
            const double degrees = .08;
            double edge = degrees;
            if (polar) {
                if (!HasSector(hemisphere + quarter)) edge = Math.Min(edge, latitude - 60);
            } else {
                double east = longitude - quarter * 90;
                if (!HasSector(hemisphere + (quarter + 3) % 4)) edge = Math.Min(edge, east);
                if (!HasSector(hemisphere + (quarter + 1) % 4)) edge = Math.Min(edge, 90 - east);
                if (!HasSector(5 - hemisphere + quarter)) edge = Math.Min(edge, latitude);
                if (latitude > 60 - degrees) {
                    double polarEdge = hemisphere == 0 ? 60.001 : -60.001;
                    float coverage = SampleSector(hemisphere + 4, polarEdge, longitude, 0).Weight;
                    if (coverage < 1)
                        edge = Math.Min(edge, 60 - latitude + degrees * coverage);
                }
            }
            return LunarShadowRelief.SmoothStep((float)(edge / degrees));
        }

        private bool HasSector(int sector) => products[sector * 2] != null || products[sector * 2 + 1] != null;

        public void Dispose() {
            foreach (var photo in photos) photo?.Dispose();
        }
    }
}
