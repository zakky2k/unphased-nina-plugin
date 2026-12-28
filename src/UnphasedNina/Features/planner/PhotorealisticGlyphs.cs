// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NINA.Astrometry;
using Body = CosineKitty.Body;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features.planner {
    internal static partial class PhotorealisticGlyphs {
        internal static bool DrawBody(DrawingContext dc, NOVAS.Body body, Point centre, double radius,
            Brush ink, Brush background, BodyIllumination? phase, bool night, double altitude = double.PositiveInfinity) {
            return DrawSolarBody(dc, NightChartControl.SolarBody(body), centre, radius, ink, background, phase, night, altitude);
        }
    }
}
