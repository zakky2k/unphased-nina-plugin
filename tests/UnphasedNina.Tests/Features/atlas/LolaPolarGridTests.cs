// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.atlas;

/// <summary>
/// Readers for the bare LOLA polar-stereographic elevation grids. Fixtures from NASA arrive in a
/// later change, so every case here builds its own product in memory: the byte layout, the datum
/// shift and the projection are all arithmetic, and arithmetic fails on assumptions rather than on
/// files.
/// </summary>
public class LolaPolarGridTests {
    // The published 240 m north cap: 3812 samples, 0.240 km each, |latitude| 75 to 90.
    private const int PublishedSize = 3812;
    private const double PublishedScaleKm = 0.240;
    private const int PublishedDatumHalfMetres = 20000; // Ten kilometres of cache offset in half-metres.

    private static readonly PolarCap PublishedNorth =
        new(PublishedSize, PublishedScaleKm, 75, true);
    private static readonly PolarCap PublishedSouth =
        new(PublishedSize, PublishedScaleKm, 75, false);

    [Test]
    public void RawBandCopiesWholeRowsFromAnywhereInTheGrid() {
        const int size = 8;
        using var source = Grid(size, (x, y) => (short)(y * size + x));
        var grid = new LolaPolarGrid(source, size);
        var band = new byte[3 * size * 2];
        grid.ReadRawBand(2, 3, band, CancellationToken.None);
        var expected = new byte[3 * size * 2];
        for (int i = 0; i < 3 * size; i++) {
            short dn = (short)((i / size + 2) * size + i % size);
            expected[2 * i] = (byte)dn;
            expected[2 * i + 1] = (byte)(dn >> 8);
        }
        Assert.That(band, Is.EqualTo(expected),
            "a band starting mid-grid is the whole rows it asked for, little-endian, nothing skipped");
        var last = new byte[size * 2];
        grid.ReadRawBand(size - 1, 1, last, CancellationToken.None);
        var bottom = new byte[size * 2];
        for (int x = 0; x < size; x++) {
            short dn = (short)((size - 1) * size + x);
            bottom[2 * x] = (byte)dn;
            bottom[2 * x + 1] = (byte)(dn >> 8);
        }
        Assert.That(last, Is.EqualTo(bottom),
            "the final band ends on the last row of the product, so a one-row band reaches it");
    }

    [Test]
    public void RawBandStopsAtTheCancellationToken() {
        const int size = 8;
        using var source = Grid(size, (x, y) => (short)(y * size + x));
        var grid = new LolaPolarGrid(source, size);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.That(() => grid.ReadRawBand(0, 4, new byte[4 * size * 2], cancelled.Token),
            Throws.InstanceOf<OperationCanceledException>(),
            "the cache converter hands the token in per band, so a cancelled conversion stops at once");
    }

    [Test]
    public void CacheBandShiftsEverySampleOntoTheCacheDatum() {
        const int size = 4;
        // The product's samples are signed int16, so 32767 is the highest DN one can hold; the
        // published south label's own DERIVED_MINIMUM and DERIVED_MAXIMUM are -15526 and 14050,
        // inside a signed sample either way they are read.
        int[] stored = [-20000, 0, 32767, -1, -19999, 1, 30000, 32766, 2, 3, 4, 5, 6, 7, 8, 9];
        using var source = Grid(size, (x, y) => (short)stored[y * size + x]);
        var grid = new LolaPolarGrid(source, size);
        var band = new byte[size * size * 2];
        grid.ReadCacheBand(0, size, band, PublishedDatumHalfMetres, CancellationToken.None);
        ushort[] cache = CacheSamples(band);
        Assert.Multiple(() => {
            Assert.That(cache[0], Is.Zero, "the deepest real polar sample sits exactly on the cache datum");
            Assert.That(cache[1], Is.EqualTo(20000),
                "DN zero is the 1737400 m reference radius, ten kilometres of half-metres above the 1727400 m cache datum");
            Assert.That(cache[2], Is.EqualTo(52767), "the largest DN a signed product holds stays inside unsigned half-metres");
            Assert.That(cache[3], Is.EqualTo(19999));
            Assert.That(cache[4], Is.EqualTo(1), "one half-metre above the datum stays one half-metre above it");
            Assert.That(cache[5], Is.EqualTo(20001));
            Assert.That(cache[6], Is.EqualTo(50000));
        });
    }

