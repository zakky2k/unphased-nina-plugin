// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features.atlas {
    // A ZIP index gives random access to locally compressed tiles. Decode a bounded set per
    // render so that large assets never need a full native-resolution bitmap in memory.
    internal static class LunarRasterCache {
        internal const int Side = 512;
        private const int PreviewFactor = 4;
        private const int TileLimit = 64;

        internal static void Convert(BitmapSource source, string path, bool elevation, CancellationToken token, int jpegQuality = 92) {
            int channels = elevation ? 2 : 3;
            Convert(source.PixelWidth, source.PixelHeight, path, elevation, token, (y, rows, band) =>
                source.CopyPixels(new Int32Rect(0, y, source.PixelWidth, rows), band, source.PixelWidth * channels, 0), jpegQuality);
        }

        internal static void Convert(int width, int height, string path, bool elevation, CancellationToken token,
            Action<int, int, byte[]> readBand, int jpegQuality = 92, bool preparedPhoto = false) {
            int channels = elevation ? 2 : 3;
            int stride = width * channels;
            int previewWidth = width / PreviewFactor, previewHeight = height / PreviewFactor;
            var preview = new byte[previewWidth * previewHeight * channels];
            var band = new byte[stride * Side];
            var tile = new byte[Side * Side * channels];
            int highest = 0;
            using var file = File.Create(path);
            using var archive = new ZipArchive(file, ZipArchiveMode.Create);
            for (int y = 0; y < height; y += Side) {
                token.ThrowIfCancellationRequested();
                int rows = Math.Min(Side, height - y);
                readBand(y, rows, band);
                ReduceBand(band, preview, y, rows, width, elevation, ref highest);
                for (int x = 0; x < width; x += Side) {
                    token.ThrowIfCancellationRequested();
                    int columns = Math.Min(Side, width - x);
                    int tileStride = columns * channels;
                    for (int r = 0; r < rows; r++)
                        Buffer.BlockCopy(band, r * stride + x * channels, tile, r * tileStride, tileStride);
                    using var entry = archive.CreateEntry(TileName(x / Side, y / Side),
                        elevation ? CompressionLevel.Fastest : CompressionLevel.NoCompression).Open();
                    if (elevation) entry.Write(tile, 0, tileStride * rows);
                    else SavePhoto(entry, tile, columns, rows, jpegQuality, preparedPhoto);
                }
            }
            if (elevation) {
                using var metadata = new BinaryWriter(archive.CreateEntry("maximum").Open());
                metadata.Write(highest);
            }
            using var overview = archive.CreateEntry("preview", CompressionLevel.NoCompression).Open();
            if (elevation) {
                using var zlib = new ZLibStream(overview, CompressionLevel.Fastest);
                zlib.Write(preview);
            } else {
                SavePhoto(overview, preview, previewWidth, previewHeight, jpegQuality, preparedPhoto);
            }
        }

        private static void ReduceBand(byte[] band, byte[] preview, int y, int rows, int width, bool elevation, ref int highest) {
            int channels = elevation ? 2 : 3;
            int previewWidth = width / PreviewFactor;
            for (int r = 0; r < rows; r += PreviewFactor) {
                for (int x = 0; x < width; x += PreviewFactor) {
                    int target = ((y + r) / PreviewFactor * previewWidth + x / PreviewFactor) * channels;
                    if (elevation) {
                        int sum = 0;
                        for (int dy = 0; dy < PreviewFactor; dy++)
                            for (int dx = 0; dx < PreviewFactor; dx++) {
                                int p = ((r + dy) * width + x + dx) * 2;
                                int sampleHeight = band[p] | band[p + 1] << 8;
                                sum += sampleHeight;
                                highest = Math.Max(highest, sampleHeight);
                            }
                        int sample = (sum + 8) / 16;
                        preview[target] = (byte)sample;
                        preview[target + 1] = (byte)(sample >> 8);
                    } else {
                        for (int c = 0; c < 3; c++) {
                            int sum = 0;
                            for (int dy = 0; dy < PreviewFactor; dy++)
                                for (int dx = 0; dx < PreviewFactor; dx++)
                                    sum += band[((r + dy) * width + x + dx) * 3 + c];
                            preview[target + c] = (byte)((sum + 8) / 16);
                        }
                    }
                }
            }
        }

        private static void SavePhoto(Stream stream, byte[] data, int width, int height, int jpegQuality, bool lossless) {
            var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, data, width * 3);
            BitmapEncoder encoder = lossless ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = jpegQuality };
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var encoded = new MemoryStream();
            encoder.Save(encoded);
            encoded.WriteTo(stream);
        }

        internal static void EncodePreparedPhoto(string source, string destination, int width, int height,
            int jpegQuality, CancellationToken token) {
            int columns = (width + Side - 1) / Side, rows = (height + Side - 1) / Side;
            int count = columns * rows + 1;
            using var prepared = LunarPhotoArchive.Open(source, (long)width * height * 5 + (16 << 20), count);
            if (prepared.Entries.Count != count)
                throw new InvalidDataException("The prepared photo has an unexpected number of tiles.");
            using var file = File.Create(destination);
            using var output = new ZipArchive(file, ZipArchiveMode.Create);
            for (int row = 0; row < rows; row++)
                for (int col = 0; col < columns; col++)
                    Encode(TileName(col, row), Math.Min(Side, width - col * Side),
                        Math.Min(Side, height - row * Side));
            Encode("preview", width / PreviewFactor, height / PreviewFactor);

            void Encode(string name, int w, int h) {
                token.ThrowIfCancellationRequested();
                using var input = new MemoryStream(LunarPhotoArchive.ReadEntry(prepared, name,
                    (long)w * h * 4 + (1 << 20)));
                var png = new PngBitmapDecoder(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                if (png.Frames.Count != 1 || png.Frames[0].PixelWidth != w || png.Frames[0].PixelHeight != h)
                    throw new InvalidDataException("A prepared photo tile has unexpected dimensions.");
                var image = new FormatConvertedBitmap(png.Frames[0], PixelFormats.Bgr24, null, 0);
                var pixels = new byte[w * h * 3];
                image.CopyPixels(pixels, w * 3, 0);
                using var entry = output.CreateEntry(name, CompressionLevel.NoCompression).Open();
                SavePhoto(entry, pixels, w, h, jpegQuality, false);
            }
        }

        private static void ReadElevation(ZipArchive archive, string name, int width, int height, byte[] tile) {
            if (archive.GetEntry(name + ".dem") != null) {
                byte[] raw = LunarPhotoArchive.ReadEntry(archive, name + ".dem", 1 + width * height * 2);
                float[] meters = AtlasHeightTile.Decode(raw, width, height, true);
                for (int i = 0; i < meters.Length; i++) {
                    if (!float.IsFinite(meters[i]) || meters[i] < -10000 || meters[i] > 22767)
                        throw new InvalidDataException("Invalid predictive lunar elevation.");
                    int value = ((int)meters[i] + 10000) * 2;
                    tile[2 * i] = (byte)value;
                    tile[2 * i + 1] = (byte)(value >> 8);
                }
                return;
            }
            using var input = OpenEntry(archive, name);
            input.ReadExactly(tile.AsSpan(0, width * height * 2));
            if (input.ReadByte() != -1) throw new InvalidDataException("An elevation tile has unexpected data.");
        }

        private static string TileName(int x, int y) => FormattableString.Invariant($"{x}-{y}");

        private static ZipArchive Open(string path) {
            var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try {
                return new ZipArchive(file, ZipArchiveMode.Read);
            } catch {
                file.Dispose();
                throw;
            }
        }

        internal static T ReadPreview<T>(string path, Func<Stream, T> decode) {
            using var archive = Open(path);
            var entry = archive.GetEntry("preview") ?? throw new InvalidDataException("Lunar cache entry preview is missing.");
            using var stream = entry.Open();
            var result = decode(stream);
            AtlasRasterTrace.Opened(Path.GetFileName(path), "preview", "preview");
            AtlasRasterTrace.Read("preview", entry.Length);
            return result;
        }

        private static Stream OpenEntry(ZipArchive archive, string name) =>
            (archive.GetEntry(name) ?? throw new InvalidDataException($"Lunar cache entry {name} is missing.")).Open();

        internal static void VerifyPortable(string path, LunarAtlasAssets.NasaAsset asset, long fileLimit,
            CancellationToken token) {
            if (!asset.Tiled) {
                using var file = File.OpenRead(path);
                if (asset.Elevation) {
                    using var zlib = new ZLibStream(file, CompressionMode.Decompress);
                    VerifyLength(zlib, (long)asset.Width * asset.Height * 2, token);
                } else VerifyJpeg(file, asset.Width, asset.Height);
                return;
            }

            int columns = (asset.Width + Side - 1) / Side;
            int rows = (asset.Height + Side - 1) / Side;
            int count = columns * rows + (asset.Elevation ? 2 : 1);
            using var archive = LunarPhotoArchive.Open(path, fileLimit, count);
            if (archive.Entries.Count != count)
                throw new InvalidDataException("The raster cache has an unexpected number of entries.");
            int previewWidth = asset.Width / PreviewFactor, previewHeight = asset.Height / PreviewFactor;
            if (asset.Elevation) {
                byte[] maximum = LunarPhotoArchive.ReadEntry(archive, "maximum", sizeof(int));
                if (maximum.Length != sizeof(int) || BitConverter.ToUInt32(maximum) > ushort.MaxValue)
                    throw new InvalidDataException("The elevation cache has an invalid maximum.");
                using var preview = OpenEntry(archive, "preview");
                using var zlib = new ZLibStream(preview, CompressionMode.Decompress);
                VerifyLength(zlib, (long)previewWidth * previewHeight * 2, token);
            } else {
                using var preview = new MemoryStream(LunarPhotoArchive.ReadEntry(archive, "preview",
                    (long)previewWidth * previewHeight * 4 + (1 << 20)));
                VerifyJpeg(preview, previewWidth, previewHeight);
            }

            var rawTile = asset.Elevation ? new byte[Side * Side * 2] : null;
            for (int row = 0; row < rows; row++) {
                int height = Math.Min(Side, asset.Height - row * Side);
                for (int col = 0; col < columns; col++) {
                    token.ThrowIfCancellationRequested();
                    int width = Math.Min(Side, asset.Width - col * Side);
                    string name = TileName(col, row);
                    if (asset.Elevation) {
                        ReadElevation(archive, name, width, height, rawTile);
                    } else {
                        using var tile = new MemoryStream(LunarPhotoArchive.ReadEntry(archive, name, 2 << 20));
                        VerifyJpeg(tile, width, height);
                    }
                }
            }
        }

        private static void VerifyLength(Stream stream, long length, CancellationToken token) {
            Span<byte> block = stackalloc byte[8192];
            while (length > 0) {
                token.ThrowIfCancellationRequested();
                int size = (int)Math.Min(length, block.Length);
                stream.ReadExactly(block[..size]);
                length -= size;
            }
            if (stream.ReadByte() != -1) throw new InvalidDataException("The elevation cache has unexpected data.");
        }

        private static void VerifyJpeg(Stream stream, int width, int height) {
            var decoder = new JpegBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
            if (decoder.Frames.Count != 1 || decoder.Frames[0].PixelWidth != width || decoder.Frames[0].PixelHeight != height)
                throw new InvalidDataException("A lunar JPEG cache has unexpected dimensions.");
        }

        internal sealed class Reader : IDisposable {
            private readonly ZipArchive archive;
            private readonly string source;
            private readonly int channels;
            private readonly int columns;
            private readonly Dictionary<int, byte[]> tiles = new();
            private readonly Queue<int> order = new();
            private int lastKey = -1;
            private byte[] lastTile = Array.Empty<byte>();

            internal int Width { get; }
            internal int Height { get; }
            internal float HighestKm { get; }

            internal Reader(string path, int width, int height, bool elevation) {
                archive = Open(path);
                source = Path.GetFileName(path);
                Width = width;
                Height = height;
                channels = elevation ? 2 : 3;
                columns = (width + Side - 1) / Side;
                if (elevation) {
                    try {
                        using var metadata = new BinaryReader(OpenEntry(archive, "maximum"));
                        HighestKm = metadata.ReadInt32() * .0005f;
                    } catch {
                        archive.Dispose();
                        throw;
                    }
                }
            }

            internal float HeightAt(int x, int y) {
                var data = Pixel(x, y, out int offset);
                return (data[offset] | data[offset + 1] << 8) * .0005f;
            }

            internal int ColorAt(int x, int y) {
                var data = Pixel(x, y, out int offset);
                return data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16;
            }

            internal LunarGpuPhotoTile ReadPhotoTile(int col, int row) {
                if (channels != 3) throw new InvalidOperationException("The opened raster stores elevation.");
                int w = Math.Min(Side, Width - col * Side);
                int h = Math.Min(Side, Height - row * Side);
                return LunarGpuPhotoGrid.ReadBgr(RawTile(col, row), w, w, h, 0, 0);
            }

            private byte[] Pixel(int x, int y, out int offset) {
                int col = x / Side, row = y / Side;
                int w = Math.Min(Side, Width - col * Side);
                offset = ((y % Side) * w + x % Side) * channels;
                var tile = RawTile(col, row);
                lastKey = row * columns + col;
                lastTile = tile;
                return tile;
            }

            private byte[] RawTile(int col, int row) {
                int key = row * columns + col;
                if (key == lastKey) return lastTile;
                if (!tiles.TryGetValue(key, out var tile)) {
                    int h = Math.Min(Side, Height - row * Side);
                    int w = Math.Min(Side, Width - col * Side);
                    tile = new byte[w * h * channels];
                    var name = TileName(col, row);
                    string stored = channels == 2 && archive.GetEntry(name + ".dem") != null ? name + ".dem" : name;
                    var member = archive.GetEntry(stored) ?? throw new InvalidDataException($"Lunar cache entry {stored} is missing.");
                    if (channels == 2) {
                        ReadElevation(archive, name, w, h, tile);
                    } else {
                        using var entry = member.Open();
                        using var jpeg = new MemoryStream();
                        entry.CopyTo(jpeg);
                        jpeg.Position = 0;
                        var frame = BitmapFrame.Create(jpeg, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                        if (frame.PixelWidth != w || frame.PixelHeight != h)
                            throw new InvalidDataException("A lunar JPEG tile has an unexpected size.");
                        var bgr = new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0);
                        bgr.CopyPixels(tile, w * channels, 0);
                    }
                    AtlasRasterTrace.Opened(source, "native", name);
                    AtlasRasterTrace.Read(name, member.Length);
                    if (tiles.Count == TileLimit) tiles.Remove(order.Dequeue());
                    tiles.Add(key, tile);
                    order.Enqueue(key);
                }
                return tile;
            }

            public void Dispose() => archive.Dispose();
        }
    }
}
