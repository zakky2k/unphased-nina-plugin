// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, you can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features {
    /// <summary>How much lighter the printed photo goes, chosen per job rather than on screen.</summary>
    internal enum PrintBrighten { None, Light, Medium }

    /// <summary>What the printer gets, as chosen in the print dialog.</summary>
    internal sealed record PrintOptions(PrintBrighten Brighten, bool LabelOverride) {
        internal static readonly PrintOptions AsSeen = new(PrintBrighten.None, false);

        internal double Level => Brighten switch {
            PrintBrighten.Light => .25,
            PrintBrighten.Medium => .5,
            _ => 0
        };

        internal bool ChangesAnything => Brighten != PrintBrighten.None || LabelOverride;
    }

    internal static class PrintPicture {
        /// <summary>
        /// Lighten a bitmap for paper. A photographic moon prints dark because a screen is lit from
        /// behind and paper is not, so lifting the mid-tones more than the highlights is what reads
        /// as "lighter" without blowing out the bright terrain: that is a gamma lift, not a gain.
        /// The letters are deliberately kept out of this pass - the atlas brightens its ground and
        /// redraws its labels on top at full contrast.
        /// </summary>
        internal static BitmapSource Lighten(BitmapSource source, double level) {
            if (level <= 0) return source;
            double gamma = 1 / (1 + level);
            var table = new byte[256];
            for (int i = 0; i < 256; i++) table[i] = (byte)Math.Round(255 * Math.Pow(i / 255.0, gamma));

            // Un-premultiply first: the layers are Pbgra32, and lifting a channel that already has
            // alpha multiplied into it darkens the soft edge of the disc instead of lightening it.
            var straight = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int stride = straight.PixelWidth * 4;
            var pixels = new byte[stride * straight.PixelHeight];
            straight.CopyPixels(pixels, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4) {
                pixels[i] = table[pixels[i]];
                pixels[i + 1] = table[pixels[i + 1]];
                pixels[i + 2] = table[pixels[i + 2]];
            }
            var lifted = BitmapSource.Create(straight.PixelWidth, straight.PixelHeight, straight.DpiX, straight.DpiY,
                PixelFormats.Bgra32, null, pixels, stride);
            lifted.Freeze();
            return lifted;
        }
    }
}