    [Test]
    public void CacheBandRefusesASampleThatFallsOffTheCacheDatum() {
        const int size = 2;
        using var source = Grid(size, (x, y) => (short)(x + y == 0 ? -20001 : 0));
        var grid = new LolaPolarGrid(source, size);
        var band = new byte[size * size * 2];
        Exception error = null;
        try {
            grid.ReadCacheBand(0, size, band, PublishedDatumHalfMetres, CancellationToken.None);
        } catch (InvalidDataException caught) {
            error = caught;
        }
        Assert.That(error, Is.Not.Null,
            "a sample one half-metre under the datum would wrap to 65535, a summit instead of a pit");
        Assert.That(error.Message, Does.Contain("-20001"), "the message names the offending sample");
        // The top of the range only bites for another datum, which is why it is a parameter: a product
        // measured against a reference 35 km below the cache's own would push DN zero past unsigned 16-bit.
        Assert.That(() => grid.ReadCacheBand(0, size, band, 70000, CancellationToken.None),
            Throws.InstanceOf<InvalidDataException>(), "the upper end is checked as well as the lower");
    }

    [Test]
    public void ASourceThatIsNotExactlyASquareOfSamplesIsRefused() {
        Assert.Multiple(() => {
            Assert.That(() => new LolaPolarGrid(new MemoryStream(new byte[7 * 8 * 2]), 8),
                Throws.InstanceOf<InvalidDataException>(),
                "one missing row is a truncated download, and it shifts every later row by a row");
            Assert.That(() => new LolaPolarGrid(new MemoryStream(new byte[8 * 8 * 2 + 2]), 8),
                Throws.InstanceOf<InvalidDataException>(), "trailing bytes are not part of the product either");
            Assert.That(() => new LolaPolarGrid(new MemoryStream(), 0),
                Throws.InstanceOf<InvalidDataException>(), "a label with no size is not a grid");
        });
    }

    [Test]
    public void SampleAtAndReadRowAgreeOnSignedSamples() {
        const int size = 4;
        int[] stored = [1, -1, 0, -9000, 30000, -30000, 12345, -12345, 7, 8, 9, 10, 11, 12, 13, 14];
        using var source = Grid(size, (x, y) => (short)stored[y * size + x]);
        var grid = new LolaPolarGrid(source, size);
        var row = new short[size];
        grid.ReadRow(1, row);
        Assert.Multiple(() => {
            // High and low bytes differ everywhere, so a byte-order slip cannot hide in the pattern.
            Assert.That(row, Is.EqualTo(new short[] { 30000, -30000, 12345, -12345 }));
            Assert.That(grid.SampleAt(1, 0), Is.EqualTo(-1), "a signed sample near the wrap reads back signed");
            Assert.That(grid.SampleAt(3, 1), Is.EqualTo(-12345));
            Assert.That(grid.SampleAt(size - 1, size - 1), Is.EqualTo(14));
            Assert.That(() => grid.SampleAt(size, 0), Throws.InstanceOf<ArgumentOutOfRangeException>(),
                "one past the cap is a bug in the caller, not a sample of the neighbouring row");
        });
    }

    [Test]
    public void ThePoleSitsAtTheCentreOfTheSquare() {
        Assert.Multiple(() => {
            foreach (double longitude in new[] { 0.0, 37.0, 90.0, 180.0, 250.0, 359.0 }) {
                var (x, y) = PublishedNorth.Pixel(90, longitude);
                Assert.That(x, Is.EqualTo(PublishedNorth.Centre).Within(.6),
                    $"longitude {longitude}: the pole is the centre, within the half-pixel the label itself carries");
                Assert.That(y, Is.EqualTo(PublishedNorth.Centre).Within(.6), $"longitude {longitude}");
            }
        });
    }

    [TestCase(7624, 0.120, 3811.5)]
    [TestCase(3812, 0.240, 1905.5)]
    [TestCase(15248, 0.060, 7623.5)]
    public void ThePoleIsTheSampleUnderTheLabelProjectionOffset(int size, double mapScaleKm, double offset) {
        // LINE_PROJECTION_OFFSET and SAMPLE_PROJECTION_OFFSET in the published labels, measured from
        // SAMPLE_FIRST_PIXEL 1 in a product registered to pixels rather than to their corners.
        var cap = new PolarCap(size, mapScaleKm, 75, true);
        var (x, y) = cap.Pixel(90, 0);
        Assert.Multiple(() => {
            Assert.That(cap.Centre, Is.EqualTo(offset).Within(1e-9), $"size {size}");
            Assert.That(PolarCap.Index(x), Is.EqualTo(size / 2 - 1),
                $"size {size}: the pole is the middle of one sample, not the corner where four meet");
            Assert.That(PolarCap.Index(y), Is.EqualTo(size / 2 - 1), $"size {size}");
            // The 75 degree parallel's stereographic radius in this product's own pixels, from the
            // label's radius rather than the code's, so a wrong centre would show up as an overshoot.
            double radius = 2 * 1737.4 * Math.Tan(7.5 * Math.PI / 180) / mapScaleKm;
            Assert.That(Math.Abs(radius - offset), Is.LessThan(1.5),
                $"size {size}: the 75 degree parallel stands within 1.5 px of the square's edge, the label's offsets being half-pixel quantities");
        });
    }

