// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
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

        // What follows asks the other question about the near field: not whether a finer stride finds shadow,
        // but what that stride costs when the picture is deep enough to use it. A full-resolution shadow
        // redraw over the poles is a few hundred metres per pixel, while over the 60 m caps the near field
        // walks the first five kilometres of every ray at sixty metres - four or five times the marching the
        // picture can hold, and on a desktop at Hermite on the equinox that measured 5 s of redraw becoming
        // 13 s. The change under test floors the fine stride at the mask pixel's own ground size.

        // Only the pitches the renderer can actually reach are measured. LunarShadowRelief.Render turns the
        // near field on where the mask pixel is no finer than half the coarse stride, and half of the 948 m
        // stride the installed 64 samples-per-degree map implies is 474 m: a 500 m or 900 m pixel never gets
        // a near field at all, so timing one says nothing about the app. What is left is 150 m and 270 m, the
        // depths a polar redraw really draws at, and 400 m, the deepest pitch still inside the envelope.

        // And both suns, because at two degrees up those two fields measured 93 to 96 percent shadowed, and
        // a ray that hits a full obstruction returns at once - the fine stride barely runs and the near field
        // looks almost free. The geometry that has to be paid for is a mostly lit field, where every ray
        // walks out to its reach limit and the first five kilometres are marched at the fine stride. Nothing
        // here asserts how the lit share splits; it is printed so the expensive rows are visible.

        // The same neighbourhood as MeasureNearFieldAgainstADenseReference, deliberately: the pitches are
        // views of one field rather than three fields. The area is fixed and the point count follows the
        // pitch - a whole number of samples of that pitch across it, so 100 by 70, 56 by 39 and 38 by 26.
        private const double PitchFieldWidthKm = 15, PitchFieldHeightKm = 10.5;
        private const double PitchCentreLatitude = 88.6, PitchCentreLongitude = 43;
        private static readonly double[] MaskPitchKilometres = [.15, .27, .40];
        // Two degrees is the terminator the mask exists for; twelve is the same rectangle in daylight.
        private static readonly double[] SunElevationsDegrees = [2, 12];
        // Every variant is timed three times and the fastest kept: over the 988-point 400 m field a whole
        // march is two or three milliseconds, which is one or two stopwatch ticks of noise. The occlusion
        // values are the same on every attempt, so only the timing is a statistic here.
        private const int TimedRepeats = 3;

        /// <summary>
        /// The 60 m caps over Hermite, marched five ways at three mask pitches and under two suns: the
        /// production coarse stride alone, the fifty metre reference the others are aiming at, the near field
        /// at the terrain's own spacing as 0.11.10.0 shipped it, the same stride floored at the mask pitch
        /// (the change under test), and the same stride floored at half the mask pitch (the softer version of
        /// it). The table is the output; the assertions only check the ordering the floors claim - every near
        /// field closer to the reference than the coarse stride, and each floor not far from the uncapped
        /// near field it stands in for.
        /// </summary>
        [Test, Explicit("Converts the published 60 m LOLA caps found in UNPHASED_NASA_FIXTURES and times the near field against three mask pitches under a low and a high sun.")]
        public void TimesTheNearFieldAgainstTheMaskPitch() {
            var fixtures = Environment.GetEnvironmentVariable("UNPHASED_NASA_FIXTURES");
            Assert.That(fixtures, Is.Not.Null.And.Not.Empty,
                "point UNPHASED_NASA_FIXTURES at the folder holding ldem_75n_60m.img and ldem_75s_60m.img");
            var tier = LunarAtlasAssets.PolarTiers[1];
            foreach (var cap in tier.Caps)
                Assert.That(File.Exists(Path.Combine(fixtures, cap.File)), Is.True,
                    $"{cap.File} ({cap.Name}) has to be in {fixtures} for this test");

            var scratch = Path.Combine(TestContext.CurrentContext.WorkDirectory, "near-field-pitch",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            var previousFolder = LunarAtlasAssets.FolderPath;
            LunarAtlasAssets.FolderPath = scratch;
            try {
                foreach (var asset in tier.Caps)
                    using (var source = File.OpenRead(Path.Combine(fixtures, asset.File)))
                        LunarAtlasAssets.ConvertNasa(source, asset.Path, asset, CancellationToken.None);
                LunarAtlasAssets.SelectPolar(tier);
                LunarElevation.Invalidate();
                using var caps = LunarPolarTerrain.TryOpen(tier);
                Assert.That(caps, Is.Not.Null, "the 60 m caps this test just converted have to open");

                // The dimensions of the elevation map the plugin can install as "NASA LOLA 64 ppd", so the
                // coarse stride the march picks here is the one production picks rather than a finer or
                // coarser stand-in: half a cell of a 5760-wide grid, 0.947 km.
                var grid = new LunarElevation.HeightGrid(
                    Floats(LunarAtlasAssets.ElevationWidth, LunarAtlasAssets.ElevationHeight),
                    LunarAtlasAssets.ElevationWidth, LunarAtlasAssets.ElevationHeight);
                grid.AttachPolar(caps);
                Assert.That(grid.HighestKm, Is.GreaterThan(BaseKm),
                    "the caps, not the flat base grid, are what bounds how far a ray is worth walking");
                float coarse = LunarShadowRelief.RayStep(grid, false);
                TestContext.WriteLine($"{tier.Name}, {caps.MapScaleKm * 1000:F0} m per sample, highest "
                    + $"{grid.HighestKm:F3} km; base grid {grid.Width} x {grid.Height} flat at {BaseKm} km, cell "
                    + $"{grid.CellKm:F3} km, coarse march stride {coarse * ElevationDatumKm:F4} km");
                Assert.That(coarse * ElevationDatumKm,
                    Is.EqualTo(LunarAtlasGeometry.RadiusKm * MathF.Tau / LunarAtlasAssets.ElevationWidth * .5f)
                        .Within(.001f),
                    "this base grid is the installed 64 samples-per-degree map, so the march has be walking "
                    + "the stride production walks");

                // The rectangle of ground is built once per pitch and marched under both suns: the lattice,
                // the projection round-trip and the local heights do not move when the sun does, and a
                // bilinear sample per point is the cheapest part of this test.
                var measurements = new List<PitchMeasurement>();
                foreach (double pitchKm in MaskPitchKilometres) {
                    var field = BuildPitchField(grid, caps, tier, pitchKm);
                    foreach (double elevation in SunElevationsDegrees)
                        measurements.Add(MarchPitchUnderSun(field, grid, caps, coarse, elevation));
                }

                // Sanity only, and only about ordering: a floor may cost accuracy against the uncapped near
                // field, it may not throw the accuracy away, and it may never leave the march worse off than
                // no near field at all. Every pitch here is inside the envelope production enables, so there
                // is no row where the near field is expected to stand down and match the baseline.
                foreach (var m in measurements) {
                    string at = $"at a {m.PitchKm * 1000:F0} m mask pixel with the sun {m.SunElevationDegrees:F0} degrees up";
                    Assert.That(m.Uncapped.MeanDifference, Is.LessThan(m.Baseline.MeanDifference),
                        $"{at}: the uncapped near field has to leave the march closer to the reference than no "
                        + $"near field at all (uncapped {m.Uncapped.MeanDifference:F4}, baseline "
                        + $"{m.Baseline.MeanDifference:F4})");
                    Assert.That(m.PitchFloor.MeanDifference, Is.LessThan(m.Baseline.MeanDifference),
                        $"{at}: the pitch-floored near field has to leave the march closer to the reference "
                        + $"than no near field at all (floor at {m.PitchKm * 1000:F0} m "
                        + $"{m.PitchFloor.MeanDifference:F4}, baseline {m.Baseline.MeanDifference:F4})");
                    Assert.That(m.HalfPitchFloor.MeanDifference, Is.LessThan(m.Baseline.MeanDifference),
                        $"{at}: the half-pitch-floored near field has to leave the march closer to the "
                        + $"reference than no near field at all (floor at {m.PitchKm * 500:F0} m "
                        + $"{m.HalfPitchFloor.MeanDifference:F4}, baseline {m.Baseline.MeanDifference:F4})");
                    // A regression bound, not a tuned value: the measured cost of the half-pitch floor over
                    // the uncapped near field grows with the pitch - 0.0006 and 0.0008 at 150 m, 0.0034 and
                    // 0.0042 at 270 m, 0.0051 and 0.0057 at 400 m, low sun then high sun - because a coarser
                    // sample lattice carries more of its own error against the fifty metre reference. The
                    // baseline's own distance from the reference at those same six rows is 0.0172 to 0.0287,
                    // so this limit still says a half-pitch floor keeps most of what the near field bought.
                    Assert.That(m.HalfPitchFloor.MeanDifference, Is.AtMost(m.Uncapped.MeanDifference + .008f),
                        $"{at}: flooring the near field at half the mask pitch must not move it away from the "
                        + $"reference (half-pitch floor {m.HalfPitchFloor.MeanDifference:F4} against uncapped "
                        + $"{m.Uncapped.MeanDifference:F4})");
                    // Same shape for the hard floor: 0.0035, 0.0038, 0.0073, 0.0090, 0.0099 and 0.0138
                    // measured at the six rows here, so the slack catches a floor that broke and marched
                    // nothing rather than one that gave up a hair of agreement for a large saving in samples.
                    Assert.That(m.PitchFloor.MeanDifference, Is.AtMost(m.Uncapped.MeanDifference + .02f),
                        $"{at}: flooring the near field at the mask pitch must not move it away from the "
                        + $"reference (pitch floor {m.PitchFloor.MeanDifference:F4} against uncapped "
                        + $"{m.Uncapped.MeanDifference:F4})");
                }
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

        private readonly record struct PitchField(double PitchKm, int Columns, int Rows, Vector3[] Normals,
            float[] Locals, float LowestKm, float HighestKm, float MeanKm);

        private readonly record struct PitchMeasurement(double PitchKm, double SunElevationDegrees,
            int Columns, int Rows, float CoarseStrideKm, float UncappedStrideKm, float PitchFloorStrideKm,
            float HalfPitchFloorStrideKm, Pass Baseline, Pass Reference, Pass Uncapped, Pass PitchFloor,
            Pass HalfPitchFloor, int ReferenceBeyondBaseline, int UncappedBeyondBaseline,
            int PitchFloorBeyondBaseline, int HalfPitchFloorBeyondBaseline, int ReferenceAgainstBaseline,
            int UncappedAgainstBaseline, int PitchFloorAgainstBaseline, int HalfPitchFloorAgainstBaseline);

        /// <summary>
        /// The sample lattice for one mask pitch over the Hermite rectangle, shared by both suns: the same
        /// inversion of the cap's polar-stereographic axes MeasureField uses, and the same check against the
        /// product's own geometry - every point has to land back on the pixel its metres imply, or the three
        /// pitches would be marching three different fields and the two suns different ground.
        /// </summary>
        private static PitchField BuildPitchField(LunarElevation.HeightGrid grid, LunarPolarTerrain caps,
            LunarAtlasAssets.PolarTier tier, double pitchKm) {
            const double Radians = Math.PI / 180;
            bool north = PitchCentreLatitude >= 0;
            int columns = (int)Math.Round(PitchFieldWidthKm / pitchKm);
            int rows = (int)Math.Round(PitchFieldHeightKm / pitchKm);
            double rhoCentre = 2 * LunarAtlasGeometry.RadiusKm * Math.Tan((90 - Math.Abs(PitchCentreLatitude)) / 2 * Radians);
            double xCentre = rhoCentre * Math.Sin(PitchCentreLongitude * Radians);
            double yCentre = (north ? 1 : -1) * rhoCentre * Math.Cos(PitchCentreLongitude * Radians);

            int points = columns * rows;
            var normals = new Vector3[points];
            var locals = new float[points];
            double heightSum = 0;
            float lowest = float.MaxValue, highest = float.MinValue;
            // Same inversion of the cap's polar-stereographic axes as MeasureField, and the same check
            // against the product's own geometry: every point has to land back on the pixel its metres
            // imply, or the pitches would be marching different fields.
            var source = north ? tier.North : tier.South;
            var capGeometry = new PolarCap(source.Width, caps.MapScaleKm, LunarPolarTerrain.CapLatitudeDegrees, north);
            double projectionError = 0;
            for (int row = 0; row < rows; row++)
                for (int column = 0; column < columns; column++) {
                    double dx = xCentre + (column + .5 - columns / 2.0) * pitchKm;
                    double dy = yCentre + (row + .5 - rows / 2.0) * pitchKm;
                    double rho = Math.Sqrt(dx * dx + dy * dy);
                    double latitude = (north ? 1 : -1) * (90 - 2 * Math.Atan(rho / (2 * LunarAtlasGeometry.RadiusKm)) / Radians);
                    double longitude = Math.Atan2(dx, north ? dy : -dy) / Radians;
                    var (pixelX, pixelY) = capGeometry.Pixel(latitude, longitude);
                    projectionError = Math.Max(projectionError, Math.Max(Math.Abs(pixelX - (capGeometry.Centre + dx / caps.MapScaleKm)),
                        Math.Abs(pixelY - (capGeometry.Centre + dy / caps.MapScaleKm))));
                    int i = row * columns + column;
                    double cosLatitude = Math.Cos(latitude * Radians), sinLatitude = Math.Sin(latitude * Radians);
                    normals[i] = new Vector3((float)(cosLatitude * Math.Cos(longitude * Radians)),
                        (float)(cosLatitude * Math.Sin(longitude * Radians)), (float)sinLatitude);
                    float u = (float)(.5 + longitude / 360), v = (float)(.5 - latitude / 180);
                    locals[i] = grid.SampleKm(u, v);
                    heightSum += locals[i];
                    lowest = Math.Min(lowest, locals[i]);
                    highest = Math.Max(highest, locals[i]);
                }

            Assert.That(projectionError, Is.LessThan(1e-6),
                $"{pitchKm * 1000:F0} m: the metres to lat/lon inversion has to round-trip through "
                + $"PolarCap.Pixel, worst error {projectionError:F6} of a cap pixel");
            return new PitchField(pitchKm, columns, rows, normals, locals, lowest, highest,
                (float)(heightSum / points));
        }

        /// <summary>
        /// Marches one pitch rectangle under one sun five ways and prints one block of the table: the coarse
        /// stride alone, the fifty metre reference the near fields are aiming at, and the three near fields -
        /// uncapped, floored at the mask pitch, floored at half the mask pitch.
        /// </summary>
        private static PitchMeasurement MarchPitchUnderSun(PitchField field, LunarElevation.HeightGrid grid,
            LunarPolarTerrain caps, float coarse, double sunElevationDegrees) {
            const double Radians = Math.PI / 180;
            var normals = field.Normals;
            var locals = field.Locals;
            int points = normals.Length;
            double elevation = sunElevationDegrees * Radians;
            var suns = new Vector3[points];
            var incidences = new float[points];
            double nearStepSum = 0;
            // The sun is local east at every point rather than one inertial direction, and the heading is
            // the sunward tangent resolved onto east and terrain north - which is how NearFieldStep measures
            // it inside the march.
            for (int i = 0; i < points; i++) {
                var normal = normals[i];
                double latitude = Math.Asin(Math.Clamp(normal.Z, -1f, 1f));
                double longitude = Math.Atan2(normal.Y, normal.X);
                var east = new Vector3((float)-Math.Sin(longitude), (float)Math.Cos(longitude), 0);
                suns[i] = Vector3.Normalize(normal * (float)Math.Sin(elevation)
                    + east * (float)Math.Cos(elevation));
                incidences[i] = Vector3.Dot(normal, suns[i]);
                var tangent = (suns[i] - normal * incidences[i]) / (float)Math.Cos(elevation);
                Vector3 terrainNorth = Vector3.Cross(normal, east);
                var heading = new Vector2(Vector3.Dot(tangent, east), Vector3.Dot(tangent, terrainNorth));
                nearStepSum += grid.NearStepKm((float)latitude, heading);
            }

            // nearFloorPixel is in the projection plane's own units, which is what the floor inside the march
            // multiplies back into ground kilometres; a plane unit is about RadiusKm of ground, and the
            // march uses the elevation datum for the conversion.
            float pitchPixel = (float)(field.PitchKm / ElevationDatumKm);
            float halfPitchPixel = (float)(field.PitchKm * .5 / ElevationDatumKm);

            // A couple of dozen untimed rays each way first, so the milliseconds below are marching rather
            // than the first call into the shadow pass paying for its own compilation.
            for (int i = 0; i < 32 && i < points; i++) {
                LunarShadowRelief.CastOcclusion(grid, normals[i], suns[i], incidences[i], locals[i], coarse,
                    ReliefKernel.Legacy, refineHorizon: true, nearField: true, nearFloorPixel: pitchPixel);
                LunarShadowRelief.CastOcclusion(grid, normals[i], suns[i], incidences[i], locals[i], coarse,
                    ReliefKernel.Legacy, refineHorizon: true, nearField: false);
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            // Three timed passes each, fastest kept: the whole table costs a few hundred milliseconds per
            // field, so a single timed pass at the 400 m pitch would be a two or three millisecond reading
            // with a stopwatch tick or two of noise in it. The occlusion values are the same every attempt,
            // so the values kept are the values reported.
            (float[] Values, long Milliseconds) March(float stride, bool nearField, float pixel) {
                float[] kept = null;
                long fastest = long.MaxValue;
                for (int attempt = 0; attempt < TimedRepeats; attempt++) {
                    var values = new float[points];
                    watch.Restart();
                    for (int i = 0; i < points; i++)
                        values[i] = LunarShadowRelief.CastOcclusion(grid, normals[i], suns[i], incidences[i],
                            locals[i], stride, ReliefKernel.Legacy, refineHorizon: true, nearField: nearField,
                            nearFloorPixel: pixel);
                    long elapsed = watch.ElapsedMilliseconds;
                    if (elapsed < fastest) {
                        fastest = elapsed;
                        kept = values;
                    }
                }
                return (kept, fastest);
            }

            var (baseline, baselineMs) = March(coarse, false, 0);
            var (dense, denseMs) = March((float)(ReferenceStepKm / ElevationDatumKm), false, 0);
            var (uncapped, uncappedMs) = March(coarse, true, 0);
            var (pitchFloored, pitchMs) = March(coarse, true, pitchPixel);
            var (halfFloored, halfMs) = March(coarse, true, halfPitchPixel);

            var passes = new[] {
                Summarise("baseline coarse stride", baseline, dense, baselineMs),
                Summarise("50 m reference", dense, dense, denseMs),
                Summarise("uncapped near field", uncapped, dense, uncappedMs),
                Summarise("pitch-floored near field", pitchFloored, dense, pitchMs),
                Summarise("half-pitch-floored", halfFloored, dense, halfMs)
            };
            TestContext.WriteLine($"{field.PitchKm * 1000:F0} m mask pixel, sun {sunElevationDegrees:F0} degrees up "
                + $"toward local east: {points} points, {field.Columns} by {field.Rows} at "
                + $"{field.PitchKm * 1000:F0} m steps over the same {PitchFieldWidthKm:F1} by "
                + $"{PitchFieldHeightKm:F1} km centred {PitchCentreLatitude}, {PitchCentreLongitude}; the ground "
                + $"there {field.LowestKm:F3} to {field.HighestKm:F3} km, mean {field.MeanKm:F3} km above the datum");
            foreach (var pass in passes)
                TestContext.WriteLine($"  {pass.Label,-26} mean occlusion {pass.Mean:F4}, shadowed at or above 0.5 "
                    + $"{pass.Shadowed} of {points} ({100 * pass.Share:F1} percent), mean absolute difference from "
                    + $"the reference {pass.MeanDifference:F4}, {pass.Milliseconds} ms");

            // The three near-field strides on this line are arithmetic rather than measurement: at this
            // latitude the blend weight is one, so the stride the march asks the grid for is the cap's own
            // pixel, and what each pass walks is that spacing clamped by the private
            // LunarShadowRelief.NearFieldStep between its floor - thirty metres, or the mask pixel, or half
            // of it - and the coarse stride it is there to improve on. Reproducing that clamp is what makes
            // the timings above readable.
            float ceilingKm = coarse * ElevationDatumKm;
            float StrideAt(double floorKm) => floorKm >= ceilingKm
                ? 0f
                : Math.Clamp(Math.Max(caps.MapScaleKm, (float)floorKm), .03f, ceilingKm);
            float uncappedStride = StrideAt(.03);
            float pitchStride = StrideAt(Math.Max(.03, field.PitchKm));
            float halfStride = StrideAt(Math.Max(.03, field.PitchKm * .5));
            TestContext.WriteLine($"  near-field stride, uncapped {uncappedStride * 1000:F0} m, pitch-floored "
                + $"{pitchStride * 1000:F0} m, half-pitch-floored {halfStride * 1000:F0} m; spacing the grid "
                + $"reports for these rays, mean {nearStepSum / points:F4} km; coarse stride {ceilingKm:F4} km; "
                + $"reference stride {ReferenceStepKm * 1000:F0} m");

            double against = Math.Max(1, baselineMs);
            TestContext.WriteLine($"  milliseconds against the baseline pass: reference {(double)denseMs / against:F1}x, "
                + $"uncapped {(double)uncappedMs / against:F1}x, pitch floor {(double)pitchMs / against:F1}x, "
                + $"half-pitch floor {(double)halfMs / against:F1}x");

            // Both directions across the 0.5 line, because that - a rim that cast nothing now casting
            // something, or the reverse - is what an observer sees, and it is the honesty check on "the floor
            // keeps most of the gain" that a mean absolute difference cannot be. The second number of each
            // pair is the same helper with its arguments swapped: points the pass leaves lit that the coarse
            // stride shadowed.
            int referenceBeyond = BeyondBaseline(dense, baseline), referenceUnshadows = BeyondBaseline(baseline, dense);
            int uncappedBeyond = BeyondBaseline(uncapped, baseline), uncappedUnshadows = BeyondBaseline(baseline, uncapped);
            int pitchBeyond = BeyondBaseline(pitchFloored, baseline), pitchUnshadows = BeyondBaseline(baseline, pitchFloored);
            int halfBeyond = BeyondBaseline(halfFloored, baseline), halfUnshadows = BeyondBaseline(baseline, halfFloored);
            TestContext.WriteLine($"  points the pass shadows that the baseline leaves lit: reference {referenceBeyond}, "
                + $"uncapped {uncappedBeyond}, pitch floor {pitchBeyond}, half-pitch floor {halfBeyond}; points it "
                + $"leaves lit that the baseline shadows: reference {referenceUnshadows}, uncapped "
                + $"{uncappedUnshadows}, pitch floor {pitchUnshadows}, half-pitch floor {halfUnshadows}");
            return new PitchMeasurement(field.PitchKm, sunElevationDegrees, field.Columns, field.Rows, ceilingKm,
                uncappedStride, pitchStride, halfStride, passes[0], passes[1], passes[2], passes[3], passes[4],
                referenceBeyond, uncappedBeyond, pitchBeyond, halfBeyond, referenceUnshadows, uncappedUnshadows,
                pitchUnshadows, halfUnshadows);
        }

        /// <summary>Points this march shadows that the baseline march leaves lit.</summary>
        /// <remarks>
        /// Swapping the arguments counts the other crossing of the 0.5 line: what this march gave up.
        /// </remarks>
        private static int BeyondBaseline(float[] values, float[] baseline) {
            int count = 0;
            for (int i = 0; i < values.Length; i++)
                if (values[i] >= .5f && baseline[i] < .5f) count++;
            return count;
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
