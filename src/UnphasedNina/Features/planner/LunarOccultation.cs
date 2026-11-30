// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CosineKitty;
using NINA.Astrometry;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.planner {
    internal sealed record LunarOccultation(OverlayChoice Choice, DateTimeOffset Start, DateTimeOffset Closest,
        DateTimeOffset End, double SeparationDegrees, double? EdgeClearanceArcminutes = null) {
        internal TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Local;
        private DateTimeOffset ClockTime(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, TimeZone);

        internal string Details => EdgeClearanceArcminutes is { } clearance ? DeepSkyDetails(clearance)
            : $"Lunar occultation · {Choice.Name}\n"
            + $"Predicted start: {ClockTime(Start):ddd HH:mm:ss}\n"
            + $"Closest: {ClockTime(Closest):ddd HH:mm:ss} · {SeparationDegrees * 60:0.##}′ separation\n"
            + $"Predicted end: {ClockTime(End):ddd HH:mm:ss}";

        private string DeepSkyDetails(double clearance) {
            var distance = clearance < 0 ? "estimated overlap" : $"{clearance:0.##}′ estimated clearance";
            return $"Moon near deep-sky target · {Choice.Name}\n"
                + $"Enters range: {ClockTime(Start):ddd HH:mm:ss}\n"
                + $"Closest: {ClockTime(Closest):ddd HH:mm:ss} · {distance} ({SeparationDegrees * 60:0.##}′ centre separation)\n"
                + $"Leaves range: {ClockTime(End):ddd HH:mm:ss}";
        }
    }

    internal static class LunarOccultationSearch {
        internal const int MaximumClearanceArcminutes = 300;
        private const double MoonRadiusKm = 1737.4;
        private const double Degrees = 180 / Math.PI;
        private const double SampleSeconds = 10 * 60;
        private const double PaddingSeconds = 2 * 60 * 60;

        private readonly record struct Position(AstroVector Moon, AstroVector Target, double RadiusDegrees,
            double RightAscension, double Declination);

        internal static bool IsStellarTarget(FramingTarget target) =>
            string.Equals(target?.ObjectType?.Trim(), "1STAR", StringComparison.OrdinalIgnoreCase);

        internal static bool IsExtendedType(string objectType) => objectType?.Trim().ToUpperInvariant() is
            "GALXY" or "GALCL" or "BRTNB" or "DRKNB" or "PLNNB" or "SNREM" or "GLOCL" or "OPNCL" or "CL+NB"
            or "LMCDN" or "SMCDN" or "GX+DN" or "LMCGC" or "SMCGC" or "GX+GC" or "LMCOC" or "SMCOC"
            or "LMCCN" or "SMCCN" or "G+C+N" or "ASTER";

        internal static bool IsExtendedTarget(FramingTarget target) =>
            target?.Extent?.IsValid == true && IsExtendedType(target.ObjectType);

        internal static IReadOnlyList<LunarOccultation> Find(OverlayChoice choice, Site site, DateTimeOffset first,
            DateTimeOffset last, Func<bool> cancelled, int? clearanceArcminutes = null) =>
            Find(choice, site, first, last, cancelled, SampleSeconds, null, clearanceArcminutes);

        internal static LunarOccultation FindNext(IReadOnlyList<OverlayChoice> choices, Site site, DateTimeOffset after,
            DateTimeOffset until, Func<bool> cancelled, Func<LunarOccultation, bool> canShow, int? clearanceArcminutes = null) {
            const int chunkDays = 7;
            // Coarser discovery still refines the local minimum and both contacts at full precision.
            const double discoverySeconds = 30 * 60;
            if (choices.Count == 0) return null;
            for (var start = after; start < until && !cancelled();) {
                var end = start.AddDays(chunkDays);
                if (end > until) end = until;
                var moonPositions = new Dictionary<DateTimeOffset, Equatorial>();
                var events = new List<LunarOccultation>();
                foreach (var choice in choices) {
                    if (cancelled()) return null;
                    events.AddRange(Find(choice, site, start, end, cancelled, discoverySeconds, moonPositions, clearanceArcminutes));
                }
                if (cancelled()) return null;
                var next = events.OrderBy(occurrence => occurrence.Closest)
                    .FirstOrDefault(occurrence => occurrence.Closest >= after.AddSeconds(1) && canShow(occurrence));
                if (next != null) return next;
                start = end;
            }
            return null;
        }

        private static IReadOnlyList<LunarOccultation> Find(OverlayChoice choice, Site site, DateTimeOffset first,
            DateTimeOffset last, Func<bool> cancelled, double discoverySeconds,
            Dictionary<DateTimeOffset, Equatorial> moonPositions, int? clearanceArcminutes) {
            var (body, radiusKm) = Planet(choice.Planet);
            var target = choice.Target;
            var extent = clearanceArcminutes is >= 1 and <= MaximumClearanceArcminutes && IsExtendedTarget(target) ? target.Extent : null;
            bool proximity = extent != null;
            if (last <= first || (body == Body.Invalid && !IsStellarTarget(target) && !proximity))
                return Array.Empty<LunarOccultation>();

            var observer = new Observer(site.Lat, site.Lon, site.Elev);
            double duration = (last - first).TotalSeconds;
            double ra = (extent?.RightAscensionHours ?? target?.RightAscensionHours ?? 0) * 15 / Degrees;
            double dec = (extent?.DeclinationDegrees ?? target?.DeclinationDegrees ?? 0) / Degrees;
            double x = Math.Cos(ra) * Math.Cos(dec), y = Math.Sin(ra) * Math.Cos(dec), z = Math.Sin(dec);
            double targetRadius = proximity ? extent.LongestDiameterArcseconds / 7200 : 0;
            double threshold = proximity ? clearanceArcminutes.Value / 60.0 : 0;
            Position At(double seconds) {
                var instant = first.AddSeconds(seconds);
                var time = new AstroTime(instant.UtcDateTime);
                if (moonPositions == null || !moonPositions.TryGetValue(instant, out var moon)) {
                    moon = Astronomy.Equator(Body.Moon, time, observer, EquatorEpoch.OfDate, Aberration.Corrected);
                    moonPositions?.Add(instant, moon);
                }
                double moonRadius = AngularRadius(MoonRadiusKm, moon.dist);
                if (body != Body.Invalid) {
                    var planet = Astronomy.Equator(body, time, observer, EquatorEpoch.OfDate, Aberration.Corrected);
                    return new(moon.vec, planet.vec, moonRadius + AngularRadius(radiusKm, planet.dist), planet.ra, planet.dec);
                }

                var equatorial = new AstroVector(x, y, z, time);
                var ofDate = Astronomy.RotateVector(Astronomy.Rotation_EQJ_EQD(time), equatorial);
                var sphere = Astronomy.EquatorFromVector(ofDate);
                return new(moon.vec, ofDate, moonRadius + targetRadius, sphere.ra, sphere.dec);
            }

            double Separation(double seconds) {
                var position = At(seconds);
                return Astronomy.AngleBetween(position.Moon, position.Target);
            }

            double Gap(double seconds) {
                var position = At(seconds);
                return Astronomy.AngleBetween(position.Moon, position.Target) - position.RadiusDegrees - threshold;
            }

            var events = new List<LunarOccultation>();
            double lower = -PaddingSeconds, upper = duration + PaddingSeconds;
            double before = Gap(lower), at = Gap(lower + discoverySeconds);
            for (double sample = lower + discoverySeconds; sample <= upper - discoverySeconds; sample += discoverySeconds) {
                if (cancelled()) return Array.Empty<LunarOccultation>();
                double after = Gap(sample + discoverySeconds);
                if (at < before && at <= after) {
                    double overlap = Minimum(Gap, sample - discoverySeconds, sample + discoverySeconds);
                    if (Gap(overlap) < 0) {
                        // A large target can enter the threshold well before the chart starts.
                        double contactPadding = proximity ? 48 * 60 * 60 : 0;
                        double contactStep = proximity ? 30 * 60 : SampleSeconds;
                        double? start = Contact(Gap, overlap, lower - contactPadding, -contactStep);
                        double? end = Contact(Gap, overlap, upper + contactPadding, contactStep);
                        if (start is { } ingress && end is { } egress) {
                            double closest = proximity ? overlap : Minimum(Separation, ingress, egress);
                            if (closest >= 0 && closest <= duration) {
                                var position = At(closest);
                                double altitude = Astronomy.Horizon(position.Target.t, observer, position.RightAscension,
                                    position.Declination, Refraction.None).altitude;
                                if (altitude >= 0 && (!proximity || MoonAboveHorizon(position, observer, targetRadius))) {
                                    double separation = Astronomy.AngleBetween(position.Moon, position.Target);
                                    events.Add(new(choice, first.AddSeconds(ingress), first.AddSeconds(closest),
                                        first.AddSeconds(egress), separation,
                                        proximity ? (separation - position.RadiusDegrees) * 60 : null));
                                }
                            }
                        }
                    }
                }
                before = at;
                at = after;
            }
            return events;
        }

        private static double AngularRadius(double radiusKm, double distanceAu) =>
            Math.Asin(radiusKm / (distanceAu * Astronomy.KM_PER_AU)) * Degrees;

        private static bool MoonAboveHorizon(Position position, Observer observer, double targetRadius) {
            var moon = Astronomy.EquatorFromVector(position.Moon);
            var altitude = Astronomy.Horizon(position.Moon.t, observer, moon.ra, moon.dec, Refraction.None).altitude;
            return altitude + position.RadiusDegrees - targetRadius >= 0;
        }

        private static double Minimum(Func<double, double> measure, double start, double end) {
            while (end - start > 0.5) {
                double third = (end - start) / 3;
                if (measure(start + third) <= measure(end - third)) end -= third;
                else start += third;
            }
            return (start + end) / 2;
        }

        private static double? Contact(Func<double, double> gap, double inside, double limit, double step) {
            double outside = inside;
            do {
                if (outside == limit) return null;
                outside = step < 0 ? Math.Max(limit, outside + step) : Math.Min(limit, outside + step);
            } while (gap(outside) < 0);

            while (Math.Abs(inside - outside) > 0.5) {
                double middle = (inside + outside) / 2;
                if (gap(middle) < 0) inside = middle;
                else outside = middle;
            }
            return (inside + outside) / 2;
        }

        // Approximate disc radii in kilometres. Saturn's rings and lunar limb relief are omitted.
        private static (Body Body, double RadiusKm) Planet(NOVAS.Body? body) => body switch {
            NOVAS.Body.Mercury => (Body.Mercury, 2439.7),
            NOVAS.Body.Venus => (Body.Venus, 6051.8),
            NOVAS.Body.Mars => (Body.Mars, 3389.5),
            NOVAS.Body.Jupiter => (Body.Jupiter, 69911),
            NOVAS.Body.Saturn => (Body.Saturn, 58232),
            NOVAS.Body.Uranus => (Body.Uranus, 25362),
            NOVAS.Body.Neptune => (Body.Neptune, 24622),
            _ => (Body.Invalid, 0)
        };
    }
}