    [Test]
    public void TheCapBoundaryMeetsTheEdgeOfTheSquareOnItsOwnSide() {
        // Which edge each longitude meets is the orientation question, and it was answered by measurement
        // rather than by the labels: compared against the plugin's own global elevation grid, longitude 0
        // of a north cap runs to the bottom edge of the square and longitude 180 to the top.
        (double Longitude, string Side)[] edges = [(0, "bottom"), (90, "right"), (180, "top"), (270, "left")];
        Assert.Multiple(() => {
            foreach (var (longitude, side) in edges) {
                var (x, y) = PublishedNorth.Pixel(75, longitude);
                double distance = Math.Min(Math.Min(x, PublishedSize - x), Math.Min(y, PublishedSize - y));
                // 1905.5 px from the label's projection offset to the near edge, 1906.1 px of
                // stereographic radius at 75 degrees: the parallel meets the square at the edge, and
                // only the label's half-pixel registration says which side of it.
                Assert.That(distance, Is.LessThan(1.5),
                    $"longitude {longitude} at the {side} edge is within 1.5 px of it, the label offsets being half-pixel quantities");
                bool vertical = side == "top" || side == "bottom";
                double along = (vertical ? y - PublishedNorth.Centre : x - PublishedNorth.Centre)
                    * (side == "top" || side == "left" ? -1 : 1);
                double across = vertical ? x - PublishedNorth.Centre : y - PublishedNorth.Centre;
                Assert.Multiple(() => {
                    Assert.That(along, Is.GreaterThan(0),
                        $"longitude {longitude} runs outward from the centre towards the {side} edge");
                    Assert.That(Math.Abs(across), Is.LessThan(.01),
                        $"longitude {longitude} leaves the centre along one axis only, so the cap is not rotated");
                });
            }
        });
    }

    [Test]
    public void TheTwoCapsDifferOnlyByTheMirrorTheGridDocuments() {
        // The labels give CENTER_LONGITUDE 0 and MAP_PROJECTION_ROTATION 0 for both caps, which does
        // not say which way round the south product is; a global grid settles that in a later change.
        // What can be pinned now is that the two caps differ by exactly the one transform Pixel
        // carries, so that single sign is the only thing the measurement will ask anyone to flip.
        Assert.Multiple(() => {
            foreach (double latitude in new[] { 90.0, 86.25, 75.0 })
                foreach (double longitude in new[] { 0.0, 37.0, 123.0, 250.0 }) {
                    var (northX, northY) = PublishedNorth.Pixel(latitude, longitude);
                    var (southX, southY) = PublishedSouth.Pixel(-latitude, longitude);
                    Assert.That(southX, Is.EqualTo(northX).Within(1e-9),
                        $"latitude {latitude} longitude {longitude}: one column for longitude 0 in both caps");
                    Assert.That(southY + northY, Is.EqualTo(2 * PublishedNorth.Centre).Within(1e-9),
                        $"latitude {latitude} longitude {longitude}: mirror images about the pole's row");
                }
            var (x, y) = PublishedSouth.Pixel(-75, 0);
            Assert.That(PublishedSouth.LatitudeAt(x, y), Is.EqualTo(-75).Within(.01),
                "the south lookup stays in the south product instead of a flipped north one");
        });
    }

