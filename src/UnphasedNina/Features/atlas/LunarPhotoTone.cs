// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;

namespace Zakfo.Unphased.Features.atlas;

internal sealed record LunarLayerTone(int Brightness, int Contrast, int Saturation) {
    internal bool Valid => Brightness is >= -100 and <= 100 && Contrast is >= -100 and <= 100 && Saturation is >= 0 and <= 200;
    internal LunarPhotoTone.Grade CreateGrade() => LunarPhotoTone.Grade.From(Brightness, Contrast, Saturation);
}

internal sealed record LunarPhotoTone(int Luminance, int Brightness, int Contrast, int Saturation) {
    internal bool Valid => Luminance is >= 0 and <= 100 && Brightness is >= -100 and <= 100 &&
        Contrast is >= -100 and <= 100 && Saturation is >= 0 and <= 200;
    internal Grade CreateGrade() => Grade.From(Brightness, Contrast, Saturation);

    // Keep the curve in step with the Cache builder canvas. BGR samples use the same
    // display range as the photo caches. Composite tone operates on premultiplied bytes.
    internal readonly record struct Grade(double Exposure, double Contrast, double Saturation) {
        internal static Grade From(int brightness, int contrast, int saturation) =>
            new(Math.Pow(2, brightness / 100d), Math.Pow(2, contrast / 100d), saturation / 100d);

        private bool Neutral => Exposure == 1 && Contrast == 1 && Saturation == 1;

        internal Vector3 Apply(Vector3 color) {
            if (Neutral) return color;
            var (light, target, chroma) = Curve(color.Z / 255d, color.Y / 255d, color.X / 255d);
            return (color - new Vector3((float)(light * 255))) * (float)chroma + new Vector3((float)(target * 255));
        }

        internal void Apply(Span<byte> bgra, int index) {
            double alpha = bgra[index + 3];
            if (alpha == 0 || Neutral) return;
            double b = bgra[index] / alpha, g = bgra[index + 1] / alpha, r = bgra[index + 2] / alpha;
            var (light, target, chroma) = Curve(r, g, b);
            bgra[index] = Channel(b);
            bgra[index + 1] = Channel(g);
            bgra[index + 2] = Channel(r);

            byte Channel(double value) => (byte)Math.Clamp(Math.Round((target + (value - light) * chroma) * alpha), 0, alpha);
        }

        private (double Light, double Target, double Chroma) Curve(double r, double g, double b) {
            double light = .2126 * r + .7152 * g + .0722 * b;
            double distance = 2 * light - 1;
            double magnitude = Math.Abs(distance);
            double contrasted = .5 + .5 * distance * Contrast / (1 + (Contrast - 1) * magnitude);
            double target = contrasted * Exposure / (1 + (Exposure - 1) * contrasted);
            double low = light - Math.Min(r, Math.Min(g, b));
            double high = Math.Max(r, Math.Max(g, b)) - light;
            double chroma = Math.Min(Saturation, Math.Min(low > 0 ? target / low : double.PositiveInfinity,
                high > 0 ? (1 - target) / high : double.PositiveInfinity));
            return (light, target, chroma);
        }
    }
}
