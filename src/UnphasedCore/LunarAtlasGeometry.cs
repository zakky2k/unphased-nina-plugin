// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using CosineKitty;

namespace Zakfo.Unphased.Core;

/// <summary>Apparent viewing geometry in the Moon's mean body-fixed frame.</summary>
public readonly record struct LunarAtlasGeometry(
    Vector3 Observer, Vector3 Sun, Vector3 North, Vector3 Horizon, Vector3 EquatorialNorth,
    double ObserverDistanceKm) {
    public const double RadiusKm = 1737.4;
    private const double AuKm = 149597870.7;
    private const double LightAuPerDay = 173.1446326846693;
    private const double Radians = Math.PI / 180;

    public double IlluminatedFraction => (1 + Math.Clamp(Vector3.Dot(Observer, Sun), -1, 1)) / 2.0;

    public static LunarAtlasGeometry Calculate(DateTimeOffset instant, Site site) {
        var time = new AstroTime(instant.UtcDateTime);
        var observer = new Observer(site.Lat, site.Lon, site.Elev);
        var station = Astronomy.ObserverVector(time, observer, EquatorEpoch.J2000);
        var earth = Astronomy.HelioVector(Body.Earth, time);
        var receiver = earth + station;
        var emission = time;
        var moon = earth + Astronomy.GeoMoon(time);
        // The endpoints share heliocentric axes, but have different timestamps.
        AstroVector ToReceiver(AstroVector from) =>
            new(receiver.x - from.x, receiver.y - from.y, receiver.z - from.z, from.t);
        for (int i = 0; i < 2; i++) {
            emission = time.AddDays(-ToReceiver(moon).Length() / LightAuPerDay);
            moon = Astronomy.HelioVector(Body.Earth, emission) + Astronomy.GeoMoon(emission);
        }
        var toObserver = ToReceiver(moon);
        // In the heliocentric frame the Sun is at the origin. The lunar pole and
        // prime meridian are evaluated at emission time, in the same J2000 frame.
        var axis = Astronomy.RotationAxis(Body.Moon, emission);
        var pole = Unit(axis.north);
        double ra = axis.ra * 15 * Radians;
        double spin = axis.spin * Radians;
        var node = new Vector3((float)-Math.Sin(ra), (float)Math.Cos(ra), 0);
        var equator = Vector3.Cross(pole, node);
        var prime = node * (float)Math.Cos(spin) + equator * (float)Math.Sin(spin);
        var east = Vector3.Cross(pole, prime);

        Vector3 BodyFixed(AstroVector direction) {
            var unit = Unit(direction);
            return Vector3.Normalize(new(Vector3.Dot(unit, prime), Vector3.Dot(unit, east), Vector3.Dot(unit, pole)));
        }

        var view = BodyFixed(toObserver);
        var north = Vector3.Normalize(Project(Vector3.UnitZ, view));
        var zenith = BodyFixed(Astronomy.RotateVector(Astronomy.Rotation_HOR_EQJ(time, observer),
            new AstroVector(0, 0, 1, time)));
        var equatorialPole = BodyFixed(Astronomy.RotateVector(Astronomy.Rotation_EQD_EQJ(time),
            new AstroVector(0, 0, 1, time)));
        return new(view, BodyFixed(new AstroVector(-moon.x, -moon.y, -moon.z, emission)),
            north, HorizonUp(zenith, view, north), Vector3.Normalize(Project(equatorialPole, view)),
            toObserver.Length() * AuKm);
    }

    private static Vector3 Unit(AstroVector v) => Vector3.Normalize(new((float)v.x, (float)v.y, (float)v.z));
    private static Vector3 Project(Vector3 v, Vector3 observer) => v - Vector3.Dot(v, observer) * observer;

    internal static Vector3 HorizonUp(Vector3 zenith, Vector3 view, Vector3 north) {
        var projected = Project(zenith, view);
        float distance = projected.Length();
        // At zenith/nadir the parallactic angle is undefined. Fade toward lunar
        // north within half a degree, damping all directions at the singularity.
        float blend = Math.Clamp(distance / 0.008726535f, 0, 1);
        if (blend >= 1) return projected / distance;
        var right = Vector3.Cross(north, view);
        float angle = MathF.Atan2(Vector3.Dot(projected, right), Vector3.Dot(projected, north));
        angle *= blend * blend * (3 - 2 * blend);
        return north * MathF.Cos(angle) + right * MathF.Sin(angle);
    }
}
