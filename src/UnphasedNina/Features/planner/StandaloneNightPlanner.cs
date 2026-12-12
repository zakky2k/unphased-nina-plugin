// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.IO;
using System.Text.Json;
using CosineKitty;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.planner;

internal static class StandaloneNightPlanner {
    private sealed record Target(string Name, double RaHours, double DecDegrees);
    private sealed record Request(string Date, int Nights, string TimeZone, double SiteLatitude, double SiteLongitude,
        double SiteElevation, string[] Planets, Target[] Targets);
    private static readonly Body[] Planets = [Body.Mercury, Body.Venus, Body.Mars, Body.Jupiter, Body.Saturn, Body.Uranus, Body.Neptune];

    internal static string Compute(string input, CancellationToken token) {
        var request = JsonSerializer.Deserialize<Request>(input) ?? throw new InvalidDataException("A night plan is required.");
        if (!DateOnly.TryParseExact(request.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var morning)
            || morning.Year is < 2 or > 9998)
            throw new InvalidDataException("Choose a valid night-ending date in YYYY-MM-DD format.");
        if (request.Nights is < 1 or > NightChartVM.MaxZoomNights)
            throw new InvalidDataException("Choose between one and seven nights.");
        if (!double.IsFinite(request.SiteLatitude) || Math.Abs(request.SiteLatitude) > 90 ||
            !double.IsFinite(request.SiteLongitude) || Math.Abs(request.SiteLongitude) > 180 ||
            !double.IsFinite(request.SiteElevation) || request.SiteElevation is < -500 or > 10000)
            throw new InvalidDataException("Choose valid observing site coordinates and elevation.");
        if (string.IsNullOrWhiteSpace(request.TimeZone) || !TimeZoneInfo.TryFindSystemTimeZoneById(request.TimeZone, out var zone))
            throw new InvalidDataException("Choose a recognised observing time zone.");
        string[] planetNames = request.Planets ?? [];
        Target[] targets = request.Targets ?? [];
        if (planetNames.Length > Planets.Length || planetNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != planetNames.Length)
            throw new InvalidDataException("Each of the seven planets can appear once.");
        var planets = planetNames.Select(name => Planets.FirstOrDefault(b => string.Equals(b.ToString(), name, StringComparison.OrdinalIgnoreCase), Body.Invalid)).ToArray();
        if (planets.Contains(Body.Invalid)) throw new InvalidDataException("Choose Mercury, Venus, Mars, Jupiter, Saturn, Uranus or Neptune.");
        if (targets.Length > 10 || targets.Any(t => t == null || string.IsNullOrWhiteSpace(t.Name) || t.Name.Trim().Length > 120 ||
            !double.IsFinite(t.RaHours) || t.RaHours is < 0 or >= 24 || !double.IsFinite(t.DecDegrees) || Math.Abs(t.DecDegrees) > 90))
            throw new InvalidDataException("Choose at most ten named J2000 targets with RA in [0, 24) hours and declination in [-90, 90] degrees.");
        var site = new Site(request.SiteLatitude, request.SiteLongitude, request.SiteElevation);
        var calculator = new NightCalculator(site, zone);
        var observer = new Observer(site.Lat, site.Lon, site.Elev);
        var nights = new List<NightPayload>();
        string warning = null;
        var start = NightFrame.NoonForMorning(morning.ToDateTime(TimeOnly.MinValue), zone);
        for (int i = 0; i < request.Nights; i++) {
            token.ThrowIfCancellationRequested();
            var noon = NightFrame.NoonForMorning(morning.AddDays(i).ToDateTime(TimeOnly.MinValue), zone);
            try { nights.Add(calculator.Compute(noon)); }
            catch (NightException e) when (e.Code == "polar") {
                warning = $"The Sun has no sunset-to-sunrise window for the night ending {morning.AddDays(i):yyyy-MM-dd} at this site.";
                break;
            }
        }
        var end = start.AddMinutes(nights.Count * NightChartVM.OneNightMinutes);
        var frame = NightFrame.For(nights, nights.Count);
        var sunSamples = frame?.SunSeries.Where(s => s.Time <= end).ToArray() ?? [];
        var moonSamples = frame?.MoonSamples.Where(s => s.Time <= end).ToArray() ?? [];
        var times = sunSamples.Select(s => s.Time).ToArray();
        double[] Sample(Func<AstroTime, Equatorial> equatorial) => times.Select(t => {
            token.ThrowIfCancellationRequested();
            var at = new AstroTime(t.UtcDateTime);
            var eq = equatorial(at);
            return Math.Round(Astronomy.Horizon(at, observer, eq.ra, eq.dec, Refraction.None).altitude, 3);
        }).ToArray();
        var tracks = planets.Select(body => new { name = body.ToString(), kind = "planet",
            altitudes = Sample(at => Astronomy.Equator(body, at, observer, EquatorEpoch.OfDate, Aberration.Corrected)) })
            .Concat(targets.Select(target => new { name = target.Name.Trim(), kind = "target",
                altitudes = Sample(at => Astronomy.EquatorFromVector(Astronomy.RotateVector(Astronomy.Rotation_EQJ_EQD(at),
                    Astronomy.VectorFromSphere(new Spherical(target.DecDegrees, target.RaHours * 15, 1), at)))) })).ToArray();
        return JsonSerializer.Serialize(new {
            date = request.Date, nights = request.Nights, timeZone = request.TimeZone, start, end, times,
            sun = sunSamples.Select(s => s.Altitude), moon = moonSamples.Select(s => s.Altitude),
            moonIllumination = moonSamples.Select(s => s.IllumFraction), tracks,
            events = nights.SelectMany(p => p.Events).Where(e => e.Time <= end).Select(e => new { band = e.Band, edge = e.Edge, time = e.Time }),
            rows = nights.Select((p, index) => {
                var row = new NightRowVM(p, NightChartVM.OneNightMinutes);
                var nextNoon = NightFrame.NoonForMorning(morning.AddDays(index + 1).ToDateTime(TimeOnly.MinValue), zone);
                object[] Windows(IReadOnlyList<(double Start, double End)> intervals) => intervals.Select(v =>
                    (object)new { start = p.FrameNoon.AddMinutes(v.Start), end = p.FrameNoon.AddMinutes(v.End) }).ToArray();
                return new { date = morning.AddDays(index), sunset = p.Sunset, sunrise = p.Sunrise,
                    darkMinutes = p.DarkMinutes, moonlessMinutes = NightRowVM.WholeMinutes(row.MoonlessDarkIntervals.Sum(v => v.End-v.Start)),
                    dark = Windows(row.DarkIntervals), moonless = Windows(row.MoonlessDarkIntervals),
                    moonrise = p.Moon.Rise.Where(t => t >= p.FrameNoon && t < nextNoon), moonset = p.Moon.Set.Where(t => t >= p.FrameNoon && t < nextNoon),
                    midnightIllumination = p.MidnightIllumFraction, waxing = p.Waxing, limb = p.Limb };
            }), warning
        });
    }
}
