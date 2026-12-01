// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, you can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zakfo.Unphased.Features {
    /// <summary>How much lighter the printed photo goes, chosen per job rather than on screen.</summary>
    internal enum PrintBrighten { None, Light, Medium }

    /// <summary>
    /// Which way the paper goes. Its own name rather than System.Printing's, because the views also
    /// have to lay the page out in that shape before the printer is involved.
    /// </summary>
    internal enum PrintOrientation { Landscape, Portrait }

    /// <summary>What the printer gets, as chosen in the print dialog.</summary>
    internal sealed record PrintOptions(PrintBrighten Brighten, bool LabelOverride,
        PrintOrientation Orientation = PrintOrientation.Landscape) {
        internal static readonly PrintOptions AsSeen = new(PrintBrighten.None, false);

        internal double Level => Brighten switch {
            PrintBrighten.Light => .12,
            PrintBrighten.Medium => .25,
            _ => 0
        };

        /// <summary>
        /// A4 at screen resolution, the paper the preview draws before the printer says otherwise.
        /// The preview has to draw the same shape the page will be, so the orientation lives here too.
        /// </summary>
        internal Size Paper => Orientation == PrintOrientation.Portrait
            ? new Size(794, 1122)
            : new Size(1122, 794);
    }

    internal static class PrintPicture {
        /// <summary>
        /// Apply the requested gain to the ground colors, preserving transparency. The Atlas
        /// adds the geometric night and terrain shadows after the gain, followed by the ink.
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
