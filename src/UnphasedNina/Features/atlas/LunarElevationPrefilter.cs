// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// Builds a derived elevation cache in which every sample is replaced by the weighted mean
    /// of its own neighbourhood. The point is comparison, not correction: the grid is sampled
    /// once per cell, so a shadow march that lands on cell centres reads a systematically
    /// different surface from one that lands between them. A pre-filtered copy removes that
    /// difference, at the cost of the relief that lives inside a cell.
    /// </summary>
    internal static class LunarElevationPrefilter {
        /// <summary>
        /// One separable [1 2 1] / 4 pass along each axis, so an output sample is the 16-tap
        /// weighted mean of its 3x3 neighbourhood. Longitude wraps, because the grid is
        /// equirectangular and a cut at the seam would show as a line every 360 degrees.
        /// Heights are half-metres, so the whole filter stays in integers.
        /// </summary>
        internal static void FilterRow(ushort[] source, int above, int same, int below,
            ushort[] target, int offset, int width) {
            for (int x = 0; x < width; x++) {
                int left = x == 0 ? width - 1 : x - 1;
                int right = x == width - 1 ? 0 : x + 1;
                int sum = Tap(source, above + left, above + x, above + right)
                    + 2 * Tap(source, same + left, same + x, same + right)
                    + Tap(source, below + left, below + x, below + right);
                target[offset + x] = (ushort)((sum + 8) / 16);
            }
        }

        private static int Tap(ushort[] source, int left, int middle, int right) =>
            source[left] + 2 * source[middle] + source[right];

        /// <summary>
        /// Rewrites the whole tiled elevation cache at <paramref name="source"/> into a
        /// pre-filtered cache at <paramref name="target"/>. Rows are streamed a band at a
        /// time, with one row of the neighbouring band on each side, so tiles never meet a
        /// seam of their own smoothing.
        /// </summary>
        internal static void Build(string source, int width, int height, string target,
            IProgress<double> progress, CancellationToken token) {
            using var reader = new LunarRasterCache.Reader(source, width, height, true);
            var filtered = new ushort[width];
            LunarRasterCache.Convert(width, height, target, true, token, (y, rows, band) => {
                int top = Math.Max(0, y - 1), bottom = Math.Min(height - 1, y + rows);
                var raw = new ushort[width * (bottom - top + 1)];
                reader.ReadBand(top, bottom - top + 1, raw);
                for (int r = 0; r < rows; r++) {
                    token.ThrowIfCancellationRequested();
                    int at = (y + r - top) * width;
                    FilterRow(raw, Math.Max(0, at - width), at, Math.Min(raw.Length - width, at + width),
                        filtered, 0, width);
                    Buffer.BlockCopy(filtered, 0, band, r * width * 2, width * 2);
                }
                progress.Report((double)(y + rows) / height);
            });
        }
    }
}
