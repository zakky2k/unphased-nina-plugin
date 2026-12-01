// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Numerics;
using NINA.Core.Utility;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// The two LOLA 75 degree polar caps as a height field the shading pass can read in the same
    /// (u, v) coordinates the equirectangular elevation grid uses.
    ///
    /// The equirectangular grid is stretched by 1 / cos(latitude), so at 80 degrees its own cell is
    /// six times wider in kilometres of longitude than it is at the equator and the poles come out
    /// soft however good the installed map is. The caps hold the same latitudes at 120 m or 60 m in
    /// polar stereographic, which is why they are stored in their own projection: this class projects
    /// the handful of points the shadow march asks for instead of resampling a whole band.
    ///
    /// Every height this class returns is kilometres above the same 1727.4 km datum the equirectangular
    /// caches use, because the caps are converted with the twenty thousand half-metre shift in
    /// LunarAtlasAssets.PolarDatumHalfMetres. Mixing the datums by ten kilometres is invisible in a
    /// picture, so it is stated here once.
    ///
    /// Latitudes and longitudes on this class's own parameters are in DEGREES - the same numbers
    /// HeightGrid derives from u and v - while anything handed to System.Math trigonometry is in
    /// radians and is named for it.
    /// </summary>
    internal sealed class LunarPolarTerrain : IDisposable {
        /// <summary>The boundary parallel every published cap product starts at.</summary>
        internal const double CapLatitudeDegrees = 75;

        // The band the two fields are mixed across. It starts where the cap starts, so the switch cannot
        // show up as a line of sudden detail at 75 degrees, and it is four degrees wide: at those
        // latitudes the equirectangular grid's own cell is already five to seven times its equatorial
        // size in longitude, so it has nothing the 120 m cap does not have, and a ramp that wide is far
        // too gradual for a shadow march to draw as a seam.
        internal const double BlendFromDegrees = 75;
        internal const double BlendToDegrees = 79;

        // One cap pixel of north-south ground distance, expressed as degrees of latitude on the
        // sphere this plugin draws: 30.3 km to the degree, so 120 m is 0.004 degrees.
        private const double RadiansPerDegree = Math.PI / 180;
        private const double KmPerLatitudeDegree = LunarAtlasGeometry.RadiusKm * RadiansPerDegree;

        // A polar stereographic product gets finer per degree of longitude the nearer the parallel is
        // to the pole, so the longitude step that means one pixel diverges as the stereographic radius
        // goes to zero. Three degrees is far more ground than a cap pixel resolves and keeps the probe
        // on the map on the far side of the pole.
        private const double MaximumLongitudeStepRadians = 3 * RadiansPerDegree;

        /// <summary>
        /// One cap: its own tile cache plus the geometry that says where a planetocentric point sits
        /// in it. The gate is there because the cache's Reader keeps one ZIP archive and one mutable
        /// tile LRU, so it is only safe on one thread at a time, while LunarElevation.Current is shared
        /// by every render the atlas and the planner start on a worker thread.
        /// </summary>
        private sealed class Cap {
            internal readonly LunarRasterCache.Reader Reader;
            internal readonly PolarCap Geometry;
            internal readonly object Gate = new();

            internal Cap(LunarRasterCache.Reader reader, PolarCap geometry) {
                Reader = reader;
                Geometry = geometry;
            }

            internal void Dispose() => Reader.Dispose();
        }

        private readonly Cap north;
        private readonly Cap south;

        /// <summary>Ground size of one cap pixel in km: 0.12 for the 120 m tier, 0.06 for the 60 m tier.</summary>
        internal float MapScaleKm { get; }

        /// <summary>
        /// The highest point either cap records, in km above the cache datum. The cache writer stores that
        /// number beside the tiles when the cap is converted, so reading it costs nothing, and a shadow ray
        /// can then be bounded by the terrain it will actually cross instead of by the coarse grid alone -
        /// the coarse grid's own maximum is up to eight kilometres lower over the poles than the caps'.
        /// </summary>
        internal float HighestKm => Math.Max(north.Reader.HighestKm, south.Reader.HighestKm);

        private LunarPolarTerrain(Cap north, Cap south, double mapScaleKm) {
            this.north = north;
            this.south = south;
            MapScaleKm = (float)mapScaleKm;
        }

        /// <summary>
        /// Open both caps of the selected tier, or return null for "no polar terrain" after one log
        /// line. A half-installed or unreadable cap must leave the coarse grid exactly as it was
        /// rather than throw from the middle of a render, which is how the rest of this folder treats
        /// a bad cache. The sampling path below has no try/catch in it at all.
        /// </summary>
        internal static LunarPolarTerrain TryOpen(LunarAtlasAssets.PolarTier tier) {
            if (tier == null) return null;
            Cap openedNorth = null, openedSouth = null;
            try {
                double mapScaleKm = tier.PixelMetres / 1000.0;
                openedNorth = Open(tier.North, mapScaleKm, true);
                openedSouth = Open(tier.South, mapScaleKm, false);
                return new LunarPolarTerrain(openedNorth, openedSouth, mapScaleKm);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) {
                Logger.Error("Unphased could not open the selected LOLA polar terrain caches.", ex);
                openedNorth?.Dispose();
                openedSouth?.Dispose();
                return null;
            }
        }

        private static Cap Open(LunarAtlasAssets.NasaAsset asset, double mapScaleKm, bool isNorth) {
            // Constructing the Reader costs one open ZIP archive, which every sample then reads
            // through; nothing below re-opens the file or re-reads its metadata.
            var reader = new LunarRasterCache.Reader(asset.Path, asset.Width, asset.Height, true);
            try {
                // Read the corners and the pole once, here. A cache whose tiles are truncated or whose
                // entries are missing has to fail while the grid is being built, where one error line
                // and the coarse map are the answer, and not three seconds into a shadow march.
                reader.HeightAt(0, 0);
                reader.HeightAt(asset.Width - 1, 0);
                reader.HeightAt(0, asset.Height - 1);
                reader.HeightAt(asset.Width - 1, asset.Height - 1);
                reader.HeightAt(asset.Width / 2, asset.Height / 2);
                return new Cap(reader, new PolarCap(asset.Width, mapScaleKm, CapLatitudeDegrees, isNorth));
            } catch {
                reader.Dispose();
                throw;
            }
        }

        /// <summary>Does either cap product reach this latitude? Degrees.</summary>
        internal bool Covers(float latitudeDegrees) => Math.Abs(latitudeDegrees) >= CapLatitudeDegrees;

        /// <summary>
        /// How much of the cap a point takes, on |latitude| in degrees: zero up to and including the
        /// cap's own boundary parallel, one at BlendToDegrees and beyond, smoothstep in between. A
        /// straight ramp would leave a kink at both ends that a low sun draws as a hairline circle
        /// around the pole; this one has zero slope at both.
        /// </summary>
        internal static float BlendWeight(float latitudeDegrees) {
            float t = (Math.Abs(latitudeDegrees) - (float)BlendFromDegrees)
                / (float)(BlendToDegrees - BlendFromDegrees);
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return t * t * (3 - 2 * t);
        }

        /// <summary>Cap height in kilometres above the cache datum, from the grid's own u and v.</summary>
        internal float SampleKm(float u, float v) => Sample((.5 - v) * 180, (u - .5) * 360);

        internal float Sample(double latitudeDegrees, double longitudeDegrees) {
            Cap cap = Pick(latitudeDegrees);
            var (x, y) = cap.Geometry.Pixel(latitudeDegrees, longitudeDegrees);
            return Sample(cap, x, y);
        }

        /// <summary>
        /// East and north slopes in the same convention and units as HeightGrid.Slopes - a rise over
        /// a run, east first - measured on the cap rather than on the equirectangular grid.
        ///
        /// The cap has no latitude or longitude grid to difference along, so the probes are taken in
        /// lat/lon and divided by the ground distance between them: one cap pixel of north-south
        /// distance each way, and a step in longitude of one pixel at the point's own stereographic
        /// radius, which is MapScaleKm over Rho radians. The longitude probe is never allowed a
        /// baseline shorter than one cap pixel, because at the pole itself the ground distance between
        /// two longitudes goes to zero and a slope over nothing is not a slope.
        /// </summary>
        internal Vector2 Slopes(float u, float v) => Slopes((.5 - v) * 180, (u - .5) * 360);

        internal Vector2 Slopes(double latitudeDegrees, double longitudeDegrees) {
            Cap cap = Pick(latitudeDegrees);
            double pixel = cap.Geometry.MapScaleKm;
            double halfStep = pixel / KmPerLatitudeDegree;
            double north = Sample(latitudeDegrees + halfStep, longitudeDegrees)
                - Sample(latitudeDegrees - halfStep, longitudeDegrees);
            double longitudeStep = Math.Min(pixel / PolarCap.Rho(latitudeDegrees), MaximumLongitudeStepRadians);
            double ground = LunarAtlasGeometry.RadiusKm * Math.Cos(latitudeDegrees * RadiansPerDegree) * longitudeStep;
            if (ground < pixel) ground = pixel;
            double east = Sample(latitudeDegrees, longitudeDegrees + longitudeStep / RadiansPerDegree)
                - Sample(latitudeDegrees, longitudeDegrees - longitudeStep / RadiansPerDegree);
            return new Vector2((float)(east / (2 * ground)), (float)(north / (2 * pixel)));
        }

        private Cap Pick(double latitudeDegrees) => latitudeDegrees >= 0 ? north : south;

        private static float Sample(Cap cap, double x, double y) {
            int size = cap.Geometry.Size;
            int left = PolarCap.Index(x), top = PolarCap.Index(y);
            float fx = (float)(x - left), fy = (float)(y - top);
            // A point below the cap's boundary parallel projects outside the square, and the blend
            // weight keeps this sampler from ever being asked for one. Clamp anyway: a wrong number
            // here would show up as a ring of broken terrain at 75 degrees and nowhere else.
            if (fx < 0f) fx = 0f;
            else if (fx > 1f) fx = 1f;
            if (fy < 0f) fy = 0f;
            else if (fy > 1f) fy = 1f;
            if (left < 0) left = 0;
            else if (left > size - 1) left = size - 1;
            if (top < 0) top = 0;
            else if (top > size - 1) top = size - 1;
            int right = Math.Min(left + 1, size - 1), bottom = Math.Min(top + 1, size - 1);
            lock (cap.Gate) {
                float along = cap.Reader.HeightAt(left, top) * (1 - fx) + cap.Reader.HeightAt(right, top) * fx;
                float below = cap.Reader.HeightAt(left, bottom) * (1 - fx) + cap.Reader.HeightAt(right, bottom) * fx;
                return along * (1 - fy) + below * fy;
            }
        }

        public void Dispose() {
            north.Dispose();
            south.Dispose();
        }
    }
}