    [Test]
    public void PixelAndLatitudeAreInversesToAHundredthOfADegree() {
        Assert.Multiple(() => {
            foreach (var cap in new[] { PublishedNorth, PublishedSouth }) {
                foreach (double latitude in new[] { 90, 89.5, 86, 80, 75 })
                    foreach (double longitude in new[] { 0, 37, 123, 250 }) {
                        var (x, y) = cap.Pixel(cap.North ? latitude : -latitude, longitude);
                        Assert.That(cap.LatitudeAt(x, y), Is.EqualTo(cap.North ? latitude : -latitude).Within(.01),
                            $"{cap.Size} at {latitude}, {longitude}: a round trip keeps its latitude, the tolerances being the label's half-pixel offsets");
                    }
                // The single-argument form is the vertical column through the centre.
                var (centreColumnX, centreColumnY) = cap.Pixel(cap.North ? 80 : -80, 0);
                Assert.That(centreColumnX, Is.EqualTo(cap.Centre).Within(1e-9));
                Assert.That(cap.LatitudeAt(centreColumnY), Is.EqualTo(cap.North ? 80 : -80).Within(.01));
            }
        });
    }

    [Test]
    public void ACapCoversExactlyItsOwnBandOfLatitude() {
        Assert.Multiple(() => {
            Assert.That(PublishedNorth.Covers(90), Is.True);
            Assert.That(PublishedNorth.Covers(75), Is.True, "the label's boundary parallel belongs to the product");
            Assert.That(PublishedNorth.Covers(74.99), Is.False, "one hundredth below it belongs to the global map");
            Assert.That(PublishedSouth.Covers(-75), Is.True);
            Assert.That(PublishedSouth.Covers(-74.9), Is.False);
            Assert.That(PublishedSouth.Covers(30), Is.False, "a south cap never claims a north latitude");
        });
    }

    [Test]
    public void ASyntheticCraterReadsBackAtItsOwnCoordinates() {
        // The published geometry, but a crater of our own: zeros are DN zero, the label's reference
        // radius, so one sample tells us where the projection actually puts a stated position.
        short crater = -8000; // Four kilometres deep in the product's own half-metres.
        var bytes = new byte[PublishedSize * PublishedSize * 2];
        var (x, y) = PublishedNorth.Pixel(81.5, 250);
        int column = PolarCap.Index(x), row = PolarCap.Index(y);
        Assert.That(column, Is.InRange(2, PublishedSize - 3));
        Assert.That(row, Is.InRange(2, PublishedSize - 3));
        int at = (row * PublishedSize + column) * 2;
        bytes[at] = (byte)crater;
        bytes[at + 1] = (byte)(crater >> 8);
        using var source = new MemoryStream(bytes, false);
        var grid = new LolaPolarGrid(source, PublishedSize);
        Assert.Multiple(() => {
            Assert.That(grid.SampleAt(column, row), Is.EqualTo(crater),
                "the projected pixel of 81.5 N 250 E holds the crater: a wrong sign or a half-pixel shift lands on a zero");
            Assert.That(grid.SampleAt(column + 1, row), Is.Zero);
            Assert.That(grid.SampleAt(column, row + 1), Is.Zero);
            Assert.That(grid.SampleAt(column - 1, row), Is.Zero);
            Assert.That(grid.SampleAt(column, row - 1), Is.Zero);
        });
        var band = new byte[3 * PublishedSize * 2];
        grid.ReadRawBand(row - 1, 3, band, CancellationToken.None);
        Assert.That(band[at - (row - 1) * PublishedSize * 2], Is.EqualTo(bytes[at]),
            "the band a tile would carry holds the crater at the same column");
        var cache = new byte[3 * PublishedSize * 2];
        grid.ReadCacheBand(row - 1, 3, cache, PublishedDatumHalfMetres, CancellationToken.None);
        int offset = at - (row - 1) * PublishedSize * 2;
        Assert.That(cache[offset] | cache[offset + 1] << 8, Is.EqualTo(12000),
            "a 4 km pit is 12000 half-metres over the cache datum, the value the installed caches hold");
    }

