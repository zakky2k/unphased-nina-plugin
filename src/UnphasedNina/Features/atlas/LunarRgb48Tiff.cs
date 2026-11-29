// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;

namespace Zakfo.Unphased.Features.atlas {
    // The 2025 NASA TIFF stores little-endian 48-bit RGB in one LZW strip per scanline.
    // WIC cannot copy pixels from its >2 GiB source, so decode just the scanlines we need.
    internal sealed class LunarRgb48Tiff {
        private readonly Stream source;
        private readonly int width;
        private readonly uint[] offsets;
        private readonly int[] sizes;
        private readonly byte[] encoded, row;
        private readonly ushort[] prefixes = new ushort[4096];
        private readonly byte[] suffixes = new byte[4096], stack = new byte[4096];

        internal LunarRgb48Tiff(Stream source, int width, int height) {
            this.source = source;
            this.width = width;
            using var reader = new BinaryReader(source, System.Text.Encoding.UTF8, leaveOpen: true);
            if (reader.ReadUInt32() != 0x002a4949)
                throw new InvalidDataException("Unexpected 2025 NASA TIFF header.");
            source.Position = reader.ReadUInt32();
            int count = reader.ReadUInt16();
            var tags = new Dictionary<ushort, (int Type, uint Count, uint Value)>();
            for (int i = 0; i < count; i++) {
                var tag = reader.ReadUInt16();
                tags.Add(tag, (reader.ReadUInt16(), reader.ReadUInt32(), reader.ReadUInt32()));
            }
            uint Entry(ushort tag, uint fallback = 0) => tags.TryGetValue(tag, out var value)
                ? value.Type == 3 && value.Count == 1 ? value.Value & 0xffff : value.Value
                : fallback;
            if (Entry(256) != width || Entry(257) != height || Entry(259) != 5 || Entry(262) != 2 ||
                Entry(274, 1) != 1 || Entry(277) != 3 || Entry(278) != 1 || Entry(284, 1) != 1 ||
                Entry(317, 1) != 1 || Entry(339, 1) != 1 ||
                !tags.TryGetValue(258, out var bits) || bits.Type != 3 || bits.Count != 3 ||
                !tags.TryGetValue(273, out var stripOffsets) || stripOffsets.Type != 4 || stripOffsets.Count != height ||
                !tags.TryGetValue(279, out var stripSizes) || stripSizes.Type != 4 || stripSizes.Count != height)
                throw new InvalidDataException("Unexpected 2025 NASA TIFF layout.");
            source.Position = bits.Value;
            if (reader.ReadUInt16() != 16 || reader.ReadUInt16() != 16 || reader.ReadUInt16() != 16)
                throw new InvalidDataException("The 2025 NASA TIFF must have 16-bit RGB channels.");
            offsets = new uint[height];
            sizes = new int[height];
            source.Position = stripOffsets.Value;
            for (int i = 0; i < height; i++) offsets[i] = reader.ReadUInt32();
            source.Position = stripSizes.Value;
            for (int i = 0; i < height; i++) {
                uint size = reader.ReadUInt32();
                if (size == 0 || size > width * 12 || (long)offsets[i] + size > source.Length)
                    throw new InvalidDataException("Invalid 2025 NASA TIFF strip range.");
                sizes[i] = (int)size;
            }
            row = new byte[width * 6];
            encoded = new byte[sizes.Max()];
        }

        internal void ReadBand(int firstRow, int rows, byte[] bgr, CancellationToken token) {
            for (int y = 0; y < rows; y++) {
                token.ThrowIfCancellationRequested();
                int index = firstRow + y;
                source.Position = offsets[index];
                source.ReadExactly(encoded.AsSpan(0, sizes[index]));
                Decode(sizes[index]);
                int target = y * width * 3;
                for (int i = 0; i < row.Length; i += 6) {
                    bgr[target++] = row[i + 5];
                    bgr[target++] = row[i + 3];
                    bgr[target++] = row[i + 1];
                }
            }
        }

        private void Decode(int length) {
            const int clear = 256, end = 257, firstEntry = 258;
            int bits = 9, next = firstEntry, previous = -1;
            int input = 0, output = 0, buffered = 0;
            int first = 0;
            uint accumulator = 0;
            while (true) {
                while (buffered < bits) {
                    if (input == length) throw new InvalidDataException("Incomplete TIFF LZW strip.");
                    accumulator = (accumulator << 8) | encoded[input++];
                    buffered += 8;
                }
                buffered -= bits;
                int code = (int)(accumulator >> buffered) & ((1 << bits) - 1);
                if (code == end) break;
                if (code == clear) {
                    bits = 9;
                    next = firstEntry;
                    previous = -1;
                    continue;
                }
                if (code > next || (previous < 0 && code >= clear))
                    throw new InvalidDataException("Invalid TIFF LZW code.");
                int entry = code, count = 0;
                if (entry == next) {
                    stack[count++] = (byte)first;
                    entry = previous;
                }
                while (entry >= firstEntry) {
                    stack[count++] = suffixes[entry];
                    entry = prefixes[entry];
                }
                first = entry;
                if (output + count + 1 > row.Length)
                    throw new InvalidDataException("The TIFF strip expands beyond one scanline.");
                row[output++] = (byte)first;
                while (count > 0) row[output++] = stack[--count];
                if (previous >= 0 && next < prefixes.Length) {
                    prefixes[next] = (ushort)previous;
                    suffixes[next++] = (byte)first;
                    // TIFF LZW grows the code width one entry before a power of two.
                    if (bits < 12 && next == (1 << bits) - 1) bits++;
                }
                previous = code;
            }
            if (output != row.Length) throw new InvalidDataException("Unexpected TIFF LZW scanline size.");
        }
    }
}
