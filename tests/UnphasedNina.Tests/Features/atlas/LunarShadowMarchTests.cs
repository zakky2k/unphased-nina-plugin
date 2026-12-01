// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas {
    /// <summary>
    /// The shadow march's near field: the first stretch of a ray walks at the spacing of the terrain it is
    /// reading instead of at the planet-wide floor. Two things have to be true for that to be worth its
    /// cost, and both are measured here rather than assumed - that the spacing the march should use really
    /// does depend on which way the ray points (an equirectangular grid closes up by cos latitude, a polar
    /// cap does not), and that a narrow low ridge which the coarse stride steps over really does go on to
    /// shadow the ground behind it once the stride is fine enough.
    /// </summary>
    public class LunarShadowMarchTests {
        // A cap of the same 1024 samples the other polar fixtures use, but at 120 m rather than 893 m,
        // because the ridge this test cares about is a few hundred metres across. The square then covers
        // to 61 km from the pole, so the test works at 89 degrees, where the published caps are at their
        // finest anyway.
        private const int CapSize = 1024;
        private const int PixelMetres = 120;
        private const double MapScaleKm = PixelMetres / 1000.0;

        private const double DatumShiftKm = LunarAtlasGeometry.RadiusKm - 1727.4;
        private const float BaseKm = 6f;

        private string folder;
        private string previousFolder;
        private LunarAtlasAssets.PolarTier tier;

        [SetUp]
        public void MakeTier() {
            folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "shadow-march",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            previousFolder = LunarAtlasAssets.FolderPath;
            LunarAtlasAssets.FolderPath = folder;
            tier = new LunarAtlasAssets.PolarTier("fixture polar caps", "fixture-polar", "0 B", PixelMetres,
                FixtureAsset("ldem_fixture_75n.img", "fixture-polar-n.tiles"),
                FixtureAsset("ldem_fixture_75s.img", "fixture-polar-s.tiles"));
        }

        [TearDown]
        public void RemoveTier() {
            LunarElevation.Invalidate();
            LunarAtlasAssets.FolderPath = previousFolder;
            try {
                Directory.Delete(folder, true);
            } catch (IOException) {
                // The scratch folder goes with the run.
            }
        }

        private static LunarAtlasAssets.NasaAsset FixtureAsset(string file, string cache) =>
            new("fixture " + cache, file, new string('0', 64), cache, CapSize, CapSize, "0 B",
                0, 0, true, true) { Polar = true };

        [Test]
        public void ANorthSouthRayAndAnEastWestRayNeedDifferentMarchSteps() {
            // The 64 samples-per-degree elevation map the plugin can install: 0.474 km per cell along a
            // meridian, and a twentieth of that along the 85th parallel.
            var grid = new LunarElevation.HeightGrid(Floats(128, 64), 128, 64);
            float latitude = 85f * MathF.PI / 180f;
            float northSouth = grid.NearStepKm(latitude, new Vector2(0, 1));
            float eastWest = grid.NearStepKm(latitude, new Vector2(1, 0));
            float equatorEastWest = grid.NearStepKm(0f, new Vector2(1, 0));

            TestContext.WriteLine($"cell {grid.CellKm:F3} km; along a meridian at 85 deg {northSouth:F4} km; "
                + $"along the 85th parallel {eastWest:F4} km; along the equator {equatorEastWest:F4} km");

            // A meridian ray meets a new row once per cell whatever the latitude.
            Assert.That(northSouth, Is.EqualTo(grid.CellKm).Within(.001f));
            // An east-west ray meets a new column cos(latitude) sooner, so it needs a step twelve times
            // finer at 85 degrees - and a march set for the meridian is blind to it.
            Assert.That(eastWest, Is.EqualTo(grid.CellKm * MathF.Cos(latitude)).Within(.001f));
            Assert.That(northSouth / eastWest, Is.GreaterThan(10f));
            // At the equator both directions are one cell apart, so latitude alone says nothing useful.
            Assert.That(equatorEastWest, Is.EqualTo(grid.CellKm).Within(.001f));
        }

        [Test]
        public void ACapSetsOneStepForEveryDirectionBecauseItIsNotALatLonGrid() {
            var grid = new LunarElevation.HeightGrid(Floats(2880, 1440), 2880, 1440);
            WriteFlatCaps();
            using var caps = Open();
            grid.AttachPolar(caps);

            float polar = grid.NearStepKm(89f * MathF.PI / 180f, new Vector2(1, 0));
            float polarNorth = grid.NearStepKm(89f * MathF.PI / 180f, new Vector2(0, 1));
            float equator = grid.NearStepKm(0f, new Vector2(1, 0));

            TestContext.WriteLine($"cap step {polar:F4} km east, {polarNorth:F4} km north; "
                + $"base step at the equator {equator:F4} km");

            // Where the cap carries the terrain, its own spacing is the spacing, in every direction:
            // polar stereographic does not converge.
            Assert.That(polar, Is.EqualTo((float)MapScaleKm).Within(.0001f));
            Assert.That(polarNorth, Is.EqualTo(polar));
            // And where it does not, the equirectangular grid still decides.
            Assert.That(equator, Is.EqualTo(grid.CellKm).Within(.001f));
        }

        [Test]
        public void AttachingACapRaisesTheHeightTheRayReachIsBoundedBy() {
            // The reach bound multiplies the highest terrain into how far a ray can be worth walking.
            // Over the poles the coarse grid's own maximum is kilometres below what the caps hold, so a
            // ray would be cut off before the ridge that shadows it.
            var grid = new LunarElevation.HeightGrid(Floats(128, 64), 128, 64);
            float without = grid.HighestKm;
            WriteFlatCaps(BaseKm + 1.9f);
            grid.AttachPolar(Open());
            TestContext.WriteLine($"highest without caps {without:F3} km, with caps {grid.HighestKm:F3} km");
            Assert.That(grid.HighestKm, Is.GreaterThan(without + .5f));
        }

        [Test]
        public void TheNearFieldCatchesARidgeTheCoarseStrideWalksOver() {
            // A 30 m ridge a quarter of a kilometre across, 2.85 km along a ray at 89 degrees: far too
            // low to hide from a fine stride, and far too narrow for the planet-wide floor of a kilometre
            // to land on. The coarse march samples at 1.9 km and 3.8 km, either side of it.
            const double latitude = 89;
            const double arcKm = 2.85;
            var cap = new ushort[CapSize * CapSize];
            Fill(cap, (ushort)Math.Round(BaseKm * 2000));
            var north = new PolarCap(CapSize, MapScaleKm, 75, true);

            float cos = MathF.Cos((float)(latitude * Math.PI / 180));
            float sin = MathF.Sin((float)(latitude * Math.PI / 180));
            var normal = new Vector3(cos, 0, sin);
            var east = new Vector3(0, 1, 0);
            // A sun four tenths of a degree up: the margin a ridge needs at 2.85 km is about 23 m, so
            // the 30 m ridge is a real obstruction and a 10 m one would not be.
            var sun = Vector3.Normalize(normal * MathF.Sin(.4f * MathF.PI / 180f) + east * MathF.Cos(.4f * MathF.PI / 180f));
            var sunward = (sun - normal * Vector3.Dot(normal, sun))
                / MathF.Sqrt(Math.Max(0, 1 - Vector3.Dot(normal, sun) * Vector3.Dot(normal, sun)));

            double arc = arcKm / LunarAtlasGeometry.RadiusKm;
            var (sinArc, cosArc) = MathF.SinCos((float)arc);
            var spot = normal * (float)cosArc + sunward * (float)sinArc;
            double spotLatitude = Math.Asin(Math.Clamp(spot.Z, -1, 1)) * 180 / Math.PI;
            double spotLongitude = Math.Atan2(spot.Y, spot.X) * 180 / Math.PI;
            var (x, y) = north.Pixel(spotLatitude, spotLongitude);
            int column = PolarCap.Index(x), row = PolarCap.Index(y);
            Assert.That(column, Is.InRange(6, CapSize - 7), "the ridge sits inside the cap square");
            Assert.That(row, Is.InRange(6, CapSize - 7), "the ridge sits inside the cap square");
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                    cap[(row + dy) * CapSize + column + dx] = (ushort)Math.Round((BaseKm + .03) * 2000);
            WriteCache(tier.North, cap);
            WriteCache(tier.South, cap);

            var grid = new LunarElevation.HeightGrid(Floats(2880, 1440), 2880, 1440);
            grid.AttachPolar(Open());
            float step = LunarShadowRelief.RayStep(grid, false);
            float localKm = grid.SampleKm(.5f, (float)(.5 - (float)latitude / 180f));
            TestContext.WriteLine($"local height {localKm:F3} km, coarse step {step * 1727.4:F3} km, "
                + $"highest {grid.HighestKm:F3} km");

            float missed = LunarShadowRelief.CastOcclusion(grid, normal, sun, Vector3.Dot(normal, sun),
                localKm, step, ReliefKernel.Legacy, refineHorizon: true, nearField: false);
            float caught = LunarShadowRelief.CastOcclusion(grid, normal, sun, Vector3.Dot(normal, sun),
                localKm, step, ReliefKernel.Legacy, refineHorizon: true, nearField: true);
            TestContext.WriteLine($"coarse march occlusion {missed:F3}, near-field march occlusion {caught:F3}");

            Assert.That(missed, Is.LessThan(.3f), "the coarse stride walks over it and only the curvature "
                + "of the surface is left to block the sun");
            Assert.That(caught, Is.GreaterThan(missed + .3f),
                "the near field has to find the ridge and add its shadow to the mask");
        }

        // Everything above decides the stride on terrain this file wrote. What follows measures it on the
        // published product: two grazing-sun fields over the 120 m LOLA caps, marched three ways - the
        // production coarse stride, the same stride with the near field on, and a fifty metre stride that
        // is the answer the other two are aiming at.

        // A field a shade over ten kilometres across, sampled finer than the cap itself reads: at 120 m a
        // step of 150 m still lands on a new sample of the published product, and the whole test - both
        // caps converted, both fields marched three ways - costs a handful of seconds.
        private const int FieldColumns = 100, FieldRows = 70;
        private const double FieldStepMetres = 150;
        private const double ReferenceStepKm = .05;

        // Two degrees above the horizon: lower and the solar disc is itself mostly down, so every pass
        // answers "dark" and the table says nothing about the stride. The bearing is local east at every
        // point, which is one compass bearing rather than one inertial direction - near the pole the two
        // are not the same thing, and the march only ever sees the local one.
        private const double SunElevationRadians = 2 * Math.PI / 180;
        private const float ElevationDatumKm = (float)LunarAtlasGeometry.RadiusKm - 10f;

        /// <summary>
        /// The three marches over two fields of published polar terrain, and the shadow maps they produce.
        /// The point of the table is the ratio between what the near field costs and how much of what the
        /// fifty metre reference shadows it brings back; nothing here asserts a number about the real
        /// relief, because the honest output is the table.
        /// </summary>
        [Test, Explicit("Converts the published 120 m LOLA caps found in UNPHASED_NASA_FIXTURES and writes six shadow PNGs into UNPHASED_PRINT_PREVIEW_DIR.")]
        public void MeasureNearFieldAgainstADenseReference() {
            var fixtures = Environment.GetEnvironmentVariable("UNPHASED_NASA_FIXTURES");
            var output = Environment.GetEnvironmentVariable("UNPHASED_PRINT_PREVIEW_DIR");
            Assert.That(fixtures, Is.Not.Null.And.Not.Empty,
                "point UNPHASED_NASA_FIXTURES at the folder holding ldem_75n_120m.img and ldem_75s_120m.img");
            Assert.That(output, Is.Not.Null.And.Not.Empty, "point UNPHASED_PRINT_PREVIEW_DIR at the print preview folder");
            Directory.CreateDirectory(output);
            var scratch = Path.Combine(TestContext.CurrentContext.WorkDirectory, "near-field-reference",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            var previousFolder = LunarAtlasAssets.FolderPath;
            LunarAtlasAssets.FolderPath = scratch;
            try {
                foreach (var asset in new[] { LunarAtlasAssets.PolarTiers[0].North, LunarAtlasAssets.PolarTiers[0].South })
                    using (var source = File.OpenRead(Path.Combine(fixtures, asset.File)))
                        LunarAtlasAssets.ConvertNasa(source, asset.Path, asset, CancellationToken.None);
                LunarAtlasAssets.SelectPolar(LunarAtlasAssets.PolarTiers[0]);
                LunarElevation.Invalidate();
                using var caps = LunarPolarTerrain.TryOpen(LunarAtlasAssets.PolarTiers[0]);
                Assert.That(caps, Is.Not.Null, "the 120 m caps this test just converted have to open");

                // A flat base grid six kilometres high: at and above 88 degrees the blend weight is one, so
                // every height the march reads there is the cap's own, and the coarse grid only contributes
                // the sample the march pays for anyway.
                var grid = new LunarElevation.HeightGrid(Floats(2880, 1440), 2880, 1440);
                grid.AttachPolar(caps);
                Assert.That(grid.HighestKm, Is.GreaterThan(BaseKm),
                    "the caps, not the flat base grid, are what bounds how far a ray is worth walking");
                TestContext.WriteLine($"caps {caps.MapScaleKm * 1000:F0} m per sample, highest {grid.HighestKm:F3} km; "
                    + $"base grid 2880 x 1440, cell {grid.CellKm:F3} km");

                var hermite = MeasureField(grid, caps, output, "hermite", 88.6, 43, true);
                var shackleton = MeasureField(grid, caps, output, "shackleton", -89.6, 150, false);
                Assert.That(hermite.Recovered + shackleton.Recovered, Is.GreaterThan(0),
                    "over two fields of published polar craters the near field has to bring back at least one "
                    + "of the points the fifty metre reference shadows and the coarse stride does not "
                    + $"(north {hermite.Missed} missed / {hermite.Recovered} recovered, "
                    + $"south {shackleton.Missed} missed / {shackleton.Recovered} recovered)");
            } finally {
                LunarElevation.Invalidate();
                LunarAtlasAssets.FolderPath = previousFolder;
                try {
                    Directory.Delete(scratch, true);
                } catch (IOException) {
                    // The scratch folder goes with the run.
                }
            }
        }

        /// <summary>
        /// Samples one rectangle of ground given in the cap product's own polar-stereographic metres, marches
        /// it three ways, prints the statistics and writes the three shadow maps. Returns how many points the
        /// reference shadowed that the coarse stride did not, and how many of those the near field recovered.
        /// </summary>
        private static (int Missed, int Recovered) MeasureField(LunarElevation.HeightGrid grid,
            LunarPolarTerrain caps, string output, string label, double centreLatitude, double centreLongitude,
            bool north) {
            const double Radians = Math.PI / 180;
            // The cap's own axes, as PolarCap.Pixel stores them: x grows with rho * sin(longitude) and y
            // with rho * cos(longitude) for the north cap, mirrored for the south one. The inversion below
            // is the same relation ShadeAroundPole uses, with the south cap's sign on both the latitude and
            // the y term inside atan2.
            double rhoCentre = 2 * LunarAtlasGeometry.RadiusKm * Math.Tan((90 - Math.Abs(centreLatitude)) / 2 * Radians);
            double xCentre = rhoCentre * Math.Sin(centreLongitude * Radians);
            double yCentre = (north ? 1 : -1) * rhoCentre * Math.Cos(centreLongitude * Radians);

            var points = FieldColumns * FieldRows;
            var normals = new Vector3[points];
            var suns = new Vector3[points];
            var incidences = new float[points];
            var locals = new float[points];
            double nearStepSum = 0, heightSum = 0, lowest = double.MaxValue, highest = double.MinValue;
            // The two signs of the inversion above are the only thing that decides which craters this
            // field is over, so they are checked against PolarCap.Pixel itself: every point, projected
            // through the cap geometry the product is stored in, has to land back on the pixel its
            // metres imply. A mirrored axis or a swapped atan2 would move the field across the pole and
            // this would fail by hundreds of pixels.
            var published = LunarAtlasAssets.PolarTiers[0];
            var source = north ? published.North : published.South;
            var capGeometry = new PolarCap(source.Width, caps.MapScaleKm, LunarPolarTerrain.CapLatitudeDegrees, north);
            double projectionError = 0;
            for (int row = 0; row < FieldRows; row++)
                for (int column = 0; column < FieldColumns; column++) {
                    double dx = xCentre + (column + .5 - FieldColumns / 2.0) * FieldStepMetres / 1000;
                    double dy = yCentre + (row + .5 - FieldRows / 2.0) * FieldStepMetres / 1000;
                    double rho = Math.Sqrt(dx * dx + dy * dy);
                    double latitude = (north ? 1 : -1) * (90 - 2 * Math.Atan(rho / (2 * LunarAtlasGeometry.RadiusKm)) / Radians);
                    double longitude = Math.Atan2(dx, north ? dy : -dy) / Radians;
                    var (pixelX, pixelY) = capGeometry.Pixel(latitude, longitude);
                    projectionError = Math.Max(projectionError, Math.Max(Math.Abs(pixelX - (capGeometry.Centre + dx / caps.MapScaleKm)),
                        Math.Abs(pixelY - (capGeometry.Centre + dy / caps.MapScaleKm))));
                    int i = row * FieldColumns + column;
                    double cosLatitude = Math.Cos(latitude * Radians), sinLatitude = Math.Sin(latitude * Radians);
                    normals[i] = new Vector3((float)(cosLatitude * Math.Cos(longitude * Radians)),
                        (float)(cosLatitude * Math.Sin(longitude * Radians)), (float)sinLatitude);
                    var east = new Vector3(-MathF.Sin((float)(longitude * Radians)), MathF.Cos((float)(longitude * Radians)), 0);
                    suns[i] = Vector3.Normalize(normals[i] * (float)Math.Sin(SunElevationRadians)
                        + east * (float)Math.Cos(SunElevationRadians));
                    incidences[i] = Vector3.Dot(normals[i], suns[i]);
                    float u = (float)(.5 + longitude / 360), v = (float)(.5 - latitude / 180);
                    locals[i] = grid.SampleKm(u, v);
                    heightSum += locals[i];
                    lowest = Math.Min(lowest, locals[i]);
                    highest = Math.Max(highest, locals[i]);
                    // The heading the near-field stride is asked for: the sunward tangent, resolved onto
                    // local east and north, which is how NearFieldStep measures it inside the march.
                    var tangent = (suns[i] - normals[i] * incidences[i]) / (float)Math.Cos(SunElevationRadians);
                    Vector3 terrainNorth = Vector3.Cross(normals[i], east);
                    var heading = new Vector2(Vector3.Dot(tangent, east), Vector3.Dot(tangent, terrainNorth));
                    nearStepSum += grid.NearStepKm((float)(latitude * Radians), heading);
                }

            Assert.That(projectionError, Is.LessThan(1e-6),
                $"{label}: the metres to lat/lon inversion above has to round-trip through PolarCap.Pixel, "
                + $"worst error {projectionError:F6} of a cap pixel");
            float coarse = LunarShadowRelief.RayStep(grid, false);
            float[] March(float stride, bool nearField) {
                var values = new float[points];
                for (int i = 0; i < points; i++)
                    values[i] = LunarShadowRelief.CastOcclusion(grid, normals[i], suns[i], incidences[i],
                        locals[i], stride, ReliefKernel.Legacy, refineHorizon: true, nearField: nearField);
                return values;
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var baseline = March(coarse, false);
            long baselineMs = watch.ElapsedMilliseconds;
            watch.Restart();
            var nearField = March(coarse, true);
            long nearFieldMs = watch.ElapsedMilliseconds;
            watch.Restart();
            var reference = March((float)(ReferenceStepKm / ElevationDatumKm), false);
            long referenceMs = watch.ElapsedMilliseconds;

            var passes = new[] {
                Summarise("coarse stride", baseline, reference, baselineMs),
                Summarise("with near field", nearField, reference, nearFieldMs),
                Summarise("50 m reference", reference, reference, referenceMs)
            };
            int missed = 0, recovered = 0;
            for (int i = 0; i < points; i++)
                if (reference[i] >= .5f && baseline[i] < .5f) {
                    missed++;
                    if (nearField[i] >= .5f) recovered++;
                }

            TestContext.WriteLine($"{label}: {points} points, {FieldColumns} by {FieldRows} at {FieldStepMetres:F0} m "
                + $"steps = {FieldColumns * FieldStepMetres / 1000:F0} by {FieldRows * FieldStepMetres / 1000:F0} km, "
                + $"sun two degrees up toward local east, centred {centreLatitude}, {centreLongitude}; the ground "
                + $"there {lowest:F3} to {highest:F3} km, mean {heightSum / points:F3} km above the datum");
            foreach (var pass in passes)
                TestContext.WriteLine($"  {pass.Label,-16} mean occlusion {pass.Mean:F4}, shadowed at or above 0.5 "
                    + $"{pass.Shadowed} of {points} ({100 * pass.Share:F1} percent), mean absolute difference from "
                    + $"the reference {pass.MeanDifference:F4}, {pass.Milliseconds} ms");
            TestContext.WriteLine($"  the reference shadows {missed} points the coarse stride does not; the near "
                + $"field recovers {recovered} of them");
            TestContext.WriteLine($"  spacing the march would walk the near field at here, mean "
                + $"{nearStepSum / points:F4} km; coarse stride {coarse * ElevationDatumKm:F4} km on this 2880 cell "
                + $"grid, against {LunarAtlasGeometry.RadiusKm * MathF.Tau / LunarAtlasAssets.ElevationWidth * .5f:F4} km "
                + $"for the installed 5760 cell map; reference stride {ReferenceStepKm:F3} km");
            foreach (var (suffix, values) in new[] { ("baseline", baseline), ("nearfield", nearField), ("dense", reference) })
                WriteFieldPng(Path.Combine(output, $"shadow-{label}-{suffix}.png"), values);
            return (missed, recovered);
        }

        private readonly record struct Pass(string Label, float Mean, float Share, float MeanDifference,
            int Shadowed, long Milliseconds);

        private static Pass Summarise(string label, float[] values, float[] reference, long milliseconds) {
            float sum = 0, difference = 0;
            int shadowed = 0;
            for (int i = 0; i < values.Length; i++) {
                sum += values[i];
                difference += Math.Abs(values[i] - reference[i]);
                if (values[i] >= .5f) shadowed++;
            }
            return new Pass(label, sum / values.Length, (float)shadowed / values.Length,
                difference / values.Length, shadowed, milliseconds);
        }

        /// <summary>One march's occlusion per sample, zero for lit and 255 for fully shadowed.</summary>
        private static void WriteFieldPng(string path, float[] values) {
            var bytes = new byte[values.Length];
            for (int i = 0; i < values.Length; i++)
                bytes[i] = (byte)Math.Round(255 * Math.Clamp(values[i], 0, 1));
            var bitmap = new WriteableBitmap(FieldColumns, FieldRows, 96, 96, PixelFormats.Gray8, null);
            bitmap.WritePixels(new System.Windows.Int32Rect(0, 0, FieldColumns, FieldRows), bytes, FieldColumns, 0);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(path)) encoder.Save(file);
        }

        private void WriteFlatCaps(float kilometres = BaseKm) {
            var cap = new ushort[CapSize * CapSize];
            Fill(cap, (ushort)Math.Round(kilometres * 2000));
            WriteCache(tier.North, cap);
            WriteCache(tier.South, cap);
        }

        private LunarPolarTerrain Open() {
            var terrain = LunarPolarTerrain.TryOpen(tier);
            Assert.That(terrain, Is.Not.Null, "the fixture caps this test just wrote have to open");
            return terrain;
        }

        private static void WriteCache(LunarAtlasAssets.NasaAsset asset, ushort[] halfMetres) {
            Directory.CreateDirectory(Path.GetDirectoryName(asset.Path));
            LunarRasterCache.Convert(CapSize, CapSize, asset.Path, true, CancellationToken.None,
                (y, rows, band) => {
                    for (int r = 0; r < rows; r++)
                        for (int x = 0; x < CapSize; x++) {
                            ushort value = halfMetres[(y + r) * CapSize + x];
                            band[(r * CapSize + x) * 2] = (byte)value;
                            band[(r * CapSize + x) * 2 + 1] = (byte)(value >> 8);
                        }
                });
        }

        private static float[] Floats(int width, int height) {
            var values = new float[width * height];
            Fill(values, BaseKm);
            return values;
        }

        private static void Fill(ushort[] samples, ushort value) {
            for (int i = 0; i < samples.Length; i++) samples[i] = value;
        }

        private static void Fill(float[] values, float value) {
            for (int i = 0; i < values.Length; i++) values[i] = value;
        }
    }
}
