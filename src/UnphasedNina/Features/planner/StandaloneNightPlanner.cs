// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CosineKitty;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.planner;

internal static partial class StandaloneNightPlanner {
    private sealed record Target(string Name, double RaHours, double DecDegrees, string Id = null,
        string ObjectType = null, LunarAlertExtent Extent = null) {
        internal bool IsValid => !string.IsNullOrWhiteSpace(Name) && Name.Trim().Length <= 80 &&
            PlannerTargetRules.ValidCoordinates(RaHours, DecDegrees);
    }
    private sealed record Request(string Date, int Nights, string TimeZone, double SiteLatitude, double SiteLongitude,
        double SiteElevation, string[] Planets, Target[] Targets, Selection Session = null, HorizonRequest Horizon = null,
        AlertRequest Alerts = null, bool Measure = false, bool Warm = false, OrreryObservation Orrery = null);
    internal sealed record OrreryObservation(string Body, long Utc, double Latitude, double Longitude, double Elevation);

    internal static string ObserveOrrery(OrreryObservation input) {
        Body body;
        if (input.Body == "Lunar") body = Body.Moon;
        else if (!Enum.TryParse(input.Body, out body) || body == Body.Moon || body.ToString() != input.Body)
            throw new InvalidDataException("Unknown observer target.");
        var instant = DateTimeOffset.FromUnixTimeMilliseconds(input.Utc);
        var site = new Site(input.Latitude, input.Longitude, input.Elevation);
        var angles = OrreryEphemeris.Observe(body, instant, site)
            ?? throw new InvalidDataException("No observing data for this target and date.");
        object lunar = null;
        if (body == Body.Moon) {
            var geometry = LunarAtlasGeometry.Calculate(instant, site);
            static float[] Coordinates(System.Numerics.Vector3 v) => [v.X, v.Y, v.Z];
            lunar = new { observer = Coordinates(geometry.Observer), up = Coordinates(geometry.Horizon),
                sun = Coordinates(geometry.Sun) };
        }
        return JsonSerializer.Serialize(new { body = input.Body, utc = input.Utc, lunar,
            altitude = angles.AltitudeDegrees, azimuth = angles.AzimuthDegrees });
    }

    private sealed record HorizonRequest(string Reference, double[][] Points, Target Target = null);
    private sealed record AlertRequest(bool Occultations, bool Proximity, int Clearance, long? After = null, long? Until = null);
    private sealed record Selection(long Instant, Change[] Actions);
    private sealed record Change(int? Days, string Date, int? Nights, long? Tonight);
    private static readonly Body[] Planets = [Body.Mercury, Body.Venus, Body.Mars, Body.Jupiter, Body.Saturn, Body.Uranus, Body.Neptune];

