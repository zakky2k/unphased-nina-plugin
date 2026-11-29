// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NUnit.Framework;
using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.planner {
    [NonParallelizable, Apartment(ApartmentState.STA)]
    public class LunarAtlasRenderSmoke {
        [Test, Explicit("Checks the bundled 8K NASA texture and exports a photo crop from it.")]
        public void VerifyAndRenderBundledPhotoTexture() {
            using var stream = typeof(LunarAtlasRenderer).Assembly.GetManifestResourceStream("LunarAtlas.Color.jpg");
            Assert.That(stream, Is.Not.Null, "the bundled 8K color texture is embedded in the plugin");
            var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            Assert.That(Convert.ToHexString(SHA256.HashData(bytes.ToArray())),
                Is.EqualTo("2DEC6A93B89F55FD3C6CB457BAB80CC8A4D1012B1015359B0D00C3DB99FA2C05"),
                "the bundled texture matches the regenerated NASA derivative");
            bytes.Position = 0;
            var texture = LunarAtlasRenderer.LoadColor(bytes, 8192);
            Assert.That(texture.Width, Is.EqualTo(8192));
            Assert.That(texture.Height, Is.EqualTo(4096));
            var geometry = LunarAtlasGeometry.Calculate(Utc(27, 12), new Site(50.0755, 14.4378, 250));
            var projection = new LunarProjection(geometry, false);
            var crop = new Rect(-.65, -.60, .97, .78);
            var high = LunarAtlasRenderer.Render(projection, crop, 969, 779, CancellationToken.None, source: texture);
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            Save(high, Path.Combine(folder, "photo-crop-8k.png"));
            TestContext.WriteLine($"Bundled texture {bytes.Length} bytes JPEG, decoded {texture.Width}x{texture.Height}");
        }

        [Test, Explicit("Writes the lunar appearance and relief checks to PNGs.")]
        public void RenderPhasesAndCopernicusAtSunrise() {
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            var prague = new Site(50.0755, 14.4378, 250);
            var sydney = new Site(-33.8688, 151.2093, 50);
            var preview = new DrawingVisual();
            using (var drawing = preview.RenderOpen()) {
                drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 1200, 800));
                foreach (var (site, row) in new[] { (prague, 0), (sydney, 1) }) {
                    int column = 0;
                    foreach (var (day, hour) in new[] { (19, 18), (26, 6), (31, 18) }) {
                        var geometry = LunarAtlasGeometry.Calculate(Utc(day, hour), site);
                        var timer = Stopwatch.StartNew();
                        var bitmap = LunarAtlasRenderer.Render(geometry, horizonUp: true, CancellationToken.None);
                        TestContext.WriteLine($"Row {row}, January {day}: {timer.Elapsed.TotalMilliseconds:F1} ms for {bitmap.PixelWidth}px");
                        var disk = new Rect(column * 400 + 8, row * 400 + 8, 384, 384);
                        drawing.DrawImage(bitmap, disk);
                        drawing.DrawEllipse(null, new Pen(Brushes.DimGray, .7), new Point(disk.X + 192, disk.Y + 192), 192, 192);
                        column++;
                    }
                }
            }
            var montage = new RenderTargetBitmap(1200, 800, 96, 96, PixelFormats.Pbgra32);
            montage.Render(preview);
            Save(montage, Path.Combine(folder, "horizon-up-phases.png"));

            var sunrise = LunarAtlasGeometry.Calculate(Utc(27, 12), prague);
            var right = Vector3.Cross(sunrise.North, sunrise.Observer);
            const double radians = Math.PI / 180;
            double lat = 9.62 * radians, lon = -20.08 * radians;
            var crater = new Vector3((float)(Math.Cos(lat) * Math.Cos(lon)),
                (float)(Math.Cos(lat) * Math.Sin(lon)), (float)Math.Sin(lat));
            double distance = sunrise.ObserverDistanceKm / LunarAtlasGeometry.RadiusKm;
            double scale = Math.Sqrt(distance * distance - 1) / (distance - Vector3.Dot(crater, sunrise.Observer));
            var zoom = new DrawingVisual();
            using (var drawing = zoom.RenderOpen()) {
                drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 880, 440));
                foreach (bool relief in new[] { false, true }) {
                    var bitmap = LunarAtlasRenderer.Render(sunrise, horizonUp: false, CancellationToken.None, relief);
                    double radius = bitmap.PixelWidth / 2.0;
                    int x = (int)(radius * (1 + scale * Vector3.Dot(crater, right)));
                    int y = (int)(radius * (1 - scale * Vector3.Dot(crater, sunrise.North)));
                    var crop = new CroppedBitmap(bitmap, new Int32Rect(x - 55, y - 55, 110, 110));
                    drawing.DrawImage(crop, new Rect(relief ? 440 : 0, 0, 440, 440));
                }
            }
            var closeup = new RenderTargetBitmap(880, 440, 96, 96, PixelFormats.Pbgra32);
            closeup.Render(zoom);
            Save(closeup, Path.Combine(folder, "copernicus-relief-off-on.png"));
            TestContext.WriteLine(folder);
        }

        private static DateTimeOffset Utc(int day, int hour) => new(2026, 1, day, hour, 0, 0, TimeSpan.Zero);

        private static void Save(BitmapSource bitmap, string path) {
            using var stream = File.Create(path);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(stream);
        }
    }
}
