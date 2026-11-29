// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NINA.Core.Utility;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// Optional, user-initiated upgrades for the lunar atlas, fetched from NASA's Scientific
    /// Visualization Studio only when the person presses the download button. Downloads are
    /// verified against pinned SHA-256 hashes and converted once into compact local caches;
    /// nothing here ever runs unattended and the plugin works fully without these files.
    /// </summary>
    internal static class LunarAtlasAssets {
        private const string SvsBase = "https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/";

        internal const string ElevationFile = "ldem_16_uint.tif";
        internal const string ElevationSha256 = "45A2B32D56E81ED30DB07FEAD8ABC842B249B6511219D9CA2C53F81BC2DC5D62";
        internal const int ElevationWidth = 5760, ElevationHeight = 2880;

        internal const string ColorFile = "lroc_color_poles_16k.tif";
        internal const string ColorSha256 = "DBFF4356479764D89F9FD7722140043EDDBC2CAFBAD4DEC5950858E2DF77AC54";
        internal const int ColorWidth = 16384, ColorHeight = 8192;

        internal static string FolderPath { get; } = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unphased", "lunar-atlas");

        internal static string ElevationCachePath => System.IO.Path.Combine(FolderPath, "elevation-16.zlib");
        internal static string ColorCachePath => System.IO.Path.Combine(FolderPath, "color-16k.jpg");

        internal static string ElevationUrl => SvsBase + ElevationFile;
        internal static string ColorUrl => SvsBase + ColorFile;

        internal static bool ElevationInstalled => File.Exists(ElevationCachePath);
        internal static bool ColorInstalled => File.Exists(ColorCachePath);

        internal static long ElevationCacheBytes => CacheBytes(ElevationCachePath);
        internal static long ColorCacheBytes => CacheBytes(ColorCachePath);

        private static long CacheBytes(string path) {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0;
        }

        internal static void RemoveElevationCache() {
            if (File.Exists(ElevationCachePath)) File.Delete(ElevationCachePath);
            Logger.Info("Unphased removed the optional lunar elevation cache.");
        }

        internal static void RemoveColorCache() {
            if (File.Exists(ColorCachePath)) File.Delete(ColorCachePath);
            Logger.Info("Unphased removed the optional lunar 16K photo cache.");
        }

        internal static Task DownloadElevationAsync(IProgress<double> progress, CancellationToken token) =>
            FetchAndConvertAsync(ElevationFile, ElevationSha256, progress, token, ConvertElevation);

        internal static Task DownloadColorAsync(IProgress<double> progress, CancellationToken token) =>
            FetchAndConvertAsync(ColorFile, ColorSha256, progress, token, ConvertColor);

        /// <summary>
        /// Decodes a NASA grayscale uint16 TIFF (heights in half-metres, datum +20000) into the
        /// zlib-compressed little-endian grid layout the elevation loader expects.
        /// </summary>
        internal static void ConvertElevation(Stream tif, string cachePath) {
            var decoder = new TiffBitmapDecoder(tif, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth != ElevationWidth || frame.PixelHeight != ElevationHeight)
                throw new InvalidDataException("Elevation TIFF has an unexpected size.");
            var gray = new FormatConvertedBitmap(frame, PixelFormats.Gray16, null, 0);
            using var file = File.Create(cachePath);
            using var zlib = new ZLibStream(file, CompressionMode.Compress, true);
            int stride = gray.PixelWidth * 2;
            var row = new byte[stride];
            for (int y = 0; y < gray.PixelHeight; y++) {
                gray.CopyPixels(new Int32Rect(0, y, gray.PixelWidth, 1), row, stride, 0);
                zlib.Write(row);
            }
        }

        /// <summary>
        /// Re-encodes a NASA RGB TIFF as an optimized JPEG (quality 90) for the photo cache,
        /// which keeps the installed upgrade smaller than the original download.
        /// </summary>
        internal static void ConvertColor(Stream tif, string cachePath) {
            var decoder = new TiffBitmapDecoder(tif, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth != ColorWidth || frame.PixelHeight != ColorHeight)
                throw new InvalidDataException("Colour TIFF has an unexpected size.");
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(frame));
            using var file = File.Create(cachePath);
            encoder.Save(file);
        }

        /// <summary>The high-resolution photo texture, or null when it has not been installed.</summary>
        private static LunarAtlasRenderer.PhotoTexture? highColor;

        internal static LunarAtlasRenderer.PhotoTexture? HighColor() {
            var loaded = highColor;
            if (loaded != null || !ColorInstalled) return loaded;
            lock (typeof(LunarAtlasAssets)) {
                if (highColor == null) {
                    try {
                        using var stream = File.OpenRead(ColorCachePath);
                        var decoder = new JpegBitmapDecoder(stream,
                            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        var bgr = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgr24, null, 0);
                        var pixels = new byte[ColorWidth * ColorHeight * 3];
                        bgr.CopyPixels(pixels, ColorWidth * 3, 0);
                        highColor = new LunarAtlasRenderer.PhotoTexture(pixels, ColorWidth, ColorHeight);
                    } catch (Exception ex) {
                        Logger.Error("Unphased could not load the installed 16K photo cache.", ex);
                        return null;
                    }
                }
            }
            return highColor;
        }

        private static async Task FetchAndConvertAsync(string file, string sha256, IProgress<double> progress,
            CancellationToken token, Action<Stream, string> convert) {
            Directory.CreateDirectory(FolderPath);
            var target = System.IO.Path.Combine(FolderPath, file);
            var part = target + ".part";
            var cache = CacheFor(file);
            var cachePart = cache + ".part";
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) })
            using (var response = await http.GetAsync(SvsBase + file, HttpCompletionOption.ResponseHeadersRead, token)) {
                response.EnsureSuccessStatusCode();
                long total = response.Content.Headers.ContentLength ?? -1;
                await using var source = await response.Content.ReadAsStreamAsync(token);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var output = File.Create(part);
                var buffer = new byte[1 << 16];
                long done = 0, nextReport = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, token)) > 0) {
                    output.Write(buffer, 0, read);
                    hash.AppendData(buffer, 0, read);
                    done += read;
                    if (total > 0 && done >= nextReport) {
                        progress.Report((double)done / total);
                        nextReport = done + (1 << 20);
                    }
                }
                if (Convert.ToHexString(hash.GetHashAndReset()) != sha256)
                    throw new InvalidDataException($"Downloaded {file} did not match its pinned hash.");
            }
            File.Move(part, target, true);
            progress.Report(1);
            // Convert the verified download into the compact cache, then drop the bulky original.
            try {
                using var tif = File.OpenRead(target);
                convert(tif, cachePart);
            } catch {
                File.Delete(target);
                File.Delete(cachePart);
                throw;
            }
            File.Delete(target);
            File.Move(cachePart, cache, true);
            Logger.Info($"Unphased installed the optional lunar detail file {file}.");
        }

        private static string CacheFor(string file) => file == ElevationFile ? ElevationCachePath : ColorCachePath;
    }
}