    private static object ProjectHorizon(HorizonRequest request, PlannerChartData chart, Site site,
        Target[] targets, CancellationToken token) {
        if (request == null || chart.Days.Count == 0) return null;
        if (request.Points is not { Length: >= 2 and <= 2048 } || request.Points.Any(point =>
                point is not { Length: 2 } || !double.IsFinite(point[0]) || !double.IsFinite(point[1])
                || point[0] is < 0 or >= 360 || point[1] is < -90 or > 90)
            || request.Points.Zip(request.Points.Skip(1)).Any(pair => pair.First[0] >= pair.Second[0]))
            throw new InvalidDataException("Expected sorted, distinct horizon azimuths and valid altitudes.");
        var points = request.Points.Select(point => (point[0], point[1])).ToArray();
        var start = chart.Interval.StartUtc;
        Func<double, (double, double)> track;
        if (request.Reference == "Lunar") {
            track = PlannerHorizon.ObserverTrack(site, start, Body.Moon);
        } else if (Enum.TryParse<Body>(request.Reference, out var body) && body.ToString() == request.Reference
            && (body == Body.Sun || Planets.Contains(body))) {
            track = PlannerHorizon.ObserverTrack(site, start, body);
        } else if (request.Reference?.StartsWith("target:", StringComparison.Ordinal) == true
            && int.TryParse(request.Reference.AsSpan("target:".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            && index < targets.Length) {
            var target = targets[index];
            track = PlannerHorizon.ObserverTrack(site, start, target.RaHours, target.DecDegrees);
        } else if (request.Reference == "saved-target" && request.Target is { IsValid: true } saved) {
            track = PlannerHorizon.ObserverTrack(site, start, saved.RaHours, saved.DecDegrees);
        } else throw new InvalidDataException("Choose a valid horizon reference.");

        var clock = Stopwatch.StartNew();
        var last = chart.Days[^1];
        double frameEnd = chart.Interval.DurationMinutes;
        double windowEnd = last.Windows.Dark.Count == 0 ? frameEnd
            : (last.Payload.FrameNoon - start).TotalMinutes + last.Windows.Dark[^1].End;
        var samples = PlannerHorizon.Project(frameEnd, windowEnd, track, azimuth => PlannerHorizon.AltitudeAt(points, azimuth),
            () => token.IsCancellationRequested);
        token.ThrowIfCancellationRequested();
        var rows = chart.Days.Select(day => {
            double offset = (day.Payload.FrameNoon - start).TotalMinutes;
            return new { darkMinutes = PlannerHorizon.ClearMinutes(samples, day.Windows.Dark, offset),
                         moonlessMinutes = PlannerHorizon.ClearMinutes(samples, day.Windows.Moonless, offset) };
        }).ToArray();
        return new { reference = request.Reference, rows, projectionMs = clock.Elapsed.TotalMilliseconds,
            samples = samples.TakeWhile(sample => sample.Minutes <= frameEnd)
                .Select(s => new[] { s.Minutes, Math.Round(s.Azimuth, 4), Math.Round(s.Altitude, 4), Math.Round(s.Horizon, 4) }) };
    }

    private static LunarAlertTarget[] AlertTargets(AlertRequest options, Body[] planets, Target[] targets) {
        if (options == null) return [];
        return (options.Occultations
                ? planets.Select(body => new LunarAlertTarget(body.ToString(), body.ToString(), body))
                : Enumerable.Empty<LunarAlertTarget>())
            .Concat(targets.Select(target => new LunarAlertTarget(target.Id ?? target.Name, target.Name,
                RightAscensionHours: target.RaHours, DeclinationDegrees: target.DecDegrees,
                ObjectType: target.ObjectType, Extent: target.Extent))
                .Where(target => options.Occultations && LunarAlertSearch.IsStellarType(target.ObjectType) ||
                    options.Proximity && LunarAlertSearch.IsExtendedTarget(target))).ToArray();
    }

    private static object AlertResult(LunarAlert alert) => new {
        id = alert.Target.Id, name = alert.Target.Name, start = alert.Start, closest = alert.Closest,
        end = alert.End, separationDegrees = alert.SeparationDegrees, edgeClearanceArcminutes = alert.EdgeClearanceArcminutes
    };

    private static string NextAlert(AlertRequest options, LunarAlertTarget[] choices, Site site, TimeZoneInfo zone,
        NightCalculator calculator, CancellationToken token) {
        var after = DateTimeOffset.FromUnixTimeMilliseconds(options.After.Value);
        var until = DateTimeOffset.FromUnixTimeMilliseconds(options.Until.Value);
        if (until <= after || until - after > TimeSpan.FromDays(7) || after.Year < 2 || until.Year >= 9999)
            throw new InvalidDataException("Choose a valid lunar-alert search interval of up to seven days.");
        bool HasNight(LunarAlert item) {
            try {
                var morning = ObservingNight.EndingDate(item.Closest, zone);
                calculator.Compute(ObservingNight.StartUtc(morning, zone));
                return true;
            } catch (NightException) {
                return false;
            }
        }
        var next = LunarAlertSearch.FindNext(choices, site, after, until, () => token.IsCancellationRequested,
            HasNight, options.Proximity ? options.Clearance : null);
        token.ThrowIfCancellationRequested();
        return JsonSerializer.Serialize(new { lunarAlert = next == null ? null : AlertResult(next) });
    }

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

    private static DateOnly Morning(string date) {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var morning)
            || morning.Year is < 2 or > 9998)
            throw new InvalidDataException("Choose a valid night-ending date in YYYY-MM-DD format.");
        return morning;
    }

