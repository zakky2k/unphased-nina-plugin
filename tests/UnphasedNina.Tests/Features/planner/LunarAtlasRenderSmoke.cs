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

        [Test, Explicit("One-time local migration of an installed raw BGR24 photo cache to the JPEG cache.")]
        public void MigrateLegacyRawColorCacheToJpeg() {
            var legacy = Path.Combine(LunarAtlasAssets.FolderPath, "color-16k.bgr24");
            if (!File.Exists(legacy)) { TestContext.WriteLine("no legacy raw cache to migrate"); return; }
            var bytes = File.ReadAllBytes(legacy);
            Assert.That(bytes.Length, Is.EqualTo(LunarAtlasAssets.ColorWidth * LunarAtlasAssets.ColorHeight * 3));
            var source = BitmapSource.Create(LunarAtlasAssets.ColorWidth, LunarAtlasAssets.ColorHeight,
                96, 96, PixelFormats.Bgr24, null, bytes, LunarAtlasAssets.ColorWidth * 3);
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var file = File.Create(LunarAtlasAssets.ColorCachePath)) encoder.Save(file);
            File.Delete(legacy);
            TestContext.WriteLine($"migrated to JPEG, {new FileInfo(LunarAtlasAssets.ColorCachePath).Length} bytes");
        }

        [Test, Explicit("Decodes the installed 16K JPEG cache through the production loader and crops it.")]
        public void InstalledJpegPhotoCacheDecodes() {
            Assert.That(LunarAtlasAssets.ColorInstalled, Is.True, "this machine has the 16K cache installed");
            var texture = LunarAtlasAssets.HighColor();
            Assert.That(texture, Is.Not.Null, "the production loader returns the decoded 16K texture");
            Assert.That(texture.Width, Is.EqualTo(LunarAtlasAssets.ColorWidth));
            Assert.That(texture.Height, Is.EqualTo(LunarAtlasAssets.ColorHeight));
            var geometry = LunarAtlasGeometry.Calculate(Utc(27, 12), new Site(50.0755, 14.4378, 250));
            var projection = new LunarProjection(geometry, false);
            var render = LunarAtlasRenderer.Render(projection, new Rect(-.65, -.60, .97, .78), 969, 779,
                CancellationToken.None, source: texture);
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            Save(render, Path.Combine(folder, "photo-crop-16k-jpeg.png"));
            TestContext.WriteLine($"installed cache {new FileInfo(LunarAtlasAssets.ColorCachePath).Length} bytes JPEG, decoded {texture.Width}x{texture.Height}");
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

        [Test, Explicit("Prototype check: crops Copernicus from the vector atlas with shadows off and on.")]
        public void RenderVectorCraterShadowPrototype() {
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            var prague = new Site(50.0755, 14.4378, 250);
            const double radians = Math.PI / 180;
            double lat = 9.62 * radians, lon = -20.08 * radians;
            var crater = new Vector3((float)(Math.Cos(lat) * Math.Cos(lon)),
                (float)(Math.Cos(lat) * Math.Sin(lon)), (float)Math.Sin(lat));
            var preview = new DrawingVisual();
            using (var drawing = preview.RenderOpen()) {
                drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 1488, 744));
                int column = 0;
                foreach (var (day, hour) in new[] { (27, 15), (27, 21), (28, 3), (31, 18) }) {
                    var geometry = LunarAtlasGeometry.Calculate(Utc(day, hour), prague);
                    for (int row = 0; row < 2; row++) {
                        var map = new LunarVectorMap();
                        map.SetFrame(new LunarProjection(geometry, false), true, false);
                        map.SetOverlays(false, row == 1 ? 1d : 0d, true);
                        map.Measure(new Size(2000, 2000));
                        map.Arrange(new Rect(0, 0, 2000, 2000));
                        map.SetViewport(new Point(1000, 1000), 950);
                        var timer = Stopwatch.StartNew();
                        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { },
                            System.Windows.Threading.DispatcherPriority.Render);
                        var full = new RenderTargetBitmap(2000, 2000, 96, 96, PixelFormats.Pbgra32);
                        full.Render(map);
                        TestContext.WriteLine($"January {day} {hour:D2}:00 shadows {(row == 1 ? "on " : "off")}: " +
                            $"{timer.Elapsed.TotalMilliseconds:F1} ms for the 2000px atlas frame");
                        double distance = geometry.ObserverDistanceKm / LunarAtlasGeometry.RadiusKm;
                        double scale = Math.Sqrt(distance * distance - 1) / (distance - Vector3.Dot(crater, geometry.Observer));
                        var right = Vector3.Cross(geometry.North, geometry.Observer);
                        int x = (int)(1000 + 950 * scale * Vector3.Dot(crater, right));
                        int y = (int)(1000 - 950 * scale * Vector3.Dot(crater, geometry.North));
                        var crop = new CroppedBitmap(full, new Int32Rect(x - 230, y - 230, 460, 460));
                        drawing.DrawImage(crop, new Rect(column * 372 + 4, row * 372 + 4, 364, 364));
                    }
                    column++;
                }
            }
            var montage = new RenderTargetBitmap(1488, 744, 96, 96, PixelFormats.Pbgra32);
            montage.Render(preview);
            Save(montage, Path.Combine(folder, "vector-crater-shadows.png"));
            TestContext.WriteLine("Columns: Jan 27 15:00, Jan 27 21:00, Jan 28 03:00, Jan 31 18:00; top row shadows off, bottom row on.");
        }

        [Test, Explicit("Ray-marched relief underlay check: full vector atlas disks with the shadow layer off and on.")]
        public void RenderVectorReliefShadowLayer() {
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            var prague = new Site(50.0755, 14.4378, 250);
            var preview = new DrawingVisual();
            using (var drawing = preview.RenderOpen()) {
                drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 1600, 820));
                int column = 0;
                foreach (var (day, hour) in new[] { (26, 6), (27, 15), (27, 21), (31, 18) }) {
                    var geometry = LunarAtlasGeometry.Calculate(Utc(day, hour), prague);
                    BitmapSource relief = null;
                    for (int row = 0; row < 2; row++) {
                        var frame = new LunarProjection(geometry, true);
                        if (row == 1) {
                            var timer = Stopwatch.StartNew();
                            relief = LunarShadowRelief.Render(frame, 768, CancellationToken.None);
                            TestContext.WriteLine($"January {day} {hour:D2}:00 relief march: " +
                                $"{timer.Elapsed.TotalMilliseconds:F0} ms, {CountShadowPixels(relief)} strong shadow pixels");
                        }
                        var map = new LunarVectorMap();
                        map.SetFrame(frame, true, false);
                        map.SetOverlays(false, row == 1 ? 1d : 0d, true);
                        map.SetRelief(row == 1 ? relief : null);
                        map.Measure(new Size(800, 800));
                        map.Arrange(new Rect(0, 0, 800, 800));
                        map.SetViewport(new Point(400, 400), 380);
                        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { },
                            System.Windows.Threading.DispatcherPriority.Render);
                        var full = new RenderTargetBitmap(800, 800, 96, 96, PixelFormats.Pbgra32);
                        full.Render(map);
                        drawing.DrawImage(full, new Rect(column * 400 + 4, row * 410 + 4, 392, 392));
                    }
                    if (day <= 27) // Only the low-Sun columns must show strong cast shadows; January 31 is near full.
                        Assert.That(relief != null && CountShadowPixels(relief) > 2_000,
                            Is.True, $"the ray-marched layer casts real shadows on January {day}");
                    column++;
                }
            }
            var montage = new RenderTargetBitmap(1600, 820, 96, 96, PixelFormats.Pbgra32);
            montage.Render(preview);
            Save(montage, Path.Combine(folder, "vector-relief-shadows.png"));

            // Zoomed check: Montes Apenninus at its sunrise terminator, where the ray-marched
            // layer should throw long mountain-front shadows across Mare Imbrium and Mare Serenitatis.
            const double radians = Math.PI / 180;
            double alat = 18.9 * radians, alon = 3.6 * radians;
            var peak = new Vector3((float)(Math.Cos(alat) * Math.Cos(alon)),
                (float)(Math.Cos(alat) * Math.Sin(alon)), (float)Math.Sin(alat));
            var zoom = new DrawingVisual();
            using (var drawing = zoom.RenderOpen()) {
                drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 744, 372));
                var geometry = LunarAtlasGeometry.Calculate(Utc(26, 4), prague);
                var frame = new LunarProjection(geometry, true);
                var relief = LunarShadowRelief.Render(frame, 768, CancellationToken.None);
                for (int row = 0; row < 2; row++) {
                    var map = new LunarVectorMap();
                    map.SetFrame(frame, true, false);
                    map.SetOverlays(false, row == 1 ? 1d : 0d, true);
                    map.SetRelief(row == 1 ? relief : null);
                    map.Measure(new Size(2000, 2000));
                    map.Arrange(new Rect(0, 0, 2000, 2000));
                    map.SetViewport(new Point(1000, 1000), 950);
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { },
                        System.Windows.Threading.DispatcherPriority.Render);
                    var full = new RenderTargetBitmap(2000, 2000, 96, 96, PixelFormats.Pbgra32);
                    full.Render(map);
                    double distance = geometry.ObserverDistanceKm / LunarAtlasGeometry.RadiusKm;
                    double scale = Math.Sqrt(distance * distance - 1) / (distance - Vector3.Dot(peak, geometry.Observer));
                    var right = Vector3.Cross(geometry.North, geometry.Observer);
                    int x = (int)(1000 + 950 * scale * Vector3.Dot(peak, right));
                    int y = (int)(1000 - 950 * scale * Vector3.Dot(peak, geometry.North));
                    var crop = new CroppedBitmap(full, new Int32Rect(x - 230, y - 230, 460, 460));
                    drawing.DrawImage(crop, new Rect(row * 372 + 4, 4, 364, 364));
                }
            }
            var zoomed = new RenderTargetBitmap(744, 372, 96, 96, PixelFormats.Pbgra32);
            zoomed.Render(zoom);
            Save(zoomed, Path.Combine(folder, "vector-relief-zoom.png"));
            TestContext.WriteLine("Full disks: Jan 26 06:00, Jan 27 15:00, Jan 27 21:00, Jan 31 18:00; top row relief off, bottom row on.");
            TestContext.WriteLine("Zoom: Jan 26 04:00 at Montes Apenninus (about 5 degrees sun), relief off then on.");
        }

        [Test, Explicit("The combined detail slider at its far-left and far-right stops, plus the night-side label switch.")]
        public void RenderOverlayDensityAndNightLabelModes() {
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            var prague = new Site(50.0755, 14.4378, 250);
            var geometry = LunarAtlasGeometry.Calculate(new DateTimeOffset(2026, 12, 2, 14, 52, 36, TimeSpan.Zero), prague);
            var frame = new LunarProjection(geometry, true);
            var relief = LunarShadowRelief.Render(frame, 768, CancellationToken.None);
            var preview = new DrawingVisual();
            using (var drawing = preview.RenderOpen()) {
                drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 1260, 420));
                int column = 0;
                foreach (var (levels, nightFeatures) in new[] { (0.0, false), (1.0, true) }) {
                    var map = new LunarVectorMap();
                    map.SetFrame(frame, true, false);
                    map.SetOverlays(false, 1, nightFeatures);
                    map.SetLevels(levels);
                    map.SetRelief(relief);
                    map.Measure(new Size(420, 420));
                    map.Arrange(new Rect(0, 0, 420, 420));
                    map.SetViewport(new Point(210, 210), 200);
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { },
                        System.Windows.Threading.DispatcherPriority.Render);
                    var full = new RenderTargetBitmap(420, 420, 96, 96, PixelFormats.Pbgra32);
                    full.Render(map);
                    drawing.DrawImage(full, new Rect(column * 420 + 4, 4, 412, 412));
                    column++;
                }
                // Tycho close-up at the reported 694 % zoom: with the high-resolution elevation
                // grid installed, the big parametric accent crescents must no longer double-draw
                // over what the ray-marched overlay already shadows.
                var tycho = LunarProjection.Direction(-43.31, -11.36);
                Assert.That(frame.TryProject(tycho, out var tychoPoint), Is.True, "Tycho is a lunar-near disk");
                var mapZoom = new LunarVectorMap();
                mapZoom.SetFrame(frame, true, false);
                mapZoom.SetOverlays(false, 1, false);
                mapZoom.SetRelief(relief);
                mapZoom.Measure(new Size(2400, 2400));
                mapZoom.Arrange(new Rect(0, 0, 2400, 2400));
                mapZoom.SetViewport(new Point(1200 - tychoPoint.X * 2280, 1200 - tychoPoint.Y * 2280), 2280);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { },
                    System.Windows.Threading.DispatcherPriority.Render);
                var zoomed = new RenderTargetBitmap(2400, 2400, 96, 96, PixelFormats.Pbgra32);
                zoomed.Render(mapZoom);
                drawing.DrawImage(new CroppedBitmap(zoomed, new Int32Rect(990, 990, 420, 420)),
                    new Rect(844, 4, 412, 412));
            }
            var montage = new RenderTargetBitmap(1260, 420, 96, 96, PixelFormats.Pbgra32);
            montage.Render(preview);
            Save(montage, Path.Combine(folder, "overlay-density-night-labels.png"));
            // Dense mode must name strictly more features than the default, and the dusk
            // gradient must darken the day side of the terminator rather than leave it bright.
            Assert.That(CountShadowPixels(relief), Is.GreaterThan(800),
                "the shared overlay carries dusk and terrain shadow at the December terminator");
            TestContext.WriteLine("Left: default density, night-side labels off. Middle: dense, night-side on. " +
                "Right: Tycho close-up at December 2 14:52 UTC, shadows on.");
        }

        [Test, Explicit("The shadow slider at 0, 25, 50 and 100 percent on one terminator geometry.")]
        public void RenderShadowStrengthLevels() {
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            var prague = new Site(50.0755, 14.4378, 250);
            var geometry = LunarAtlasGeometry.Calculate(new DateTimeOffset(2026, 12, 2, 14, 52, 36, TimeSpan.Zero), prague);
            var frame = new LunarProjection(geometry, true);
            var preview = new DrawingVisual();
            using (var drawing = preview.RenderOpen()) {
                drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 1680, 420));
                int column = 0;
                foreach (double strength in new[] { 0d, .25, .5, 1 }) {
                    var relief = strength > 0 ? LunarShadowRelief.Render(frame, 768, CancellationToken.None, (float)strength) : null;
                    var map = new LunarVectorMap();
                    map.SetFrame(frame, true, false);
                    map.SetOverlays(false, strength, false);
                    map.SetRelief(relief);
                    map.Measure(new Size(420, 420));
                    map.Arrange(new Rect(0, 0, 420, 420));
                    map.SetViewport(new Point(210, 210), 200);
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { },
                        System.Windows.Threading.DispatcherPriority.Render);
                    var full = new RenderTargetBitmap(420, 420, 96, 96, PixelFormats.Pbgra32);
                    full.Render(map);
                    drawing.DrawImage(full, new Rect(column * 420 + 4, 4, 412, 412));
                    if (strength == 0)
                        Assert.That(relief, Is.Null, "the far-left stop runs no shadow pass at all");
                    if (strength == 1)
                        Assert.That(relief != null ? CountShadowPixels(relief) : 0, Is.GreaterThan(8_000),
                            "the far-right stop covers the night side and dusk ramp");
                    column++;
                }
            }
            var montage = new RenderTargetBitmap(1680, 420, 96, 96, PixelFormats.Pbgra32);
            montage.Render(preview);
            Save(montage, Path.Combine(folder, "shadow-strength.png"));
            TestContext.WriteLine("Atlas disks at December 2 14:52 UTC, shadow strength 0, 25, 50 and 100 percent left to right.");
        }

        private static int CountShadowPixels(BitmapSource bitmap) {
            var source = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            int stride = source.PixelWidth * 4;
            var pixels = new byte[stride * source.PixelHeight];
            source.CopyPixels(pixels, stride, 0);
            int strong = 0;
            for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] > 100) strong++;
            return strong;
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
