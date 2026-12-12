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
    internal static class PhotorealisticGlyphs {
        private const int MoonSprite = 1;
        private static readonly (double Altitude, Color Transmission)[] LunarColourStops = {
            (0, Color.FromRgb(236, 99, 63)),
            (7, Color.FromRgb(255, 159, 104)),
            (15, Color.FromRgb(255, 222, 145)),
            (23, Colors.White)
        };

        // Sprite bounds in the generated atlas, ordered from left to right and top to bottom.
        private static readonly Int32Rect[] Bounds = {
            new(9, 76, 247, 247), new(269, 84, 229, 228), new(516, 84, 220, 227),
            new(755, 84, 225, 228), new(1005, 83, 235, 232),
            new(11, 380, 242, 244), new(256, 409, 254, 174), new(511, 382, 231, 235),
            new(753, 383, 224, 235), new(987, 371, 260, 258),
            new(12, 680, 241, 227), new(258, 671, 240, 246), new(506, 680, 244, 237),
            new(751, 674, 240, 242), new(993, 669, 247, 247),
            new(36, 962, 199, 217), new(257, 959, 245, 233), new(510, 949, 234, 241),
            new(760, 987, 198, 156), new(990, 954, 253, 240)
        };

        private static readonly Lazy<BitmapSource[]> Colour = new(() => Load(night: false));
        private static readonly Lazy<BitmapSource[]> Red = new(() => Load(night: true));
        private static readonly Lazy<BitmapSource[]> LowMoon = new(() => LunarColourStops
            .Select(stop => TintMoon(Colour.Value[MoonSprite], stop.Transmission)).ToArray());

        internal static bool DrawBody(DrawingContext dc, NOVAS.Body body, Point centre, double radius,
            Brush ink, Brush background, BodyIllumination? phase, bool night, double altitude = double.PositiveInfinity) {
            return DrawSolarBody(dc, NightChartControl.SolarBody(body), centre, radius, ink, background, phase, night, altitude);
        }

        internal static bool DrawSolarBody(DrawingContext dc, Body body, Point centre, double radius,
            Brush ink, Brush background, BodyIllumination? phase, bool night, double altitude) {
            int index = body switch {
                Body.Sun => 0,
                Body.Moon => MoonSprite,
                Body.Mercury => 2,
                Body.Venus => 3,
                Body.Mars => 4,
                Body.Jupiter => 5,
                Body.Saturn => 6,
                Body.Uranus => 7,
                Body.Neptune => 8,
                _ => -1
            };
            if (index < 0) return false;
            if (phase.HasValue) {
                dc.DrawEllipse(background, new Pen(ink, 0.65), centre, radius, radius);
                var mask = NightChartControl.IlluminatedDisc(centre, radius, phase);
                if (mask == null) return true;
                dc.PushClip(mask);
            }
            if (index == MoonSprite && !night && altitude < LunarColourStops[^1].Altitude)
                DrawLowMoon(dc, centre, radius, altitude);
            else
                Draw(dc, (night ? Red : Colour).Value[index], centre, radius);
            if (phase.HasValue) dc.Pop();
            return true;
        }

        internal static bool DrawTarget(DrawingContext dc, string objectType, Point centre, double radius, bool night) {
            int index = objectType?.Trim().ToUpperInvariant() switch {
                "GALXY" => 9,
                "GALCL" => 10,
                "BRTNB" or "LMCDN" or "SMCDN" or "GX+DN" => 11,
                "DRKNB" => 12,
                "PLNNB" => 13,
                "GLOCL" or "LMCGC" or "SMCGC" or "GX+GC" => 14,
                "OPNCL" or "LMCOC" or "SMCOC" or "ASTER" or "3STAR" or "4STAR" or "8STAR" => 15,
                "CL+NB" or "LMCCN" or "SMCCN" or "G+C+N" => 16,
                "1STAR" or "QUASR" => 17,
                "2STAR" => 18,
                "SNREM" => 19,
                _ => -1
            };
            if (index < 0) return false;
            Draw(dc, (night ? Red : Colour).Value[index], centre, radius);
            return true;
        }

        private static void Draw(DrawingContext dc, BitmapSource sprite, Point centre, double radius) {
            double scale = 2 * radius / Math.Max(sprite.PixelWidth, sprite.PixelHeight);
            double width = sprite.PixelWidth * scale, height = sprite.PixelHeight * scale;
            dc.DrawImage(sprite, new Rect(centre.X - width / 2, centre.Y - height / 2, width, height));
        }

        // Approximate atmospheric reddening of the lit texture. The chart still uses geometric altitude.
        private static void DrawLowMoon(DrawingContext dc, Point centre, double radius, double altitude) {
            int index = 0;
            while (altitude > LunarColourStops[index + 1].Altitude) index++;
            double low = LunarColourStops[index].Altitude;
            double high = LunarColourStops[index + 1].Altitude;
            double fraction = Math.Clamp((altitude - low) / (high - low), 0, 1);
            var sprites = LowMoon.Value;
            if (fraction < 1) Draw(dc, sprites[index], centre, radius);
            if (fraction <= 0) return;
            dc.PushOpacity(fraction);
            Draw(dc, sprites[index + 1], centre, radius);
            dc.Pop();
        }

        private static BitmapSource TintMoon(BitmapSource original, Color transmission) {
            if (transmission == Colors.White) return original;
            var source = new FormatConvertedBitmap(original, PixelFormats.Bgra32, null, 0);
            int stride = source.PixelWidth * 4;
            var pixels = new byte[stride * source.PixelHeight];
            source.CopyPixels(pixels, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4) {
                pixels[i] = (byte)(pixels[i] * transmission.B / 255);
                pixels[i + 1] = (byte)(pixels[i + 1] * transmission.G / 255);
                pixels[i + 2] = (byte)(pixels[i + 2] * transmission.R / 255);
            }
            var sprite = BitmapSource.Create(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Bgra32,
                null, pixels, stride);
            sprite.Freeze();
            return sprite;
        }

        private static BitmapSource[] Load(bool night) {
            BitmapSource atlas = Sheet();
            if (night) {
                atlas = new FormatConvertedBitmap(atlas, PixelFormats.Bgra32, null, 0);
                int stride = atlas.PixelWidth * 4;
                byte[] pixels = new byte[stride * atlas.PixelHeight];
                atlas.CopyPixels(pixels, stride, 0);
                for (int i = 0; i < pixels.Length; i += 4) {
                    double light = .0722 * pixels[i] + .7152 * pixels[i + 1] + .2126 * pixels[i + 2];
                    pixels[i] = 8;
                    pixels[i + 1] = 10;
                    pixels[i + 2] = (byte)(40 + light * .7);
                }
                atlas = BitmapSource.Create(atlas.PixelWidth, atlas.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            }
            return Bounds.Select(bounds => {
                var sprite = new CroppedBitmap(atlas, bounds);
                sprite.Freeze();
                return (BitmapSource)sprite;
            }).ToArray();
        }

        /// <summary>
        /// Reassembles the sprite sheet from the two parts it ships as: an RGB JPEG for the
        /// photographs and a zlib alpha plane for the rims. A PNG of photographs pays for the
        /// photographic content and again for the alpha stored inside every pixel, which is what made
        /// this one asset 1.8 MB. The result is the same premultiplied BGRA sheet the PNG decoder used
        /// to hand back, so every sprite downstream is unchanged.
        /// </summary>
        private static BitmapSource Sheet() {
            using var sheet = Open("PhotorealisticGlyphs.jpg");
            using var mask = Open("PhotorealisticGlyphs.Alpha.zlib");
            var rgb = new FormatConvertedBitmap(BitmapFrame.Create(sheet, BitmapCreateOptions.None, BitmapCacheOption.OnLoad),
                PixelFormats.Bgr24, null, 0);
            int width = rgb.PixelWidth, height = rgb.PixelHeight, stride = width * 4;
            var alpha = new byte[width * height];
            using (var plane = new ZLibStream(mask, CompressionMode.Decompress)) plane.ReadExactly(alpha);
            if (alpha.Length != width * height)
                throw new InvalidDataException("The glyph alpha plane does not match the glyph sheet.");
            var color = new byte[width * height * 3];
            rgb.CopyPixels(color, width * 3, 0);
            var pixels = new byte[stride * height];
            for (int sample = 0, pixel = 0; sample < alpha.Length; sample++, pixel += 4) {
                byte coverage = alpha[sample];
                pixels[pixel] = (byte)(color[sample * 3] * coverage / 255);
                pixels[pixel + 1] = (byte)(color[sample * 3 + 1] * coverage / 255);
                pixels[pixel + 2] = (byte)(color[sample * 3 + 2] * coverage / 255);
                pixels[pixel + 3] = coverage;
            }
            var atlas = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            atlas.Freeze();
            return atlas;
        }

        private static Stream Open(string name) =>
            typeof(PhotorealisticGlyphs).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidDataException($"Missing embedded glyph asset {name}.");
    }
}
