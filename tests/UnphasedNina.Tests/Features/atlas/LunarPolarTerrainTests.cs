// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.atlas;

/// <summary>
/// The LOLA polar caps as a height field the shading pass samples through the shared elevation grid.
/// Nothing here reads a NASA file: every cap is written with the plugin's own cache converter, so the
/// projection, the datum shift, the blend and the slope denominators are all checked against numbers
/// this file decides. A fixture the size of the published 120 m product would be 7624 samples across
/// and a hundred megabytes, and none of that is what can go wrong.
/// </summary>
public class LunarPolarTerrainTests {
    // The published caps run from the 75 degree parallel to the pole, and that parallel's stereographic
    // radius on this sphere is 2 * 1737.4 * tan(7.5 degrees) = 457.4 km - which is why the published
    // 7624 samples at 120 m and 15248 at 60 m measure 914.8 km across. 1024 samples at 893 m is the
    // same cap at a quarter of the linear size, so the projection lands where it lands for real too.
    private const int CapSize = 1024;
    private const int PixelMetres = 893;
    private const double MapScaleKm = PixelMetres / 1000.0;
    private const double Centre = CapSize / 2.0 - .5;

    // Fixture samples are written as half-metres over the plugin's 1727.4 km cache datum, so a height
    // in kilometres above the products' own 1737.4 km reference radius is ten kilometres more.
    private const double DatumShiftKm = LunarAtlasGeometry.RadiusKm - 1727.4;

    private string folder;
    private string previousFolder;
    private LunarAtlasAssets.PolarTier tier;

