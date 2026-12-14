// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CosineKitty;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.planner;

internal static class StandaloneNightPlanner {
    private sealed record Target(string Name, double RaHours, double DecDegrees);
    private sealed record Request(string Date, int Nights, string TimeZone, double SiteLatitude, double SiteLongitude,
        double SiteElevation, string[] Planets, Target[] Targets);
    private static readonly Body[] Planets = [Body.Mercury, Body.Venus, Body.Mars, Body.Jupiter, Body.Saturn, Body.Uranus, Body.Neptune];

    // Render once per server. The browser clips each disc to the current illuminated
    // portion so moving the time cursor never starts a helper or requests a new image.
    internal static string Glyphs() {
        Body[] bodies = [Body.Sun, Body.Moon, .. Planets];
        string[] targets = ["", "GALXY", "GALCL", "BRTNB", "DRKNB", "PLNNB", "GLOCL", "OPNCL",
            "CL+NB", "1STAR", "2STAR", "SNREM", "QUASR", "LMCDN", "SMCDN", "GX+DN", "LMCGC", "SMCGC",
            "GX+GC", "LMCOC", "SMCOC", "ASTER", "3STAR", "4STAR", "8STAR", "LMCCN", "SMCCN", "G+C+N"];
        var styles = Enum.GetValues<PlanetGlyphStyle>();
        const int size = 64;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) {
            var background = new SolidColorBrush(Color.FromRgb(16, 29, 45));
            for (int row = 0; row < styles.Length; row++) {
                var style = styles[row];
                Point Centre(int column) => new((column + .5) * size, (row + .5) * size);
                for (int i = 0; i < bodies.Length; i++) {
                    var body = bodies[i];
                    double radius = body == Body.Saturn && style is PlanetGlyphStyle.Phase or PlanetGlyphStyle.Detailed ? 20 : 29;
                    PlanetArtwork.Draw(dc, body, Centre(i), radius, Brushes.White, background, style, null, false, 1);
                }
                for (int i = 0; i < targets.Length; i++) {
                    var centre = Centre(bodies.Length + i);
                    if (style == PlanetGlyphStyle.Photorealistic &&
                        PhotorealisticGlyphs.DrawTarget(dc, targets[i], centre, 29, false)) continue;
                    DeepSkyGlyph.Draw(dc, targets[i], centre, 27, Brushes.White, background);
                }
            }
        }
        var image = new RenderTargetBitmap((bodies.Length + targets.Length) * size, styles.Length * size, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return JsonSerializer.Serialize(new { size, bodies = bodies.Select(b => b.ToString()), targets,
            styles = styles.Select(s => s.ToString()), png = buffer.ToArray() });
    }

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
        var start = ObservingNight.StartUtc(morning, zone);
        for (int i = 0; i < request.Nights; i++) {
            token.ThrowIfCancellationRequested();
            var noon = ObservingNight.StartUtc(morning.AddDays(i), zone);
            try { nights.Add(calculator.Compute(noon)); }
            catch (NightException e) when (e.Code == "polar") {
                warning = $"The Sun has no sunset-to-sunrise window for the night ending {morning.AddDays(i):yyyy-MM-dd} at this site.";
                break;
            }
        }
        // A polar stop can shorten the requested range or leave it empty.
        var end = nights.Count == 0 ? start : ObservingNight.Interval(morning, zone, nights.Count).EndUtc;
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
        var phases = planets.Where(body => body is Body.Mercury or Body.Venus).Prepend(Body.Moon)
            .ToDictionary(body => body.ToString(), body => times.Select(t => {
                token.ThrowIfCancellationRequested();
                var phase = OverlayEphemeris.PhaseAt(body, site, t);
                return new { fraction = Math.Round(phase.Fraction, 5), angle = Math.Round(phase.BrightSideDegrees, 2) };
            }).ToArray());
        return JsonSerializer.Serialize(new {
            date = request.Date, nights = request.Nights, timeZone = request.TimeZone, start, end, times,
            sun = sunSamples.Select(s => s.Altitude), moon = moonSamples.Select(s => s.Altitude),
            moonIllumination = moonSamples.Select(s => s.IllumFraction), tracks, phases,
            events = nights.SelectMany(p => p.Events).Where(e => e.Time <= end).Select(e => new { band = e.Band, edge = e.Edge, time = e.Time }),
            rows = nights.Select((p, index) => {
                var interval = ObservingNight.Interval(morning.AddDays(index), zone);
                var row = new NightRowVM(p, interval.DurationMinutes);
                var nextNoon = interval.EndUtc;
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