    /// <summary>A bare binary product in memory, exactly size * size signed int16 samples.</summary>
    private static MemoryStream Grid(int size, Func<int, int, short> sample) {
        var bytes = new byte[size * size * 2];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++) {
                short dn = sample(x, y);
                bytes[(y * size + x) * 2] = (byte)dn;
                bytes[(y * size + x) * 2 + 1] = (byte)(dn >> 8);
            }
        return new MemoryStream(bytes, false);
    }

    private static ushort[] CacheSamples(byte[] band) {
        var samples = new ushort[band.Length / 2];
        for (int i = 0; i < samples.Length; i++) samples[i] = (ushort)(band[2 * i] | band[2 * i + 1] << 8);
        return samples;
    }

    /// <summary>
    /// The one place the polar products are checked against elevation data the plugin already trusts.
    /// A cap is converted, then read against the bundled global grid along parallels inside the cap.
    /// A wrong datum shows up as a constant height offset that no picture would reveal; a cap projected
    /// the wrong way round shows up as a longitudinal profile that only matches when mirrored, so both
    /// hypotheses are measured side by side instead of assumed - the projection sign in PolarCap.Pixel
    /// is the single thing this settles. Comparing a 120 m grid with a 12 km grid one sample at a time
    /// measures mostly relief the coarse grid cannot hold, so both sides are averaged over the same
    /// 2 by 2 degree box before the profiles are compared.
    /// </summary>
    [TestCase(true), TestCase(false)]
    [Explicit("Needs the 120 m caps in UNPHASED_NASA_FIXTURES and compares a converted cap to the elevation fixture.")]
    public void APolarCapMatchesTheElevationFixture(bool north) {
        var folder = Environment.GetEnvironmentVariable("UNPHASED_NASA_FIXTURES");
        Assert.That(folder, Is.Not.Null.And.Not.Empty, "point UNPHASED_NASA_FIXTURES at the LOLA polar caps");
        var cap = north ? LunarAtlasAssets.PolarNorth120 : LunarAtlasAssets.PolarSouth120;
        var path = Path.Combine(folder, cap.File + ".cross-cache");
        using (var source = File.OpenRead(Path.Combine(folder, cap.File)))
            LunarAtlasAssets.ConvertNasa(source, path, cap, CancellationToken.None);
        try {
            using var reader = new LunarRasterCache.Reader(path, cap.Width, cap.Height, true);
            var grid = new PolarCap(cap.Width, 0.120, 75, north);
            var global = LunarElevation.ReadZlibGrid(
                Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "lunar-elevation-1024.zlib"), 1024);
            foreach (var latitude in new[] { 76f, 80f, 84f }) {
                var signed = north ? latitude : -latitude;
                var gridRow = new List<float>();
                var capRow = new List<float>();
                var mirrored = new List<float>();
                for (var longitude = -180f; longitude < 180f; longitude += 2f) {
                    gridRow.Add(BlockMean(global, signed, longitude, 1f));
                    capRow.Add(BlockMean(reader, grid, signed, longitude, 1f));
                    mirrored.Add(BlockMean(reader, grid, signed, -longitude, 1f));
                }
                float offset = capRow.Zip(gridRow).Average(pair => pair.First - pair.Second);
                TestContext.WriteLine($"{cap.File} at {signed:F0} deg: cap minus grid {offset * 1000:F0} m, "
                    + $"scatter {StandardDeviation(capRow.Zip(gridRow).Select(pair => pair.First - pair.Second)) * 1000:F0} m, "
                    + $"profile match {Correlation(capRow, gridRow):F3}, mirrored {Correlation(mirrored, gridRow):F3}");
                Assert.That(Math.Abs(offset), Is.LessThan(.5f),
                    "a constant height offset between the cap and the grid means the two datums are apart");
                // Measured margins are wide: 0.98 to 1.00 the right way round against 0.11 to 0.74 mirrored,
                // with the two grids agreeing to within 100 to 120 m. Near the pole itself the
                // 12 km grid has too little longitudinal detail for the comparison to say anything, which
                // is why the sweep stops at 84 degrees.
                Assert.That(Correlation(capRow, gridRow), Is.GreaterThan(.95f), cap.File);
                Assert.That(Correlation(mirrored, gridRow), Is.LessThan(.85f),
                    "the cap has to line up with the global grid the way Pixel projects it, not mirrored");
            }
        } finally {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Prints which longitude orientation a cap actually has against the bundled global grid. Sampling
    /// a 120 m grid and a 12 km grid at the same point measures mostly relief the coarse grid cannot
    /// hold, so both sides are reduced to the same coarse cell first: the cap is averaged over a 2 by 2
    /// degree box and compared with the coarse grid at the box centre. Every hypothesis the labels leave
    /// open is reported - mirrored or not, and rotated by 0, 90, 180 or 270 degrees - because a cap that
    /// is the right way round but a quarter turn out would shade the poles with the wrong terrain and
    /// no single picture would make that obvious.
    /// </summary>
    [TestCase(true), TestCase(false)]
    [Explicit("Needs the 120 m caps in UNPHASED_NASA_FIXTURES; prints the orientation sweep.")]
    public void ThePolarCapOrientationIsSettledBySweepingTheHypotheses(bool north) {
        var folder = Environment.GetEnvironmentVariable("UNPHASED_NASA_FIXTURES");
        Assert.That(folder, Is.Not.Null.And.Not.Empty, "point UNPHASED_NASA_FIXTURES at the LOLA polar caps");
        var cap = north ? LunarAtlasAssets.PolarNorth120 : LunarAtlasAssets.PolarSouth120;
        var path = Path.Combine(folder, cap.File + ".sweep-cache");
        using (var source = File.OpenRead(Path.Combine(folder, cap.File)))
            LunarAtlasAssets.ConvertNasa(source, path, cap, CancellationToken.None);
        try {
            using var reader = new LunarRasterCache.Reader(path, cap.Width, cap.Height, true);
            var grid = new PolarCap(cap.Width, 0.120, 75, north);
            var global = LunarElevation.Current;
            for (var latitude = 76f; latitude <= 88f; latitude += 4f) {
                var signed = north ? latitude : -latitude;
                var line = $"{cap.File} at {signed:F0} deg:";
                foreach (var mirrored in new[] { false, true })
                    foreach (var shift in new[] { 0f, 90f, 180f, 270f }) {
                        var fine = new List<float>();
                        var coarse = new List<float>();
                        for (var longitude = -180f; longitude < 180f; longitude += 2f) {
                            var probe = mirrored ? -(longitude + shift) : longitude + shift;
                            fine.Add(BlockMean(reader, grid, signed, probe, 1f));
                            coarse.Add(BlockMean(global, signed, longitude, 1f));
                        }
                        line += $" {(mirrored ? "mirror" : "plain")} {shift:F0} = {Correlation(fine, coarse):F2};";
                    }
                TestContext.WriteLine(line);
            }
        } finally {
            File.Delete(path);
        }
    }

    /// <summary>The cap's height averaged over plus and minus the given degrees of latitude and longitude.</summary>
    private static float BlockMean(LunarRasterCache.Reader reader, PolarCap grid, double latitude,
        double longitude, double halfDegrees) {
        float sum = 0;
        int steps = 0;
        for (var dLat = -halfDegrees; dLat <= halfDegrees; dLat += 1f)
            for (var dLon = -halfDegrees; dLon <= halfDegrees; dLon += 1f) {
                sum += HeightAt(reader, grid, latitude + dLat, longitude + dLon);
                steps++;
            }
        return sum / steps;
    }

    private static float BlockMean(LunarElevation.HeightGrid grid, double latitude, double longitude,
        double halfDegrees) {
        float sum = 0;
        int steps = 0;
        for (var dLat = -halfDegrees; dLat <= halfDegrees; dLat += 1f)
            for (var dLon = -halfDegrees; dLon <= halfDegrees; dLon += 1f) {
                sum += grid.SampleKm(.5f + (float)(longitude + dLon) / 360, .5f - (float)(latitude + dLat) / 180);
                steps++;
            }
        return sum / steps;
    }

    private static float HeightAt(LunarRasterCache.Reader reader, PolarCap grid, double latitude, double longitude) {
        var (x, y) = grid.Pixel(latitude, longitude);
        float fx = (float)(x - PolarCap.Index(x)), fy = (float)(y - PolarCap.Index(y));
        int left = Math.Clamp(PolarCap.Index(x), 0, grid.Size - 1);
        int top = Math.Clamp(PolarCap.Index(y), 0, grid.Size - 1);
        int right = Math.Min(left + 1, grid.Size - 1), bottom = Math.Min(top + 1, grid.Size - 1);
        float along = reader.HeightAt(left, top) * (1 - fx) + reader.HeightAt(right, top) * fx;
        float below = reader.HeightAt(left, bottom) * (1 - fx) + reader.HeightAt(right, bottom) * fx;
        return along * (1 - fy) + below * fy;
    }

    private static float Correlation(List<float> left, List<float> right) {
        float meanLeft = left.Average(), meanRight = right.Average();
        float covariance = 0, leftSum = 0, rightSum = 0;
        for (int i = 0; i < left.Count; i++) {
            covariance += (left[i] - meanLeft) * (right[i] - meanRight);
            leftSum += (left[i] - meanLeft) * (left[i] - meanLeft);
            rightSum += (right[i] - meanRight) * (right[i] - meanRight);
        }
        return leftSum <= 0 || rightSum <= 0 ? 0 : covariance / MathF.Sqrt(leftSum * rightSum);
    }

    private static float StandardDeviation(IEnumerable<float> values) {
        var list = values.ToList();
        float mean = list.Average();
        return MathF.Sqrt(list.Sum(value => (value - mean) * (value - mean)) / list.Count);
    }
}