    [SetUp]
    public void MakeTier() {
        folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "polar-terrain",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        // Every fixture cache carries a NasaAsset, and an asset's path is inside the atlas folder, so
        // the whole test works against a scratch folder of its own rather than the run's.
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
            // The scratch folder goes with the run; a handle something else still holds must not fail
            // a test that has already asserted everything it meant to.
        }
    }

    private static LunarAtlasAssets.NasaAsset FixtureAsset(string file, string cache) =>
        new("fixture " + cache, file, new string('0', 64), cache, CapSize, CapSize, "0 B",
            0, 0, true, true) { Polar = true };

    [Test]
    public void ACraterWrittenIntoEachCapReadsBackAtTheCoordinatesItWasPlacedAt() {
        // One feature of interest, padded to three by three so all four nodes the bilinear reads sit
        // inside it: the reading is then the crater's own height rather than a weighted average, and a
        // projected position one pixel out would still land on the flat floor beside it.
        const double craterLat = 81.5, craterLon = 250;
        const double craterAboveReferenceKm = -4;
        var northCap = new ushort[CapSize * CapSize];
        var southCap = new ushort[CapSize * CapSize];
        Fill(northCap, HalfMetres(0));
        Fill(southCap, HalfMetres(0));
        foreach (bool north in new[] { true, false }) {
            var geometry = new PolarCap(CapSize, MapScaleKm, 75, north);
            var (x, y) = geometry.Pixel(north ? craterLat : -craterLat, craterLon);
            int column = PolarCap.Index(x), row = PolarCap.Index(y);
            Assert.That(column, Is.InRange(4, CapSize - 5), $"{Label(north)}: the crater lands inside the square");
            Assert.That(row, Is.InRange(4, CapSize - 5), $"{Label(north)}: the crater lands inside the square");
            var cap = north ? northCap : southCap;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    cap[(row + dy) * CapSize + column + dx] = HalfMetres(craterAboveReferenceKm);
        }
        WriteCache(tier.North, northCap);
        WriteCache(tier.South, southCap);
        using var terrain = Open();
        foreach (bool north in new[] { true, false }) {
            double signed = north ? craterLat : -craterLat;
            Assert.Multiple(() => {
                // Ten kilometres of datum shift minus four kilometres of pit is six kilometres.
                Assert.That(terrain.Sample(signed, craterLon),
                    Is.EqualTo(DatumShiftKm + craterAboveReferenceKm).Within(.001f),
                    $"{Label(north)}: the projected pixel of {signed}, {craterLon} holds the crater");
                Assert.That(terrain.SampleKm(.5f + (float)craterLon / 360, .5f - (float)signed / 180),
                    Is.EqualTo(DatumShiftKm + craterAboveReferenceKm).Within(.001f),
                    $"{Label(north)}: read through the grid's own u and v as the shading pass calls it");
                // Five degrees of longitude at 81 degrees is twenty-two kilometres, fifty cap pixels.
                Assert.That(terrain.Sample(signed, craterLon - 5), Is.EqualTo(DatumShiftKm).Within(.001f),
                    $"{Label(north)}: beside the crater is the floor it was dug in");
                Assert.That(terrain.Sample(signed, craterLon + 180), Is.EqualTo(DatumShiftKm).Within(.001f),
                    $"{Label(north)}: the crater is not painted on the far side of the pole as well");
                Assert.That(terrain.Covers((float)signed), Is.True);
            });
        }
        Assert.Multiple(() => {
            Assert.That(terrain.Covers(60), Is.False, "the coarse map owns 60 degrees");
            Assert.That(terrain.Covers(74.9f), Is.False, "and everything up to the cap's own boundary parallel");
            Assert.That(terrain.Covers(-89.9f), Is.True);
        });
    }

    [Test]
    public void CoarseGridHeightsBelowTheBandComeThroughBitForBitWhenACapIsSelected() {
        // The regression guard: a selected cap must not disturb one single sample the coarse map used
        // to give, which is everything outside the blend band. Compared exactly, with no tolerance.
        var heights = new float[720 * 360];
        for (int row = 0; row < 360; row++)
            for (int col = 0; col < 720; col++)
                heights[row * 720 + col] = (float)(.01 * row + .005 * col);
        var floor = new ushort[CapSize * CapSize];
        Fill(floor, HalfMetres(2));
        WriteCache(tier.North, floor);
        WriteCache(tier.South, floor);
        var without = new LunarElevation.HeightGrid(heights, 720, 360);
        var with = new LunarElevation.HeightGrid(heights, 720, 360);
        using var terrain = Open();
        with.AttachPolar(terrain);
        int compared = 0, changed = 0;
        for (double latitude = -73.9; latitude <= 73.9; latitude += 4.37)
            for (double longitude = -179.5; longitude <= 179.5; longitude += 23.9)
                foreach (var kernel in new[] { ReliefKernel.Legacy, ReliefKernel.Cubic, ReliefKernel.Filtered }) {
                    float u = .5f + (float)longitude / 360, v = .5f - (float)latitude / 180;
                    if (without.SampleKm(u, v, kernel) != with.SampleKm(u, v, kernel)) changed++;
                    compared++;
                }
        Assert.Multiple(() => {
            Assert.That(compared, Is.GreaterThan(1500));
            Assert.That(changed, Is.Zero, $"the coarse map changed at {changed} of {compared} samples below the band");
            // And inside the cap it is the cap's own height: the coarse grid at 89 degrees is still
            // under five kilometres and the fixture floor sits twelve kilometres up.
            Assert.That(with.SampleKm(.5f, .5f - 89f / 180), Is.EqualTo(DatumShiftKm + 2).Within(.001f),
                "near the pole the cap's value dominates");
            Assert.That(without.SampleKm(.5f, .5f - 89f / 180), Is.LessThan(5f),
                "the same point on the coarse grid alone is a different world");
            Assert.That(with.SampleKm(.5f, .5f + 89f / 180), Is.EqualTo(DatumShiftKm + 2).Within(.001f),
                "and so it is at the south pole");
        });
    }

    [Test]
    public void TheBlendBandMovesSmoothlyFromTheCoarseGridToTheCap() {
        var heights = new float[720 * 360];
        Fill(heights, 3f);
        var floor = new ushort[CapSize * CapSize];
        Fill(floor, HalfMetres(2));
        WriteCache(tier.North, floor);
        WriteCache(tier.South, floor);
        var plain = new LunarElevation.HeightGrid(heights, 720, 360);
        var blended = new LunarElevation.HeightGrid(heights, 720, 360);
        using var terrain = Open();
        blended.AttachPolar(terrain);
        float At(double latitude) => blended.SampleKm(.25f, .5f - (float)latitude / 180);
        Assert.Multiple(() => {
            Assert.That(plain.SampleKm(.25f, .5f - 82f / 180), Is.EqualTo(3f).Within(1e-5f),
                "the coarse side of the comparison is a flat three kilometres");
            Assert.That(At(74), Is.EqualTo(3f).Within(1e-4f), "nothing has moved one degree before the band");
            Assert.That(At(75), Is.EqualTo(3f).Within(1e-4f),
                "the band opens on the cap's own boundary parallel with no step onto it");
            // smoothstep at its midpoint is exactly one half, between three and twelve kilometres.
            Assert.That(At(77), Is.EqualTo(7.5f).Within(.002f), "the middle of the band is halfway between the two maps");
            Assert.That(At(79), Is.EqualTo(DatumShiftKm + 2).Within(.002f), "the band closes twelve kilometres up");
            Assert.That(At(89.5), Is.EqualTo(DatumShiftKm + 2).Within(.001f));
            Assert.That(At(79) - At(75), Is.EqualTo(9f).Within(.003f),
                "the whole transition is the nine kilometres between the two maps, no more");
            // The step to rule out: a twentieth of a degree either side of each end of the band has to
            // stay inside a few tens of metres, where the band as a whole moves nine kilometres. A hard
            // switch at either end would show up here as thousands of metres.
            Assert.That(Math.Abs(At(79.1) - At(78.9)), Is.LessThan(.05f),
                $"a step at the end of the band: {At(78.9)} km to {At(79.1)} km");
            Assert.That(Math.Abs(At(75.1) - At(74.9)), Is.LessThan(.05f),
                $"a step at the start of the band: {At(74.9)} km to {At(75.1)} km");
            // Walking the band a tenth of a degree at a time: nothing goes backwards by more than the
            // last bit of a bilinear over a flat floor, and every tenth of a degree inside the band
            // carries its share of the nine kilometres, so the change is spread rather than pasted.
            var values = new List<float>();
            for (double latitude = 74; latitude <= 82.01; latitude += .1) values.Add(At(latitude));
            Assert.That(FirstDrop(values, 1e-4f), Is.EqualTo(0),
                "the sample moves from the coarse grid to the cap in one direction all the way across");
            Assert.That(values[^1] - values[0], Is.EqualTo(9f).Within(.003f));
            Assert.That(At(78.5) - At(75.5), Is.GreaterThan(6f),
                "most of the nine kilometres is spent inside the band, not at its ends");
            foreach (double latitude in new[] { 76.0, 76.5, 77.0, 77.5, 78.0 })
                Assert.That(At(latitude + .5) - At(latitude), Is.InRange(.9f, 1.8f),
                    $"{latitude} to {latitude + .5} degrees: a steady share of the transition");
        });
    }

    /// <summary>
    /// The first tenth of a degree at which the walk went backwards by more than the tolerance, or zero
    /// if it never did. The tolerance is there for the last bit of an interpolated constant, which is
    /// noise, and not for the nine kilometres of transition, which is the thing being measured.
    /// </summary>
    private static double FirstDrop(List<float> values, float tolerance) {
        for (int i = 1; i < values.Count; i++)
            if (values[i] < values[i - 1] - tolerance) return Math.Round(74 + .1 * i, 1);
        return 0;
    }

    [Test]
    public void ACapSampleWrittenFromASignedDnReadsBackAtTheRadiusThatDnImplies() {
        // The published products are signed half-metres against a 1737.4 km reference radius and the
        // installed caches are unsigned half-metres against 1727.4 km, twenty thousand half-metres
        // apart. A pit six hundred and seventeen metres below the reference radius has to come back as
        // exactly that radius, and not as ten kilometres of something else.
        const short dn = -1234;
        ushort stored = (ushort)(LunarAtlasAssets.PolarDatumHalfMetres + dn);
        Assert.That(stored, Is.EqualTo(18766));
        var floor = new ushort[CapSize * CapSize];
        Fill(floor, stored);
        WriteCache(tier.North, floor);
        WriteCache(tier.South, floor);
        using var terrain = Open();
        Assert.Multiple(() => {
            foreach (var latitude in new[] { 85.3, -85.3 }) {
                float sample = terrain.Sample(latitude, -140);
                Assert.That(sample, Is.EqualTo(stored * .0005f).Within(1e-5f),
                    $"{latitude}: the stored half-metres are the height the sampler reports");
                Assert.That(LunarAtlasGeometry.RadiusKm - 10 + sample,
                    Is.EqualTo(LunarAtlasGeometry.RadiusKm + dn * .0005).Within(1e-5),
                    $"{latitude}: the cache datum plus the sample is the radius the raw signed sample implies");
            }
            Assert.That(terrain.Sample(88, 0) - terrain.Sample(-88, 0), Is.EqualTo(0).Within(1e-5f),
                "neither cap drifted by a different amount from the other");
        });
    }

    [TestCase(true), TestCase(false)]
    public void AConeCentredOnThePoleSlopesOutwardAndItsSlopeTracksTheCone(bool north) {
        // The cone rises twenty metres for every kilometre out from the pole. Its height depends on
        // the stereographic radius alone, so a step in longitude changes nothing while a step in
        // latitude changes it by the ground distance between the probes - which is exactly what the
        // slope denominators have to recover from a product that has no latitude grid to difference.
        WriteCone(ConeCap(.02));
        var terrain = Open();
        double latitude = north ? 82 : -82;
        Vector2 gentle = terrain.Slopes(.5f + 123f / 360, .5f - (float)latitude / 180);
        Assert.Multiple(() => {
            Assert.That(Math.Abs(gentle.X), Is.LessThan(.001f),
                $"a parallel of a cone holds its height, so nothing slopes east-west (got {gentle.X})");
            // Away from the pole is the way the cone grows, and that is southward for the north cap.
            Assert.That(gentle.Y, Is.EqualTo(north ? -.0201f : .0201f).Within(.001f),
                "the slope points away from the pole, at the cone's own two per cent");
        });
        terrain.Dispose();
        WriteCone(ConeCap(.06));
        using var steeper = Open();
        Vector2 grown = steeper.Slopes(.5f + 123f / 360, .5f - (float)latitude / 180);
        Assert.Multiple(() => {
            Assert.That(Math.Abs(grown.Y), Is.EqualTo(Math.Abs(gentle.Y) * 3).Within(.002f),
                "three times the cone is three times the slope");
            Assert.That(Math.Sign(grown.Y), Is.EqualTo(Math.Sign(gentle.Y)),
                "and it still points the same way, away from the pole");
            Assert.That(Math.Abs(grown.X), Is.LessThan(.001f));
        });
    }

    [Test]
    public void APlaneTiltedEastAcrossTheCapGivesAnEastSlopeOverTheGroundDistanceItCovers() {
        // The cone says nothing about the east term, because a cone holds its height along a parallel.
        // A plane tilted in the product's own x direction does: the longitude probes are a cap pixel
        // apart in the product, and the denominator has to be the ground between them, which at 82
        // degrees is 0.995 of a pixel - the stereographic scale of the product at that latitude.
        var samples = new ushort[CapSize * CapSize];
        for (int y = 0; y < CapSize; y++)
            for (int x = 0; x < CapSize; x++)
                samples[y * CapSize + x] = (ushort)Math.Round(.02 * MapScaleKm * (x - Centre) * 2000 + 30000);
        WriteCache(tier.North, samples);
        WriteCache(tier.South, samples);
        using var terrain = Open();
        Vector2 north = terrain.Slopes(.5f, .5f - 82f / 180);
        Vector2 south = terrain.Slopes(.5f, .5f + 82f / 180);
        Assert.Multiple(() => {
            Assert.That(north.X, Is.EqualTo(.02f).Within(.001f),
                "the east slope is the tilt over the ground the probes straddle, not over a degree of longitude");
            Assert.That(south.X, Is.EqualTo(.02f).Within(.001f), "and the same in the south cap");
            // Longitude 0 leaves the pole straight along the product's own rows, so a plane that only
            // varies across columns has no north component at all.
            Assert.That(Math.Abs(north.Y), Is.LessThan(.001f), $"the plane does not slope northward (got {north.Y})");
            Assert.That(Math.Abs(south.Y), Is.LessThan(.001f), $"nor in the other cap (got {south.Y})");
        });
        // Eighty-eight degrees is still a resolvable parallel: the step the product asks for is under
        // the few degrees the sampler clamps it to, and the probes stay a cap pixel of ground apart.
        Vector2 near = terrain.Slopes(.5f, .5f - 88f / 180);
        Assert.That(near.X, Is.EqualTo(.02f).Within(.001f), $"88 degrees: still the tilt (got {near.X})");
        // At the pole itself a circle of latitude is smaller than one cap pixel, so the longitude step
        // the product would ask for runs off past the far side of the square. The step is clamped and
        // the baseline never treated as shorter than a pixel, so the east term goes quiet there rather
        // than dividing by the nothing between two longitudes.
        Vector2 atPole = terrain.Slopes(.5f, .5f - 89.99f / 180);
        Assert.Multiple(() => {
            Assert.That(float.IsNaN(atPole.X) || float.IsInfinity(atPole.X), Is.False,
                "at the pole the east term is still a number");
            Assert.That(Math.Abs(atPole.X), Is.LessThan(.02f),
                $"and it is damped where a parallel is narrower than a pixel, not amplified (got {atPole.X})");
            Assert.That(Math.Abs(atPole.Y), Is.LessThan(.001f), $"the north term at the pole (got {atPole.Y})");
        });
    }

    [Test]
    public void TheCapSlopeIsBlendedWithTheCoarseGridBeforeTheShadingClamp() {
        // The coarse side is a flat grid, so its slopes are zero everywhere and the cap's own slope is
        // the whole answer inside the band. The cone is two per cent, well inside the shading clamp.
        WriteCone(ConeCap(.02));
        using var terrain = Open();
        var heights = new float[720 * 360];
        var plain = new LunarElevation.HeightGrid(heights, 720, 360);
        var blended = new LunarElevation.HeightGrid(heights, 720, 360);
        blended.AttachPolar(terrain);
        float u = .5f + 40f / 360;
        Vector2 coarse = plain.Slopes(u, .5f - 85f / 180, 85f * MathF.PI / 180);
        Vector2 mixed = blended.Slopes(u, .5f - 85f / 180, 85f * MathF.PI / 180);
        Assert.Multiple(() => {
            Assert.That(coarse.X, Is.EqualTo(0).Within(1e-6f), "a flat coarse grid has no east slope");
            Assert.That(coarse.Y, Is.EqualTo(0).Within(1e-6f), "a flat coarse grid has no north slope");
            Assert.That(mixed.X, Is.EqualTo(0).Within(.001f));
            Assert.That(mixed.Y, Is.EqualTo(-.0201f).Within(.001f),
                "at 85 degrees the cap's slope is the answer, not the flat coarse grid's zero");
            Assert.That(Math.Abs(mixed.Y), Is.LessThan(.75f), "and it never reaches the shading clamp");
            Vector2 outside = blended.Slopes(u, .5f - 40f / 180, 40f * MathF.PI / 180);
            Assert.That(outside, Is.EqualTo(coarse), "outside the band the slopes are the coarse grid's, untouched");
        });
    }

    [Test]
    public void TheCapCachesStayUsableWhenSeveralRendersSampleThemAtOnce() {
        // LunarRasterCache.Reader holds one ZIP archive and one mutable tile LRU, so it is not safe on
        // its own, while LunarElevation.Current is shared by every render the atlas and the planner put
        // on a worker thread. Each thread has to get the heights the same reads give one after another.
        var floor = new ushort[CapSize * CapSize];
        for (int y = 0; y < CapSize; y++)
            for (int x = 0; x < CapSize; x++)
                floor[y * CapSize + x] = HalfMetres(.001 * (x + y));
        WriteCache(tier.North, floor);
        WriteCache(tier.South, floor);
        using var terrain = Open();
        const int perThread = 400;
        float At(int i) => terrain.SampleKm(.5f + (float)(i * 7 % 360) / 360, .5f - (75f + i % 15) / 180);
        var expected = new float[perThread];
        for (int i = 0; i < perThread; i++) expected[i] = At(i);
        var threads = new Task<float[]>[4];
        using var start = new ManualResetEventSlim();
        for (int t = 0; t < threads.Length; t++)
            threads[t] = Task.Run(() => {
                start.Wait();
                var read = new float[perThread];
                for (int i = 0; i < perThread; i++) read[i] = At(i);
                return read;
            });
        start.Set();
        Task.WaitAll(threads);
        int differing = 0;
        foreach (var thread in threads) {
            float[] read = thread.Result;
            for (int i = 0; i < perThread; i++) if (read[i] != expected[i]) differing++;
        }
        Assert.Multiple(() => {
            Assert.That(differing, Is.Zero,
                $"{threads.Length} threads by {perThread} samples of a shared cap, readings that differ from the same readings in series: {differing}");
            Assert.That(expected[200], Is.GreaterThan(9f).And.LessThan(13f),
                "the samples are real heights, not zeros nobody compared");
        });
    }

    [TestCase("polar-120", false, TestName = "OnlyOneCapOfTheSelectedTierIsOnDisk")]
    [TestCase("polar-120", true, TestName = "BothCapsOfTheSelectedTierAreCorrupt")]
    [TestCase("polar-60", true, TestName = "TheSelectedTierIsAValidCacheOfTheWrongShape")]
    [NonParallelizable]
    public void ABrokenTierLeavesTheSharedGridOnTheCoarseMap(string key, bool writeBoth) {
        var previous = LunarAtlasAssets.FolderPath;
        var broken = Path.Combine(folder, "broken-atlas");
        Directory.CreateDirectory(broken);
        LunarAtlasAssets.FolderPath = broken;
        try {
            var installed = Array.Find(LunarAtlasAssets.PolarTiers, option => option.Key == key);
            Assert.That(installed, Is.Not.Null);
            // The same selection file the polar menu writes through LunarAtlasAssets.SelectPolar, here
            // written directly so the test can name a tier whose caches it has broken on purpose.
            File.WriteAllText(Path.Combine(broken, "polar-selected.txt"), installed.Key);
            var north = Path.Combine(broken, installed.North.Cache);
            var south = Path.Combine(broken, installed.South.Cache);
            if (writeBoth) {
                if (key == "polar-60") {
                    // A cache that is a real cache of the wrong product: it opens, and then every tile
                    // the cap's own published size asks for is missing from it.
                    var small = new ushort[64 * 64];
                    Fill(small, HalfMetres(1));
                    WriteCacheAt(north, small, 64, 64);
                    WriteCacheAt(south, small, 64, 64);
                } else {
                    File.WriteAllText(north, "this is not a lunar cache");
                    File.WriteAllText(south, "this is not a lunar cache");
                }
            } else {
                File.WriteAllText(north, "this is not a lunar cache");
            }

            LunarElevation.Invalidate();
            var coarse = LunarElevation.Current;
            Assert.That(coarse.SampleKm(.31f, .47f), Is.Zero, "without valid elevation data, terrain falls back to a smooth sphere");
            float[] before = Probe(coarse);

            var selected = LunarAtlasAssets.SelectedPolar();
            if (writeBoth) {
                Assert.That(selected, Is.SameAs(installed),
                    "a tier whose files are both there is the tier the render will be asked to use");
            } else {
                Assert.That(selected, Is.Null, "a tier counts as installed only when both caps are on disk");
            }
            Assert.That(LunarPolarTerrain.TryOpen(selected), Is.Null,
                "an unusable tier is no polar terrain at all, and it is logged rather than thrown");

            LunarElevation.Invalidate();
            float[] now = Probe(LunarElevation.Current);
            Assert.Multiple(() => {
                Assert.That(now, Is.EqualTo(before),
                    "the shared grid reads exactly as it did with no polar terrain in the folder");
                Assert.That(File.Exists(north), Is.True, "a bad cache stays where it is for the observer to see");
                Assert.That(File.Exists(south), Is.EqualTo(writeBoth), "and so does the other half of the pair");
            });
        } finally {
            LunarAtlasAssets.FolderPath = previous;
            LunarElevation.Invalidate();
        }
    }

    [Test]
    public void DroppingThePolarTerrainClosesBothCapCaches() {
        // The caches stay open for the life of the grid, which is why dropping it has to close them:
        // until it does, the converter cannot rewrite either file and a re-install would fail.
        var floor = new ushort[CapSize * CapSize];
        Fill(floor, HalfMetres(2));
        WriteCache(tier.North, floor);
        WriteCache(tier.South, floor);
        var grid = new LunarElevation.HeightGrid(new float[8], 4, 2);
        grid.AttachPolar(Open());
        Assert.Multiple(() => {
            Assert.That(grid.SampleKm(.5f, .5f - 85f / 180), Is.EqualTo(DatumShiftKm + 2).Within(.001f),
                "the cap is the height the grid reports at 85 degrees, over a four cell coarse grid");
            Assert.That(CanRewrite(tier.North.Path), Is.False, "its cache is open while the grid holds it");
        });
        grid.DetachPolar();
        Assert.Multiple(() => {
            Assert.That(grid.SampleKm(.5f, .5f - 85f / 180), Is.EqualTo(0f).Within(1e-6f),
                "once it is dropped the grid is the coarse map again, to the sample");
            Assert.That(CanRewrite(tier.North.Path), Is.True, "the north handle is closed, so the file can be replaced");
            Assert.That(CanRewrite(tier.South.Path), Is.True, "and the south one too");
        });
    }

    /// <summary>Heights across the whole map, both poles included, for a sample by sample comparison.</summary>
    private static float[] Probe(LunarElevation.HeightGrid grid) {
        var values = new float[96];
        for (int i = 0; i < 32; i++) {
            float latitude = -89.5f + i * 5.6f;
            for (int j = 0; j < 3; j++) {
                float u = .5f + (j * 11 + i * 7) / 96f;
                values[i * 3 + j] = j == 2
                    ? grid.SampleKm(u, .5f - latitude / 180, ReliefKernel.Cubic)
                    : grid.SampleKm(u, .5f - latitude / 180);
            }
        }
        return values;
    }

    private static bool CanRewrite(string path) {
        try {
            using var rewrite = File.Create(path);
            return true;
        } catch (IOException) {
            return false;
        }
    }

    /// <summary>A cone over the cache datum, rising the given kilometres per kilometre from the pole.</summary>
    private static ushort[] ConeCap(double slopePerKm) {
        var samples = new ushort[CapSize * CapSize];
        for (int y = 0; y < CapSize; y++)
            for (int x = 0; x < CapSize; x++) {
                double dx = x + .5 - Centre, dy = y + .5 - Centre;
                double kilometres = MapScaleKm * Math.Sqrt(dx * dx + dy * dy);
                samples[y * CapSize + x] = (ushort)Math.Round(kilometres * slopePerKm * 2000);
            }
        return samples;
    }

    private void WriteCone(ushort[] samples) {
        WriteCache(tier.North, samples);
        WriteCache(tier.South, samples);
    }

    /// <summary>
    /// The deep-zoom path carries the caps too. A detail grid is built beside a finer tile cache for every
    /// zoomed render, so if only the overview grid had caps the poles would stay soft exactly where the
    /// zoom is deepest, which is where a 120 m product is supposed to pay. The detail cache here is flat at
    /// 3 km and the caps sit at 12 km above their own reference radius, so each reading says which of the
    /// two grids it came from.
    /// </summary>
    [Test]
    public void ADeepZoomGridSamplesTheCapsAsWellAsItsOwnTiles() {
        var cap = new ushort[CapSize * CapSize];
        Fill(cap, HalfMetres(12));
        WriteCache(tier.North, cap);
        WriteCache(tier.South, cap);
        var detailPath = Path.Combine(folder, "detail-64.tiles");
        var flat = new ushort[256 * 128];
        Fill(flat, HalfMetres(3 - DatumShiftKm)); // Three kilometres over the cache datum.
        WriteCacheAt(detailPath, flat, 256, 128);
        using var tiles = new LunarRasterCache.Reader(detailPath, 256, 128, true);
        using var caps = Open();
        var grid = LunarElevation.DetailGrid(tiles, caps);
        Assert.Multiple(() => {
            Assert.That(grid.SampleKm(.5f + 40 / 360f, .5f - 88 / 180f),
                Is.EqualTo(12 + DatumShiftKm).Within(.01f), "the north side of a deep zoom reads the cap");
            Assert.That(grid.SampleKm(.5f - 60 / 360f, .5f + 88 / 180f),
                Is.EqualTo(12 + DatumShiftKm).Within(.01f), "and so does the south cap");
            Assert.That(grid.SampleKm(.5f + 40 / 360f, .5f - 30 / 180f),
                Is.EqualTo(3).Within(.01f), "away from the caps the detail cache is used as it always was");
        });
    }

    /// <summary>
    /// Hillshades the same polar crop twice, once with the published 120 m caps installed and once with the
    /// selection off, and writes both PNGs. This is the evidence that the download buys something visible:
    /// both passes sample the same coarse base grid, so any difference in the pictures is the caps. The
    /// slopes are the shading pass's own readings, so the printed statistics say how much relief the lighting
    /// can actually see rather than how much relief a number of pixels implies.
    /// </summary>
    [Test, Explicit("Needs the 120 m caps in UNPHASED_NASA_FIXTURES and UNPHASED_PRINT_PREVIEW_DIR; writes two hillshaded polar crops.")]
    public void RenderPolarHillshadeWithAndWithoutTheCaps() {
        var fixtures = Environment.GetEnvironmentVariable("UNPHASED_NASA_FIXTURES");
        var output = Environment.GetEnvironmentVariable("UNPHASED_PRINT_PREVIEW_DIR");
        Assert.That(fixtures, Is.Not.Null.And.Not.Empty, "point UNPHASED_NASA_FIXTURES at the LOLA polar caps");
        Assert.That(output, Is.Not.Null.And.Not.Empty, "point UNPHASED_PRINT_PREVIEW_DIR at the print preview folder");
        Directory.CreateDirectory(output);
        var scratch = Path.Combine(TestContext.CurrentContext.WorkDirectory, "polar-render",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        var previousFolder = LunarAtlasAssets.FolderPath;
        LunarAtlasAssets.FolderPath = scratch;
        try {
            foreach (var asset in new[] { LunarAtlasAssets.PolarNorth120, LunarAtlasAssets.PolarSouth120 })
                using (var source = File.OpenRead(Path.Combine(fixtures, asset.File)))
                    LunarAtlasAssets.ConvertNasa(source, asset.Path, asset, CancellationToken.None);
            foreach (var (label, selection) in new[] {
                ("off", (LunarAtlasAssets.PolarTier)null), ("on", LunarAtlasAssets.PolarTiers[0])
            }) {
                LunarAtlasAssets.SelectPolar(selection);
                LunarElevation.Invalidate();
                var grid = LunarElevation.Current;
                Hillshade(grid, label, Path.Combine(output, $"polar-hillshade-{label}.png"));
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

    // 72 to 90 degrees north, 0 to 60 east: the crop straddles the 75 degree boundary and the blend band
    // above it, so the picture shows coarse grid, ramp and cap in one frame and a seam would show up in it.
    // Light from the east at ten degrees above the horizon, which is how grazing polar sunlight reads relief.
    private const int CropWidth = 720, CropHeight = 540;
    private const double SouthLatitude = 72, NorthLatitude = 90, WestLongitude = 0, EastLongitude = 60;

    private static void Hillshade(LunarElevation.HeightGrid grid, string label, string path) {
        var bytes = new byte[CropWidth * CropHeight];
        var magnitudes = new float[CropWidth * CropHeight];
        var light = new Vector3(0.985f, 0f, 0.174f); // East, ten degrees up.
        for (int y = 0; y < CropHeight; y++) {
            double latitude = NorthLatitude - (NorthLatitude - SouthLatitude) * y / (CropHeight - 1);
            float v = (float)(.5 - latitude / 180);
            for (int x = 0; x < CropWidth; x++) {
                double longitude = WestLongitude + (EastLongitude - WestLongitude) * x / (CropWidth - 1);
                float u = (float)(.5 + longitude / 360);
                var slope = grid.Slopes(u, v, (float)(latitude * Math.PI / 180));
                magnitudes[y * CropWidth + x] = MathF.Sqrt(slope.X * slope.X + slope.Y * slope.Y);
                var normal = Vector3.Normalize(new Vector3(-slope.X, -slope.Y, 1));
                float lit = MathF.Max(0, Vector3.Dot(normal, light));
                bytes[y * CropWidth + x] = (byte)Math.Round(255 * MathF.Min(1, .15f + lit));
            }
        }
        var bitmap = new WriteableBitmap(CropWidth, CropHeight, 96, 96, PixelFormats.Gray8, null);
        bitmap.WritePixels(new System.Windows.Int32Rect(0, 0, CropWidth, CropHeight), bytes, CropWidth, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);
        var sorted = (float[])magnitudes.Clone();
        Array.Sort(sorted);
        TestContext.WriteLine($"{label}: grid {grid.Width} x {grid.Height}, mean slope "
            + $"{magnitudes.Average():F4}, median {sorted[sorted.Length / 2]:F4}, 95th percentile "
            + $"{sorted[(int)(sorted.Length * .95)]:F4}, pixels steeper than 0.05 "
            + $"{100 * magnitudes.Count(slope => slope > .05f) / magnitudes.Length:F1} percent");
        // Per band of latitude, because a seam in the blend would show up here as a step between two
        // neighbouring bands rather than in the average over the whole crop.
        var rowMeans = new float[CropHeight];
        for (int y = 0; y < CropHeight; y++)
            rowMeans[y] = Enumerable.Range(y * CropWidth, CropWidth).Average(pixel => magnitudes[pixel]);
        TestContext.WriteLine(string.Join(", ", new[] { (72, 74), (74, 76), (76, 78), (78, 80), (80, 84), (84, 90) }
            .Select(band => {
                int first = (int)Math.Ceiling((NorthLatitude - band.Item2) * (CropHeight - 1)
                    / (NorthLatitude - SouthLatitude));
                int last = (int)Math.Floor((NorthLatitude - band.Item1) * (CropHeight - 1)
                    / (NorthLatitude - SouthLatitude));
                return $"{band.Item1} to {band.Item2} deg {rowMeans.Skip(first).Take(last - first + 1).Average():F4}";
            })));
    }

    /// <summary>
    /// The same small polar crop three times - caps off, 120 m caps, 60 m caps - sampled on a grid of equal
    /// ground steps rather than equal degrees, because a lat/lon grid is what the overview is: a full disc
    /// puts only a narrow band of pixels past 79 degrees and each of them spans kilometres of ground, which
    /// is why comparing tiers there shows nothing at all. This crop is 300 km across at 300 m per step, so
    /// the cap pixel size is at the sampling scale and the tiers are allowed to differ.
    /// </summary>
    [Test, Explicit("Needs the 120 m and 60 m caps in UNPHASED_NASA_FIXTURES and UNPHASED_PRINT_PREVIEW_DIR; writes one 300 km polar crop for each tier.")]
    public void RenderPolarCropAtCapResolutionForEveryTier() {
        var fixtures = Environment.GetEnvironmentVariable("UNPHASED_NASA_FIXTURES");
        var output = Environment.GetEnvironmentVariable("UNPHASED_PRINT_PREVIEW_DIR");
        Assert.That(fixtures, Is.Not.Null.And.Not.Empty, "point UNPHASED_NASA_FIXTURES at the LOLA polar caps");
        Assert.That(output, Is.Not.Null.And.Not.Empty, "point UNPHASED_PRINT_PREVIEW_DIR at the print preview folder");
        Directory.CreateDirectory(output);
        var scratch = Path.Combine(TestContext.CurrentContext.WorkDirectory, "polar-zoom",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        var previousFolder = LunarAtlasAssets.FolderPath;
        LunarAtlasAssets.FolderPath = scratch;
        try {
            foreach (var tier in LunarAtlasAssets.PolarTiers)
                foreach (var asset in new[] { tier.North, tier.South })
                    using (var source = File.OpenRead(Path.Combine(fixtures, asset.File)))
                        LunarAtlasAssets.ConvertNasa(source, asset.Path, asset, CancellationToken.None);
            foreach (var (label, selection) in new[] {
                ("off", (LunarAtlasAssets.PolarTier)null),
                ("120m", LunarAtlasAssets.PolarTiers[0]),
                ("60m", LunarAtlasAssets.PolarTiers[1])
            }) {
                LunarAtlasAssets.SelectPolar(selection);
                LunarElevation.Invalidate();
                var (bytes, magnitudes) = ShadeAroundPole(LunarElevation.Current);
                WritePng(Path.Combine(output, $"polar-300km-{label}.png"), bytes);
                var sorted = (float[])magnitudes.Clone();
                Array.Sort(sorted);
                TestContext.WriteLine($"{label}: mean slope {magnitudes.Average():F4}, median "
                    + $"{sorted[sorted.Length / 2]:F4}, 95th percentile {sorted[(int)(sorted.Length * .95)]:F4}, "
                    + $"pixels steeper than 0.05 {100 * magnitudes.Count(value => value > .05f) / magnitudes.Length:F1} percent");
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

    private const double ViewAcrossKm = 300;
    private const int ViewPixels = 1000;

    /// <summary>
    /// Hillshades a square centred on the north pole whose steps are all the same distance over the ground,
    /// inverted through the same polar-stereographic relation the caps are stored in, and returns the slopes
    /// it shaded. This is the sampling a zoomed Atlas view has - a pixel per step on the ground - rather than
    /// a degree grid that converges at the pole, so the picture and the statistics describe one thing.
    /// Light from the east at ten degrees up, as in the wider crop above.
    /// </summary>
    private static (byte[] Bytes, float[] Magnitudes) ShadeAroundPole(LunarElevation.HeightGrid grid) {
        double kmPerPixel = ViewAcrossKm / ViewPixels;
        var bytes = new byte[ViewPixels * ViewPixels];
        var magnitudes = new float[ViewPixels * ViewPixels];
        var light = new Vector3(0.985f, 0f, 0.174f);
        for (int y = 0; y < ViewPixels; y++) {
            double dy = (y + .5 - ViewPixels / 2.0) * kmPerPixel;
            for (int x = 0; x < ViewPixels; x++) {
                double dx = (x + .5 - ViewPixels / 2.0) * kmPerPixel;
                double rho = Math.Sqrt(dx * dx + dy * dy);
                double latitude = 90 - 2 * Math.Atan(rho / (2 * LunarAtlasGeometry.RadiusKm)) / Math.PI * 180;
                double longitude = Math.Atan2(dx, dy) / Math.PI * 180;
                float u = (float)(.5 + longitude / 360), v = (float)(.5 - latitude / 180);
                var slope = grid.Slopes(u, v, (float)(latitude * Math.PI / 180));
                magnitudes[y * ViewPixels + x] = MathF.Sqrt(slope.X * slope.X + slope.Y * slope.Y);
                var normal = Vector3.Normalize(new Vector3(-slope.X, -slope.Y, 1));
                bytes[y * ViewPixels + x] = (byte)Math.Round(255 * MathF.Min(1,
                    .15f + MathF.Max(0, Vector3.Dot(normal, light))));
            }
        }
        return (bytes, magnitudes);
    }

    private static void WritePng(string path, byte[] bytes) {
        var bitmap = new WriteableBitmap(ViewPixels, ViewPixels, 96, 96, PixelFormats.Gray8, null);
        bitmap.WritePixels(new System.Windows.Int32Rect(0, 0, ViewPixels, ViewPixels), bytes, ViewPixels, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);
    }

    private LunarPolarTerrain Open() {
        var terrain = LunarPolarTerrain.TryOpen(tier);
        Assert.That(terrain, Is.Not.Null, "the fixture caps this test just wrote have to open");
        return terrain;
    }

    private static string Label(bool north) => north ? "north cap" : "south cap";

    /// <summary>Half-metres over the cache datum for a height above the products' own reference radius.</summary>
    private static ushort HalfMetres(double kilometresAboveReferenceRadius) =>
        (ushort)Math.Round((kilometresAboveReferenceRadius + DatumShiftKm) * 2000);

    private void WriteCache(LunarAtlasAssets.NasaAsset asset, ushort[] halfMetres) =>
        WriteCacheAt(asset.Path, halfMetres, CapSize, CapSize);

    private static void WriteCacheAt(string path, ushort[] halfMetres, int width, int height) {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        LunarRasterCache.Convert(width, height, path, true, CancellationToken.None, (y, rows, band) => {
            for (int r = 0; r < rows; r++)
                for (int x = 0; x < width; x++) {
                    ushort value = halfMetres[(y + r) * width + x];
                    band[(r * width + x) * 2] = (byte)value;
                    band[(r * width + x) * 2 + 1] = (byte)(value >> 8);
                }
        });
    }

    private static void Fill(ushort[] samples, ushort value) {
        for (int i = 0; i < samples.Length; i++) samples[i] = value;
    }

    private static void Fill(float[] values, float value) {
        for (int i = 0; i < values.Length; i++) values[i] = value;
    }
}
