// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using NUnit.Framework;
using Zakfo.Unphased.Core;

namespace UnphasedCore.Tests;

public class LunarAtlasGeometryTests {
    // JPL Horizons DE441 / MOON_ME, observer table quantities 4,10,14,15,16,17.
    private const double Degrees = 180 / Math.PI;

    [TestCase(false, 19, 18, .81839, 354.616242, 3.833235, 164.605028, -1.051820, 270.88, 345.5852, 256.861749, -16.194709)]
    [TestCase(true, 19, 18, 1.02127, 356.073566, 2.840531, 164.605028, -1.051820, 263.90, 345.2470, 133.179307, -20.881028)]
    [TestCase(false, 26, 6, 50.58717, 356.055237, -4.736223, 85.453488, -.886989, 250.57, 341.4051, 17.146513, -21.241329)]
    [TestCase(true, 26, 6, 51.21663, 356.759278, -6.236664, 85.453486, -.886989, 250.66, 341.3978, 29.981381, 31.564782)]
    [TestCase(false, 27, 12, 65.15783, 357.911449, -5.655386, 70.261493, -.851769, 257.01, 346.0980, 74.357670, 17.244397)]
    [TestCase(true, 27, 12, 64.41340, 357.045723, -7.344054, 70.261493, -.851769, 256.97, 345.6455, 315.572408, 16.079750)]
    [TestCase(false, 31, 18, 98.26151, 3.895188, -4.126334, 18.677064, -.724120, 292.85, 10.2636, 93.167019, 34.345701)]
    [TestCase(true, 31, 18, 97.84614, 2.337190, -5.048514, 18.677066, -.724120, 294.10, 9.7677, 299.341013, -1.585646)]
    public void MatchesHorizons(bool sydney, int day, int hour, double illumination, double observerLon,
        double observerLat, double sunLon, double sunLat, double brightLimbPa, double polePa, double azimuth, double altitude) {
        var site = sydney ? new Site(-33.8688, 151.2093, 50) : new Site(50.0755, 14.4378, 250);
        var instant = new DateTimeOffset(2026, 1, day, hour, 0, 0, TimeSpan.Zero);
        var geometry = LunarAtlasGeometry.Calculate(instant, site);
        double PositionAngle(Vector3 direction) => Math.Atan2(
            Vector3.Dot(direction, Vector3.Cross(geometry.Observer, geometry.EquatorialNorth)),
            Vector3.Dot(direction, geometry.EquatorialNorth)) * Degrees;
        double Longitude(Vector3 vector) => Math.Atan2(vector.Y, vector.X) * Degrees;
        double Latitude(Vector3 vector) => Math.Asin(vector.Z) * Degrees;
        double az = azimuth / Degrees, alt = altitude / Degrees, lat = site.Lat / Degrees;
        double zenithPa = Math.Atan2(-Math.Cos(lat) * Math.Sin(az),
            Math.Sin(lat) * Math.Cos(alt) - Math.Cos(lat) * Math.Cos(az) * Math.Sin(alt)) * Degrees;
        static double Delta(double actual, double expected) => Math.IEEERemainder(actual - expected, 360);
        var deltas = new[] {
            100 * geometry.IlluminatedFraction - illumination,
            Delta(Longitude(geometry.Observer), observerLon), Latitude(geometry.Observer) - observerLat,
            Delta(Longitude(geometry.Sun), sunLon), Latitude(geometry.Sun) - sunLat,
            Delta(PositionAngle(geometry.Sun), brightLimbPa), Delta(PositionAngle(geometry.North), polePa),
            Delta(PositionAngle(geometry.Horizon), zenithPa)
        };
        TestContext.WriteLine($"{(sydney ? "Sydney" : "Prague")} {instant:u}  " +
            string.Join("  ", deltas.Select(d => d.ToString("+0.00000;-0.00000;0", System.Globalization.CultureInfo.InvariantCulture))));
        Assert.Multiple(() => {
            Assert.That(deltas[0], Is.EqualTo(0).Within(.015), "illuminated percentage");
            Assert.That(deltas[1], Is.EqualTo(0).Within(.025), "observer longitude");
            Assert.That(deltas[2], Is.EqualTo(0).Within(.025), "observer latitude");
            Assert.That(deltas[3], Is.EqualTo(0).Within(.025), "solar longitude");
            Assert.That(deltas[4], Is.EqualTo(0).Within(.025), "solar latitude");
            Assert.That(deltas[5], Is.EqualTo(0).Within(.075), "bright-limb position angle");
            Assert.That(deltas[6], Is.EqualTo(0).Within(.025), "lunar pole position angle");
            Assert.That(deltas[7], Is.EqualTo(0).Within(.025), "zenith position angle");
        });
    }
}
