// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NINA.Core.Utility;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// Optional, user-initiated upgrades for the lunar atlas. Downloads are
    /// verified against the expected source and converted once into local caches;
    /// nothing here ever runs unattended and the plugin works fully without these files.
    /// </summary>
    internal static class LunarAtlasAssets {
        private const string SvsBase = "https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/";
        // The polar elevation grids are not an SVS render: they come straight from the PDS Geosciences
        // Node, which is where the LOLA team's own gridded products live.
        private const string LolaBase =
            "https://pds-geosciences.wustl.edu/lro/lro-l-lola-3-rdr-v1/lrolol_1xxx/data/lola_gdr/polar/img/";
        internal const string Full2025Photo = "lroc_color_16bit_srgb.tif";

        internal const string ElevationFile = "ldem_16_uint.tif";
        internal const string ElevationSha256 = "45A2B32D56E81ED30DB07FEAD8ABC842B249B6511219D9CA2C53F81BC2DC5D62";
        internal const int ElevationWidth = 5760, ElevationHeight = 2880;

        internal const string ColorFile = "lroc_color_poles_16k.tif";
        internal const string ColorSha256 = "DBFF4356479764D89F9FD7722140043EDDBC2CAFBAD4DEC5950858E2DF77AC54";
        internal const int ColorWidth = 16384, ColorHeight = 8192;

        // The 8K mosaic that earlier releases carried inside the assembly. It is now an upgrade like
        // the others: the bundled texture is the 4K derivative every install can hold.
        internal const string Color8kFile = "lroc_color_poles_8k.tif";
        internal const string Color8kSha256 = "4AF8B0CD4D50C30851359D98E7E72040240DD8D03256B58B345B5B76E9EDB4EF";
        internal const int Color8kWidth = 8192, Color8kHeight = 4096;
        internal const string HighColorCache = "color-16k.jpg";

        internal sealed record NasaAsset(string Name, string File, string Checksum, string Cache, int Width,
            int Height, string Size, long Bytes, long ConvertedBytes, bool Elevation, bool Tiled) {
            // Set for mosaics whose samples are 16-bit and whose raw high byte is noticeably
            // brighter than the 2019 reference; the renderer balances them with a tone curve.
            internal bool Source16Bit { get; init; }
            // A polar cap is the same kind of asset with a different home and a different reading of its
            // Width and Height: they are the sides of a square in polar stereographic projection, not the
            // edges of an equirectangular map.
            internal bool Polar { get; init; }
            internal string Base { get; init; }
            internal string Url => (Base ?? SvsBase) + File;
            internal string Path => System.IO.Path.Combine(FolderPath, Cache);
            internal string MenuText => $"{Name} · {Width:N0} × {Height:N0} · {Size}";

            // ConvertedBytes is what the installed cache actually measures, taken from copies installed
            // on a real machine rather than estimated - see the table in
            // docs/LUNAR-ATLAS-VALIDATION.md. The 2025 mosaic is the reason it is worth recording: 2.4 GiB
            // of source becomes 60 MB of cache, so a single figure covering both routes overstates what
            // is needed by gigabytes.
            //
            // A download holds the fetched source and the converted cache on disk at the same time, so
            // it must fit both plus a quarter extra for the scratch copies. A hand-fetched file is
            // already on the drive, so only the cache still has to fit. The 64 MiB floor keeps room for
            // the scratch files whatever the map turns out to be.
            private long Margin(long needed) => Math.Max(64L << 20, (long)(needed * .25));
            internal long MinimumFreeBytes => Bytes + ConvertedBytes + Margin(Bytes + ConvertedBytes);
            internal long LocalFreeBytes => ConvertedBytes + Margin(ConvertedBytes);
        }

        internal static readonly NasaAsset[] ElevationOptions = [
            new(LunarCatalogues.Name("elevation-16"), ElevationFile, ElevationSha256, "elevation-16.zlib",
                ElevationWidth, ElevationHeight, "31.7 MiB", 33_201_026, 29_586_733, true, false),
            new(LunarCatalogues.Name("elevation-64"), "ldem_64_uint.tif", "0F40BCE8B42864DEDDB6943A38474879E691D5B20647AA5E54C2612B23106499", "elevation-64.tiles",
                23040, 11520, "506.3 MiB", 530_934_146, 460_742_653, true, true)
        ];

        // LOLA's polar grids are signed half-metre heights against a reference radius of 1737.4 km, while
        // the elevation caches this plugin already holds are unsigned half-metres against 1727.4 km - see
        // LunarElevation.Decode and LunarShadowRelief.ElevationDatumKm. The two datums are exactly 10 km
        // apart, so the ingest shifts every sample by 20,000 half-metres. Without that shift the caps would
        // sit 10 km above the rest of the Moon and every polar shadow would be wrong.
        internal const int PolarDatumHalfMetres = 20_000;

        // Sizes and fingerprints measured on the published files on 2026-12-01, not from a product page.
        // ConvertedBytes is the cache each conversion actually produced, measured the same way every other
        // map's figure was: 110.9 MiB of signed samples becomes 92 to 96 MiB of 120 m tiles, and 443 MiB
        // becomes 336 to 352 MiB at 60 m.
        internal static readonly NasaAsset PolarNorth120 = new(LunarCatalogues.Name("lola-120") + " · North pole", "ldem_75n_120m.img",
            "75C4F50576E763761DBCC73638D1EB65A3C3C73A54127FC8B5E1672829CF7FB1", "polar-120n.tiles",
            7624, 7624, "110.9 MiB", 116_250_752, 96_929_538, true, true) { Polar = true, Base = LolaBase };
        internal static readonly NasaAsset PolarSouth120 = new(LunarCatalogues.Name("lola-120") + " · South pole", "ldem_75s_120m.img",
            "AE3AFC3C75C33D43666CA06C83CA08F0B12EF03B7D36D2D791D972730794391B", "polar-120s.tiles",
            7624, 7624, "110.9 MiB", 116_250_752, 100_900_471, true, true) { Polar = true, Base = LolaBase };
        internal static readonly NasaAsset PolarNorth60 = new(LunarCatalogues.Name("lola-60") + " · North pole", "ldem_75n_60m.img",
            "16412A3729955825284306010BFCB015F0D3BC716C34160EB2D6EFC134162776", "polar-60n.tiles",
            15248, 15248, "443.4 MiB", 465_003_008, 352_171_797, true, true) { Polar = true, Base = LolaBase };
        internal static readonly NasaAsset PolarSouth60 = new(LunarCatalogues.Name("lola-60") + " · South pole", "ldem_75s_60m.img",
            "D6D65D69C81AF3936CC667CED1C0BB1DCD2486F8BBB6215EDE0645177DAC6CE2", "polar-60s.tiles",
            15248, 15248, "443.4 MiB", 465_003_008, 368_692_023, true, true) { Polar = true, Base = LolaBase };

        /// <summary>
        /// A polar upgrade is always both caps: one pole alone would leave the atlas blending fine
        /// terrain on one side of the disc and coarse terrain on the other, and an observer would read
        /// that as a rendering fault rather than a half-installed map.
        /// </summary>
        internal sealed record PolarTier(string Name, string Key, string Size, int PixelMetres,
            NasaAsset North, NasaAsset South) {
            internal string MenuText => $"{Name} · 75 to 90° both caps · {Size}";
            internal NasaAsset[] Caps => [North, South];
            internal bool Installed => File.Exists(North.Path) && File.Exists(South.Path);
            internal bool SourcesPresent => File.Exists(SourcePath(North)) && File.Exists(SourcePath(South));
            internal long CacheBytes => CacheBytes(North.Path) + CacheBytes(South.Path);
            internal long ConvertedBytes => Caps.Sum(cap => cap.ConvertedBytes);
            internal long DownloadFreeBytes => Caps.Sum(cap => cap.MinimumFreeBytes);
            internal long LocalFreeBytes => Caps.Sum(cap => cap.LocalFreeBytes);
        }

        // The popup hands over the directory rather than one file, because the decision covers two files
        // and the listing shows both names, both sizes and the label beside them.
        internal const string PolarDirectoryUrl =
            "https://pds-geosciences.wustl.edu/lro/lro-l-lola-3-rdr-v1/lrolol_1xxx/data/lola_gdr/polar/img/";

        internal static readonly PolarTier[] PolarTiers = [
            new(LunarCatalogues.Name("lola-120"), "polar-120", "221.7 MiB", 120, PolarNorth120, PolarSouth120),
            new(LunarCatalogues.Name("lola-60"), "polar-60", "886.9 MiB", 60, PolarNorth60, PolarSouth60)
        ];

        internal static readonly NasaAsset[] PhotoOptions = [
            new(LunarCatalogues.Name("nasa-2019-8k"), Color8kFile, Color8kSha256, "color-8k.jpg",
                Color8kWidth, Color8kHeight, "48.3 MiB", 50_641_970, 7_612_126, false, false),
            new(LunarCatalogues.Name("nasa-2019-16k"), ColorFile, ColorSha256, "color-16k.jpg",
                ColorWidth, ColorHeight, "178.3 MiB", 187_004_094, 27_083_230, false, false),
            new(LunarCatalogues.Name("nasa-2019-27k"), "lroc_color_poles.tif", "15A6B44B26DC963123EA6E14C4E1E193DAA00162D8B40AC36BF3CC0E0740D287", "color-2019-full.tiles",
                27360, 13680, "494.1 MiB", 518_090_428, 78_812_781, false, true),
            new(LunarCatalogues.Name("nasa-2025"), Full2025Photo, "4BE1ED002F72C2A96AB245AF64CF8A84C560D5498A2A7E7E3B568D38E2833752", "color-2025-full.tiles",
                27360, 13680, "2.4 GiB", 2_618_490_100, 62_738_936, false, true) { Source16Bit = true }
        ];

        internal static string FolderPath { get; set; } = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unphased", "lunar-atlas");
        internal static event Action CacheSelectionChanged;
        internal static int CacheSelectionRevision { get; private set; }

        internal static void UseBestInstalledCaches() {
            Select(false, PhotoOptions.LastOrDefault(option => File.Exists(option.Path)));
            Select(true, ElevationOptions.LastOrDefault(option => File.Exists(option.Path)));
            SelectPolar(PolarTiers.LastOrDefault(tier => tier.Installed));
            LunarPolarPhoto.SelectInstalled(LunarPolarPhoto.InstalledBytes > 0);
            LunarWacPhoto.Select(LunarWacPhoto.HasInstalled);
            LunarElevation.Invalidate();
            LunarAtlasRenderer.InvalidateColor();
            CacheSelectionRevision++;
            CacheSelectionChanged?.Invoke();
        }

        // Named rather than indexed: the menu now runs smallest to largest, so the first entry is no
        // longer the deep cache the render smoke test pins.
        internal static string ColorCachePath => System.IO.Path.Combine(FolderPath, HighColorCache);
        internal static string RobbinsCachePath => System.IO.Path.Combine(FolderPath, "robbins-v1.gz");

        internal const string RobbinsUrl = "https://astrogeology.usgs.gov/ckan/dataset/f89f5478-b69a-486c-b9b5-30d7b0c5ad2b/resource/c4f25cc2-4f8a-4207-a845-5e176da3ac5a/download/lunar_crater_database_robbins_2018";
        internal const string RobbinsSha256 = "694137E141138892555D0F976446875331D3317EA506DDF055D91B917CA307AB";

        internal static bool ColorInstalled => File.Exists(ColorCachePath);

        internal static long CacheBytes(string path) {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0;
        }

        /// <summary>
        /// Where a source file the observer fetched by hand would sit: the published NASA file name,
        /// in the same folder as the converted caches. Existence is only a hint - nothing is converted
        /// from it until the pinned fingerprint has been checked over the whole file.
        /// </summary>
        internal static string SourcePath(NasaAsset asset) => System.IO.Path.Combine(FolderPath, asset.File);

        internal static bool SourcePresent(NasaAsset asset) {
            try {
                return File.Exists(SourcePath(asset));
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                LunarRasterDiagnostics.Error("Unphased could not look for a hand-fetched lunar map.", ex);
                return false;
            }
        }

        private static string SelectionPath(bool elevation) =>
            System.IO.Path.Combine(FolderPath, elevation ? "elevation-selected.txt" : "photo-selected.txt");

        internal static NasaAsset? Selected(bool elevation) {
            var options = elevation ? ElevationOptions : PhotoOptions;
            var selection = SelectionPath(elevation);
            try {
                using var file = File.Open(selection, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var reader = new StreamReader(file);
                var name = reader.ReadLine();
                if (name == "bundled") return null;
                var selected = options.FirstOrDefault(option => option.Cache == name && File.Exists(option.Path));
                if (selected != null) return selected;
            } catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
                // Earlier revisions did not persist a selection.
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                LunarRasterDiagnostics.Error("Unphased could not read the lunar atlas map selection.", ex);
            }
            return options.LastOrDefault(option => File.Exists(option.Path));
        }

        internal static void Select(bool elevation, NasaAsset? option) {
            Directory.CreateDirectory(FolderPath);
            var path = SelectionPath(elevation);
            var pending = path + "." + Guid.NewGuid().ToString("N") + ".part";
            try {
                File.WriteAllText(pending, option?.Cache ?? "bundled");
                File.Move(pending, path, true);
            } finally {
                File.Delete(pending);
            }
        }

        // The polar overlay is chosen independently of the base elevation grid, so it has its own
        // selection file: a machine can hold the 60 m caps and still run the 16 ppd overview everywhere
        // else, and turning the caps off must not forget which base grid was in use.
        private static string PolarSelectionPath => System.IO.Path.Combine(FolderPath, "polar-selected.txt");

        internal static PolarTier? SelectedPolar() {
            try {
                using var file = File.Open(PolarSelectionPath, FileMode.Open, FileAccess.Read,
                    FileShare.Read | FileShare.Delete);
                using var reader = new StreamReader(file);
                var key = reader.ReadLine();
                if (key == "off") return null;
                var tier = PolarTiers.FirstOrDefault(option => option.Key == key && option.Installed);
                if (tier != null) return tier;
            } catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
                // No polar terrain has been chosen on this machine yet.
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                LunarRasterDiagnostics.Error("Unphased could not read the polar terrain selection.", ex);
            }
            return PolarTiers.LastOrDefault(option => option.Installed);
        }

        internal static void SelectPolar(PolarTier? tier) {
            Directory.CreateDirectory(FolderPath);
            var pending = PolarSelectionPath + "." + Guid.NewGuid().ToString("N") + ".part";
            try {
                File.WriteAllText(pending, tier?.Key ?? "off");
                File.Move(pending, PolarSelectionPath, true);
            } finally {
                File.Delete(pending);
            }
        }

        internal static async Task DownloadPolarAsync(PolarTier tier, IProgress<double> progress,
            CancellationToken token) {
            foreach (var (cap, part) in tier.Caps.Select((cap, index) => (cap, index * .5)))
                await DownloadAsync(cap, new HalfProgress(progress, part, .5), token);
        }

        internal static async Task InstallLocalPolarAsync(PolarTier tier, IProgress<double> progress,
            CancellationToken token) {
            var missing = tier.Caps.FirstOrDefault(cap => !File.Exists(SourcePath(cap)));
            if (missing != null)
                throw new FileNotFoundException(
                    $"Both caps have to be in the folder. {missing.File} is not there.", SourcePath(missing));
            foreach (var (cap, part) in tier.Caps.Select((cap, index) => (cap, index * .5)))
                await InstallLocalAsync(cap, new HalfProgress(progress, part, .5), token);
        }

        // One bar across two files: each cap reports 0 to 1 and the pair reports 0 to 1, so the progress
        // the observer watches does not jump back half way when the second cap starts.
        private sealed class HalfProgress(IProgress<double> outer, double from, double span) : IProgress<double> {
            public void Report(double value) => outer.Report(from + Math.Clamp(value, 0, 1) * span);
        }

        internal static async Task DownloadAsync(NasaAsset asset, IProgress<double> progress, CancellationToken token) {
            Directory.CreateDirectory(FolderPath);
            var drive = new DriveInfo(System.IO.Path.GetPathRoot(FolderPath));
            if (drive.AvailableFreeSpace < asset.MinimumFreeBytes)
                throw new IOException("The lunar atlas cache drive does not have enough free space.");
            await FetchAndConvertAsync(asset.Url, asset.Path, asset.Bytes, asset.Checksum, progress, token,
                (stream, path, cancel) => ConvertNasa(stream, path, asset, cancel));
        }

        /// <summary>
        /// Install from a copy the observer already put in the cache folder, instead of fetching it
        /// again: verify the pinned SHA-256 across the whole file, convert it locally, then discard the
        /// source exactly as a download would. A matching file name is never enough on its own, and a
        /// file that fails the hash leaves no cache behind.
        /// </summary>
        internal static async Task InstallLocalAsync(NasaAsset asset, IProgress<double> progress,
            CancellationToken token) {
            var source = SourcePath(asset);
            if (!File.Exists(source))
                throw new FileNotFoundException("The local copy of the lunar map is no longer in the folder.", source);
            var drive = new DriveInfo(System.IO.Path.GetPathRoot(FolderPath));
            // The source is already on this drive, so it is not asked for again: only the converted
            // cache and the scratch copies still have to fit.
            if (drive.AvailableFreeSpace < asset.LocalFreeBytes)
                throw new IOException("The lunar atlas cache drive does not have enough free space.");
            var cachePart = asset.Path + "." + Guid.NewGuid().ToString("N") + ".part";
            try {
                await VerifyLocalAsync(source, asset.Bytes, asset.Checksum, progress, token);
                progress.Report(1);
                using (var input = File.OpenRead(source))
                    ConvertNasa(input, cachePart, asset, token);
                token.ThrowIfCancellationRequested();
                File.Move(cachePart, asset.Path, true);
                Logger.Info($"Unphased installed {asset.Cache} from the local copy of {asset.File}.");
                try {
                    File.Delete(source);
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    // The map is installed; a source file Explorer or antivirus still holds open is a
                    // cleanup note, not a failed install, and must not be reported as a bad fingerprint.
                    LunarRasterDiagnostics.Error($"Unphased installed {asset.Cache} but could not discard {source}.", ex);
                }
            } finally {
                File.Delete(cachePart);
            }
        }

        private static async Task VerifyLocalAsync(string path, long bytes, string checksum,
            IProgress<double> progress, CancellationToken token) {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != bytes)
                throw new InvalidDataException(
                    $"The local file is {info.Length:N0} bytes; NASA publishes {bytes:N0} for it.");
            await using var input = File.OpenRead(path);
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, token)) > 0) {
                token.ThrowIfCancellationRequested();
                hasher.AppendData(buffer, 0, read);
                done += read;
                progress.Report(Math.Min(.9, (double)done / bytes));
            }
            if (Convert.ToHexString(hasher.GetHashAndReset()) != checksum)
                throw new InvalidDataException("The local file did not match the SHA-256 NASA publishes for it.");
        }

        internal static Task DownloadRobbinsAsync(IProgress<double> progress, CancellationToken token) =>
            FetchAndConvertAsync(RobbinsUrl, RobbinsCachePath, 96_227_201, RobbinsSha256,
                progress, token, LunarCraterCatalog.ConvertArchive);

        internal static void ConvertNasa(Stream tif, string path, NasaAsset asset, CancellationToken token, int? jpegQuality = null) {
            if (asset.Polar) {
                // Stored in its own projection rather than resampled into an equirectangular band: an
                // equirect strip at 120 m would have to be sampled at 120 m per degree of longitude at the
                // cap edge and at the pole, which is a factor of nearly four in width for nothing. The
                // shading pass projects the few points it needs instead.
                var cap = new LolaPolarGrid(tif, asset.Width);
                LunarRasterCache.Convert(asset.Width, asset.Height, path, true, token,
                    (y, rows, band) => cap.ReadCacheBand(y, rows, band, PolarDatumHalfMetres, token));
                return;
            }
            if (asset.File == Full2025Photo) {
                var rgb = new LunarRgb48Tiff(tif, asset.Width, asset.Height);
                LunarRasterCache.Convert(asset.Width, asset.Height, path, false, token,
                    (y, rows, band) => rgb.ReadBand(y, rows, band, token), jpegQuality ?? 92);
                return;
            }
            var decoder = new TiffBitmapDecoder(tif, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth != asset.Width || frame.PixelHeight != asset.Height)
                throw new InvalidDataException("NASA TIFF has an unexpected size.");
            if (asset.Tiled) {
                var format = asset.Elevation ? PixelFormats.Gray16 : PixelFormats.Bgr24;
                var source = new FormatConvertedBitmap(frame, format, null, 0);
                LunarRasterCache.Convert(source, path, asset.Elevation, token, jpegQuality ?? 92);
            } else if (asset.Elevation) {
                SaveElevation(frame, path, token);
            } else {
                SaveColor(frame, path, jpegQuality ?? 90);
            }
        }

        // NASA uint16 heights use half-metres relative to a radius of 1727.4 km.
        private static void SaveElevation(BitmapSource frame, string cachePath, CancellationToken token) {
            var gray = new FormatConvertedBitmap(frame, PixelFormats.Gray16, null, 0);
            using var file = File.Create(cachePath);
            using var zlib = new ZLibStream(file, CompressionMode.Compress, true);
            int stride = gray.PixelWidth * 2;
            var row = new byte[stride];
            for (int y = 0; y < gray.PixelHeight; y++) {
                token.ThrowIfCancellationRequested();
                gray.CopyPixels(new Int32Rect(0, y, gray.PixelWidth, 1), row, stride, 0);
                zlib.Write(row);
            }
        }

        /// <summary>
        /// Re-encodes a NASA RGB TIFF as an optimized JPEG (quality 90) for the photo cache,
        /// which keeps the installed upgrade smaller than the original download.
        /// </summary>
        private static void SaveColor(BitmapSource frame, string cachePath, int jpegQuality) {
            var encoder = new JpegBitmapEncoder { QualityLevel = jpegQuality };
            encoder.Frames.Add(BitmapFrame.Create(frame));
            using var file = File.Create(cachePath);
            encoder.Save(file);
        }

        /// <summary>The high-resolution photo texture, or null when it has not been installed.</summary>
        internal static LunarAtlasRenderer.PhotoTexture? HighColor() => ReadPhoto(Selected(false));

        internal static LunarAtlasRenderer.PhotoTexture? ReadPhoto(NasaAsset? asset) {
            if (asset == null) return null;
            var tone = asset.Source16Bit ? LunarAtlasRenderer.Bright16BitTone : null;
            try {
                if (asset.Tiled) return LunarRasterCache.ReadPreview(asset.Path, stream => {
                    using var jpeg = new MemoryStream();
                    stream.CopyTo(jpeg);
                    jpeg.Position = 0;
                    return LunarAtlasRenderer.LoadColor(jpeg, asset.Width / 4) with { DetailAsset = asset, Tone = tone };
                });
                using var stream = File.Open(asset.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return LunarAtlasRenderer.LoadColor(stream, asset.Width) with { Tone = tone };
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or NotSupportedException) {
                LunarRasterDiagnostics.Error("Unphased could not load the selected lunar photo cache.", ex);
                return null;
            }
        }

        private static async Task FetchAndConvertAsync(string url, string cache, long bytes, string checksum,
            IProgress<double> progress,
            CancellationToken token, Action<Stream, string, CancellationToken> convert) {
            Directory.CreateDirectory(FolderPath);
            var cachePart = cache + "." + Guid.NewGuid().ToString("N") + ".part";
            var download = cachePart + ".download";
            try {
                await FetchAsync(url, download, bytes, checksum, progress, token);
                progress.Report(1);
                using (var source = File.OpenRead(download))
                    convert(source, cachePart, token);
                token.ThrowIfCancellationRequested();
                File.Move(cachePart, cache, true);
                Logger.Info($"Unphased installed the optional lunar detail file {System.IO.Path.GetFileName(cache)}.");
            } finally {
                File.Delete(download);
                File.Delete(cachePart);
            }
        }

        internal static async Task FetchAsync(string url, string part, long total, string checksum,
            IProgress<double> progress, CancellationToken token) {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(1) };
            await using var output = File.Create(part);
            var buffer = new byte[1 << 16];
            string revision = null;
            for (int attempt = 0; output.Position < total; attempt++) {
                try {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    if (output.Position > 0) {
                        request.Headers.Range = new RangeHeaderValue(output.Position, null);
                        if (revision != null) request.Headers.IfRange = new RangeConditionHeaderValue(EntityTagHeaderValue.Parse(revision));
                    }
                    using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                    response.EnsureSuccessStatusCode();
                    if (response.StatusCode == HttpStatusCode.PartialContent) {
                        var range = response.Content.Headers.ContentRange;
                        if (range?.From != output.Position || range?.Length != total ||
                            (revision != null && response.Headers.ETag?.ToString() != revision))
                            throw new InvalidDataException("The resumed lunar atlas download does not match the expected file.");
                    } else {
                        if (response.Content.Headers.ContentLength is long length && length != total)
                            throw new InvalidDataException("The lunar atlas download has an unexpected size.");
                        output.SetLength(0);
                        output.Position = 0;
                        revision = response.Headers.ETag is { IsWeak: false } tag ? tag.ToString() : null;
                    }
                    await CopyDownloadAsync(response, output, total, buffer, progress, token);
                } catch (Exception ex) when (attempt < 3 && !token.IsCancellationRequested &&
                    ex is IOException or HttpRequestException or OperationCanceledException) {
                    await Task.Delay(750, token);
                }
            }
            output.Position = 0;
            var hash = await SHA256.HashDataAsync(output, token);
            if (Convert.ToHexString(hash) != checksum)
                throw new InvalidDataException($"The download from {url} did not match its pinned hash.");
        }

        private static async Task CopyDownloadAsync(HttpResponseMessage response, Stream output, long total, byte[] buffer,
            IProgress<double> progress, CancellationToken token) {
            await using var source = await response.Content.ReadAsStreamAsync(token);
            using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            long nextReport = output.Position;
            while (true) {
                readTimeout.CancelAfter(TimeSpan.FromSeconds(45));
                int read = await source.ReadAsync(buffer, readTimeout.Token);
                if (read == 0) break;
                if (output.Position + read > total)
                    throw new InvalidDataException("The lunar atlas download exceeded its expected size.");
                await output.WriteAsync(buffer.AsMemory(0, read), token);
                if (output.Position < total && output.Position >= nextReport) {
                    progress.Report((double)output.Position / total);
                    nextReport = output.Position + (1 << 20);
                }
            }
            if (output.Position != total) throw new EndOfStreamException("The lunar atlas download was incomplete.");
        }
    }
}
