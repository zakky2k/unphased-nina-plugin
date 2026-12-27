// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features.atlas {
    internal static class LunarPhotoArchive {
        // The original north-cap pilot uses a 19 x 19 grid plus its manifest.
        // Larger products provide their own file and directory limits.
        internal const long NorthFileLimit = 448L << 20;
        internal const long RegionalFileLimit = 32L << 20;
        internal const int ManifestLimit = 64 << 10;
        private const int PilotMaxEntries = 19 * 19 + 1;

        internal static ZipArchive Open(string path, long? fileLimit, int? entryLimit = null, bool projected = false) {
            var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try {
                if (fileLimit.HasValue) {
                    CheckFileLength(file.Length, fileLimit.Value);
                    CheckDirectory(file, entryLimit ?? PilotMaxEntries, projected);
                }
                return new ZipArchive(file, ZipArchiveMode.Read);
            } catch {
                file.Dispose();
                throw;
            }
        }

        internal static void CheckFileLength(long length, long limit) {
            if (length <= 0 || length > limit)
                throw new InvalidDataException("The photo cache archive has an unexpected file size.");
        }

        private static void CheckDirectory(FileStream file, int maxEntries, bool projected) {
            // Cache writers emit a single-disk ZIP with an uncommented directory.
            // Bound the directory on disk before ZipArchive allocates and indexes its entries.
            Span<byte> end = stackalloc byte[22];
            if (file.Length < end.Length)
                throw new InvalidDataException("The photo cache archive is incomplete.");
            file.Position = file.Length - end.Length;
            file.ReadExactly(end);
            int entries = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
            long directoryLength = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]);
            long directoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);
            long directoryEnd = file.Length - end.Length;
            if (projected && directoryEnd >= 76) {
                // Large projected rasters can use a fixed-size ZIP64 end record and locator.
                Span<byte> tail = stackalloc byte[76];
                file.Position = directoryEnd - tail.Length;
                file.ReadExactly(tail);
                if (BinaryPrimitives.ReadUInt32LittleEndian(tail[56..]) == 0x07064b50) {
                    directoryEnd -= tail.Length;
                    long count = BinaryPrimitives.ReadInt64LittleEndian(tail[32..]);
                    if (BinaryPrimitives.ReadUInt32LittleEndian(tail) != 0x06064b50 ||
                        BinaryPrimitives.ReadInt64LittleEndian(tail[4..]) != 44 ||
                        BinaryPrimitives.ReadInt64LittleEndian(tail[16..]) != 0 ||
                        BinaryPrimitives.ReadInt64LittleEndian(tail[24..]) != count ||
                        count < 1 || count > maxEntries ||
                        (directoryLength != uint.MaxValue && directoryLength != BinaryPrimitives.ReadInt64LittleEndian(tail[40..])) ||
                        (directoryOffset != uint.MaxValue && directoryOffset != BinaryPrimitives.ReadInt64LittleEndian(tail[48..])) ||
                        BinaryPrimitives.ReadInt32LittleEndian(tail[60..]) != 0 ||
                        BinaryPrimitives.ReadInt64LittleEndian(tail[64..]) != directoryEnd ||
                        BinaryPrimitives.ReadInt32LittleEndian(tail[72..]) != 1)
                        throw new InvalidDataException("Invalid projected ZIP64 directory.");
                    entries = (int)count;
                    directoryLength = BinaryPrimitives.ReadInt64LittleEndian(tail[40..]);
                    directoryOffset = BinaryPrimitives.ReadInt64LittleEndian(tail[48..]);
                }
            }
            if (BinaryPrimitives.ReadUInt32LittleEndian(end) != 0x06054b50
                || BinaryPrimitives.ReadUInt32LittleEndian(end[4..]) != 0
                || BinaryPrimitives.ReadUInt16LittleEndian(end[8..]) != Math.Min(entries, ushort.MaxValue)
                || BinaryPrimitives.ReadUInt16LittleEndian(end[10..]) != Math.Min(entries, ushort.MaxValue)
                || entries < (projected ? 1 : 2) || entries > maxEntries
                || BinaryPrimitives.ReadUInt16LittleEndian(end[20..]) != 0
                || directoryLength < entries * 46 || directoryLength > Math.Max(128 << 10, (projected ? entries : maxEntries) * 128L)
                || directoryOffset < 0 || directoryOffset != directoryEnd - directoryLength)
                throw new InvalidDataException("The photo cache archive has an unsupported ZIP directory.");
            file.Position = 0;
        }

        internal static byte[] ReadEntry(ZipArchive archive, string name, long limit) {
            var entry = archive.GetEntry(name);
            if (entry == null || entry.Length <= 0 || entry.Length > limit)
                throw new InvalidDataException($"Photo cache entry {name} is missing or oversized.");
            var bytes = new byte[checked((int)entry.Length)];
            using var input = entry.Open();
            if (input.ReadAtLeast(bytes, bytes.Length, false) != bytes.Length || input.ReadByte() != -1)
                throw new InvalidDataException($"Photo cache entry {name} does not match its declared size.");
            AtlasRasterTrace.Read(name, bytes.Length);
            return bytes;
        }

        internal static void ValidatePng(ReadOnlySpan<byte> png, string name, int width, int height) {
            ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
            if (png.Length < 33 || !png[..8].SequenceEqual(signature)
                || BinaryPrimitives.ReadUInt32BigEndian(png[8..]) != 13 || !png[12..16].SequenceEqual("IHDR"u8))
                throw new InvalidDataException($"Photo cache tile {name} is not a PNG with a valid header.");
            if (BinaryPrimitives.ReadUInt32BigEndian(png[16..]) != width
                || BinaryPrimitives.ReadUInt32BigEndian(png[20..]) != height)
                throw new InvalidDataException($"Photo cache tile {name} has unexpected PNG dimensions.");

            // Text/profile chunks and animation frames can inflate independently of the tile geometry.
            // Cache tiles contain a single image with raw colour and alpha.
            var chunks = png[33..];
            while (chunks.Length >= 12) {
                uint length = BinaryPrimitives.ReadUInt32BigEndian(chunks);
                if (length > chunks.Length - 12) break;
                var kind = chunks[4..8];
                if (kind.SequenceEqual("IHDR"u8) || kind.SequenceEqual("iCCP"u8)
                    || kind.SequenceEqual("zTXt"u8) || kind.SequenceEqual("iTXt"u8)
                    || kind.SequenceEqual("acTL"u8) || kind.SequenceEqual("fcTL"u8) || kind.SequenceEqual("fdAT"u8))
                    throw new InvalidDataException($"Photo cache tile {name} has an unsupported PNG chunk.");
                if (kind.SequenceEqual("IEND"u8) && length == 0 && chunks.Length == 12) return;
                if (kind.SequenceEqual("IEND"u8)) break;
                chunks = chunks[(12 + (int)length)..];
            }
            throw new InvalidDataException($"Photo cache tile {name} has an invalid PNG chunk layout.");
        }

        internal static byte[] ReadEncodedTile(ZipArchive archive, string name, int width, int height,
            string encoding, bool kaguyaNative = false) {
            byte[] encoded = ReadEntry(archive, name, width * 5L * height + 65536);
            using var stream = new MemoryStream(encoded, writable: false);
            const BitmapCreateOptions options = BitmapCreateOptions.PreservePixelFormat;
            const BitmapCacheOption cache = BitmapCacheOption.OnDemand;
            if (encoding == "png") ValidatePng(encoded, name, width, height);
            BitmapDecoder decoder = encoding switch {
                "png" => new PngBitmapDecoder(stream, options, cache),
                "jpeg" => new JpegBitmapDecoder(stream, options, cache),
                _ => new TiffBitmapDecoder(stream, options, cache)
            };
            if (decoder.Frames.Count != 1 || decoder.Frames[0].PixelWidth != width || decoder.Frames[0].PixelHeight != height)
                throw new InvalidDataException($"Photo cache tile {name} has unexpected dimensions.");
            var frame = decoder.Frames[0];
            var pixels = new byte[width * height * 4];
            if (kaguyaNative && encoding == "tiff") {
                if (frame.Format != PixelFormats.Gray16)
                    throw new InvalidDataException($"Kaguya TIFF tile {name} must preserve unsigned 16-bit samples.");
                var native = new ushort[width * height];
                frame.CopyPixels(native, width * 2, 0);
                for (int i = 0; i < native.Length; i++) {
                    byte gray = KaguyaDisplayTone[native[i]];
                    int index = i * 4;
                    pixels[index] = pixels[index + 1] = pixels[index + 2] = gray;
                    pixels[index + 3] = 255;
                }
            } else {
                var image = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                image.CopyPixels(pixels, width * 4, 0);
            }

            string maskName = encoding == "png" || name.EndsWith(".jpg", StringComparison.Ordinal) || name.EndsWith(".tif", StringComparison.Ordinal)
                ? name[..^4] : name;
            maskName += ".mask.png";
            if (archive.GetEntry(maskName) != null) {
                byte[] mask = ReadEntry(archive, maskName, width * 2L * height + 65536);
                ValidatePng(mask, maskName, width, height);
                using var maskStream = new MemoryStream(mask, writable: false);
                var maskFrame = new PngBitmapDecoder(maskStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                if (maskFrame.Format != PixelFormats.Gray8)
                    throw new InvalidDataException($"Photo cache mask {maskName} is not eight-bit grayscale.");
                var alpha = new byte[width * height];
                maskFrame.CopyPixels(alpha, width, 0);
                for (int i = 0; i < alpha.Length; i++) pixels[4 * i + 3] = alpha[i];
            }
            return pixels;
        }

        private static readonly byte[] KaguyaDisplayTone = Enumerable.Range(0, 65536).Select(sample =>
            (byte)Math.Round(255 * Math.Min(1, Math.Log(1 + Math.Max(0, sample - 204) / 171d)
                / Math.Log(1 + (1482 - 204) / 171d)))).ToArray();
    }
}
