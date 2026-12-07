// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// A polar colour map that replaces the equirectangular mosaic inside the caps.
    ///
    /// The installed mosaics are built on an equirectangular grid, so near the poles every screen
    /// pixel pulls from a row that is squeezed toward the seam; the deep-zoom crops the atlas offers
    /// there resolve into smeared bands. A polar stereographic mosaic keeps its pixel size across the
    /// cap instead, which is why the pilot product for the north polar region is stored as its own
    /// square grid with a sidecar describing where that grid sits on the globe.
    ///
    /// The sidecar, not the code, carries the projection: the grid is defined by a scale, a centre in
    /// continuous pixel coordinates and a 2x2 matrix. Those numbers come from the source product's own
    /// PDS label and from registration measured against LOLA terrain, so a corrected mosaic needs no
    /// change here. Alpha is the source's valid-data mask, and a screen pixel that lands on a hole
    /// falls back to the mosaic it would otherwise replace rather than showing a gap.
    /// </summary>
    internal sealed class LunarPolarPhoto : ILunarRegionalPhoto {
        internal const string Format = "unphased-polar-photo-v1";
        private const string RegionalFormat = "unphased-regional-photo-v1";
        internal const string NorthPilotKey = "wac-emp-north-152";
        internal const string NorthSource = "https://data.lroc.im-ldi.com/lroc/view_rdr/WAC_EMP";
        private const string PdsDirectory = "https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/";
        private const int NorthSize = 9312, NorthTileSize = 512, NorthBandBytes = 346890624;
        internal const long NorthFreeBytes = 1200L * 1024 * 1024;
        private sealed record SourceBand(string Channel, string Product, string Hash, double White, double Gain);
        private static readonly SourceBand[] NorthBands = [
            new("red", "WAC_EMP_643NM_P900N0000_152P", "32A6D6F4AA6BB3FE6D7A4797FFB0DD7928CEB3C34BD4ECFC725A4CEA3D0359F4", .16614079726840397, 1.01291),
            new("green", "WAC_EMP_566NM_P900N0000_152P", "EEB92E224EF12C90199700F4478D94ED70D40F5E7A550FE2F5476267714E0103", .15366177844805243, 1.00442),
            new("blue", "WAC_EMP_415NM_P900N0000_152P", "A1ACF452F4361C8F30600BA69D9E3CA33B21A0DAA32628296D59BBF045DD631A", .11936659139747799, 1.00949)
        ];
        internal const string NorthCredit = "NASA/GSFC and the LROC team. PDS WAC_EMP 643, 566 and 415 nm. "
            + "Boyd et al. (2012), Mazarico et al. (2012), Scholten et al. (2012), Speyerer et al. (2014).";
        internal static string InstalledPath => CachePath(NorthPilotKey + "-installed");
        private static string SelectionPath => InstalledPath + ".enabled";
        internal static long InstalledBytes => LunarAtlasAssets.CacheBytes(InstalledPath);
        internal static bool Enabled => File.Exists(InstalledPath) && File.Exists(SelectionPath);
        // Mean arealographic radius, the same value the LOLA polar caps project with.
        private const double RadiusKm = 1737.4;
        private const double DegreesToRadians = Math.PI / 180.0;
        private const int TileLimit = 16;

        private readonly ZipArchive archive;
        private readonly string path;
        private readonly Dictionary<int, DecodedTile> tiles = new();
        private readonly Queue<int> order = new();
        private readonly int tileColumns;
        private readonly double regionPpd, westSampleCentre, northSampleCentre;
        private readonly bool tolerateUnreadableTiles;
        private readonly bool nativeKaguya;
        private readonly bool separateKaguyaProduct;
        private DecodedTile? overview;
        private readonly LunarWacProduct wac;
        private readonly double matrixA, matrixB, matrixC, matrixD;
        private int lastKey = -1;
        private DecodedTile lastTile;

        internal string Key { get; }
        internal int Width { get; }
        internal int Height { get; }
        internal int TileSize { get; }
        internal double MapScaleKm { get; }
        internal double CentreColumn { get; }
        internal double CentreRow { get; }
        internal bool North { get; }
        internal string Orientation { get; }
        internal double CoverageLatitudeDegrees { get; }
        internal double BlendFromDegrees { get; }
        internal double BlendToDegrees { get; }
        internal float GainRed { get; }
        internal float GainGreen { get; }
        internal float GainBlue { get; }
        internal bool IsRegional => regionPpd > 0;
        public bool IsKaguya => nativeKaguya || Key == LunarRegionalPhoto.Kaguya.Key;

        /// <summary>One line naming the source, for the run report and the atlas status text.</summary>
        internal string Description {
            get {
                if (regionPpd > 0) return $"{Key}: {Width}x{Height} regional photo at {regionPpd:F2} px/degree";
                string hemisphere = North ? "north" : "south";
                return $"{Key}: {Width}x{Height} polar stereographic {hemisphere} cap, "
                    + $"{(MapScaleKm * 1000).ToString("0.#", CultureInfo.InvariantCulture)} m per pixel from "
                    + CentreColumn.ToString("0.#", CultureInfo.InvariantCulture) + ","
                    + CentreRow.ToString("0.#", CultureInfo.InvariantCulture) + $", {Orientation}, "
                    + $"|lat| >= {CoverageLatitudeDegrees.ToString("0.#", CultureInfo.InvariantCulture)} "
                    + $"blending to {BlendToDegrees.ToString("0.#", CultureInfo.InvariantCulture)}";
            }
        }

        private LunarPolarPhoto(ZipArchive archive, string path, string sidecar, bool installedNorth, bool allowRegional,
            LunarRegionalPhoto regional, LunarWacProduct wac, LunarKaguyaProduct? kaguya) {
            this.path = path;
            this.wac = wac;
            separateKaguyaProduct = kaguya.HasValue;
            tolerateUnreadableTiles = installedNorth || regional != null || wac != null || separateKaguyaProduct;
            using var document = sidecar != null ? JsonDocument.Parse(File.ReadAllText(sidecar))
                : JsonDocument.Parse(LunarPhotoArchive.ReadEntry(archive, "manifest.json", LunarPhotoArchive.ManifestLimit));
            var root = document.RootElement;
            string format = root.GetProperty("format").GetString();
            bool matchingFormat = separateKaguyaProduct ? format == LunarKaguyaProduct.Format
                : wac != null ? format == LunarWacProduct.Format
                : format == Format || (allowRegional && format == RegionalFormat);
            if (!matchingFormat)
                throw new InvalidDataException($"Polar photo {sidecar} has an unexpected format.");
            Key = root.GetProperty("key").GetString();
            Width = root.GetProperty("width").GetInt32();
            Height = root.GetProperty("height").GetInt32();
            TileSize = root.GetProperty("tileSize").GetInt32();
            var geometry = root.GetProperty("geometry");
            if (format == RegionalFormat || wac is { Polar: false } || separateKaguyaProduct) {
                westSampleCentre = geometry.GetProperty("westSampleCentre").GetDouble();
                northSampleCentre = geometry.GetProperty("northSampleCentre").GetDouble();
                regionPpd = geometry.GetProperty("pixelsPerDegree").GetDouble();
                if (!double.IsFinite(regionPpd) || regionPpd <= 0 || Width / regionPpd >= 180
                    || !double.IsFinite(westSampleCentre) || Math.Abs(westSampleCentre) > 360
                    || !double.IsFinite(northSampleCentre) || Math.Abs(northSampleCentre) > 90)
                    throw new InvalidDataException($"Regional photo {sidecar} has an unusable grid.");
            } else {
                MapScaleKm = geometry.GetProperty("mapScaleKm").GetDouble();
                CentreColumn = geometry.GetProperty("centreColumn").GetDouble();
                CentreRow = geometry.GetProperty("centreRow").GetDouble();
                Orientation = geometry.GetProperty("orientation").GetString();
                North = geometry.GetProperty("north").GetBoolean();
                var matrix = geometry.GetProperty("matrix");
                matrixA = matrix.GetProperty("a").GetDouble();
                matrixB = matrix.GetProperty("b").GetDouble();
                matrixC = matrix.GetProperty("c").GetDouble();
                matrixD = matrix.GetProperty("d").GetDouble();
                CoverageLatitudeDegrees = root.GetProperty("coverageLatitudeDegrees").GetDouble();
                BlendFromDegrees = root.GetProperty("blendFromDegrees").GetDouble();
                BlendToDegrees = root.GetProperty("blendToDegrees").GetDouble();
                if (!double.IsFinite(MapScaleKm) || MapScaleKm <= 0
                    || BlendToDegrees <= BlendFromDegrees || CoverageLatitudeDegrees > BlendFromDegrees)
                    throw new InvalidDataException($"Polar photo {sidecar} has an unusable grid or blend range.");
            }
            var gains = root.GetProperty("colourMatch").GetProperty("gains");
            GainRed = (float)gains[0].GetDouble();
            GainGreen = (float)gains[1].GetDouble();
            GainBlue = (float)gains[2].GetDouble();
            if (Width <= 0 || Height <= 0 || TileSize <= 0)
                throw new InvalidDataException($"Polar photo {sidecar} has an unusable grid.");
            nativeKaguya = regional?.IsNativeKaguya == true || separateKaguyaProduct;
            if (kaguya is { } product && (Key != product.Key || TileSize != LunarRegionalPhoto.NativeTileSize
                    || Width != LunarKaguyaProduct.Size || Height != LunarKaguyaProduct.Size
                    || westSampleCentre != product.West || northSampleCentre != product.North || regionPpd != 4096
                    || archive.GetEntry("overview.png") == null || GainRed != 1 || GainGreen != 1 || GainBlue != 1))
                throw new InvalidDataException("The Kaguya package does not match the requested source tile.");
            if (regional != null) {
                bool geometryMatches = nativeKaguya
                    ? TileSize == LunarRegionalPhoto.NativeTileSize && Width == LunarRegionalPhoto.NativeSize
                        && Height == LunarRegionalPhoto.NativeSize && westSampleCentre == -27 && northSampleCentre == 15
                        && archive.GetEntry("overview.png") != null
                    : TileSize == 256 && Width / regionPpd <= 2 && Height / regionPpd <= 2
                        && westSampleCentre is >= -22 and <= -20.08 && northSampleCentre is >= 9.62 and <= 11
                        && westSampleCentre + (Width - 1) / regionPpd >= -20.08
                        && northSampleCentre - (Height - 1) / regionPpd <= 9.62;
                if (!geometryMatches || Key != regional.Key || Math.Abs(regionPpd - regional.PixelsPerDegree) > .00001
                    || GainRed != 1 || GainGreen != 1 || GainBlue != 1)
                    throw new InvalidDataException("The archive does not match the selected Copernicus photo option.");
            }
            if (installedNorth) VerifyNorthManifest(root);
            if (wac != null) VerifyWacManifest(wac);
            tileColumns = (Width + TileSize - 1) / TileSize;
            if (archive.GetEntry(TileName(0, 0)) == null)
                throw new InvalidDataException("The photo cache archive is missing its first tile.");
            this.archive = archive;
        }

        private static LunarPolarPhoto Open(string path, string sidecar, bool installedNorth = false,
            bool allowRegional = false, LunarRegionalPhoto regional = null, LunarWacProduct wac = null,
            LunarKaguyaProduct? kaguya = null) {
            long? fileLimit = kaguya.HasValue ? LunarKaguyaProduct.FileLimit
                : wac != null ? wac.FileLimit : installedNorth ? LunarPhotoArchive.NorthFileLimit
                : regional?.FileLimit;
            var archive = LunarPhotoArchive.Open(path, fileLimit,
                kaguya.HasValue ? LunarKaguyaProduct.Entries : wac?.EntryLimit ?? regional?.EntryLimit);
            try {
                return new LunarPolarPhoto(archive, path, sidecar, installedNorth, allowRegional, regional, wac, kaguya);
            } catch {
                archive.Dispose();
                throw;
            }
        }

        internal static LunarPolarPhoto OpenRegional(string path, LunarRegionalPhoto option) =>
            Open(path, null, allowRegional: true, regional: option);

        internal static LunarPolarPhoto TryOpenKaguya(LunarKaguyaProduct product) {
            try {
                return Open(product.InstalledPath, null, kaguya: product);
            } catch (Exception ex) when (IsCacheError(ex)) {
                LunarRasterDiagnostics.Error($"Unphased could not open Kaguya source {product.Key}.", ex);
                return null;
            }
        }

        internal static void VerifyKaguya(LunarKaguyaProduct product, CancellationToken token) {
            using var photo = Open(product.InstalledPath, null, kaguya: product);
            photo.ValidateTiles(null, token);
        }

        internal static LunarPolarPhoto TryOpenWac(string path, LunarWacProduct product) {
            try {
                return Open(path, null, wac: product);
            } catch (Exception ex) when (IsCacheError(ex)) {
                LunarRasterDiagnostics.Error($"Unphased could not open the {product.Key} cache.", ex);
                return null;
            }
        }

        internal static LunarPolarPhoto TryOpenRegional(string path, LunarRegionalPhoto option) {
            try {
                return OpenRegional(path, option);
            } catch (Exception ex) when (IsCacheError(ex)) {
                LunarRasterDiagnostics.Error($"Unphased could not open the {option.Name} cache.", ex);
                return null;
            }
        }

        private int TileRows => (Height + TileSize - 1) / TileSize;

        private void ValidateTiles(IProgress<double> progress, CancellationToken token) {
            int rows = TileRows;
            int midRows = nativeKaguya ? rows / LunarRegionalPhoto.NativeMidReduction : 0;
            int entries = 1 + tileColumns * rows + (nativeKaguya ? 1 + MidColumns * midRows : 0);
            if (archive.Entries.Count != entries)
                throw new InvalidDataException("The photo cache archive has an unexpected number of entries.");
            if (nativeKaguya) DecodeOverview();
            double totalRows = rows + midRows;
            for (int row = 0; row < rows; row++) {
                for (int col = 0; col < tileColumns; col++) {
                    token.ThrowIfCancellationRequested();
                    Decode(TileName(col, row), Math.Min(TileSize, Width - col * TileSize),
                        Math.Min(TileSize, Height - row * TileSize));
                }
                progress?.Report((row + 1) / totalRows);
            }
            for (int row = 0; row < midRows; row++) {
                for (int col = 0; col < MidColumns; col++) {
                    token.ThrowIfCancellationRequested();
                    Decode(TileName(col, row, LunarRegionalPhoto.NativeMidReduction), TileSize, TileSize);
                }
                progress?.Report((rows + row + 1) / totalRows);
            }
        }

        private void VerifyNorthManifest(JsonElement root) {
            if (Key != NorthPilotKey || !North || Width != 9312 || Height != 9312 || TileSize != 512
                || MapScaleKm != .2 || CentreColumn != 4655 || CentreRow != 4655
                || matrixA != 1 || matrixB != 0 || matrixC != 0 || matrixD != 1
                || CoverageLatitudeDegrees != 60 || BlendFromDegrees != 68 || BlendToDegrees != 72
                || !float.IsFinite(GainRed) || !float.IsFinite(GainGreen) || !float.IsFinite(GainBlue)
                || GainRed <= 0 || GainGreen <= 0 || GainBlue <= 0)
                throw new InvalidDataException("The cache does not use the verified WAC_EMP north geometry.");
            var sources = root.GetProperty("sources");
            foreach (var source in NorthBands) {
                var band = sources.GetProperty(source.Channel);
                if (root.GetProperty("bands").GetProperty(source.Channel).GetString() != source.Product
                    || band.GetProperty("productId").GetString() != source.Product
                    || !string.Equals(band.GetProperty("sha256").GetString(), source.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The cache manifest has an unexpected {source.Channel} source.");
            }
        }

        private void VerifyWacManifest(LunarWacProduct product) {
            if (Key != product.Key || Width != product.Width || Height != product.Height
                || TileSize != LunarWacProduct.TileSize || GainRed != 1 || GainGreen != 1 || GainBlue != 1)
                throw new InvalidDataException("The archive does not match the selected WAC_EMP product.");
            bool valid = product.Polar
                ? North == product.North && Math.Abs(MapScaleKm - product.ScaleKm) < 1e-12
                    && CentreColumn == product.Centre && CentreRow == product.Centre
                    && matrixA == 1 && matrixB == 0 && matrixC == 0 && matrixD == 1
                    && CoverageLatitudeDegrees == 60 && BlendFromDegrees == 60 && BlendToDegrees == 61
                : regionPpd == product.Pitch && Math.Abs(westSampleCentre - (product.West.Value + .5 / product.Pitch)) < 1e-10
                    && Math.Abs(northSampleCentre - (product.NorthEdge - .5 / product.Pitch)) < 1e-10;
            if (!valid) throw new InvalidDataException("The WAC_EMP archive has unexpected geographic coordinates.");
        }

        private sealed record BandProgress(IProgress<double> Progress, int Band) : IProgress<double> {
            public void Report(double fraction) => Progress?.Report((Band + fraction) / NorthBands.Length);
        }

        internal static bool LocalNorthSourcesPresent =>
            NorthBands.All(band => File.Exists(Path.Combine(LunarAtlasAssets.FolderPath, band.Product + ".IMG")));

        internal static async Task DownloadNorthAsync(bool local, IProgress<double> progress, CancellationToken token) {
            Directory.CreateDirectory(LunarAtlasAssets.FolderPath);
            if (new DriveInfo(Path.GetPathRoot(InstalledPath)).AvailableFreeSpace < (local ? 160L << 20 : NorthFreeBytes))
                throw new IOException("There is insufficient free space to install the WAC_EMP north cache.");
            string staging = InstalledPath + "." + Guid.NewGuid().ToString("N") + ".part";
            try {
                if (!local) {
                    for (int i = 0; i < NorthBands.Length; i++) {
                        var band = NorthBands[i];
                        await LunarAtlasAssets.FetchAsync(PdsDirectory + band.Product + ".IMG",
                            staging + "." + band.Channel, NorthBandBytes, band.Hash, new BandProgress(progress, i), token);
                    }
                }
                progress?.Report(1);
                await BuildNorthArchiveAsync(staging,
                    band => local ? Path.Combine(LunarAtlasAssets.FolderPath, band.Product + ".IMG")
                                  : staging + "." + band.Channel, verifyInput: local, token);
                token.ThrowIfCancellationRequested();
                File.Move(staging, InstalledPath, overwrite: true);
            } finally {
                File.Delete(staging);
                if (!local)
                    foreach (var band in NorthBands) File.Delete(staging + "." + band.Channel);
            }
        }

        internal static Task BuildNorthArchiveAsync(string output, string sourceDirectory, CancellationToken token) =>
            BuildNorthArchiveAsync(output, band => Path.Combine(sourceDirectory, band.Product + ".IMG"), true, token);

        private static async Task BuildNorthArchiveAsync(string output, Func<SourceBand, string> sourcePath,
            bool verifyInput, CancellationToken token) {
            using var red = File.OpenRead(sourcePath(NorthBands[0]));
            using var green = File.OpenRead(sourcePath(NorthBands[1]));
            using var blue = File.OpenRead(sourcePath(NorthBands[2]));
            FileStream[] inputs = [red, green, blue];
            const int rowBytes = NorthSize * sizeof(float);
            for (int i = 0; i < inputs.Length; i++) {
                if (inputs[i].Length != NorthBandBytes || (verifyInput &&
                        Convert.ToHexString(await SHA256.HashDataAsync(inputs[i], token)) != NorthBands[i].Hash))
                    throw new InvalidDataException($"WAC_EMP {NorthBands[i].Channel} did not match its published source.");
                inputs[i].Position = rowBytes;
            }

            var buffers = inputs.Select(_ => new byte[rowBytes * NorthTileSize]).ToArray();
            using var archive = new ZipArchive(File.Create(output), ZipArchiveMode.Create);
            for (int top = 0; top < NorthSize; top += NorthTileSize) {
                int rows = Math.Min(NorthTileSize, NorthSize - top);
                for (int i = 0; i < inputs.Length; i++)
                    await inputs[i].ReadExactlyAsync(buffers[i].AsMemory(0, rows * rowBytes), token);
                WriteNorthTiles(archive, buffers, top, rows, token);
            }
            using var manifest = archive.CreateEntry("manifest.json").Open();
            JsonSerializer.Serialize(manifest, new {
                format = Format, key = NorthPilotKey, width = NorthSize, height = NorthSize, tileSize = NorthTileSize,
                geometry = new { mapScaleKm = .2, centreColumn = 4655, centreRow = 4655, orientation = "identity",
                    north = true, matrix = new { a = 1, b = 0, c = 0, d = 1 } },
                coverageLatitudeDegrees = 60, blendFromDegrees = 68, blendToDegrees = 72,
                bands = NorthBands.ToDictionary(band => band.Channel, band => band.Product),
                colourMatch = new { gains = NorthBands.Select(band => band.Gain) },
                sources = NorthBands.ToDictionary(band => band.Channel, band =>
                    new { productId = band.Product, sha256 = band.Hash, url = PdsDirectory + band.Product + ".IMG" })
            });
        }

        private static void WriteNorthTiles(ZipArchive archive, byte[][] buffers, int top, int rows, CancellationToken token) {
            var red = MemoryMarshal.Cast<byte, float>(buffers[0]);
            var green = MemoryMarshal.Cast<byte, float>(buffers[1]);
            var blue = MemoryMarshal.Cast<byte, float>(buffers[2]);
            for (int left = 0; left < NorthSize; left += NorthTileSize) {
                token.ThrowIfCancellationRequested();
                int columns = Math.Min(NorthTileSize, NorthSize - left);
                var pixels = new byte[rows * columns * 4];
                for (int row = 0; row < rows; row++) {
                    int source = row * NorthSize + left, target = row * columns * 4;
                    for (int col = 0; col < columns; col++, source++, target += 4) {
                        float r = red[source], g = green[source], b = blue[source];
                        if (!Valid(r) || !Valid(g) || !Valid(b)) continue;
                        pixels[target] = Encode(b, NorthBands[2].White);
                        pixels[target + 1] = Encode(g, NorthBands[1].White);
                        pixels[target + 2] = Encode(r, NorthBands[0].White);
                        pixels[target + 3] = 255;
                    }
                }
                var bitmap = BitmapSource.Create(columns, rows, 96, 96, PixelFormats.Bgra32, null, pixels, columns * 4);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var buffer = new MemoryStream();
                png.Save(buffer);
                buffer.Position = 0;
                using var entry = archive.CreateEntry(TileName(left / NorthTileSize, top / NorthTileSize),
                    CompressionLevel.NoCompression).Open();
                buffer.CopyTo(entry);
            }

            static bool Valid(float value) => float.IsFinite(value) && BitConverter.SingleToUInt32Bits(value) < 0xff7ffffb;
            static byte Encode(float value, double white) {
                double linear = Math.Clamp(value / white, 0, 1);
                double srgb = linear <= .0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - .055;
                return (byte)Math.Round(255 * srgb);
            }
        }

        internal static Task ImportNorthAsync(string source, IProgress<double> progress, CancellationToken token) =>
            ImportArchiveAsync(source, InstalledPath, LunarPhotoArchive.NorthFileLimit,
                path => Open(path, null, installedNorth: true), progress, token);

        internal static Task ImportRegionalAsync(string source, string destination, LunarRegionalPhoto regional,
            IProgress<double> progress, CancellationToken token) =>
            ImportArchiveAsync(source, destination, regional.FileLimit,
                path => OpenRegional(path, regional), progress, token);

        internal static Task ImportWacAsync(string source, string destination, LunarWacProduct product,
            IProgress<double> progress, CancellationToken token) =>
            ImportArchiveAsync(source, destination, product.FileLimit, path => Open(path, null, wac: product), progress, token);

        internal static void VerifyInstalledArchive(string path, CancellationToken token,
            LunarWacProduct wac = null, LunarRegionalPhoto regional = null) {
            using var photo = regional != null ? OpenRegional(path, regional)
                : Open(path, null, installedNorth: wac == null, wac: wac);
            photo.ValidateTiles(null, token);
        }

        internal static Task BuildAndInstallWacAsync(LunarWacProduct product, Func<string, Task> build, CancellationToken token) =>
            StageAndInstallAsync(product.InstalledPath, build, path => Open(path, null, wac: product), null, token);

        private static Task ImportArchiveAsync(string source, string destination, long limit,
            Func<string, LunarPolarPhoto> open, IProgress<double> progress, CancellationToken token) =>
            StageAndInstallAsync(destination, async staging => {
                using var input = File.OpenRead(source);
                long length = input.Length;
                LunarPhotoArchive.CheckFileLength(length, limit);
                // This read-only handle denies writers while the original is copied.
                using var output = File.Create(staging);
                await input.CopyToAsync(output, token).ConfigureAwait(false);
                if (output.Length != length)
                    throw new InvalidDataException("The photo cache archive changed while it was being copied.");
            }, open, progress, token);

        private static async Task StageAndInstallAsync(string destination, Func<string, Task> build,
            Func<string, LunarPolarPhoto> open, IProgress<double> progress, CancellationToken token) {
            Directory.CreateDirectory(LunarAtlasAssets.FolderPath);
            string staging = destination + "." + Guid.NewGuid().ToString("N") + ".part";
            try {
                await build(staging).ConfigureAwait(false);
                using (var photo = open(staging))
                    photo.ValidateTiles(progress, token);
                token.ThrowIfCancellationRequested();
                File.Move(staging, destination, overwrite: true);
            } finally {
                File.Delete(staging);
            }
        }

        internal static void SelectInstalled(bool enabled) {
            if (enabled && File.Exists(InstalledPath)) {
                using var marker = File.Open(SelectionPath, FileMode.OpenOrCreate, FileAccess.Write);
            } else {
                File.Delete(SelectionPath);
            }
        }

        internal static void RemoveInstalled() {
            File.Delete(InstalledPath);
            SelectInstalled(false);
        }

        internal static LunarPolarPhoto TryOpenInstalled() {
            if (!File.Exists(InstalledPath)) return null;
            try {
                return Open(InstalledPath, null, installedNorth: true);
            } catch (Exception ex) when (IsCacheError(ex)) {
                LunarRasterDiagnostics.Error("Unphased could not open the installed WAC_EMP cache.", ex);
                return null;
            }
        }

        private static bool IsCacheError(Exception ex) =>
            ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
                or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException
                or NotSupportedException;

        /// <summary>Open a pilot cache by key, or return null when it was never installed.</summary>
        internal static LunarPolarPhoto TryOpen(string key) {
            if (string.IsNullOrWhiteSpace(key)) return null;
            string path = CachePath(key), sidecar = SidecarPath(key);
            if (!CachePresent(key)) return null;
            try {
                return Open(path, sidecar);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                          or JsonException or KeyNotFoundException or InvalidOperationException
                                          or FormatException or OverflowException) {
                LunarRasterDiagnostics.Error($"Unphased could not open the polar photo cache for {key}.", ex);
                return null;
            }
        }

        /// <summary>
        /// Open a pilot cache by key and fail loudly if it is not there. A benchmark asks for a named
        /// source, and silently falling back to the mosaic would measure the wrong thing.
        /// </summary>
        internal static LunarPolarPhoto OpenRequired(string key, bool allowRegional = false) {
            string path = CachePath(key), sidecar = SidecarPath(key);
            if (!File.Exists(path))
                throw new FileNotFoundException($"Polar photo cache {path} is missing. "
                    + "Prepare the named overlay with the relevant benchmark runbook and point "
                    + "UNPHASED_LUNAR_BENCH_OVERLAYS at it.", path);
            if (!File.Exists(sidecar))
                throw new FileNotFoundException($"Polar photo sidecar {sidecar} is missing.", sidecar);
            return Open(path, sidecar, allowRegional: allowRegional);
        }

        internal static string CachePath(string key) => Path.Combine(LunarAtlasAssets.FolderPath, key + ".tiles");
        internal static string SidecarPath(string key) => Path.Combine(LunarAtlasAssets.FolderPath, key + ".json");
        internal static bool CachePresent(string key) => File.Exists(CachePath(key)) && File.Exists(SidecarPath(key));

        /// <summary>
        /// The map's own sample value at a point on the globe, and how much of the map that point can
        /// use. Outside the covered latitudes, or on a hole with no valid neighbour, it returns false so
        /// the caller keeps the mosaic sample it already had.
        /// </summary>
        public int RegionalReduction(double projectedPixelRadians) => nativeKaguya ? KaguyaReduction(projectedPixelRadians) : 1;

        internal static int KaguyaReduction(double projectedPixelRadians) {
            double nativePixels = projectedPixelRadians * 4096 / DegreesToRadians;
            if (nativePixels >= LunarRegionalPhoto.NativeOverviewReduction) return LunarRegionalPhoto.NativeOverviewReduction;
            return nativePixels >= LunarRegionalPhoto.NativeMidReduction ? LunarRegionalPhoto.NativeMidReduction : 1;
        }

        internal LunarGpuPhotoGrid GpuGrid(int reduction, bool feather) {
            var geometry = IsRegional
                ? new Vector4((float)westSampleCentre, (float)northSampleCentre, (float)regionPpd, reduction)
                : new Vector4((float)CentreColumn, (float)CentreRow, (float)MapScaleKm, North ? 1 : -1);
            int edgeMode = wac != null || separateKaguyaProduct || !feather ? 1 : tolerateUnreadableTiles ? 2 : 0;
            return new(Width / reduction, Height / reduction, TileSize, geometry,
                new(IsRegional ? 1 : 2, edgeMode, (float)BlendFromDegrees, (float)BlendToDegrees),
                new(GainBlue, GainGreen, GainRed, (float)CoverageLatitudeDegrees),
                new((float)matrixA, (float)matrixB, (float)matrixC, (float)matrixD),
                () => LunarPhotoSourceVersion.Read(path, reduction), (x, y) => ReadPhotoTile(x, y, reduction));
        }

        internal LunarGpuPhotoTile ReadPhotoTile(int col, int row, int reduction) {
            int width = Math.Min(TileSize, Width / reduction - col * TileSize);
            int height = Math.Min(TileSize, Height / reduction - row * TileSize);
            if (reduction != LunarRegionalPhoto.NativeOverviewReduction) {
                var tile = Tile(TileKey(col, row, reduction), col, row, reduction);
                return new(tile.Pixels, width, height);
            }
            overview ??= DecodeOverview();
            var coarse = overview.Value;
            if (coarse.Width == 0) throw new InvalidDataException("A Kaguya overview could not be decoded.");
            var pixels = new uint[checked(width * height)];
            for (int y = 0; y < height; y++)
                coarse.Pixels.AsSpan((row * TileSize + y) * coarse.Width + col * TileSize, width)
                    .CopyTo(pixels.AsSpan(y * width, width));
            return new(pixels, width, height);
        }

        bool ILunarRegionalPhoto.TrySample(double latitude, double longitude, out float red, out float green,
            out float blue, out float weight, int reduction) =>
            TrySample(latitude, longitude, out red, out green, out blue, out weight, reduction);

        internal bool TrySample(double latitudeDegrees, double longitudeDegrees, out float red, out float green,
            out float blue, out float weight, int reduction = 1, bool feather = true) {
            var sample = SampleLayer(latitudeDegrees, longitudeDegrees, 0, reduction, feather);
            sample.Unpack(out red, out green, out blue, out weight);
            return weight > 0;
        }

        LunarPhotoLayer ILunarRegionalPhoto.SampleLayer(double latitude, double longitude, float filterDegrees,
            int reduction) => SampleLayer(latitude, longitude, filterDegrees, reduction);

        internal LunarPhotoLayer SampleLayer(double latitudeDegrees, double longitudeDegrees, float filterDegrees,
            int reduction = 1, bool feather = true) {
            if (regionPpd > 0) {
                double east = Math.IEEERemainder(longitudeDegrees - westSampleCentre, 360);
                double column = east * regionPpd + .5;
                double row = (northSampleCentre - latitudeDegrees) * regionPpd + .5;
                if (column < -.5 || column > Width + .5 || row < -.5 || row > Height + .5) return default;
                double edgeRamp = 1;
                if (wac != null) {
                    column = Math.Clamp(column, .5, Width - .5);
                    row = Math.Clamp(row, .5, Height - .5);
                } else if (tolerateUnreadableTiles && feather && !separateKaguyaProduct) {
                    double edge = Math.Min(Math.Min(column, Width - column), Math.Min(row, Height - row));
                    edgeRamp = LunarShadowRelief.SmoothStep((float)(edge / (.02 * regionPpd)));
                }
                if (edgeRamp <= 0) return default;
                column /= reduction;
                row /= reduction;
                if (separateKaguyaProduct || !feather) {
                    column = Math.Clamp(column, .5, Width / reduction - .5);
                    row = Math.Clamp(row, .5, Height / reduction - .5);
                }
                if (reduction == LunarRegionalPhoto.NativeOverviewReduction) {
                    try {
                        overview ??= DecodeOverview();
                    } catch (Exception ex) when (IsCacheError(ex)) {
                        LunarRasterDiagnostics.Error($"Unphased could not read the overview for {Key}.", ex);
                        overview = default(DecodedTile);
                    }
                    if (overview.Value.Width == 0) return default;
                    // Coarse samples are means of the corresponding native pixel blocks.
                    return SampleLayerAt(column, row, edgeRamp, filterDegrees * regionPpd / reduction, reduction, overview);
                }
                return SampleLayerAt(column, row, edgeRamp, filterDegrees * regionPpd / reduction, reduction);
            }
            double absolute = North ? latitudeDegrees : -latitudeDegrees;
            if (absolute < CoverageLatitudeDegrees || absolute < BlendFromDegrees) return default;
            double rho = 2 * RadiusKm * Math.Tan((90 - absolute) * .5 * DegreesToRadians);
            double angle = longitudeDegrees * DegreesToRadians;
            double x = rho * Math.Sin(angle) / MapScaleKm;
            double y = (North ? 1 : -1) * rho * Math.Cos(angle) / MapScaleKm;
            double ramp = wac != null ? 1 : LunarShadowRelief.SmoothStep((float)((absolute - BlendFromDegrees)
                / (BlendToDegrees - BlendFromDegrees)));
            return SampleLayerAt(CentreColumn + matrixA * x + matrixB * y, CentreRow + matrixC * x + matrixD * y,
                ramp, filterDegrees * RadiusKm * DegreesToRadians / MapScaleKm);
        }

        private LunarPhotoLayer SampleLayerAt(double column, double row, double ramp, double filterPosts,
            int reduction = 1, DecodedTile? coarse = null) {
            if (!TrySampleAt(column, row, ramp, out var color, out var weight, reduction, coarse)) return default;
            if (filterPosts <= 0) return new(color, weight, 0);

            // Estimate the low-frequency brightness on the same level as the centre sample.
            // A missing tap contributes the centre brightness, so holes do not introduce a high-pass edge.
            float light = LunarPhotoBlend.Light(color);
            double step = Math.Max(1.5, filterPosts);
            float delta = LightDelta(column - step, row) + LightDelta(column + step, row)
                + LightDelta(column, row - step) + LightDelta(column, row + step);
            return new(color, weight, light + .125f * delta);

            float LightDelta(double x, double y) => TrySampleAt(x, y, 1, out var tap, out var coverage, reduction, coarse)
                ? (LunarPhotoBlend.Light(tap) - light) * coverage : 0;
        }

        /// <summary>
        /// Bilinear over the grid in continuous coordinates, where sample i covers [i, i + 1) and its
        /// centre sits at i + 0.5. A tap that is outside the grid or inside a hole drops out and the
        /// remaining taps keep their proportions; the surviving weight is what makes the patch fade out
        /// around holes instead of dropping to the mosaic in one step.
        /// </summary>
        private bool TrySampleAt(double column, double row, double ramp, out Vector3 color, out float weight,
            int reduction, DecodedTile? coarse) {
            color = default;
            weight = 0;
            if (ramp <= 0) return false;
            double originColumn = column - .5, originRow = row - .5;
            int left = (int)Math.Floor(originColumn), top = (int)Math.Floor(originRow);
            double fx = originColumn - left, fy = originRow - top;
            double sum = 0, channelRed = 0, channelGreen = 0, channelBlue = 0;
            int width = Width / reduction, height = Height / reduction;
            for (int offsetY = 0; offsetY <= 1; offsetY++) {
                for (int offsetX = 0; offsetX <= 1; offsetX++) {
                    int sampleColumn = left + offsetX, sampleRow = top + offsetY;
                    if (sampleColumn < 0 || sampleRow < 0 || sampleColumn >= width || sampleRow >= height) continue;
                    double tap = (offsetX == 0 ? 1 - fx : fx) * (offsetY == 0 ? 1 - fy : fy);
                    if (tap <= 0) continue;
                    uint packed = coarse is { } preview ? preview.Pixels[sampleRow * width + sampleColumn]
                        : Pixel(sampleColumn, sampleRow, reduction);
                    if ((packed >> 24) < 128) continue;
                    sum += tap;
                    channelRed += tap * (packed >> 16 & 255);
                    channelGreen += tap * (packed >> 8 & 255);
                    channelBlue += tap * (packed & 255);
                }
            }
            if (sum <= 0) return false;
            weight = (float)(Math.Min(sum, 1) * ramp);
            color = new((float)Math.Clamp(channelBlue / sum * GainBlue, 0, 255),
                (float)Math.Clamp(channelGreen / sum * GainGreen, 0, 255),
                (float)Math.Clamp(channelRed / sum * GainRed, 0, 255));
            return weight > 0;
        }

        private int MidColumns => tileColumns / LunarRegionalPhoto.NativeMidReduction;

        private uint Pixel(int column, int row, int reduction) {
            int tileColumn = column / TileSize, tileRow = row / TileSize;
            int key = TileKey(tileColumn, tileRow, reduction);
            var tile = key == lastKey ? lastTile : Tile(key, tileColumn, tileRow, reduction);
            lastKey = key;
            lastTile = tile;
            return tile.Pixels[(row - tileRow * TileSize) * tile.Width + column - tileColumn * TileSize];
        }

        private int TileKey(int col, int row, int reduction) => reduction == 1 ? row * tileColumns + col
            : tileColumns * TileRows + row * MidColumns + col;

        private DecodedTile Tile(int key, int tileColumn, int tileRow, int reduction) {
            if (!tiles.TryGetValue(key, out var tile)) {
                int width = Math.Min(TileSize, Width / reduction - tileColumn * TileSize);
                int height = Math.Min(TileSize, Height / reduction - tileRow * TileSize);
                try {
                    tile = Decode(TileName(tileColumn, tileRow, reduction), width, height);
                } catch (Exception ex) when (tolerateUnreadableTiles && IsCacheError(ex)) {
                    LunarRasterDiagnostics.Error($"Unphased could not read photo tile {tileColumn}-{tileRow} in {Key}.", ex);
                    tile = new DecodedTile(new uint[width * height], width);
                }
                // At the limb, a wide WAC scanline can span more than 16 tiles.
                // Keep its working row resident instead of decoding it again on each scanline.
                int limit = separateKaguyaProduct ? 32 : nativeKaguya ? 128 : wac != null ? 64 : TileLimit;
                if (tiles.Count == limit) tiles.Remove(order.Dequeue());
                tiles.Add(key, tile);
                order.Enqueue(key);
            }
            return tile;
        }

        private DecodedTile DecodeOverview() {
            const int reduction = LunarRegionalPhoto.NativeOverviewReduction;
            return Decode("overview.png", Width / reduction, Height / reduction);
        }

        private DecodedTile Decode(string name, int width, int height) {
            byte[] encoded = LunarPhotoArchive.ReadEntry(archive, name, width * 5L * height + 65536);
            LunarPhotoArchive.ValidatePng(encoded, name, width, height);
            using var png = new MemoryStream(encoded, writable: false);
            var frames = new PngBitmapDecoder(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
            if (frames.Count != 1)
                throw new InvalidDataException($"Polar photo tile {name} must have one frame.");
            var frame = frames[0];
            if (frame.PixelWidth != width || frame.PixelHeight != height)
                throw new InvalidDataException($"Polar photo tile {name} has an unexpected size.");
            // Straight alpha, not premultiplied: the mask has to survive exactly, since a zeroed pixel
            // is a hole in the source rather than a dark one.
            var rgba = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            var bytes = new byte[width * height * 4];
            rgba.CopyPixels(bytes, width * 4, 0);
            var pixels = new uint[width * height];
            Buffer.BlockCopy(bytes, 0, pixels, 0, bytes.Length);
            return new DecodedTile(pixels, width);
        }

        private static string TileName(int column, int row, int reduction = 1) =>
            reduction == 1 ? $"{column}-{row}" : $"m-{column}-{row}";

        public void Dispose() => archive.Dispose();

        private readonly record struct DecodedTile(uint[] Pixels, int Width);
    }
}
