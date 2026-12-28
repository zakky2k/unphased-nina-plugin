// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>One black alpha mask for phase and terrain shadows in both lunar views.</summary>
    internal static class LunarShadowRelief {
        private const float MaxRayStep = MathF.PI / 720;
        private const float MaxRayArc = .12f; // Approximately 210 km.
        private const float SolarRadiusTangent = .00465f; // Mean solar angular radius, about 0.27°.
        internal const float TerminatorBlendLimit = 2 * SolarRadiusTangent;
        private const float StandardTerminatorPixels = 3;
        private const float GrazingIncidenceLimit = .035f; // About 2° into the nominal night side.
        private const float ElevationDatumKm = (float)LunarAtlasGeometry.RadiusKm - 10f;
        private static readonly float TwilightLimit = MathF.Sin(15 * MathF.PI / 180);
        // All installed grids store unsigned half-metres above the datum.
        internal static readonly float HighestPossibleTwilightIncidence = TwilightIncidence(ushort.MaxValue * .0005f);
        // Half the cell of the disk-wide elevation preview, about 950 m. Keep this floor
        // for the main march so dense detail tiles do not multiply its sample count.
        private const float MarchCellKm = (float)LunarAtlasGeometry.RadiusKm * MathF.Tau / LunarAtlasAssets.ElevationWidth * .5f;

        // The first stretch of a ray is marched at the spacing of the terrain it is actually reading
        // instead of at the planet-wide floor above. That floor exists to keep sample counts sane, and
        // it is what lets a narrow rim hide between two samples: the refinement pass below only searches
        // around an obstruction the coarse march already found, so a rim the march stepped over never
        // becomes a horizon at all. Near the ground that is where crater rims live, so the near field
        // gets the fine stride and the long range keeps the floor.
        private const float NearFieldArcKm = 5f;
        // Bound samples near the pole, where an equirectangular column can have a tiny ground pitch.
        private const float MinimumNearStepKm = .03f;
        // The near stride is never finer than this fraction of a mask pixel. Sampling at half a pixel is
        // as sharp an edge as the mask can commit to - the edge pass below already evaluates each sharp
        // pixel at quarter-pixel offsets - and measuring it against walking the terrain's own spacing to
        // the last metre says what the difference is worth. Over the same Hermite ground with the 60 m
        // caps, sun 12 degrees up so almost nothing exits early: marching at 60 m cost 2.9 to 4.0 times
        // the coarse march. A half-pixel floor brought that to 2.0 to 2.5 times with a small increase
        // in mean error against the 50 m reference. These are isolated ray timings on a synthetic field.
        private const float NearFieldPixelRatio = .5f;

        internal sealed record MarchSettings(bool Fine = true, bool SupersampleEdges = true,
            float NearReachKm = NearFieldArcKm, float PixelFloor = NearFieldPixelRatio, float? ReferenceStepKm = null);

        internal sealed class MarchCounters {
            public long Rays { get; internal set; }
            public long Probes { get; internal set; }
            public long EarlyExits { get; internal set; }
            public int EdgePixels { get; internal set; }
        }

        // The plain march step is an exact whole number of elevation cells at every zoom, so
        // every pixel walks the same subset of grid nodes and the cell pitch shows up as a
        // comb of parallel ribs inside long shadows. This off-ratio multiple costs the same
        // number of samples and decorrelates that comb instead.
        internal const float DephaseRatio = 1.2973f;

        internal static float RayStep(LunarElevation.HeightGrid grid, bool dephase) => RayStep(grid.CellKm, dephase);

        internal static float RayStep(float cellKm, bool dephase) =>
            Math.Min(MaxRayStep, Math.Max(.5f * cellKm, MarchCellKm) *
                (dephase ? DephaseRatio : 1) / ElevationDatumKm);

        internal static BitmapSource Render(LunarProjection frame, int size, CancellationToken token,
            LunarElevation.HeightGrid grid = null, bool includeSlope = true, bool grazingSunlight = false,
            bool daySideDetail = false, double recipeZoom = 1) =>
            Render(frame, new Rect(-1, -1, 2, 2), size, size, token, grid: grid, includeSlope: includeSlope,
                grazingSunlight: grazingSunlight, daySideDetail: daySideDetail, recipeZoom: recipeZoom);

        internal static BitmapSource RenderGlobe(LunarProjection frame, Rect bounds, int width, int height,
            CancellationToken token, bool preview = false, GlobeShadowMask previous = null, double recipeZoom = 1) =>
            Render(frame, bounds, width, height, token, grazingSunlight: !preview, daySideDetail: true,
                includeTerrain: !preview, previewMask: preview && previous?.Projection.Geometry.Sun == frame.Geometry.Sun ? previous : null,
                recipeZoom: recipeZoom);

        // Keep the last full terrain calculation as the source for every preview of a drag.
        // Sampling the previous preview would accumulate blur and lose coverage on a return drag.
        internal sealed class GlobeShadowMask {
            internal LunarProjection Projection { get; }
            internal BitmapSource Bitmap { get; }
            private readonly byte[] pixels;
            private readonly int width, height;

            internal GlobeShadowMask(LunarProjection projection, BitmapSource mask) {
                Projection = projection;
                Bitmap = mask;
                width = mask.PixelWidth;
                height = mask.PixelHeight;
                pixels = new byte[width * height * 4];
                mask.CopyPixels(pixels, width * 4, 0);
            }

            internal float Blend(Vector3 normal, float geometricShade) {
                if (!Projection.TryProject(normal, out var point)) return geometricShade;
                float x = (float)point.X, y = (float)point.Y;
                // Feather into the geometric preview across the old limb as new ground comes into view.
                float weight = SmoothStep((1 - MathF.Sqrt(x * x + y * y)) * Math.Min(width, height) / 8);
                if (weight <= 0) return geometricShade;
                float column = Math.Clamp((x + 1) * width / 2 - .5f, 0, width - 1);
                float row = Math.Clamp((y + 1) * height / 2 - .5f, 0, height - 1);
                int left = (int)column, top = (int)row;
                int right = Math.Min(left + 1, width - 1), bottom = Math.Min(top + 1, height - 1);
                float across = column - left, down = row - top;
                float upper = Alpha(left, top) * (1 - across) + Alpha(right, top) * across;
                float lower = Alpha(left, bottom) * (1 - across) + Alpha(right, bottom) * across;
                float shade = (upper * (1 - down) + lower * down) / 255;
                return geometricShade + (shade - geometricShade) * weight;
            }

            private byte Alpha(int x, int y) => pixels[(y * width + x) * 4 + 3];
        }

        internal static BitmapSource Render(LunarProjection frame, Rect bounds, int width, int height,
            CancellationToken token, bool refineEdges = false, LunarElevation.HeightGrid grid = null,
            bool includeSlope = true, bool grazingSunlight = false, ReliefKernel relief = ReliefKernel.Legacy,
            bool dephaseRelief = false, int smoothShadows = 0, MarchSettings march = null, MarchCounters counters = null,
            bool daySideDetail = false, bool includeTerrain = true, GlobeShadowMask previewMask = null, double recipeZoom = 1,
            byte[] suppliedAlpha = null, int[] repair = null, bool parallelOverview = false) {
            token.ThrowIfCancellationRequested();
            bool sphericalTerrain = LunarLayerRecipe.Active?.UsesSphericalTerrain == true;
            if (sphericalTerrain) {
                includeTerrain = false;
                previewMask = null;
            }
            float earliestSun = !sphericalTerrain && grazingSunlight
                ? (grid == null ? HighestPossibleTwilightIncidence : TwilightIncidence(grid.HighestKm)) : 0;
            bool nightOnly = daySideDetail && !frame.MayContainSunAbove(bounds, earliestSun);
            using var terrain = includeTerrain && !nightOnly && grid == null
                ? new LunarElevation.RenderTerrain(recipeZoom, Math.Min(bounds.Width / width, bounds.Height / height), refineEdges)
                : null;
            grid ??= terrain?.Grid;
            float twilightIncidence = includeTerrain && daySideDetail && !nightOnly && grazingSunlight
                ? TwilightIncidence(grid.HighestKm) : -GrazingIncidenceLimit;
            var sun = frame.Geometry.Sun;
            var pixels = new byte[width * height * 4];
            float dx = (float)(bounds.Width / width), dy = (float)(bounds.Height / height);
            float left = (float)bounds.X, top = (float)bounds.Y;
            float pixel = Math.Max(dx, dy), minimumEmission = MathF.Sqrt(pixel);
            float featherSearch = 2 * StandardTerminatorPixels * (dx + dy);
            float rayStep = !includeTerrain || nightOnly ? 0 : RayStep(grid, dephaseRelief);
            // At deep zoom the march spacing spans several mask pixels, so the exact
            // position of the strongest obstruction matters along a sharp shadow edge.
            bool refineHorizon = refineEdges && LunarTerrainPolicy.Refine(pixel, rayStep);
            bool nearField = refineHorizon && (march?.Fine ?? true);
            float nearFloorPixel = pixel * (march?.PixelFloor ?? NearFieldPixelRatio);
            float nearReachKm = march?.NearReachKm ?? NearFieldArcKm;
            if (march?.ReferenceStepKm is { } referenceStep) {
                rayStep = referenceStep / ElevationDatumKm;
                nearField = false;
                refineHorizon = false;
            }
            // The standalone worker receives final (already supersampled) GPU alpha.
            // Re-evaluate only uncertain centres and their four coarse neighbours.
            if (suppliedAlpha != null) {
                if (suppliedAlpha.Length != width * height || repair == null || !refineEdges)
                    throw new ArgumentException("Invalid hybrid shadow plane.");
                for (int i = 0; i < suppliedAlpha.Length; i++) pixels[4 * i + 3] = suppliedAlpha[i];
                // Only the immutable overview sampler may share a correction pass across workers.
                if (parallelOverview && repair.Length >= 128 && counters == null && !grid.OverviewSamples.IsEmpty) {
                    var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 8 };
                    Parallel.For(0, repair.Length, options, index => Repair(repair[index]));
                } else {
                    foreach (int index in repair) Repair(index);
                }
                return Finish();

                void Repair(int i) {
                    token.ThrowIfCancellationRequested();
                    int x = i % width, y = i / width;
                    byte a = Centre(x, y);
                    bool edge = x > 0 && x < width - 1 && y > 0 && y < height - 1 &&
                        (Math.Abs(a - Centre(x - 1, y)) >= LunarTerrainPolicy.EdgeContrast || Math.Abs(a - Centre(x + 1, y)) >= LunarTerrainPolicy.EdgeContrast ||
                         Math.Abs(a - Centre(x, y - 1)) >= LunarTerrainPolicy.EdgeContrast || Math.Abs(a - Centre(x, y + 1)) >= LunarTerrainPolicy.EdgeContrast);
                    pixels[4 * i + 3] = edge ? Supersample(x, y) : a;
                }
            }
            for (int y = 0; y < height; y++) {
                token.ThrowIfCancellationRequested();
                float sy = top + (y + .5f) * dy;
                if (Math.Abs(sy) >= 1) continue;
                float half = MathF.Sqrt(1 - sy * sy);
                int start = Math.Max(0, (int)((-half - left) / dx));
                int end = Math.Min(width, (int)((half - left) / dx) + 1);
                for (int x = start; x < end; x++) {
                    float sx = left + (x + .5f) * dx;
                    pixels[(y * width + x) * 4 + 3] = (byte)MathF.Round(255 * Coverage(sx, sy, 1));
                }
            }
            if (refineEdges && (march?.SupersampleEdges ?? true)) {
                // Re-evaluate high-contrast pixels at four subpixel locations. Keep the
                // source pass immutable so edge detection is independent of scan order.
                var coarse = new byte[width * height];
                for (int i = 0; i < coarse.Length; i++) coarse[i] = pixels[i * 4 + 3];
                for (int y = 1; y < height - 1; y++) {
                    token.ThrowIfCancellationRequested();
                    for (int x = 1; x < width - 1; x++) {
                        int i = y * width + x;
                        int a = coarse[i];
                        if (Math.Abs(a - coarse[i - 1]) < LunarTerrainPolicy.EdgeContrast && Math.Abs(a - coarse[i + 1]) < LunarTerrainPolicy.EdgeContrast &&
                            Math.Abs(a - coarse[i - width]) < LunarTerrainPolicy.EdgeContrast && Math.Abs(a - coarse[i + width]) < LunarTerrainPolicy.EdgeContrast) continue;
                        if (counters != null) counters.EdgePixels++;
                        pixels[i * 4 + 3] = Supersample(x, y);
                    }
                }
            }
            if (smoothShadows > 0) SmoothAcrossShadows(pixels, width, height,
                StreakAxis(frame, bounds, dx, dy), smoothShadows);
            return Finish();

            BitmapSource Finish() {
                var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
                bitmap.Freeze();
                return bitmap;
            }

            byte Centre(int x, int y) => (byte)MathF.Round(255 * Coverage(
                left + (x + .5f) * dx, top + (y + .5f) * dy, 1));

            byte Supersample(int x, int y) {
                float sx = left + (x + .5f) * dx, sy = top + (y + .5f) * dy;
                float qx = dx * .25f, qy = dy * .25f;
                float sum = Coverage(sx - qx, sy - qy, .5f) + Coverage(sx + qx, sy - qy, .5f)
                    + Coverage(sx - qx, sy + qy, .5f) + Coverage(sx + qx, sy + qy, .5f);
                return (byte)MathF.Round(sum * (255 * .25f));
            }

            float Coverage(float sx, float sy, float footprint) {
                if (!frame.TryNormalAt(sx, sy, out var normal, out float emission)) return 0;
                float incidence = Vector3.Dot(normal, sun);
                float limb = Math.Clamp((1 - MathF.Sqrt(sx * sx + sy * sy)) / (pixel * footprint) + .5f, 0, 1);
                if (nightOnly) return limb;
                if (includeTerrain && grazingSunlight && incidence > twilightIncidence && incidence < TerminatorBlendLimit)
                    return TerminatorShade(grid, normal, sun, incidence, rayStep, includeSlope, emission, relief,
                        refineHorizon, nearField, dephaseRelief, nearFloorPixel, nearReachKm, counters, daySideDetail) * limb;

                // Feather on the day side so the standard pass never lights terrain outside
                // the geometric terminator. Keep the width fixed during subpixel sampling.
                // Incidence changes faster per pixel near the limb.
                float daylight = incidence <= 0 ? 0 : incidence * Math.Max(emission, minimumEmission) <= featherSearch
                    ? StandardDaylight(frame, sx, sy, dx / 2, dy / 2, incidence)
                    : 1;
                float blocked = includeTerrain && incidence > 0 ? TerrainShade(grid, normal, sun, incidence, rayStep,
                    includeSlope, emission, relief, refineHorizon, nearField, dephaseRelief, nearFloorPixel, nearReachKm, counters) : 0;
                float shade = 1 - daylight * (1 - blocked);
                if (previewMask != null && incidence > HighestPossibleTwilightIncidence)
                    shade = previewMask.Blend(normal, shade);
                return shade * limb;
            }
        }

        internal static float TwilightIncidence(float maximumKm) {
            float ratio = ElevationDatumKm / (ElevationDatumKm + Math.Max(0, maximumKm));
            float depression = MathF.Acos(ratio) + MathF.Atan(SolarRadiusTangent);
            return -Math.Min(TwilightLimit, MathF.Sin(depression));
        }

        // Finish fading in the full-size imagery by the last incidence that can light a peak.
        internal static float PhotoTwilightFloor(float horizon) => Math.Max(-TwilightLimit, horizon - TerminatorBlendLimit);

        internal static float PhotoDetailWeight(float incidence, float floor) {
            float full = floor < 0 ? Math.Min(0, floor + TerminatorBlendLimit) : TerminatorBlendLimit;
            return incidence >= full ? 1 : incidence <= floor ? 0 : SmoothStep((incidence - floor) / (full - floor));
        }

        private static float StandardDaylight(LunarProjection frame, float x, float y, float halfX, float halfY, float incidence) {
            // Measure the change in signed solar incidence across one projected pixel.
            // The width follows the sampling footprint, including foreshortening at the limb.
            float At(float sx, float sy) => frame.TryNormalAt(sx, sy, out var normal, out _)
                ? Vector3.Dot(normal, frame.Geometry.Sun)
                : incidence;
            float width = Math.Abs(At(x + halfX, y) - At(x - halfX, y))
                + Math.Abs(At(x, y + halfY) - At(x, y - halfY));
            return width > 1e-7f ? SmoothStep(incidence / (StandardTerminatorPixels * width)) : 1;
        }

        private static float TerrainShade(LunarElevation.HeightGrid grid, Vector3 normal, Vector3 sun,
            float incidence, float step, bool includeSlope, float emission, ReliefKernel relief, bool refineHorizon,
            bool nearField, bool dephase, float nearFloorPixel, float nearReachKm, MarchCounters counters) {
            float longitude = MathF.Atan2(normal.Y, normal.X);
            float latitude = MathF.Asin(Math.Clamp(normal.Z, -1, 1));
            float u = .5f + longitude / MathF.Tau, v = .5f - latitude / MathF.PI;
            float occlusion = CastOcclusion(grid, normal, sun, incidence, grid.RaySampleKm(longitude, latitude, relief), step, relief,
                refineHorizon, nearField: nearField, dephase: dephase, nearFloorPixel: nearFloorPixel,
                nearReachKm: nearReachKm, counters: counters);
            // Photo lights its slopes directly, so its shared mask only adds cast shadows.
            if (!includeSlope || occlusion >= 1) return occlusion;
            float localIncidence = TerrainIncidence(grid, normal, sun, longitude, latitude, u, v, relief);
            return Math.Max(SlopeShade(incidence, localIncidence, emission), occlusion);
        }

        private static float TerminatorShade(LunarElevation.HeightGrid grid, Vector3 normal, Vector3 sun,
            float incidence, float step, bool includeSlope, float emission, ReliefKernel relief, bool refineHorizon,
            bool nearField, bool dephase, float nearFloorPixel, float nearReachKm, MarchCounters counters,
            bool physicalTwilight) {
            float longitude = MathF.Atan2(normal.Y, normal.X);
            float latitude = MathF.Asin(Math.Clamp(normal.Z, -1, 1));
            float u = .5f + longitude / MathF.Tau, v = .5f - latitude / MathF.PI;
            double localKm = grid.RaySampleKm(longitude, latitude, relief);
            float tanElevation = incidence / MathF.Sqrt(1 - incidence * incidence);
            float upperTan = tanElevation + SolarRadiusTangent;
            if (physicalTwilight) upperTan /= 1 - tanElevation * SolarRadiusTangent;
            // Elevations are stored above the datum. If the upper edge of the Sun's ray
            // intersects that solid sphere, all of the solar disc is hidden.
            if (upperTan < 0 && ElevationDatumKm + (float)localKm < ElevationDatumKm * MathF.Sqrt(1 + upperTan * upperTan))
                return 1;
            float localIncidence = TerrainIncidence(grid, normal, sun, longitude, latitude, u, v, relief);
            if (incidence <= 0 && localIncidence <= 0) return 1;

            float occlusion = CastOcclusion(grid, normal, sun, incidence, localKm, step, relief, refineHorizon,
                signedHorizon: true, nearField: nearField, dephase: dephase, nearFloorPixel: nearFloorPixel,
                nearReachKm: nearReachKm, counters: counters);
            float sunlight = (1 - occlusion) * Math.Clamp(localIncidence * 5, 0, 1);
            if (incidence <= 0)
                return 1 - sunlight * (physicalTwilight ? 1 : SmoothStep((incidence + GrazingIncidenceLimit) / .008f));

            // Use the same lighting rule across the sphere's zero-incidence line, then
            // blend back to the regular day-side mask as the Sun clears the horizon.
            float grazingShade = 1 - sunlight;
            float dayShade = includeSlope ? Math.Max(occlusion, SlopeShade(incidence, localIncidence, emission)) : occlusion;
            return grazingShade + (dayShade - grazingShade) * SmoothStep(incidence / TerminatorBlendLimit);
        }

        internal static float SmoothStep(float value) {
            float t = Math.Clamp(value, 0, 1);
            return t * t * (3 - 2 * t);
        }

        /// <summary>
        /// The axis the parallel streaks inside a long shadow vary along, found from how fast the
        /// solar incidence changes across the view. Averaging along it smooths the spacing of the
        /// streaks; averaging along their length would only smear the shadow edges.
        /// </summary>
        private static Vector2 StreakAxis(LunarProjection frame, Rect bounds, float dx, float dy) {
            float left = (float)bounds.X, top = (float)bounds.Y;
            float Incidence(float x, float y) =>
                frame.TryNormalAt(x, y, out var normal, out _) ? Vector3.Dot(normal, frame.Geometry.Sun) : 0;
            float gx = Incidence(left, top) - Incidence(left + dx * 4, top);
            float gy = Incidence(left, top) - Incidence(left, top + dy * 4);
            float length = MathF.Sqrt(gx * gx + gy * gy);
            if (length < 1e-6f) return new Vector2(1, 0);
            gx /= length; gy /= length;
            return new Vector2(-gy, gx);
        }

        /// <summary>
        /// Average the finished mask along the axis across the streaks. Measured and withdrawn
        /// from the interface: on a 1400 pixel mask the texture figure fell from 2.67 to 1.76 at
        /// radius one, 1.43 at two, 1.24 at three and 1.13 at four, for under ten milliseconds
        /// against roughly 300 for the march. Close to free, and it still did not read as
        /// removing the ribbing at any radius once looked at. Kept because the measurement is the
        /// useful part: the ribbing is not fine texture sitting on top of the mask, so filtering
        /// the mask afterwards is the wrong lever, and the pass should not be offered again on
        /// the strength of its numbers.
        /// </summary>
        private static void SmoothAcrossShadows(byte[] pixels, int width, int height, Vector2 axis, int radius) {
            var weights = new int[radius * 2 + 1];
            int total = 0;
            for (int offset = -radius; offset <= radius; offset++) {
                int weight = radius + 1 - Math.Abs(offset);
                weights[offset + radius] = weight;
                total += weight;
            }
            var shade = new byte[width * height];
            for (int i = 0; i < shade.Length; i++) shade[i] = pixels[i * 4 + 3];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) {
                    int sum = 0;
                    for (int offset = -radius; offset <= radius; offset++) {
                        int column = Math.Clamp((int)MathF.Round(x + axis.X * offset), 0, width - 1);
                        int row = Math.Clamp((int)MathF.Round(y + axis.Y * offset), 0, height - 1);
                        sum += shade[row * width + column] * weights[offset + radius];
                    }
                    pixels[(y * width + x) * 4 + 3] = (byte)(sum / total);
                }
        }

        private static float SlopeShade(float incidence, float localIncidence, float emission) =>
            Math.Clamp((incidence - localIncidence) * .6f / Math.Max(incidence, .1f), 0, .75f)
            * Math.Clamp((emission - .06f) * 5, 0, 1);

        private static float TerrainIncidence(LunarElevation.HeightGrid grid, Vector3 normal, Vector3 sun,
            float longitude, float latitude, float u, float v, ReliefKernel relief) {
            var east = new Vector3(-MathF.Sin(longitude), MathF.Cos(longitude), 0);
            var north = Vector3.Cross(normal, east);
            var gradient = grid.Slopes(u, v, latitude, relief);
            var terrain = Vector3.Normalize(normal - east * gradient.X - north * gradient.Y);
            return Vector3.Dot(terrain, sun);
        }

        /// <summary>
        /// The arc of one near-field step for this point, or zero when the near field is off: the spacing of
        /// the terrain measured along the direction the ray runs, never finer than the caller's floor - a
        /// fraction of the mask pixel it is drawing into - and never coarser than the main step it is there
        /// to improve on. The heading matters
        /// because an equirectangular grid closes up by cos(latitude) in longitude: on the 64
        /// samples-per-degree map an east-west ray at 85 degrees meets a new column every 41 m while a
        /// north-south one meets one every 474 m, so one planet-wide step is either blind or wasteful
        /// depending on which way it points.
        /// </summary>
        private static float NearFieldStep(LunarElevation.HeightGrid grid, Vector3 normal, Vector3 sun,
            float incidence, float step, bool dephase, float nearFloorPixel) {
            float cosine = MathF.Sqrt(Math.Max(0, 1 - incidence * incidence));
            if (cosine < 1e-6f) return 0;
            var sunward = (sun - normal * incidence) / cosine;
            float longitude = MathF.Atan2(normal.Y, normal.X);
            var east = new Vector3(-MathF.Sin(longitude), MathF.Cos(longitude), 0);
            var north = Vector3.Cross(normal, east);
            var heading = new Vector2(Vector3.Dot(sunward, east), Vector3.Dot(sunward, north));
            float kilometres = grid.NearStepKm(MathF.Asin(Math.Clamp(normal.Z, -1, 1)), heading, longitude);
            // The same off-ratio the main march uses, so the fine stride does not walk the grid's own
            // node pitch and bring the comb of ribs back at a smaller spacing.
            if (dephase) kilometres *= DephaseRatio;
            // The caller's floor, in plane units, is what stops the fine stride outrunning the picture:
            // with the finest caps installed the terrain's own spacing is 60 m, and walking that to the
            // last metre costs 2.9 to 4.0 times the coarse march over sunlit Hermite for accuracy the
            // mask cannot draw. See NearFieldPixelRatio for what each floor measured at.
            float floorKm = Math.Max(MinimumNearStepKm, nearFloorPixel * ElevationDatumKm);
            float ceilingKm = step * ElevationDatumKm;
            if (floorKm >= ceilingKm) return 0;
            kilometres = Math.Clamp(kilometres, floorKm, ceilingKm);
            return kilometres / ElevationDatumKm;
        }

        // Internal so a test can march one ray against one ridge and see what a stride change is worth;
        // everything above it is the mask that gets drawn.
        internal static float CastOcclusion(LunarElevation.HeightGrid grid, Vector3 normal, Vector3 sun,
            float incidence, double localKm, float step, ReliefKernel relief, bool refineHorizon,
            bool signedHorizon = false, bool nearField = false, bool dephase = false, float nearFloorPixel = 0,
            float nearReachKm = NearFieldArcKm, MarchCounters counters = null) {
            if (counters != null) counters.Rays++;
            float heightRoom = (grid.HighestKm - (float)localKm) / ElevationDatumKm;
            float cosine = MathF.Sqrt(Math.Max(0, 1 - incidence * incidence));
            if (cosine < 1e-6f) return 0;
            float tanElevation = incidence / cosine;
            float lowerTan = tanElevation - SolarRadiusTangent;
            if (heightRoom <= 0 && (!signedHorizon || lowerTan >= 0)) return 0;
            var sunward = (sun - normal * incidence) / cosine;
            float nearStep = nearField
                ? NearFieldStep(grid, normal, sun, incidence, step, dephase, nearFloorPixel)
                : 0;
            // Estimate where the curved surface loses sight of even the highest terrain.
            // Use the lower edge of the solar disk so the bound also covers partial shadows.
            float reach;
            if (signedHorizon && lowerTan < 0) {
                // A below-horizon ray approaches the surface before rising away again.
                reach = Math.Min(MaxRayArc + Math.Max(0, -2 * tanElevation),
                    MathF.Sqrt(lowerTan * lowerTan + 2 * Math.Max(0, heightRoom)) - lowerTan);
            } else {
                lowerTan = Math.Max(0, lowerTan);
                reach = Math.Min(MaxRayArc, 2 * heightRoom / (MathF.Sqrt(lowerTan * lowerTan + 2 * heightRoom) + lowerTan));
            }
            float deepest = -1, bestArc = 0;
            // Walk the near field at the terrain's own spacing, then resume the coarse stride from
            // wherever the fine one left off - no gap in coverage, and nothing beyond the near field
            // costs more than it used to. With the near field off this is the same sequence of samples
            // as before, step for step.
            float fine = nearField && nearStep > 0 && nearStep < step ? nearStep : 0;
            float nearFieldArc = nearReachKm / ElevationDatumKm;
            for (float arc = fine > 0 ? fine : step; arc <= reach;
                 arc += (fine > 0 && arc < nearFieldArc) ? fine : step) {
                float obstruction = Obstruction(arc);
                if (obstruction > deepest) {
                    if (obstruction >= 1) {
                        if (counters != null) counters.EarlyExits++;
                        return 1;
                    }
                    deepest = obstruction;
                    bestArc = arc;
                }
            }
            // Refine a partially blocked ray around its strongest sample. Keep the
            // original start and reach of the march, and its early exit in full shadow.
            float strideAtBest = fine > 0 && bestArc < nearFieldArc ? fine : step;
            if (refineHorizon && bestArc > strideAtBest) {
                float halfStep = .5f * strideAtBest;
                deepest = Math.Max(deepest, Obstruction(bestArc - halfStep));
                if (bestArc + halfStep <= reach)
                    deepest = Math.Max(deepest, Obstruction(bestArc + halfStep));
                if (deepest >= 1) {
                    if (counters != null) counters.EarlyExits++;
                    return 1;
                }
            }
            // Fraction of the circular solar disk below the highest sampled obstruction.
            return deepest == -1 ? 0 : .5f + (MathF.Asin(deepest) + deepest * MathF.Sqrt(1 - deepest * deepest)) / MathF.PI;

            float Obstruction(float arc) {
                if (counters != null) counters.Probes++;
                var (sin, cos) = MathF.SinCos(arc);
                var sample = normal * cos + sunward * sin;
                double sampleKm = grid.RaySampleKm(MathF.Atan2(sample.Y, sample.X),
                    MathF.Asin(Math.Clamp(sample.Z, -1, 1)), relief);
                float radius = ElevationDatumKm + (float)sampleKm;
                float horizontal = radius * sin;
                float sinHalfArc = MathF.Sin(arc * .5f);
                float margin = (float)(sampleKm - localKm) - 2 * radius * sinHalfArc * sinHalfArc - horizontal * tanElevation;
                return margin / (horizontal * SolarRadiusTangent);
            }
        }
    }
}
