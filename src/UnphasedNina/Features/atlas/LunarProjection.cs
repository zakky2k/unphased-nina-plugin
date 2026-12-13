// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using System.Windows;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>A Moon-fixed camera centre. Screen up is lunar north along its meridian.</summary>
    internal readonly record struct LunarGlobeView(double Latitude, double Longitude) {
        internal static LunarGlobeView FromObserver(Vector3 observer) => new(
            Math.Asin(Math.Clamp(observer.Z, -1, 1)) * 180 / Math.PI,
            Math.Atan2(observer.Y, observer.X) * 180 / Math.PI);

        internal LunarGlobeView Drag(System.Windows.Vector delta, double diskRadius) {
            double degreesPerPixel = 90 / Math.Max(1, diskRadius);
            return new(Math.Clamp(Latitude + delta.Y * degreesPerPixel, -90, 90),
                Math.IEEERemainder(Longitude - delta.X * degreesPerPixel, 360));
        }
    }

    internal readonly struct LunarProjection {
        internal LunarAtlasGeometry Geometry { get; }
        internal Vector3 ViewDirection { get; }
        internal bool IsGlobe { get; }
        internal Vector3 Up { get; }
        internal Vector3 Right { get; }
        internal double RadiusKm { get; }
        internal float DistanceRadii => distance;
        private readonly float distance;
        private readonly float tangent;

        internal LunarProjection(LunarAtlasGeometry geometry, bool horizonUp, LunarGlobeView? globe = null,
            double radiusKm = LunarAtlasGeometry.RadiusKm) {
            RadiusKm = radiusKm;
            Geometry = geometry;
            IsGlobe = globe.HasValue;
            if (globe is { } view) {
                ViewDirection = Direction(view.Latitude, view.Longitude);
                // The meridian tangent gives a stable north-up basis even at either pole.
                Up = Direction(view.Latitude + 90, view.Longitude);
            } else {
                ViewDirection = geometry.Observer;
                Up = horizonUp ? geometry.Horizon : geometry.North;
            }
            Right = Vector3.Cross(Up, ViewDirection);
            distance = (float)(geometry.ObserverDistanceKm / radiusKm);
            tangent = 1 / MathF.Sqrt(distance * distance - 1);
        }

        internal static Vector3 Direction(double latitude, double longitude) {
            double lat = latitude * Math.PI / 180, lon = longitude * Math.PI / 180;
            return new((float)(Math.Cos(lat) * Math.Cos(lon)), (float)(Math.Cos(lat) * Math.Sin(lon)),
                (float)Math.Sin(lat));
        }

        internal bool TryProject(Vector3 direction, out Point normalized) {
            float z = Vector3.Dot(direction, ViewDirection);
            float scale = 1 / ((distance - z) * tangent);
            normalized = new(Vector3.Dot(direction, Right) * scale, -Vector3.Dot(direction, Up) * scale);
            return z >= 1 / distance;
        }

        internal bool TryNormalAt(float x, float y, out Vector3 normal, out float emission) {
            float r2 = x * x + y * y;
            if (r2 > 1) {
                normal = default;
                emission = 0;
                return false;
            }
            float z = AxialAt(r2);
            normal = ViewDirection * z + (Right * x - Up * y) * ((distance - z) * tangent);
            emission = z - 1 / distance;
            return true;
        }

        internal bool MayContainDaylight(Rect bounds) => MayContainSunAbove(bounds, 0);

        internal bool MayContainSunAbove(Rect bounds, float minimumIncidence) {
            if (IsGlobe) return true;
            float minX = (float)bounds.Left, maxX = (float)bounds.Right;
            float minY = (float)bounds.Top, maxY = (float)bounds.Bottom;
            float nearX = Math.Max(0, Math.Max(minX, -maxX)), nearY = Math.Max(0, Math.Max(minY, -maxY));
            float nearR2 = nearX * nearX + nearY * nearY;
            if (nearR2 > 1 + 1e-6f) return false;
            float farX = Math.Max(Math.Abs(minX), Math.Abs(maxX)), farY = Math.Max(Math.Abs(minY), Math.Abs(maxY));
            float nearZ = AxialAt(Math.Min(1, nearR2)), farZ = AxialAt(Math.Min(1, farX * farX + farY * farY));
            var sun = Geometry.Sun;
            float axial = Vector3.Dot(sun, ViewDirection), x = Vector3.Dot(sun, Right), y = -Vector3.Dot(sun, Up);
            float screen = Math.Max(x * minX, x * maxX) + Math.Max(y * minY, y * maxY);
            // Bound the axial and screen terms separately. A rectangle crossing the limb
            // can overestimate daylight, but the bound must never discard a lit pixel.
            float upper = axial * (axial >= 0 ? nearZ : farZ)
                + screen * ((distance - (screen >= 0 ? farZ : nearZ)) * tangent);
            return upper >= minimumIncidence - 1e-6f;
        }

        private float AxialAt(float radiusSquared) {
            float slope2 = radiusSquared * tangent * tangent;
            return (distance * slope2 + MathF.Sqrt(1 - radiusSquared)) / (1 + slope2);
        }
    }
}
