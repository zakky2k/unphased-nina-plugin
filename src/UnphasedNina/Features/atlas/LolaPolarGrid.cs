// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// A published LOLA 75 degree polar product: a bare row-major square of little-endian signed
    /// int16 samples. The PDS3 label is a separate .lbl file, so the .img carries no header at all -
    /// a 3812 sample product is exactly 3812 * 3812 * 2 bytes, and the 15248 sample one is 465,003,008.
    /// Read bands of whole rows for the same reason the 2025 TIFF is: a render never needs the grid.
    /// </summary>
    internal sealed class LolaPolarGrid {
        private readonly Stream source;
        private readonly byte[] row;
        private readonly byte[] pair = new byte[2];

        internal int Size { get; }

        internal LolaPolarGrid(Stream source, int size) {
            // Ask for CanSeek before Length: an unseekable stream throws NotSupportedException from
            // Length, which hides the reason the product cannot be read at all.
            if (!source.CanSeek)
                throw new InvalidDataException("A LOLA polar grid is read band by band, so its source must be seekable.");
            if (size <= 0)
                throw new InvalidDataException("A LOLA polar grid needs a positive sample size from its label.");
            long bytes = (long)size * size * 2;
            if (source.Length != bytes)
                throw new InvalidDataException(
                    $"LOLA polar grid is {source.Length} bytes, not the {bytes} a {size} by {size} int16 product has.");
            this.source = source;
            Size = size;
            row = new byte[size * 2];
        }

        /// <summary>Whole rows of the product's own samples, byte for byte, into the caller's band.</summary>
        internal void ReadRawBand(int firstRow, int rows, byte[] destination, CancellationToken token) {
            for (int y = 0; y < rows; y++) {
                token.ThrowIfCancellationRequested();
                source.Position = (long)(firstRow + y) * Size * 2;
                source.ReadExactly(destination.AsSpan(y * Size * 2, Size * 2));
            }
        }

        /// <summary>
        /// The same rows as the cache stores them: unsigned 16-bit half-metres over the plugin's
        /// 1727400 m datum. A DN of 0 is the label's 1737400 m reference radius, ten kilometres above
        /// that datum, so the shift is twenty thousand half-metres - carried as a parameter because a
        /// product on another radius would need another number, not a silent constant.
        /// </summary>
        internal void ReadCacheBand(int firstRow, int rows, byte[] destination, int datumHalfMetres,
            CancellationToken token) {
            for (int y = 0; y < rows; y++) {
                token.ThrowIfCancellationRequested();
                source.Position = (long)(firstRow + y) * Size * 2;
                source.ReadExactly(row);
                int target = y * Size * 2;
                for (int x = 0; x < Size; x++) {
                    short dn = (short)(row[2 * x] | row[2 * x + 1] << 8);
                    int height = dn + datumHalfMetres;
                    // Wrapping would turn the floor of a polar pit into a summit, and only the
                    // rendered map would show it, so name the sample instead.
                    if (height < 0 || height > ushort.MaxValue)
                        throw new InvalidDataException(
                            $"LOLA sample {dn} at row {firstRow + y} column {x} leaves the cache datum of "
                            + $"{datumHalfMetres} half-metres outside 0 to {ushort.MaxValue}.");
                    destination[target++] = (byte)height;
                    destination[target++] = (byte)(height >> 8);
                }
            }
        }

        internal short SampleAt(int x, int y) {
            RequireInside(x, y);
            source.Position = ((long)y * Size + x) * 2;
            source.ReadExactly(pair);
            return (short)(pair[0] | pair[1] << 8);
        }

        internal void ReadRow(int y, short[] samples) {
            RequireInside(0, y);
            if (samples.Length < Size)
                throw new ArgumentException($"A LOLA row needs {Size} samples, the array has {samples.Length}.",
                    nameof(samples));
            source.Position = (long)y * Size * 2;
            source.ReadExactly(row);
            for (int x = 0; x < Size; x++) samples[x] = (short)(row[2 * x] | row[2 * x + 1] << 8);
        }

        private void RequireInside(int x, int y) {
            if ((uint)x >= Size || (uint)y >= Size)
                throw new ArgumentOutOfRangeException(nameof(x), $"LOLA sample {x}, {y} is outside a {Size} grid.");
        }
    }

    /// <summary>
    /// Where a planetocentric point falls in one LOLA polar cap product. Grid coordinates are
    /// continuous and 0-based, with the centre of sample index i at i + 0.5, so the pole sits at
    /// Size / 2 - 0.5: the label's LINE_PROJECTION_OFFSET and SAMPLE_PROJECTION_OFFSET are 1905.5 for
    /// the 3812 sample product, which puts the pole in the middle of one sample rather than between
    /// four. A half-pixel slip here is invisible until the cap is drawn on the map.
    /// </summary>
    internal readonly record struct PolarCap(int Size, double MapScaleKm, double CapLatitude, bool North) {
        private const double Radians = Math.PI / 180;

        /// <summary>Centre of the square in the same continuous coordinates Pixel returns.</summary>
        internal double Centre => Size / 2.0 - .5;

        internal bool Covers(double latitude) => Math.Abs(latitude) >= CapLatitude;

        /// <summary>Sample index covering the continuous coordinate Pixel returned.</summary>
        internal static int Index(double coordinate) => (int)Math.Floor(coordinate);

        internal (double X, double Y) Pixel(double latitude, double longitude) {
            double rho = Rho(latitude), angle = longitude * Radians;
            // The one place each cap's orientation is decided, and it is measured rather than read off the
            // labels: CENTER_LONGITUDE 0 with MAP_PROJECTION_ROTATION 0 does not say which way round a
            // polar product is. Both caps were converted and compared with the plugin's own global
            // elevation grid over 2 by 2 degree cells at 76 to 88 degrees: this transform correlates at
            // 0.92 to 1.00 at every latitude in both caps, while a mirror, a quarter turn or a half turn
            // in either direction comes to 0.35 or less. So longitude 180, not 0, is on the near edge of
            // the square, and the two caps remain exact mirrors of each other about the pole's row.
            double outward = North ? -1 : 1;
            return (Centre + rho * Math.Sin(angle) / MapScaleKm,
                Centre - outward * rho * Math.Cos(angle) / MapScaleKm);
        }

        /// <summary>Latitude on the central column of the cap, for the common vertical walk.</summary>
        internal double LatitudeAt(double y) => LatitudeAt(Centre, y);

        internal double LatitudeAt(double x, double y) {
            double dx = x - Centre, dy = y - Centre;
            // The inverse of Rho: the colatitude is twice the angle whose tangent is rho over twice the
            // radius, so a missing factor of two here quietly doubles every latitude the cap reports.
            double latitude = 90 - 2 * Math.Atan(Math.Sqrt(dx * dx + dy * dy) * MapScaleKm
                / (2 * LunarAtlasGeometry.RadiusKm)) / Radians;
            return North ? latitude : -latitude;
        }

        /// <summary>
        /// Stereographic distance from the pole in kilometres. The label's latitudes are already
        /// planetocentric on the same sphere the plugin uses, so no reduction is needed.
        /// Internal rather than private because the shading pass needs the same radius to choose an
        /// east-west probe that is one cap pixel apart in the product, not one degree apart on the
        /// ground - see LunarPolarTerrain.Slopes.
        /// </summary>
        internal static double Rho(double latitude) =>
            2 * LunarAtlasGeometry.RadiusKm * Math.Tan((90 - Math.Abs(latitude)) / 2 * Radians);
    }
}
