// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NUnit.Framework;
using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.planner {
    [NonParallelizable, Apartment(ApartmentState.STA)]
    public class LunarAtlasRenderSmoke {
        [Test, Explicit("Requires the original NASA 4K TIFF in UNPHASED_ATLAS_4K_TEST_TIFF.")]
        public void VerifyAndRenderOptional4KMap() {
            var path = Environment.GetEnvironmentVariable("UNPHASED_ATLAS_4K_TEST_TIFF");
            Assert.That(File.Exists(path), Is.True, "set UNPHASED_ATLAS_4K_TEST_TIFF to the NASA source TIFF");
            using var stream = File.OpenRead(path);
            var texture = LunarPhotoPack.VerifyAndDecode(stream);
            Assert.That(texture.Width, Is.EqualTo(4096));
            Assert.That(texture.Height, Is.EqualTo(2048));
            var geometry = LunarAtlasGeometry.Calculate(Utc(27, 12), new Site(50.0755, 14.4378, 250));
            var projection = new LunarProjection(geometry, false);
            var crop = new Rect(-.65, -.60, .97, .78);
            var standard = LunarAtlasRenderer.Render(projection, crop, 969, 779, CancellationToken.None);
            var high = LunarAtlasRenderer.Render(projection, crop, 969, 779, CancellationToken.None, source: texture);
            var lowPixels = new byte[969 * 779 * 4];
            var highPixels = new byte[lowPixels.Length];
            standard.CopyPixels(lowPixels, 969 * 4, 0);
            high.CopyPixels(highPixels, 969 * 4, 0);
            Assert.That(highPixels.SequenceEqual(lowPixels), Is.False);
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            Save(standard, Path.Combine(folder, "photo-crop-2k.png"));
            Save(high, Path.Combine(folder, "photo-crop-4k.png"));

            var color = BitmapSource.Create(texture.Width, texture.Height, 96, 96, PixelFormats.Bgr24,
                null, texture.Color, texture.Width * 3);
            using var estimate = new MemoryStream();
            var jpeg = new JpegBitmapEncoder { QualityLevel = 95 };
            jpeg.Frames.Add(BitmapFrame.Create(color));
            jpeg.Save(estimate);
            TestContext.WriteLine($"NASA TIFF {stream.Length} bytes, JPEG quality 95 {estimate.Length} bytes");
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
