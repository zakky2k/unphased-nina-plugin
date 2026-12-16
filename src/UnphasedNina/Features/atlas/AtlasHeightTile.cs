// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;

namespace Zakfo.Unphased.Features.atlas;

internal static class AtlasHeightTile {
    internal static float[] Decode(byte[] bytes, int width, int height, bool predictive, float? nativeStep = null) {
        var result = new float[width * height];
        if (bytes.Length == 0) throw new InvalidDataException("Empty height tile.");
        if (!predictive || bytes[0] == 'F') {
            int offset = predictive ? 1 : 0;
            if (bytes.Length != result.Length * 4 + offset) throw new InvalidDataException("Invalid Float32 tile.");
            Buffer.BlockCopy(bytes, offset, result, 0, bytes.Length - offset);
            return result;
        }
        bool scaled = bytes[0] == 'S';
        if (scaled && nativeStep is not (> 0 and <= float.MaxValue / 32767))
            throw new InvalidDataException("Missing or invalid native height increment.");
        if ((!scaled && bytes[0] != 'D') || bytes.Length != result.Length * 2 + 1)
            throw new InvalidDataException("Invalid predictive height tile.");
        float step = scaled ? nativeStep.Value : 1f;
        // Each 128-row block stores low and high byte planes. Prediction resets at each row.
        for (int start = 0; start < result.Length; start += 128 * width) {
            int size = Math.Min(128 * width, result.Length - start);
            short value = 0;
            for (int i = 0; i < size; i++) {
                if (i % width == 0) value = 0;
                int offset = 1 + start * 2 + i;
                value = unchecked((short)(value + bytes[offset] + (bytes[offset + size] << 8)));
                result[start + i] = value == short.MinValue ? float.NaN : value * step;
            }
        }
        return result;
    }
}
