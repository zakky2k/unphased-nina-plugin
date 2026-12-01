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
        /// behind and paper is not. The lift is a plain gain, so the percentage on the dialog is the
        /// percentage on the sheet: every tone goes up by that much, and only the already-white
        /// highlands run out of room at the top. A gamma lift was tried first and was too strong where
        /// it matters least - at "+25 %" it moved a shadow tone by over half again while the lit
        /// terrain barely moved, which flattened the terminator and the dark side while leaving the
        /// crater detail alone. A gain keeps the ratio between the shadowed and the lit ground, so the
        /// difference the shadow slider sets survives the trip to paper. The lettering is kept out of
        /// this pass: the atlas brightens its ground, shading included, and redraws its outlines, grid
        /// and labels on top exactly as drawn.
        /// </summary>
        internal static BitmapSource Lighten(BitmapSource source, double level) {
            if (level <= 0) return source;
            var table = new byte[256];
            for (int i = 0; i < 256; i++) table[i] = (byte)Math.Min(255, Math.Round(i * (1 + level)));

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
