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
        private const string Full2025Photo = "lroc_color_16bit_srgb.tif";

        internal const string ElevationFile = "ldem_16_uint.tif";
        internal const string ElevationSha256 = "45A2B32D56E81ED30DB07FEAD8ABC842B249B6511219D9CA2C53F81BC2DC5D62";
        internal const int ElevationWidth = 5760, ElevationHeight = 2880;

        internal const string ColorFile = "lroc_color_poles_16k.tif";
        internal const string ColorSha256 = "DBFF4356479764D89F9FD7722140043EDDBC2CAFBAD4DEC5950858E2DF77AC54";
        internal const int ColorWidth = 16384, ColorHeight = 8192;

        internal sealed record NasaAsset(string Name, string File, string Checksum, string Cache, int Width,
            int Height, string Size, long Bytes, long MinimumFreeBytes, bool Elevation, bool Tiled) {
            // Set for mosaics whose samples are 16-bit and whose raw high byte is noticeably
            // brighter than the 2019 reference; the renderer balances them with a tone curve.
            internal bool Source16Bit { get; init; }
            // Set for caches built on this machine from another installed cache: there is nothing
            // to download and no upstream checksum to pin, only a rebuild.
            internal bool Derived { get; init; }
            internal string Url => Derived ? string.Empty : SvsBase + File;
            internal string Path => System.IO.Path.Combine(FolderPath, Cache);
            internal string MenuText => $"{Name} · {Width:N0} × {Height:N0} · {Size}";
        }

        internal static readonly NasaAsset[] ElevationOptions = [
            new("NASA LOLA 16 ppd", ElevationFile, ElevationSha256, "elevation-16.zlib",
                ElevationWidth, ElevationHeight, "31.7 MiB", 33_201_026, 80L << 20, true, false),
            new("NASA LOLA 64 ppd", "ldem_64_uint.tif", "0F40BCE8B42864DEDDB6943A38474879E691D5B20647AA5E54C2612B23106499", "elevation-64.tiles",
                23040, 11520, "506.3 MiB", 530_934_146, 1600L << 20, true, true),
            new("LOLA 64 ppd, pre-filtered 3x3", "derived", "", SmoothElevationCache,
                23040, 11520, "built locally", 0, 500L << 20, true, true) { Derived = true }
        ];

        // Named for what the filter actually is, so a different kernel can be installed beside it
        // and compared: a separable [1 2 1] / 4 neighbourhood average, one pass over a 3 x 3 cell
        // block of the 0.474 km grid, which removes relief finer than about one cell.
        internal const string SmoothElevationCache = "elevation-64-pf-3x3-1pass.tiles";
        private const string LegacySmoothElevationCache = "elevation-64-smooth.tiles";

        /// <summary>
        /// Renames the pre-filtered copy written by earlier builds, which was named only for its
        /// purpose. Keeps an installed copy working when the kernel name is added to the file.
        /// </summary>
        private static void MigrateSmoothElevationCache() {
            try {
                var legacy = System.IO.Path.Combine(FolderPath, LegacySmoothElevationCache);
                var current = System.IO.Path.Combine(FolderPath, SmoothElevationCache);
                if (!File.Exists(legacy) || File.Exists(current)) return;
                File.Move(legacy, current);
                Logger.Info($"Unphased renamed the pre-filtered elevation cache to {SmoothElevationCache}.");
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                Logger.Error("Unphased could not rename the pre-filtered elevation cache.", ex);
            }
        }

        /// <summary>The NASA tiled grid the pre-filtered copy is derived from.</summary>
        internal static NasaAsset PrefilterSource =>
            ElevationOptions.Single(option => option.Elevation && option.Tiled && !option.Derived);

        internal static NasaAsset? Prefiltered => ElevationOptions.FirstOrDefault(option => option.Derived);

        internal static readonly NasaAsset[] PhotoOptions = [
            new("NASA 2019 16K", ColorFile, ColorSha256, "color-16k.jpg",
                ColorWidth, ColorHeight, "178.3 MiB", 187_004_094, 512L << 20, false, false),
            new("NASA 2019 RGB 8-bit TIFF", "lroc_color_poles.tif", "15A6B44B26DC963123EA6E14C4E1E193DAA00162D8B40AC36BF3CC0E0740D287", "color-2019-full.tiles",
                27360, 13680, "494.1 MiB", 518_090_428, 2L << 30, false, true),
            new("NASA 2025 RGB 16-bit TIFF", Full2025Photo, "4BE1ED002F72C2A96AB245AF64CF8A84C560D5498A2A7E7E3B568D38E2833752", "color-2025-full.tiles",
                27360, 13680, "2.4 GiB", 2_618_490_100, 4L << 30, false, true) { Source16Bit = true }
        ];

        internal static string FolderPath { get; set; } = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unphased", "lunar-atlas");

        internal static string ColorCachePath => PhotoOptions[0].Path;
        internal static string RobbinsCachePath => System.IO.Path.Combine(FolderPath, "robbins-v1.gz");

        internal const string RobbinsUrl = "https://astrogeology.usgs.gov/ckan/dataset/f89f5478-b69a-486c-b9b5-30d7b0c5ad2b/resource/c4f25cc2-4f8a-4207-a845-5e176da3ac5a/download/lunar_crater_database_robbins_2018";
        internal const string RobbinsSha256 = "694137E141138892555D0F976446875331D3317EA506DDF055D91B917CA307AB";

        internal static bool ColorInstalled => File.Exists(ColorCachePath);

        internal static long CacheBytes(string path) {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0;
        }

        private static string SelectionPath(bool elevation) =>
            System.IO.Path.Combine(FolderPath, elevation ? "elevation-selected.txt" : "photo-selected.txt");

        internal static NasaAsset? Selected(bool elevation) {
            var options = elevation ? ElevationOptions : PhotoOptions;
            if (elevation) MigrateSmoothElevationCache();
            var selection = SelectionPath(elevation);
            try {
                using var file = File.Open(selection, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var reader = new StreamReader(file);
                var name = reader.ReadLine();
                if (name == "bundled") return null;
                if (name == LegacySmoothElevationCache) name = SmoothElevationCache;
                var selected = options.FirstOrDefault(option => option.Cache == name && File.Exists(option.Path));
                if (selected != null) return selected;
            } catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
                // Earlier revisions did not persist a selection.
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                Logger.Error("Unphased could not read the lunar atlas map selection.", ex);
            }
            // A derived copy is never the implied choice: it exists to be compared against the
            // grid it was built from, so an explicit selection is required.
            return options.LastOrDefault(option => !option.Derived && File.Exists(option.Path));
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

        internal static async Task DownloadAsync(NasaAsset asset, IProgress<double> progress, CancellationToken token,
            bool buildPrefilteredCopy = true) {
            Directory.CreateDirectory(FolderPath);
            if (asset.Derived) {
                await BuildPrefilteredAsync(progress, token);
                return;
            }
            var drive = new DriveInfo(System.IO.Path.GetPathRoot(FolderPath));
            if (drive.AvailableFreeSpace < asset.MinimumFreeBytes)
                throw new IOException("The lunar atlas cache drive does not have enough free space.");
            await FetchAndConvertAsync(asset.Url, asset.Path, asset.Bytes, asset.Checksum, progress, token,
                (stream, path, cancel) => ConvertNasa(stream, path, asset, cancel));
            // Installing the fine grid also offers the comparison copy built from it, so switching
            // between the two later needs no download. The popup asks for it; a failure here is
            // never fatal, and the entry can be built from the map menu at any time afterwards.
            if (buildPrefilteredCopy && asset.Elevation && asset.Tiled)
                try {
                    await BuildPrefilteredAsync(new Progress<double>(), token);
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                    InvalidOperationException or OperationCanceledException) {
                    Logger.Error("Unphased could not build the pre-filtered elevation copy.", ex);
                }
        }

        /// <summary>
        /// Builds the derived, pre-filtered elevation cache from the installed NASA grid.
        /// </summary>
        internal static Task BuildPrefilteredAsync(IProgress<double> progress, CancellationToken token) {
            Directory.CreateDirectory(FolderPath);
            var asset = Prefiltered ?? throw new InvalidOperationException("No pre-filtered elevation option.");
            var source = PrefilterSource;
            if (!File.Exists(source.Path))
                throw new IOException("The pre-filtered grid is built from the installed 64 ppd NASA cache.");
            var drive = new DriveInfo(System.IO.Path.GetPathRoot(FolderPath));
            if (drive.AvailableFreeSpace < asset.MinimumFreeBytes)
                throw new IOException("The lunar atlas cache drive does not have enough free space.");
            var part = asset.Path + "." + Guid.NewGuid().ToString("N") + ".part";
            return Task.Run(() => {
                try {
                    LunarElevationPrefilter.Build(source.Path, source.Width, source.Height, part, progress, token);
                    token.ThrowIfCancellationRequested();
                    File.Move(part, asset.Path, true);
                    Logger.Info($"Unphased built the derived lunar elevation cache {asset.Cache}.");
                } finally {
                    File.Delete(part);
                }
            }, token);
        }

        internal static Task DownloadRobbinsAsync(IProgress<double> progress, CancellationToken token) =>
            FetchAndConvertAsync(RobbinsUrl, RobbinsCachePath, 96_227_201, RobbinsSha256,
                progress, token, LunarCraterCatalog.ConvertArchive);

        internal static void ConvertNasa(Stream tif, string path, NasaAsset asset, CancellationToken token) {
            if (asset.File == Full2025Photo) {
                var rgb = new LunarRgb48Tiff(tif, asset.Width, asset.Height);
                LunarRasterCache.Convert(asset.Width, asset.Height, path, false, token,
                    (y, rows, band) => rgb.ReadBand(y, rows, band, token));
                return;
            }
            var decoder = new TiffBitmapDecoder(tif, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth != asset.Width || frame.PixelHeight != asset.Height)
                throw new InvalidDataException("NASA TIFF has an unexpected size.");
            if (asset.Tiled) {
                var format = asset.Elevation ? PixelFormats.Gray16 : PixelFormats.Bgr24;
                var source = new FormatConvertedBitmap(frame, format, null, 0);
                LunarRasterCache.Convert(source, path, asset.Elevation, token);
            } else if (asset.Elevation) {
                SaveElevation(frame, path, token);
            } else {
                SaveColor(frame, path);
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
        private static void SaveColor(BitmapSource frame, string cachePath) {
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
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
                Logger.Error("Unphased could not load the selected lunar photo cache.", ex);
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

        private static async Task FetchAsync(string url, string part, long total, string checksum,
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
