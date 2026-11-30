// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Media;

namespace Zakfo.Unphased.Features.planner {
    /// <summary>
    /// The Imaging toolbar mark, drawn in a 100 × 100 view box and filled by N.I.N.A.'s theme.
    /// </summary>
    internal static class PlannerIcon {
        private const string HorizonPath = "M28,86 L39,81 45,84 51,79 58,84 65,81 72,86 V90 H28 Z";

        internal static GeometryGroup Create() {
            var badge = Ring(new Point(50, 50), 50, 4.5);
            var moonTransform = new Matrix(1, 0, 0, 0.99225003, 0, 0.40299892);
            var moon = Ring(new Point(50, 34), 18, 3.2);
            moon.Transform = new MatrixTransform(moonTransform);
            var crescent = Geometry.Parse("M50,16 A18,18 0 0 1 50,52 A30,30 0 0 0 50,16 Z").Clone();
            crescent.Transform = new MatrixTransform(
                new Matrix(1.09300554, 0, 0, 0.98437613, -6.32437515, 0.81244087) * moonTransform);

            // The host gives the entire path one fill. Use the SVG's thin stroke as filled geometry.
            var altitude = Geometry.Parse("M13,78 C24,57 34,34 50,34 C66,34 76,57 87,78")
                .GetWidenedPathGeometry(new Pen(Brushes.White, 2.046875) {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                });

            var horizonTransform = new Matrix(1.28535908, 0, 0, 1.02537274, -14.40745411, -2.00444794);
            var horizon = Geometry.Parse(HorizonPath).Clone();
            horizon.Transform = new MatrixTransform(
                horizonTransform * new Matrix(1.14800607, 0, 0, 1.04947208, -7.37975805, -7.81449212));
            var reflectedHorizon = Geometry.Parse(HorizonPath).Clone();
            reflectedHorizon.Transform = new MatrixTransform(
                horizonTransform * new Matrix(-1.03945926, 0.00149036, -0.00178861, -1.24748294, 104.17380795, 195.55032465));
            var star = Geometry.Parse("M77,17 79,23 85,25 79,27 77,33 75,27 69,25 75,23 Z");

            Geometry artwork = badge;
            foreach (var shape in new[] { moon, crescent, altitude, horizon, reflectedHorizon, star }) {
                artwork = Geometry.Combine(artwork, shape, GeometryCombineMode.Union, null);
            }

            var icon = new GeometryGroup {
                Children = new GeometryCollection { artwork }
            };
            // The host composes dockables on a background thread and renders them on the UI thread.
            icon.Freeze();
            return icon;
        }

        private static Geometry Ring(Point center, double radius, double thickness) {
            return new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(center, radius, radius),
                new EllipseGeometry(center, radius - thickness, radius - thickness));
        }
    }
}