    // Apply the browser's pending actions before sampling, in the same helper invocation.
    private static PlannerSession Resolve(Request request, TimeZoneInfo zone, out string notice) {
        notice = null;
        if (request.Session is not { } selection)
            return new PlannerSession(Morning(request.Date), zone, request.Nights);
        var session = ObservingClock.Open(DateTimeOffset.FromUnixTimeMilliseconds(selection.Instant), zone,
            request.Nights, request.Date == null ? null : Morning(request.Date));
        if (selection.Actions is not { Length: <= 64 }) throw new InvalidDataException("Invalid Planner actions.");
        foreach (var action in selection.Actions) {
            if (action is { Nights: >= 1 and <= PlannerSession.MaxNights, Date: null, Days: null, Tonight: null }) {
                session = session.Resize(action.Nights.Value, keepSelection: true);
                continue;
            }
            var before = session.SelectedUtc.Value;
            bool adjusted;
            if (action is { Days: -1 or 1, Date: null, Nights: null, Tonight: null }) {
                session = session.StepLocalDay(action.Days.Value, out adjusted);
            } else {
                var target = action switch {
                    { Date: not null, Days: null, Nights: null, Tonight: null } => Morning(action.Date),
                    { Tonight: long now, Date: null, Nights: null, Days: null } =>
                        ObservingNight.EndingDate(DateTimeOffset.FromUnixTimeMilliseconds(now), zone),
                    _ => throw new InvalidDataException("Invalid Planner action.")
                };
                session = session.NavigateLocal(target, out adjusted);
            }
            if (adjusted)
                notice = $"Clock change moved {TimeZoneInfo.ConvertTime(before, zone):HH:mm} to " +
                    $"{TimeZoneInfo.ConvertTime(session.SelectedUtc.Value, zone):HH:mm} at this site.";
        }
        if (session.FirstNight.Year is < 2 or > 9998) throw new InvalidDataException("Night outside the supported range.");
        return session;
    }

    internal static Func<string, CancellationToken, string> Open() => OpenWithCache(32, 10);

    internal static Func<string, CancellationToken, string> OpenWithCache(int capacity, int neighbours) {
        var cache = new CacheState(capacity, neighbours);
        return (input, token) => ComputeCore(input, token, cache);
    }

    internal static string Compute(string input, CancellationToken token) => ComputeCore(input, token, null);

