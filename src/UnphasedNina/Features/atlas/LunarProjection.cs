// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using System.Windows;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    internal readonly struct LunarProjection {
        internal LunarAtlasGeometry Geometry { get; }
        internal Vector3 Up { get; }
        internal Vector3 Right { get; }
        private readonly float distance;
        private readonly float tangent;

        internal LunarProjection(LunarAtlasGeometry geometry, bool horizonUp) {
            Geometry = geometry;
            Up = horizonUp ? geometry.Horizon : geometry.North;
            Right = Vector3.Cross(Up, geometry.Observer);
            distance = (float)(geometry.ObserverDistanceKm / LunarAtlasGeometry.RadiusKm);
            tangent = 1 / MathF.Sqrt(distance * distance - 1);
        }

        internal static Vector3 Direction(double latitude, double longitude) {
            double lat = latitude * Math.PI / 180, lon = longitude * Math.PI / 180;
            return new((float)(Math.Cos(lat) * Math.Cos(lon)), (float)(Math.Cos(lat) * Math.Sin(lon)),
                (float)Math.Sin(lat));
        }

        internal bool TryProject(Vector3 direction, out Point normalized) {
            float z = Vector3.Dot(direction, Geometry.Observer);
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
            float slope2 = r2 * tangent * tangent;
            float z = (distance * slope2 + MathF.Sqrt(1 - r2)) / (1 + slope2);
            normal = Geometry.Observer * z + (Right * x - Up * y) * ((distance - z) * tangent);
            emission = z - 1 / distance;
            return true;
        }
    }
}
