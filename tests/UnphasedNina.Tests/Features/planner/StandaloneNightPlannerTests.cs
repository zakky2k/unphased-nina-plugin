// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Text.Json;
using NINA.Astrometry;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Tests.Features.planner;

public class StandaloneNightPlannerTests {
    private static JsonElement Plan(string date, int nights, double latitude = 50.0755, string zone = "Europe/Prague",
                                    object session = null, double longitude = 14.4378) {
        var input = JsonSerializer.Serialize(new {
            Date = date, Nights = nights, TimeZone = zone, Session = session,
            SiteLatitude = latitude, SiteLongitude = longitude, SiteElevation = 0,
            Planets = new[] { "Mercury", "Venus", "Mars", "Jupiter", "Saturn", "Uranus", "Neptune" },
            Targets = new[] { new { Name = "M 42", RaHours = 5.588, DecDegrees = -5.39 } }
        });
        return JsonSerializer.Deserialize<JsonElement>(StandaloneNightPlanner.Compute(input, CancellationToken.None));
    }

    [Test]
    public void ChartAdaptersMatchAtEveryVisibleSample() {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
        var calculator = new NightCalculator(new Site(50.0755, 14.4378), zone);
        foreach (var (first, count, size) in new[] {
            (new DateOnly(2026, 3, 29), 1, 1381), (new DateOnly(2026, 10, 23), 7, 10141)
        }) {
            var atlas = Plan(first.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), count);
            var planner = PlannerFixture.Planner();
            planner.ShowWindow(Enumerable.Range(0, count).Select(i =>
                calculator.Compute(ObservingNight.StartUtc(first.AddDays(i), zone))).ToArray());
            planner.SetZoom(count);
            var chart = planner.Nights[0].Chart;
            var times = atlas.GetProperty("times").EnumerateArray().Select(t => t.GetDateTimeOffset()).ToArray();
            Assert.That(times, Has.Length.EqualTo(size));
            Assert.That(chart.FrameMinutes, Is.EqualTo((times[^1] - times[0]).TotalMinutes));
            Assert.That(times, Is.EqualTo(Enumerable.Range(0, size).Select(i => times[0].AddMinutes(i))));
            // Compare every plugin sample. At intermediate minutes the plugin interpolates
            // while standalone performs an independent astronomy calculation.
            var common = times.Where((_, i) => i % 10 == 0).ToArray();
            void CheckSeries(string key, Func<DateTimeOffset, double> plugin) {
                var values = atlas.GetProperty(key);
                Assert.That(values.GetArrayLength(), Is.EqualTo(size));
                Assert.That(values.EnumerateArray().Where((_, i) => i % 10 == 0).Select(s => s.GetDouble()),
                    Is.EqualTo(common.Select(plugin)));
            }
            CheckSeries("sun", chart.SunAltitudeAt);
            CheckSeries("moon", chart.MoonAltitudeAt);
            CheckSeries("moonIllumination", chart.MoonIllumAt);
            for (int i = 0; i < count; i++) {
                var row = planner.Nights[i];
                var exported = atlas.GetProperty("rows")[i];
                Assert.That(exported.GetProperty("sunset").GetDateTimeOffset(), Is.EqualTo(row.Payload.Sunset));
                Assert.That(exported.GetProperty("sunrise").GetDateTimeOffset(), Is.EqualTo(row.Payload.Sunrise));
                void Check(string key, IReadOnlyList<(double Start, double End)> intervals) {
                    var observed = exported.GetProperty(key).EnumerateArray().Select(w =>
                        (w.GetProperty("start").GetDateTimeOffset(), w.GetProperty("end").GetDateTimeOffset()));
                    var noon = row.Payload.FrameNoon;
                    Assert.That(observed, Is.EqualTo(intervals.Select(w => (noon.AddMinutes(w.Start), noon.AddMinutes(w.End)))));
                }
                Check("dark", row.DarkIntervals);
                Check("moonless", row.MoonlessDarkIntervals);
            }
        }
    }

    [TestCase("2026-03-29",23)]
    [TestCase("2026-10-25",25)]
    public void NightEndingDateAndDstSeamsMatchPlugin(string date, int localDayLength) {
        var result = Plan(date,2);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
        var morning = DateTime.ParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var noon = NightFrame.NoonForMorning(morning,zone);
        var secondNoon = NightFrame.NoonForMorning(morning.AddDays(1),zone);
        Assert.That((secondNoon-noon).TotalHours,Is.EqualTo(localDayLength));
        // The seam can be correct while the final endpoint still assumes two 24-hour days.
        var end = noon.AddHours(localDayLength + 24);
        Assert.That(result.GetProperty("end").GetDateTimeOffset(), Is.EqualTo(end));
        Assert.That(result.GetProperty("times").EnumerateArray().Last().GetDateTimeOffset(), Is.EqualTo(end));
        var calculator = new NightCalculator(new Site(50.0755,14.4378),zone);
        var expected = calculator.Compute(noon);
        var day = DateOnly.FromDateTime(morning);
        Assert.That(ObservingNight.EndingDate(secondNoon.AddTicks(-1), zone), Is.EqualTo(day));
        Assert.That(ObservingNight.EndingDate(secondNoon, zone), Is.EqualTo(day.AddDays(1)));
        var planner = PlannerFixture.Planner();
        planner.ShowWindow(new[] { expected, calculator.Compute(secondNoon) });
        planner.SelectedDate = morning;
        planner.SetZoom(1);
        Assert.That(planner.VisibleSpanMinutes, Is.EqualTo(localDayLength * 60));
        planner.SetZoom(2);
        var chart = planner.SelectedNight.Chart;
        Assert.That(chart.TimeAtMinutes(chart.FrameMinutes), Is.EqualTo(end));
        Assert.That(NightChartVM.HourGridMinutes(chart.FrameMinutes), Is.EqualTo(240));
        planner.SetScrub(72 * 60);
        Assert.That(chart.TimeAtMinutes(planner.ScrubMinutes.Value), Is.EqualTo(end));
        var expectedRow = new NightRowVM(expected);
        var rows = result.GetProperty("rows");
        Assert.That(rows.GetArrayLength(),Is.EqualTo(2));
        Assert.That(rows[0].GetProperty("date").GetString(),Is.EqualTo(date));
        Assert.That(rows[0].GetProperty("sunset").GetDateTimeOffset(),Is.EqualTo(expected.Sunset));
        Assert.That(rows[0].GetProperty("moonlessMinutes").GetInt32(),Is.EqualTo(NightRowVM.WholeMinutes(
            expectedRow.MoonlessDarkIntervals.Sum(i => i.End-i.Start))));
        var times = result.GetProperty("times").EnumerateArray().Select(e=>e.GetDateTimeOffset()).ToArray();
        Assert.That(times[0],Is.EqualTo(noon));
        Assert.That(times.Count(t => t==secondNoon),Is.EqualTo(1));
        Assert.That(times.Zip(times.Skip(1), (a,b) => (b-a).TotalMinutes), Is.All.EqualTo(1));
        Assert.That(result.GetProperty("tracks").GetArrayLength(),Is.EqualTo(8));
        Assert.That(result.GetProperty("tracks").EnumerateArray().Select(t=>t.GetProperty("altitudes").GetArrayLength()),
            Is.All.EqualTo(times.Length));
        Assert.That(result.GetProperty("moon").GetArrayLength(),Is.EqualTo(times.Length));
        Assert.That(result.GetProperty("sun")[0].GetDouble(),Is.EqualTo(expected.SunSeries[0].Altitude));

        // Move the marker from 02:30 the morning before the transition. Spring skips
        // to 03:30. Autumn chooses the first 02:30 when arriving from summer time.
        var prior = noon.AddHours(-9.5);
        var moved = Plan(null, 1, session: new {
            Instant = prior.ToUnixTimeMilliseconds(), Actions = new[] { new { Days = 1 } }
        });
        Assert.That(moved.GetProperty("date").GetString(), Is.EqualTo(date));
        Assert.That(moved.GetProperty("instant").GetInt64(), Is.EqualTo(prior.AddDays(1).ToUnixTimeMilliseconds()));
        if (localDayLength == 23) {
            Assert.That(moved.GetProperty("notice").GetString(), Does.Contain("02:30").And.Contain("03:30"));
            // Lord Howe advances only half an hour. Retain the ten minutes into the gap.
            var before = new DateTimeOffset(2026, 10, 3, 2, 10, 0, TimeSpan.FromHours(10.5));
            var gap = Plan(null, 1, -31.55, "Australia/Lord_Howe", new {
                Instant = before.ToUnixTimeMilliseconds(), Actions = new[] { new { Date = "2026-10-04" } }
            }, longitude: 159.08);
            Assert.That(gap.GetProperty("notice").GetString(), Does.Contain("02:10").And.Contain("02:40"));
            Assert.That(gap.GetProperty("instant").GetInt64(), Is.EqualTo(before.AddDays(1).ToUnixTimeMilliseconds()));
            Assert.That(gap.GetProperty("times").GetArrayLength(), Is.EqualTo(23 * 60 + 30 + 1));
        } else {
            var later = PlannerSession.Restore(secondNoon.AddHours(14.5), zone).NavigateLocal(day, out var adjusted);
            Assert.That(adjusted, Is.False);
            Assert.That(later.SelectedUtc, Is.EqualTo(prior.AddDays(1).AddHours(1)));
            // Samoa changed sides of the date line. Neither offset at the repeated
            // 03:30 matches the old UTC-11, so choose the earlier occurrence (UTC+14).
            var before = new DateTimeOffset(2011, 4, 4, 3, 30, 0, TimeSpan.FromHours(-11));
            var overlap = Plan(null, 1, -13.83, "Pacific/Apia", new {
                Instant = before.ToUnixTimeMilliseconds(), Actions = new[] { new { Date = "2021-04-04" } }
            }, longitude: -171.75);
            var first = new DateTimeOffset(2021, 4, 4, 3, 30, 0, TimeSpan.FromHours(14));
            Assert.That(overlap.GetProperty("instant").GetInt64(), Is.EqualTo(first.ToUnixTimeMilliseconds()));
            Assert.That(overlap.GetProperty("notice").GetString(), Is.Null);
        }

        // The same instant on night five should move the window only as far as necessary.
        var week = PlannerSession.Restore(noon.AddHours(7), zone, 7, day.AddDays(-4));
        var pair = week.Resize(2, keepSelection: true);
        var single = pair.Resize(1, keepSelection: true);
        Assert.That(pair.FirstNight, Is.EqualTo(day.AddDays(-1)));
        Assert.That(single.FirstNight, Is.EqualTo(day));
        Assert.That(single.SelectedUtc, Is.EqualTo(week.SelectedUtc));
    }

    [Test]
    public void CursorPhasesMatchPluginAtTheSameSiteAndTime() {
        var result = Plan("2026-12-17", 1);
        var times = result.GetProperty("times");
        var site = new Site(50.0755, 14.4378);
        var calculator = new NightCalculator(site, TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague"));
        int[] indices = [0, 7, 365, 721, 1439, 1440];
        foreach (int i in indices) {
            var time = times[i].GetDateTimeOffset();
            var sun = OverlayEphemeris.SolarHorizontal(NOVAS.Body.Sun, site, time);
            var moon = calculator.MoonAt(time);
            Assert.That(result.GetProperty("sun")[i].GetDouble(), Is.EqualTo(Math.Round(sun.Altitude, 3)));
            Assert.That(result.GetProperty("moon")[i].GetDouble(), Is.EqualTo(Math.Round(moon.Altitude, 3)));
            Assert.That(result.GetProperty("moonIllumination")[i].GetDouble(), Is.EqualTo(Math.Round(moon.IllumFraction, 4)));
        }
        foreach (var body in new[] { NOVAS.Body.Moon, NOVAS.Body.Mercury, NOVAS.Body.Venus }) {
            var phases = result.GetProperty("phases").GetProperty(body.ToString());
            Assert.That(phases.GetArrayLength(), Is.EqualTo(times.GetArrayLength()));
            foreach (int i in indices) {
                var expected = OverlayEphemeris.Phase(body, site, times[i].GetDateTimeOffset()).Value;
                Assert.That(phases[i].GetProperty("fraction").GetDouble(), Is.EqualTo(expected.Fraction).Within(.00001));
                Assert.That(phases[i].GetProperty("angle").GetDouble(), Is.EqualTo(expected.BrightSideDegrees).Within(.01));
            }
        }
    }

    [Test]
    public void PolarAndInvalidInputsAreReported() {
        var result = Plan("2026-06-22",1,latitude:89);
        Assert.That(result.GetProperty("warning").GetString(),Does.Contain("no sunset-to-sunrise"));
        Assert.That(result.GetProperty("rows").GetArrayLength(),Is.Zero);
        Assert.That(result.GetProperty("times").GetArrayLength(),Is.Zero);
        Assert.Throws<InvalidDataException>(()=>Plan("2026-01-28",8));
        Assert.Throws<InvalidDataException>(()=>Plan("2026-01-28",1,zone:"missing-planet-zone"));
        Assert.Throws<InvalidDataException>(()=>Plan(null, 1, session: new {
            Instant = 0, Actions = new[] { new { Nights = 2, Days = 1 } }
        }));
    }

    [Test]
    public void AlertInputsKeepPlottingAndEventEligibilitySeparate() {
        var site = new Site(35.15, -90.05);
        var extent = LunarOccultationTests.TestExtent(site);
        var after = new DateTimeOffset(2026, 10, 6, 6, 0, 0, TimeSpan.Zero);
        JsonElement Compute(bool proximity, int clearance, bool sized, bool forward = false) {
            object options = forward
                ? new { Occultations = false, Proximity = proximity, Clearance = clearance,
                    After = after.ToUnixTimeMilliseconds(), Until = after.AddHours(6).ToUnixTimeMilliseconds() }
                : new { Occultations = false, Proximity = proximity, Clearance = clearance };
            string json = JsonSerializer.Serialize(new {
                Date = "2026-10-06", Nights = 1, TimeZone = "America/Chicago",
                SiteLatitude = site.Lat, SiteLongitude = site.Lon, SiteElevation = site.Elev,
                Planets = new[] { "Jupiter" },
                Targets = new[] { new {
                    Id = "nebula", Name = "Synthetic nebula", RaHours = extent.RightAscensionHours,
                    DecDegrees = extent.DeclinationDegrees, ObjectType = "BRTNB", Extent = sized ? extent : null
                } },
                Alerts = options
            });
            return JsonSerializer.Deserialize<JsonElement>(StandaloneNightPlanner.Compute(json, CancellationToken.None));
        }
        var chart = Compute(true, 60, true);
        var alert = chart.GetProperty("lunarAlerts").EnumerateArray().Single();
        Assert.That(alert.GetProperty("id").GetString(), Is.EqualTo("nebula"));
        Assert.That(alert.GetProperty("edgeClearanceArcminutes").GetDouble(), Is.InRange(1, 60));
        var next = Compute(true, 60, true, forward: true);
        Assert.That(next.TryGetProperty("tracks", out _), Is.False);
        Assert.That((next.GetProperty("lunarAlert").GetProperty("closest").GetDateTimeOffset() -
            alert.GetProperty("closest").GetDateTimeOffset()).TotalSeconds, Is.Zero.Within(1));
        Assert.That(Compute(true, 1, true).GetProperty("lunarAlerts").GetArrayLength(), Is.Zero);
        Assert.That(Compute(false, 60, true).GetProperty("lunarAlerts").GetArrayLength(), Is.Zero);
        var missing = Compute(true, 60, false);
        Assert.That(missing.GetProperty("tracks").GetArrayLength(), Is.EqualTo(2));
        Assert.That(missing.GetProperty("lunarAlertTargets").GetInt32(), Is.Zero);
        Assert.That(Compute(true, 1, true, forward: true).GetProperty("lunarAlert").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test, NonParallelizable, Apartment(ApartmentState.STA), Explicit("Requires the installed N.I.N.A. NOVAS, SOFA and JPLEPH files.")]
    public void StandaloneTracksMatchNinaNovasAndSofa() {
        WpfHost.Ensure();
        var result = Plan("2026-11-27", 1);
        var site = new Site(50.0755, 14.4378);
        var instant = new DateTimeOffset(2026, 11, 26, 23, 0, 0, TimeSpan.Zero);
        var times = result.GetProperty("times").EnumerateArray().Select(e => e.GetDateTimeOffset()).ToArray();
        int index = Array.IndexOf(times, instant);
        Assert.That(index, Is.GreaterThanOrEqualTo(0));
        var target = new FramingTarget("M 42", "M 42", 5.588, -5.39);
        foreach (var track in result.GetProperty("tracks").EnumerateArray()) {
            string name = track.GetProperty("name").GetString();
            double native = name == target.Name ? OverlayEphemeris.TargetAltitude(target, site, instant)
                : OverlayEphemeris.PlanetAltitude(Enum.Parse<NOVAS.Body>(name), site, instant);
            Assert.That(track.GetProperty("altitudes")[index].GetDouble(), Is.EqualTo(native).Within(.05), name);
        }
    }
}