    private static string ComputeCore(string input, CancellationToken token, CacheState cache) {
        var request = JsonSerializer.Deserialize<Request>(input) ?? throw new InvalidDataException("A night plan is required.");
        if (request.Orrery != null) return ObserveOrrery(request.Orrery);
        long calculationStarted = request.Measure ? Stopwatch.GetTimestamp() : 0;
        if (request.Nights is < 1 or > PlannerSession.MaxNights)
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
        if (targets.Length > PlannerTargetRules.MaximumPlotted || targets.Any(t => t is not { IsValid: true }))
            throw new InvalidDataException("Choose at most ten named J2000 targets with RA in [0, 24) hours and declination in [-90, 90] degrees.");
        var site = new Site(request.SiteLatitude, request.SiteLongitude, request.SiteElevation);
        var calculator = new NightCalculator(site, zone);
        var alerts = request.Alerts;
        if (alerts != null && (alerts.Clearance is < 1 or > LunarAlertSearch.MaximumClearanceArcminutes ||
            alerts.After.HasValue != alerts.Until.HasValue))
            throw new InvalidDataException("Choose valid lunar-alert settings.");
        var choices = AlertTargets(alerts, planets, targets);
        if (alerts?.After.HasValue == true) return NextAlert(alerts, choices, site, zone, calculator, token);
        var session = Resolve(request, zone, out var notice);
        var morning = session.FirstNight;
        var phaseBodies = planets.Where(body => body is Body.Mercury or Body.Venus).Prepend(Body.Moon).ToArray();
        // Tracks depend on coordinates and selected bodies. Labels, marker, range,
        // horizon and alert options are applied at assembly or rendering time.
        string trackKey = cache == null ? null : JsonSerializer.Serialize(new {
            planets, targets = targets.Select(target => new { target.RaHours, target.DecDegrees })
        });
        (PlannerNightKey, string) Key(DateOnly date) => (new PlannerNightKey(site, zone, date), trackKey);
        int hits = 0;
        DaySamples Samples(DateOnly date) {
            DaySamples Build() => SampleDay(ObservingNight.Interval(date, zone), site, calculator,
                planets, targets, phaseBodies, token);
            if (cache == null) return Build();
            var key = Key(date);
            if (cache.Tracks.Contains(key)) hits++;
            return cache.Tracks.Get(key, Build);
        }
        if (request.Warm) {
            if (cache == null) return JsonSerializer.Serialize(new { warmed = false, complete = true });
            var candidates = CacheWarmup.PlannerNights(morning, session.Nights, cache.Neighbours);
            var missing = CacheWarmup.Missing(candidates, date => cache.Tracks.Contains(Key(date)), 1).ToArray();
            foreach (var date in missing) {
                token.ThrowIfCancellationRequested();
                var payload = PlannerChart.NightAt(calculator, site, zone, ObservingNight.StartUtc(date, zone), cache.Nights);
                if (payload == null) cache.Tracks.Get(Key(date), () => null); // Remember polar gaps.
                else Samples(date);
            }
            return JsonSerializer.Serialize(new { warmed = missing.Length > 0, complete = missing.Length == 0,
                date = missing.Length > 0 ? (DateOnly?)missing[0] : null, cachedNights = cache.Tracks.Count });
        }
        var chart = PlannerChart.Calculate(session, site, token, cache?.Nights);
        var start = chart.Interval.StartUtc;
        var end = chart.Interval.EndUtc;
        var warning = chart.PolarStop is { } stop
            ? $"The Sun has no sunset-to-sunrise window for the night ending {stop:yyyy-MM-dd} at this site."
            : null;
        var chunks = chart.Days.Select(day => Samples(day.Morning)).ToArray();
        int count = chart.Samples == null ? 0 : checked((int)chart.Interval.DurationMinutes + 1);
        var times = Merge(chunks, day => day.Times, count);
        var moon = Merge(chunks, day => day.Moon, count);
        var moonIllumination = Merge(chunks, day => day.Illumination, count);
        var sun = Merge(chunks, day => day.Sun, count);
        var tracks = planets.Select((body, i) => new { id = body.ToString(), name = body.ToString(), kind = "planet",
            altitudes = Merge(chunks, day => day.Tracks[i], count) })
            .Concat(targets.Select((target, i) => new { id = target.Id, name = target.Name.Trim(), kind = "target",
                altitudes = Merge(chunks, day => day.Tracks[planets.Length + i], count) })).ToArray();
        var phases = phaseBodies.Select((body, i) => (body, i)).ToDictionary(pair => pair.body.ToString(),
            pair => Merge(chunks, day => day.Phases[pair.i], count));
        var lunarAlerts = chart.Days.Count == 0 ? [] : choices.SelectMany(choice =>
            LunarAlertSearch.Find(choice, site, start, end, () => token.IsCancellationRequested,
                alerts.Proximity ? alerts.Clearance : null)).OrderBy(item => item.Closest).Select(AlertResult).ToArray();
        token.ThrowIfCancellationRequested();
        var horizon = ProjectHorizon(request.Horizon, chart, site, targets, token);
        return JsonSerializer.Serialize(new {
            date = morning, nights = session.Nights, timeZone = request.TimeZone, start, end, times,
            instant = session.SelectedUtc?.ToUnixTimeMilliseconds(), notice,
            sun, moon, moonIllumination, tracks, phases, lunarAlerts, lunarAlertTargets = choices.Length,
            horizon,
            measurement = request.Measure ? new { calculationMs = Stopwatch.GetElapsedTime(calculationStarted).TotalMilliseconds,
                hits, misses = chunks.Length - hits, cachedNights = cache?.Tracks.Count ?? 0 } : null,
            events = chart.Days.SelectMany(d => d.Payload.Events).Where(e => e.Time <= end)
                .Select(e => new { band = e.Band, edge = e.Edge, time = e.Time }),
            rows = chart.Days.Select(day => {
                var p = day.Payload;
                var nextNoon = day.NextNoon;
                object[] Windows(IReadOnlyList<(double Start, double End)> intervals) => intervals.Select(v =>
                    (object)new { start = p.FrameNoon.AddMinutes(v.Start), end = p.FrameNoon.AddMinutes(v.End) }).ToArray();
                return new { date = day.Morning, sunset = p.Sunset, sunrise = p.Sunrise,
                    darkMinutes = day.Windows.DarkMinutes, moonlessMinutes = day.Windows.MoonlessMinutes,
                    dark = Windows(day.Windows.Dark), moonless = Windows(day.Windows.Moonless),
                    moonrise = p.Moon.Rise.Where(t => t >= p.FrameNoon && t < nextNoon), moonset = p.Moon.Set.Where(t => t >= p.FrameNoon && t < nextNoon),
                    midnightIllumination = p.MidnightIllumFraction, waxing = p.Waxing, limb = p.Limb };
            }), warning
        });
    }
}
