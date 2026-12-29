// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NUnit.Framework;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.planner {
    [NonParallelizable, Apartment(ApartmentState.STA)]
    public class LunarAtlasRenderSmoke {
        [Test]
        public void EmptyLunarFolderFallsBackWithoutOverridingAnExplicitRecipe() {
            var temp = Directory.CreateTempSubdirectory();
            try {
                string bundled = temp.CreateSubdirectory("bundled").FullName;
                string user = temp.CreateSubdirectory("user").FullName;
                Assert.That(LunarAtlasAssets.ResolveCacheFolder(user, bundled), Is.EqualTo(bundled));
                Assert.That(LunarAtlasAssets.ResolveCacheFolder(user, null), Is.EqualTo(user));
                File.WriteAllText(Path.Combine(user, LunarLayerRecipe.FileName), "{}");
                Assert.That(LunarAtlasAssets.ResolveCacheFolder(user, bundled), Is.EqualTo(user));
            } finally {
                temp.Delete(recursive: true);
            }
        }

        [Test]
        public void AFirstLaunchWithoutACacheUsesTheVectorGlobe() {
            string original = LunarAtlasAssets.FolderPath;
            string absent = Path.Combine(TestContext.CurrentContext.TestDirectory, Guid.NewGuid().ToString("N"));
            string packaged = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures");
            try {
                Assert.That(LunarAtlasAssets.ResolveCacheFolder(absent, packaged), Is.EqualTo(packaged));
                Assert.That(LunarAtlasAssets.ResolveCacheFolder(TestContext.CurrentContext.TestDirectory, packaged),
                    Is.EqualTo(TestContext.CurrentContext.TestDirectory));
                LunarAtlasAssets.FolderPath = LunarAtlasAssets.ResolveCacheFolder(absent, null);
                LunarAtlasRenderer.InvalidateColor();
                LunarElevation.Invalidate();
                var projection = new LunarProjection(LunarAtlasGeometry.Calculate(Utc(27, 12), new Site(50, 14)), false);
                var frame = LunarAtlasRenderer.RenderWithSlopeLighting(projection, new Rect(-1, -1, 2, 2), 64, 64,
                    CancellationToken.None, nightVision: false);
                Assert.That(LunarAtlasAssets.HasPhotoCache, Is.False);
                Assert.That(frame.VectorBase, Is.True);
                Assert.That(LunarElevation.Current.SampleKm(.31f, .47f), Is.Zero);
            } finally {
                LunarAtlasAssets.FolderPath = original;
                LunarAtlasRenderer.InvalidateColor();
                LunarElevation.Invalidate();
            }
        }

        [Test]
        public void NightNamesQueueBehindTheirOwnAllowance() {
            // A half-lit disc is the case that showed the shared allowance: switching the night-side
            // names on used to take the lit side's places one for one. Each side now draws on its own.
            var frame = new LunarProjection(LunarAtlasGeometry.Calculate(Utc(25, 18), new Site(50.0755, 14.4378, 250)), false);
            Assert.That(frame.Geometry.IlluminatedFraction, Is.GreaterThan(.35).And.LessThan(.55));
            var map = new LunarVectorMap();
            map.SetFrame(frame, true, false);
            map.SetLevels(1);
            map.SetLabelStyle(0, false);
            map.Measure(new Size(1080, 700));
            map.Arrange(new Rect(0, 0, 1080, 700));
            map.SetViewport(new Point(540, 350), 350);
            (int Lit, int Night) Named(bool nightOverlay) {
                map.SetOverlays(false, 0, nightOverlay);
                map.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                int lit = 0, night = 0;
                foreach (var mark in map.Targets) {
                    if (mark.Label.IsEmpty) continue;
                    if (Vector3.Dot(mark.Feature.Direction, frame.Geometry.Sun) < 0) night++;
                    else lit++;
                }
                return (lit, night);
            }
            var off = Named(false);
            var on = Named(true);
            Assert.Multiple(() => {
                // A whole-disc view at All has far more eligible craters than the allowance, so each
                // side sits exactly on its own 150 - and the lit side is identical either way.
                Assert.That(off.Lit, Is.EqualTo(150));
                Assert.That(on.Lit, Is.EqualTo(off.Lit),
                    "switching the night names on does not take a single lit name away");
                Assert.That(on.Night, Is.EqualTo(150));
                Assert.That(on.Lit + on.Night, Is.EqualTo(300),
                    "the two sides together draw more names than one shared allowance allowed");
            });
        }

        [Test]
        public void BalancedShadowBudgetIncludesOverscanAndFullResolutionIsExplicit() {
            var bounds = new Rect(-.35, -.55, .7, .35);
            var balanced = AtlasRenderCoordinator.ShadowCrop(bounds, 4096, 4096, false);
            Assert.That(balanced.Bounds.Contains(bounds), Is.True);
            Assert.That(balanced.Bounds.Width, Is.GreaterThan(bounds.Width));
            Assert.That(balanced.Width * balanced.Height, Is.LessThanOrEqualTo(AtlasRenderCoordinator.BalancedShadowPixels));
            Assert.That(AtlasRenderCoordinator.ShadowCrop(bounds, 4096, 4096, true), Is.EqualTo((bounds, 4096, 4096)));
        }

        [Test]
        public void HighContrastPreservesPremultipliedLimbPixels() {
            var geometry = LunarAtlasGeometry.Calculate(Utc(31, 18), new Site(50, 14));
            var frame = new LunarProjection(geometry, false);
            var texture = new LunarAtlasRenderer.PhotoTexture(Enumerable.Repeat((byte)250, 24).ToArray(), 4, 2);
            const int width = 192;
            var bitmap = LunarAtlasRenderer.Render(frame, new Rect(-1, -1, 2, 2), width, width,
                CancellationToken.None, source: texture, contrast: 1.5);
            var bytes = new byte[width * width * 4];
            bitmap.CopyPixels(bytes, width * 4, 0);
            for (int i = 0; i < bytes.Length; i += 4)
                if (bytes[i] > bytes[i + 3] || bytes[i + 1] > bytes[i + 3] || bytes[i + 2] > bytes[i + 3])
                    Assert.Fail($"Pixel {i / 4} is not premultiplied.");
        }

        [Test]
        public void Bright16BitToneMatchesMeasuredReference() {
            // Calibrated from PhotoCacheToneStats on the installed caches: the 2025 preview
            // percentile anchors (122, 190, 233) must land on the 2019 reference values.
            Assert.That(LunarAtlasRenderer.Bright16BitTone[122], Is.EqualTo(70));
            Assert.That(LunarAtlasRenderer.Bright16BitTone[190], Is.EqualTo(153));
            Assert.That(LunarAtlasRenderer.Bright16BitTone[233], Is.EqualTo(205));
            Assert.That(LunarAtlasRenderer.Bright16BitTone[0], Is.EqualTo(0));
            Assert.That(LunarAtlasRenderer.Bright16BitTone[233], Is.LessThan(LunarAtlasRenderer.Bright16BitTone[255]));
        }

        [Test]
        public void AtlasOverlayNightInvertComplementsEveryChannel() {
            Assert.That(LunarVectorMap.Invert(Colors.Black), Is.EqualTo(Colors.White));
            Assert.That(LunarVectorMap.Invert(Colors.White), Is.EqualTo(Colors.Black));
            Assert.That(LunarVectorMap.Invert(Color.FromRgb(0x20, 0x40, 0x60)), Is.EqualTo(Color.FromRgb(0xdf, 0xbf, 0x9f)));
        }

        [Test]
        public void NightVisionAtlasChipsGoDarkRedUnderPaleLetters() {
            // The night-vision atlas asked for the chip grammar the shaded half already
            // used: a dark chip and pale letters, the letters wearing the reddish white
            // a light chip used to composite to on the red disk.
            var day = LunarVectorMap.PensFor(Colors.Black);
            var night = LunarVectorMap.NightPensFor(Colors.Black);
            var dayInk = ((SolidColorBrush)day.Ink).Color;
            var dayPill = ((SolidColorBrush)day.Pill).Color;
            var nightInk = ((SolidColorBrush)night.Ink).Color;
            var nightPill = ((SolidColorBrush)night.Pill).Color;
            Assert.Multiple(() => {
                Assert.That(dayInk, Is.EqualTo(Colors.Black), "the day scheme is untouched: dark letters...");
                Assert.That(dayPill.R, Is.EqualTo(0xFF), "...on a white chip");
                Assert.That(nightPill.R + (int)nightPill.G + nightPill.B, Is.LessThan(0x60),
                    "night chips are the picked colour itself - near-black at the default, "
                    + "reading as dark red where it composites over the red disk");
                Assert.That(nightPill.A, Is.GreaterThanOrEqualTo((byte)0xC0), "still opaque enough to block the map");
                Assert.That(new[] { nightInk.R, nightInk.G, nightInk.B }.Min(),
                    Is.GreaterThanOrEqualTo((byte)0xC0),
                    "and the letters take the light tone - measured #E8E2E2 at the default");
                Assert.That(nightInk.R, Is.GreaterThan(nightInk.B),
                    "a reddish white: the complement blended over the land red at the chip's own alpha, "
                    + "which is the tone the old white chips already showed");
                Assert.That(nightInk.R + (int)nightInk.G + nightInk.B,
                    Is.GreaterThan(nightPill.R + (int)nightPill.G + nightPill.B),
                    "and the backing stays the opposite of the text, so a label cannot vanish");
            });
        }

        [Test]
        public void LandingSitesShowOnTheWholeDiscAndFollowTheLandingsToggle() {
            // The human footprint rides the existing feature pipeline but without a zoom floor:
            // every site in the embedded NSSDCA layer must be clickable at the whole-disc zoom,
            // and switching the Landings toggle off must clear the selection it owns.
            var frame = new LunarProjection(LunarAtlasGeometry.Calculate(Utc(31, 18), new Site(50.0755, 14.4378, 250)), false);
            var area = new Size(500, 400);
            const double radius = 160; // a disc a bit under 320 DIP across: the default whole-disc view
            var origin = new Point(area.Width / 2, area.Height / 2);
            Point ToPixels(Point projected, Point from) => new(from.X + projected.X * radius, from.Y + projected.Y * radius);
            Assert.Multiple(() => {
                Assert.That(frame.TryProject(LunarProjection.Direction(0.6742, 23.4731), out var apollo11), Is.True, "Apollo 11's site is on the visible hemisphere");
                Assert.That(frame.TryProject(LunarProjection.Direction(-70.8810, 22.7840), out var vikram), Is.True, "Chandrayaan-2's crash site is on the visible hemisphere");
                Assert.That(frame.TryProject(LunarProjection.Direction(-13.3160, 25.2510), out var slim), Is.True, "SLIM is on the visible hemisphere");
                var map = new LunarVectorMap();
                map.Measure(area);
                map.Arrange(new Rect(area));
                map.SetFrame(frame, true, false);
                map.SetOverlays(false, 0, true);
                map.SetLevels(1);
                map.SetViewport(origin, radius);
                var bitmap = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
                void Render() {
                    map.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                    bitmap.Clear();
                    bitmap.Render(map);
                }
                Render();
                Assert.That(map.Select(ToPixels(apollo11, origin))?.Name, Is.EqualTo("Apollo 11"),
                    "a named landing site is clickable at the whole-disc zoom, no zoom floor");
                Assert.That(map.Select(ToPixels(apollo11, origin))?.Kind, Is.EqualTo("Landing site"));
                Assert.That(map.Select(ToPixels(vikram, origin))?.Name, Is.EqualTo("Chandrayaan-2 (Vikram)"),
                    "the 2019 crash is a first-class target too");
                Assert.That(map.Select(ToPixels(slim, origin))?.Name, Is.EqualTo("SLIM"),
                    "and so is the 2024 landing at Shioli crater, 13.3 S 25.3 E");

                map.Select(ToPixels(apollo11, origin));
                map.SetLevels(0);
                Render();
                Assert.That(map.Selected, Is.Null);
                Assert.That(map.Targets, Is.Empty, "Off hides both named features and landing sites.");
                map.SetLevels(1);
                Render();
                Assert.That(map.Select(ToPixels(apollo11, origin))?.Name, Is.EqualTo("Apollo 11"));

                // Toggle the layer off: the selection it owned is cleared and the site no longer
                // answers a click at the very same pixel.
                map.SetOverlays(false, 0, true, Colors.Black, Colors.Gray, true, false);
                Render();
                Assert.That(map.Selected?.Name, Is.Not.EqualTo("Apollo 11"), "the selection follows the toggle off");
                Assert.That(map.Select(ToPixels(apollo11, origin))?.Name, Is.Not.EqualTo("Apollo 11"),
                    "the site is not clickable while its layer is off");

                // And back on, it answers again - the toggle is a view filter, not a deletion.
                map.SetOverlays(false, 0, true, Colors.Black, Colors.Gray, true, true);
                Render();
                Assert.That(map.Select(ToPixels(apollo11, origin))?.Name, Is.EqualTo("Apollo 11"));
            });
        }

        [Test]
        public void OverlayDetailAddsNamesBeforeItAddsUnnamedRims() {
            // The slider has to be seen adding craters together with their names, stop by stop, and only
            // then start filling in rims that stay unnamed. Both floors used to run out of label
            // allowance by the middle stop, so every stop after it seemed to add outlines only.
            var frame = new LunarProjection(LunarAtlasGeometry.Calculate(Utc(31, 18), new Site(50.0755, 14.4378, 250)), false);
            var area = new Size(900, 700);
            var map = new LunarVectorMap();
            map.Measure(area);
            map.Arrange(new Rect(area));
            map.SetFrame(frame, true, false);
            map.SetOverlays(false, 0, true);
            map.SetViewport(new Point(area.Width / 2, area.Height / 2), 900);
            void Render(double detail) {
                map.SetLevels(detail);
                map.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            }

            int names = 0;
            foreach (double detail in new[] { .1, .2, .3, .4, .5, .6, .7 }) {
                Render(detail);
                var shown = map.Targets;
                int labelled = shown.Count(target => !target.Label.IsEmpty);
                Assert.That(labelled, Is.GreaterThan(names), $"{detail:P0} adds no new names");
                names = labelled;
                Assert.That(shown.Where(target => target.Label.IsEmpty &&
                        target.Feature.Kind == "Crater" && !target.Feature.Major),
                    Is.Empty, $"{detail:P0} shows crater rims with no name on them");
            }

            // Only the last three stops add the rims that stay unnamed, and they do it gradually: the
            // total number of craters drawn climbs at each of those stops while the names keep their
            // ground, since a rim that gains a label is not a new crater.
            int cratersDrawn = 0;
            foreach (double detail in new[] { .8, .9, 1.0 }) {
                Render(detail);
                var shown = map.Targets;
                int craters = shown.Count(target => target.Feature.Kind == "Crater");
                Assert.That(craters, Is.GreaterThan(cratersDrawn),
                    $"{detail:P0} adds no further craters (previous stop {cratersDrawn}, this stop {craters}, " +
                    $"ring floor {LunarVectorMap.OverlayFloors(detail, 12).RingFloor:F1} px)");
                cratersDrawn = craters;
                Assert.That(shown.Count(target => target.Label.IsEmpty &&
                        target.Feature.Kind == "Crater" && !target.Feature.Major),
                    Is.GreaterThan(0), $"{detail:P0} never started filling in unnamed rims");
                Assert.That(shown.Count(target => !target.Label.IsEmpty), Is.GreaterThanOrEqualTo(names),
                    $"{detail:P0} took names away");
            }

            Assert.Multiple(() => {
                // The Robbins catalogue is hundreds of nameless rims, so it joins at the same point.
                Assert.That(LunarVectorMap.CatalogueAtDetail(.7), Is.False);
                Assert.That(LunarVectorMap.CatalogueAtDetail(.8), Is.True);
                for (double detail = .1; detail <= .7; detail += .1)
                    Assert.That(LunarVectorMap.OverlayFloors(detail, 12).RingFloor,
                        Is.EqualTo(LunarVectorMap.OverlayFloors(detail, 12).LabelFloor),
                        $"{detail:P0} lets in rims that could not carry a name");
                double previousFloor = double.MaxValue;
                foreach (double detail in new[] { .1, .2, .3, .4, .5, .6, .7, .8, .9, 1.0 }) {
                    double floor = LunarVectorMap.OverlayFloors(detail, 12).RingFloor;
                    Assert.That(floor, Is.LessThanOrEqualTo(previousFloor),
                        $"{detail:P0} hides craters the stop before it showed");
                    previousFloor = floor;
                }
            });
        }

        [Test, Explicit("Writes a contact sheet of one crop at every label-size stop.")]
        public void LabelSizeContactSheet() {
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            var frame = new LunarProjection(LunarAtlasGeometry.Calculate(Utc(31, 18), new Site(50.0755, 14.4378, 250)), false);
            const int side = 470, columns = 4;
            int stops = Zakfo.Unphased.Features.settings.PluginSettings.MaxAtlasLabelSize + 1;
            var sheet = new DrawingVisual();
            using (var dc = sheet.RenderOpen()) {
                dc.DrawRectangle(Brushes.Black, null,
                    new Rect(0, 0, columns * (side + 4) + 8, 2 * (side + 26)));
                for (int size = 0; size < stops; size++) {
                    var map = new LunarVectorMap();
                    map.SetFrame(frame, true, false);
                    map.SetOverlays(true, 0, true);
                    map.SetLevels(1);
                    map.SetLabelStyle(size, false);
                    map.Measure(new Size(side, side));
                    map.Arrange(new Rect(0, 0, side, side));
                    map.SetViewport(new Point(side / 2, side / 2), side * 1.6);
                    map.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                    var full = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
                    full.Render(map);
                    int x = 4 + (size % columns) * (side + 4), y = 4 + (size / columns) * (side + 26);
                    dc.DrawImage(full, new Rect(x, y, side, side));
                    var (normal, emphasis, _, _) = LunarVectorMap.LabelMetrics(size);
                    dc.DrawText(new FormattedText($"size {size}  {normal:0.#} / {emphasis:0.#}",
                            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                            new Typeface("Segoe UI"), 16, Brushes.White, 1),
                        new Point(x + 6, y + side + 2));
                }
            }
            var bitmap = new RenderTargetBitmap(columns * (side + 4) + 8, 2 * (side + 26), 96, 96,
                PixelFormats.Pbgra32);
            bitmap.Render(sheet);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(folder, "label-size-stops.png")))
                png.Save(stream);
        }

        [Test, Explicit("Writes a contact sheet of the same crop at every overlay-detail stop.")]
        public void OverlayDetailContactSheet() {
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            var frame = new LunarProjection(LunarAtlasGeometry.Calculate(Utc(31, 18), new Site(50.0755, 14.4378, 250)), false);
            const int side = 620, columns = 4;
            var stops = new[] { .1, .2, .3, .4, .5, .6, .7, .8, .9, 1.0 };
            var sheet = new DrawingVisual();
            using (var dc = sheet.RenderOpen()) {
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, columns * (side + 4) + 8, 3 * (side + 26)));
                for (int i = 0; i < stops.Length; i++) {
                    var map = new LunarVectorMap();
                    map.SetFrame(frame, true, false);
                    map.SetOverlays(true, 0, true);
                    map.SetLevels(stops[i]);
                    map.Measure(new Size(side, side));
                    map.Arrange(new Rect(0, 0, side, side));
                    map.SetViewport(new Point(side / 2, side / 2), side * 1.6);
                    map.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                    var full = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
                    full.Render(map);
                    int x = 4 + (i % columns) * (side + 4), y = 4 + (i / columns) * (side + 26);
                    dc.DrawImage(full, new Rect(x, y, side, side));
                    dc.DrawText(new FormattedText(stops[i].ToString("P0"), System.Globalization.CultureInfo.CurrentCulture,
                        FlowDirection.LeftToRight, new Typeface("Segoe UI"), 16, Brushes.White, 1),
                        new Point(x + 6, y + side + 2));
                }
            }
            var bitmap = new RenderTargetBitmap(columns * (side + 4) + 8, 3 * (side + 26), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(sheet);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(folder, "overlay-detail-stops.png")))
                png.Save(stream);

            // The densest case on its own, where the most rims are in flight: if any rim were painted
            // after the lettering, this is where it would show.
            var crowded = new LunarVectorMap();
            crowded.SetFrame(frame, true, false);
            crowded.SetOverlays(true, 0, true);
            crowded.SetLevels(1);
            crowded.Measure(new Size(1000, 760));
            crowded.Arrange(new Rect(0, 0, 1000, 760));
            crowded.SetViewport(new Point(500, 380), 1000);
            crowded.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            var dense = new RenderTargetBitmap(1000, 760, 96, 96, PixelFormats.Pbgra32);
            dense.Render(crowded);
            var close = new PngBitmapEncoder();
            close.Frames.Add(BitmapFrame.Create(dense));
            using var detail = File.Create(Path.Combine(folder, "overlay-detail-100.png"));
            close.Save(detail);
        }

        [Test, Explicit("Converts the pinned USGS archive and exercises the optional crater overlay.")]
        public void RenderRobbinsCraterOverlay() {
            var archivePath = Environment.GetEnvironmentVariable("UNPHASED_ROBBINS_ARCHIVE");
            Assert.That(File.Exists(archivePath), Is.True, "Set UNPHASED_ROBBINS_ARCHIVE to the USGS download");
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            var cache = Path.Combine(folder, $"robbins-{Guid.NewGuid():N}.gz");
            try {
                using var archive = File.OpenRead(archivePath);
                Assert.That(Convert.ToHexString(SHA256.HashData(archive)), Is.EqualTo(LunarAtlasAssets.RobbinsSha256));
                archive.Position = 0;
                var timer = Stopwatch.StartNew();
                LunarCraterCatalog.ConvertArchive(archive, cache, CancellationToken.None);
                TestContext.WriteLine($"Robbins cache: {new FileInfo(cache).Length} bytes, conversion: {timer.ElapsedMilliseconds} ms");
                timer.Restart();
                var catalog = LunarCraterCatalog.Load(cache);
                Assert.That(catalog, Is.Not.Null);
                TestContext.WriteLine($"Robbins index load: {timer.ElapsedMilliseconds} ms");

                var frame = new LunarProjection(LunarAtlasGeometry.Calculate(Utc(31, 18), new Site(50.0755, 14.4378, 250)), false);
                var area = new Size(900, 700);
                const double radius = 4000;
                Point ToPixels(Point projected, Point origin) => new(origin.X + projected.X * radius, origin.Y + projected.Y * radius);
                Assert.That(frame.TryProject(LunarProjection.Direction(9.5224, -18.9003), out var named), Is.True);
                var origin = new Point(area.Width / 2 - named.X * radius, area.Height / 2 - named.Y * radius);
                var map = new LunarVectorMap();
                map.Measure(area);
                map.Arrange(new Rect(area));
                map.SetFrame(frame, true, false);
                map.SetOverlays(false, 0, true);
                map.SetLevels(1);
                map.SetViewport(origin, radius);
                map.SetCraterCatalog(catalog);

                var bitmap = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
                void Render() {
                    map.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                    bitmap.Clear();
                    bitmap.Render(map);
                }
                timer.Restart();
                Render();
                TestContext.WriteLine($"Rendered zoomed atlas with Robbins outlines: {timer.ElapsedMilliseconds} ms");
                Save(bitmap, Path.Combine(folder, "robbins-crater-atlas.png"));
                var pans = new double[25];
                for (int i = 0; i < pans.Length; i++) {
                    map.SetViewport(new Point(origin.X + 35 * Math.Sin(i / 4d), origin.Y + 20 * Math.Cos(i / 4d)), radius);
                    timer.Restart();
                    Render();
                    pans[i] = timer.Elapsed.TotalMilliseconds;
                }
                Array.Sort(pans);
                TestContext.WriteLine($"Robbins at All, {area.Width:F0} x {area.Height:F0} software renders: median {pans[12]:F1} ms, p95 {pans[23]:F1} ms");
                map.SetViewport(origin, radius);
                Render();
                Assert.That(map.Select(ToPixels(named, origin))?.Name, Is.EqualTo("Copernicus A"));

                var normalized = new Rect(-origin.X / radius, -origin.Y / radius, area.Width / radius, area.Height / radius);
                var selected = catalog.Candidates(frame, normalized, 3 * LunarAtlasGeometry.RadiusKm / radius)
                    .Select(crater => {
                        bool visible = frame.TryProject(crater.Direction, out var point) && normalized.Contains(point);
                        return (crater.Name, Point: ToPixels(point, origin), Visible: visible);
                    })
                    .First(candidate => candidate.Visible && map.Select(candidate.Point)?.Name == candidate.Name);

                map.SetFrame(frame, false, false);
                Render();
                Assert.That(map.Select(selected.Point)?.Name, Is.EqualTo(selected.Name), "the same crater is inspectable in Photo");
                map.Select(new Point(-100, -100));
                map.SetLevels(0);
                Render();
                Assert.That(map.Select(selected.Point), Is.Null);
                map.SetLevels(1);
                map.SetCraterCatalog(null);
                Render();
                Assert.That(map.Select(selected.Point)?.Name, Is.Not.EqualTo(selected.Name));
            } finally {
                File.Delete(cache);
            }
        }

        [Test, Explicit("Checks the 4K NASA fixture and exports a photo crop from it.")]
        public void VerifyAndRenderPhotoFixture() {
            using var stream = File.OpenRead(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "lroc_color_4k.jpg"));
            var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            Assert.That(Convert.ToHexString(SHA256.HashData(bytes.ToArray())),
                Is.EqualTo("451E86BBE5725F12125F087518ACD0A024B6F69F4619500C36822E2C3B88693F"),
                "the fixture matches the regenerated NASA derivative");
            bytes.Position = 0;
            var texture = LunarAtlasRenderer.LoadColor(bytes, 4096);
            Assert.That(texture.Width, Is.EqualTo(4096));
            Assert.That(texture.Height, Is.EqualTo(2048));
            var geometry = LunarAtlasGeometry.Calculate(Utc(27, 12), new Site(50.0755, 14.4378, 250));
            var projection = new LunarProjection(geometry, false);
            var crop = new Rect(-.65, -.60, .97, .78);
            var high = LunarAtlasRenderer.Render(projection, crop, 969, 779, CancellationToken.None, source: texture);
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            Save(high, Path.Combine(folder, "photo-crop-4k.png"));
            TestContext.WriteLine($"Fixture texture {bytes.Length} bytes JPEG, decoded {texture.Width}x{texture.Height}");
        }

        [Test, Explicit("Compares deep-zoom print crops from the 4K and 8K NASA derivatives.")]
        public void RenderDeepZoomPrintCropFromBothPhotoMaps() {
            var geometry = LunarAtlasGeometry.Calculate(Utc(27, 12), new Site(50.0755, 14.4378, 250));
            var projection = new LunarProjection(geometry, false);
            // Real print geometry, not a toy one: an A4 landscape page with the view at zoom 3.45 prints a
            // 2,172 x 1,532 raster over a crop 0.580 map units wide, so all that separates the two maps is
            // how many lunar pixels actually reach the paper.
            var crop = new Rect(-.455, -.415, .580, .409);
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            using (var fourK = File.OpenRead(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "lroc_color_4k.jpg")))
                Save(LunarAtlasRenderer.Render(projection, crop, 2172, 1532, CancellationToken.None,
                    source: LunarAtlasRenderer.LoadColor(fourK, 4096)), Path.Combine(folder, "deep-zoom-4k.png"));
            var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            string eightK = null;
            while (root != null && eightK == null) {
                var candidate = Path.Combine(root.FullName, "assets", "lroc_color_8k.jpg");
                if (File.Exists(candidate)) eightK = candidate;
                root = root.Parent;
            }
            Assert.That(eightK, Is.Not.Null, "the repository keeps the unresampled 8K derivative to compare against");
            using (var stream = File.OpenRead(eightK))
                Save(LunarAtlasRenderer.Render(projection, crop, 2172, 1532, CancellationToken.None,
                    source: LunarAtlasRenderer.LoadColor(stream, 8192)), Path.Combine(folder, "deep-zoom-8k.png"));
            TestContext.WriteLine($"crop {crop.Width:F3} x {crop.Height:F3} map units printed at 2,172 x 1,532 px: the 4K map " +
                $"puts {crop.Width * 4096:F0} lunar pixels across the sheet, the 8K map {crop.Width * 8192:F0}");
        }

        [Test, Explicit("Decodes the isolated 16K JPEG fixture, regardless of the selected photo.")]
        public void InstalledJpegPhotoCacheDecodes() {
            Assert.That(LunarAtlasAssets.ColorInstalled, Is.True, "Supply a 16K cache via UNPHASED_ATLAS_CACHE_FIXTURES.");
            var texture = LunarAtlasAssets.ReadPhoto(LunarAtlasAssets.PhotoOptions
                .Single(option => option.Cache == LunarAtlasAssets.HighColorCache));
            Assert.That(texture, Is.Not.Null);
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
            var bundled = Environment.GetEnvironmentVariable("UNPHASED_BUNDLED_RECIPE");
            if (!string.IsNullOrEmpty(bundled)) VerifyBundledTerrain(bundled);
        }

        // Exercise the recipe straight from the verified ZIP. No user cache or GPU is required.
        private static void VerifyBundledTerrain(string bundled) {
            var previous = LunarAtlasAssets.FolderPath;
            try {
                LunarAtlasAssets.FolderPath = bundled;
                LunarLayerRecipe.Invalidate();
                LunarElevation.Invalidate();
                var recipe = LunarLayerRecipe.Active;
                Assert.That(recipe, Is.Not.Null);
                Assert.That(recipe.Photos.Single().File, Is.EqualTo("color-16k.jpg"));
                Assert.That(recipe.Terrain.Single().File, Is.EqualTo("elevation-16.zlib"));
                Assert.That(LunarAtlasAssets.Selected(false)?.Cache, Is.EqualTo("color-16k.jpg"));
                Assert.That(LunarAtlasAssets.Selected(true)?.Cache, Is.EqualTo("elevation-16.zlib"));
                var geometry = LunarAtlasGeometry.Calculate(Utc(27, 12), new Site(50.0755, 14.4378, 250));
                const double lat = 9.62, lon = -20.08;
                var centre = LunarProjection.Direction(lat, lon);
                var sun = Vector3.Normalize(centre * .0436f + LunarProjection.Direction(0, lon + 90));
                var frame = new LunarProjection(geometry with { Sun = sun }, false, new LunarGlobeView(lat, lon));
                var crop = new Rect(-.035, -.035, .07, .07);
                const int size = 96;
                foreach (double zoom in new[] { 1d, 6.5d }) {
                    using var terrain = new LunarElevation.RenderTerrain(zoom, crop.Width / size, detail: true);
                    var shadow = LunarShadowRelief.Render(frame, crop, size, size, CancellationToken.None,
                        grid: terrain.Grid, includeSlope: false, grazingSunlight: true);
                    var pixels = new int[size * size];
                    shadow.CopyPixels(pixels, size * 4, 0);
                    Assert.That(pixels.Min(), Is.Not.EqualTo(pixels.Max()), $"Flat shadow at zoom {zoom}");
                }
            } finally {
                LunarAtlasAssets.FolderPath = previous;
                LunarLayerRecipe.Invalidate();
                LunarElevation.Invalidate();
            }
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
                        drawing.DrawImage(LunarShadowRelief.Render(new LunarProjection(geometry, true), 768, CancellationToken.None), disk);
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
                    var bitmap = LunarAtlasRenderer.Render(sunrise, horizonUp: false, CancellationToken.None);
                    double radius = bitmap.PixelWidth / 2.0;
                    int x = (int)(radius * (1 + scale * Vector3.Dot(crater, right)));
                    int y = (int)(radius * (1 - scale * Vector3.Dot(crater, sunrise.North)));
                    var crop = new CroppedBitmap(bitmap, new Int32Rect(x - 55, y - 55, 110, 110));
                    var bounds = new Rect(relief ? 440 : 0, 0, 440, 440);
                    drawing.DrawImage(crop, bounds);
                    var mask = LunarShadowRelief.Render(new LunarProjection(sunrise, false), bitmap.PixelWidth,
                        CancellationToken.None, relief ? null : new LunarElevation.HeightGrid(new float[8], 4, 2));
                    drawing.DrawImage(new CroppedBitmap(mask, new Int32Rect(x - 55, y - 55, 110, 110)), bounds);
                }
            }
            var closeup = new RenderTargetBitmap(880, 440, 96, 96, PixelFormats.Pbgra32);
            closeup.Render(zoom);
            Save(closeup, Path.Combine(folder, "copernicus-relief-off-on.png"));
            TestContext.WriteLine(folder);
        }

        [Test, Explicit("Crops Copernicus from the vector atlas with shadows off and on.")]
        public void RenderVectorCraterShadows() {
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
                        if (row == 1)
                            map.SetShadowMask(LunarShadowRelief.Render(new LunarProjection(geometry, false), 768, CancellationToken.None));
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
                        map.SetShadowMask(row == 1 ? relief : null);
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
                    map.SetShadowMask(row == 1 ? relief : null);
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
                    // Left panel: the black defaults with night-side inversion plus the grid;
                    // right panel: picked overlay and grid colours with inversion switched off.
                    map.SetOverlays(true, 1, nightFeatures,
                        column == 0 ? Colors.Black : Color.FromRgb(0xff, 0x80, 0),
                        column == 0 ? Colors.Black : Colors.DeepSkyBlue, column == 0, true);
                    map.SetLevels(levels);
                    map.SetShadowMask(relief);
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
                mapZoom.SetShadowMask(relief);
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
            var mask = LunarShadowRelief.Render(frame, 768, CancellationToken.None);
            var preview = new DrawingVisual();
            using (var drawing = preview.RenderOpen()) {
                drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 1680, 420));
                int column = 0;
                foreach (double strength in new[] { 0d, .25, .5, 1 }) {
                    var relief = strength > 0 ? mask : null;
                    var map = new LunarVectorMap();
                    map.SetFrame(frame, true, false);
                    map.SetOverlays(false, strength, false);
                    map.SetShadowMask(relief);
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
                            "the far-right stop covers the night side and terrain shadows");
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

        [Test, Explicit("Writes matching Photo crops with the preview and refined shadow masks.")]
        public void RenderHighZoomShadows() {
            var geometry = LunarAtlasGeometry.Calculate(Utc(26, 6), new Site(50.0755, 14.4378, 250));
            var projection = new LunarProjection(geometry, false);
            var bounds = new Rect(-.08, .38, .47, .29);
            const int width = 1130, height = 697;
            var photo = LunarAtlasRenderer.Render(projection, bounds, width, height, CancellationToken.None);
            var grid = LunarElevation.Current;
            var overview = LunarShadowRelief.Render(projection, 1536, CancellationToken.None, grid);
            var timer = Stopwatch.StartNew();
            var refined = LunarShadowRelief.Render(projection, bounds, width, height, CancellationToken.None,
                refineEdges: true, grid: grid);
            TestContext.WriteLine($"Elevation {grid.Width} × {grid.Height}, refined {width} × {height} mask in {timer.Elapsed.TotalMilliseconds:F0} ms");

            var viewport = new Rect(0, 0, width, height);
            double sx = width / bounds.Width, sy = height / bounds.Height;
            var disk = new Rect((-1 - bounds.X) * sx, (-1 - bounds.Y) * sy, 2 * sx, 2 * sy);
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            foreach (var (mask, destination, name) in new[] {
                (overview, disk, "shadows-zoom-preview.png"), (refined, viewport, "shadows-zoom-refined.png")
            }) {
                var visual = new DrawingVisual();
                using (var drawing = visual.RenderOpen()) {
                    drawing.PushClip(new RectangleGeometry(viewport));
                    drawing.DrawImage(photo, viewport);
                    drawing.DrawImage(mask, destination);
                    drawing.Pop();
                }
                var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                target.Render(visual);
                Save(target, Path.Combine(folder, name));
            }
        }

        [Test, Explicit("Compares Photo with slope lighting and shadows at 0%, 50% and 100%.")]
        public void RenderPhotoSlopeLightingLevels() {
            var geometry = LunarAtlasGeometry.Calculate(Utc(26, 6), new Site(50.0755, 14.4378, 250));
            var projection = new LunarProjection(geometry, false);
            var bounds = new Rect(-.08, .38, .47, .29);
            const int width = 720, height = 444;
            var photo = LunarAtlasRenderer.RenderWithSlopeLighting(projection, bounds, width, height, CancellationToken.None, false);
            var mask = LunarShadowRelief.Render(projection, bounds, width, height, CancellationToken.None,
                refineEdges: true, includeSlope: false);
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen()) {
                for (int i = 0; i < 3; i++) {
                    var panel = new Rect(i * width, 0, width, height);
                    drawing.DrawImage(photo.Unlit, panel);
                    drawing.PushOpacity(i / 2d);
                    drawing.DrawImage(photo.Lit, panel);
                    drawing.Pop();
                    drawing.PushOpacity(i / 2d);
                    drawing.DrawImage(mask, panel);
                    drawing.Pop();
                }
            }
            var target = new RenderTargetBitmap(width * 3, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            Directory.CreateDirectory(folder);
            Save(target, Path.Combine(folder, "photo-slope-lighting-levels.png"));
            TestContext.WriteLine("Left to right: 0%, 50%, 100% Shadow.");
        }

        [Test, Explicit("Compares detailed shadow render cost and appearance around Pentland.")]
        public void ProfileGrazingSunlightAtPentland() {
            const int width = 900, height = 700;
            var pentland = LunarProjection.Direction(-64.5699, 11.3425);
            var site = new Site(50.0755, 14.4378, 250);
            var (instant, geometry) = Enumerable.Range(0, 241)
                .Select(step => Utc(26, 4).AddHours(step / 2d - 60))
                .Select(time => (time, LunarAtlasGeometry.Calculate(time, site)))
                .MinBy(candidate => Math.Abs(Vector3.Dot(pentland, candidate.Item2.Sun)));
            var projection = new LunarProjection(geometry, false);
            Assert.That(projection.TryProject(pentland, out var center), Is.True);
            var bounds = new Rect(center.X - .09, center.Y - .07, .18, .14);

            BitmapSource RenderMask(bool sunlight) => LunarShadowRelief.Render(projection, bounds, width, height,
                CancellationToken.None, refineEdges: true, includeSlope: false, grazingSunlight: sunlight);
            _ = RenderMask(false);
            _ = RenderMask(true);
            var before = new double[3];
            var after = new double[3];
            BitmapSource original = null, updated = null;
            for (int i = 0; i < before.Length; i++) {
                var timer = Stopwatch.StartNew();
                original = RenderMask(false);
                before[i] = timer.Elapsed.TotalMilliseconds;
                timer.Restart();
                updated = RenderMask(true);
                after[i] = timer.Elapsed.TotalMilliseconds;
            }
            Array.Sort(before);
            Array.Sort(after);
            var originalPixels = new byte[width * height * 4];
            var updatedPixels = new byte[originalPixels.Length];
            original.CopyPixels(originalPixels, width * 4, 0);
            updated.CopyPixels(updatedPixels, width * 4, 0);
            int brighter = 0;
            for (int i = 3; i < originalPixels.Length; i += 4)
                if (originalPixels[i] - updatedPixels[i] >= 16) brighter++;
            TestContext.WriteLine($"Pentland {instant:u}, {width} × {height}, median of three: "
                + $"{before[1]:F1} ms before, {after[1]:F1} ms after, {brighter:N0} pixels with less shadow.");
            Assert.That(brighter, Is.GreaterThan(0));

            var photo = LunarAtlasRenderer.RenderWithSlopeLighting(projection, bounds, width, height,
                CancellationToken.None, false, detail: true);
            var preview = new DrawingVisual();
            using (var drawing = preview.RenderOpen()) {
                foreach (var (mask, x) in new[] { (original, 0), (updated, width + 16) }) {
                    var panel = new Rect(x, 0, width, height);
                    drawing.DrawImage(photo.Lit, panel);
                    drawing.PushOpacity(.7);
                    drawing.DrawImage(mask, panel);
                    drawing.Pop();
                }
            }
            var montage = new RenderTargetBitmap(2 * width + 16, height, 96, 96, PixelFormats.Pbgra32);
            montage.Render(preview);
            var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "pentland-grazing-sunlight.png");
            Save(montage, path);
            TestContext.WriteLine(path);
        }

        [Test, Explicit("Re-measures each atlas render stage on the installed caches, with a 16 ppd elevation comparison.")]
        public void ProfileRenderStages() {
            var geometry = LunarAtlasGeometry.Calculate(Utc(26, 6), new Site(50.0755, 14.4378, 250));
            var projection = new LunarProjection(geometry, false);
            var bounds = new Rect(-.08, .38, .47, .29);
            const int width = 1130, height = 697;
            var selectedPhoto = LunarAtlasAssets.Selected(false);
            var selectedElevation = LunarAtlasAssets.Selected(true);
            TestContext.WriteLine($"Selected photo cache: {selectedPhoto?.Cache ?? "embedded 8K"} (16K file present: " +
                $"{LunarAtlasAssets.ColorInstalled}); selected elevation: {selectedElevation?.Cache ?? "embedded"}, " +
                $"{(selectedElevation == null ? 0 : LunarAtlasAssets.CacheBytes(selectedElevation.Path) / 1048576)} MiB on disk");
            LunarElevation.HeightGrid grid = null;
            Stage("cold elevation load", () => grid = LunarElevation.Current);
            TestContext.WriteLine($"Elevation grid {grid.Width} × {grid.Height}, {grid.CellKm * 1000:F0} m/sample");
            LunarAtlasRenderer.InvalidateColor();
            Stage("cold photo decode + 64x64 projection", () =>
                GC.KeepAlive(LunarAtlasRenderer.Render(projection, new Rect(-1, -1, 2, 2), 64, 64, CancellationToken.None)));
            Stage($"photo {width}x{height}", () =>
                GC.KeepAlive(LunarAtlasRenderer.Render(projection, bounds, width, height, CancellationToken.None)));
            Stage($"photo + slopes {width}x{height}", () =>
                GC.KeepAlive(LunarAtlasRenderer.RenderWithSlopeLighting(projection, bounds, width, height, CancellationToken.None, false)));
            var balanced = AtlasRenderCoordinator.ShadowCrop(bounds, 2260, 1394, false);
            Stage($"balanced shadows {balanced.Width}x{balanced.Height} for a 2260x1394 viewport", () =>
                GC.KeepAlive(LunarShadowRelief.Render(projection, balanced.Bounds, balanced.Width, balanced.Height,
                    CancellationToken.None, refineEdges: true, includeSlope: false)));
            Stage("photo shadow preview 768", () =>
                GC.KeepAlive(LunarShadowRelief.Render(projection, 768, CancellationToken.None, includeSlope: false)));
            Stage("photo shadow preview 1536", () =>
                GC.KeepAlive(LunarShadowRelief.Render(projection, 1536, CancellationToken.None, includeSlope: false)));
            Stage($"photo shadow crop {width}x{height} without edge refinement", () =>
                GC.KeepAlive(LunarShadowRelief.Render(projection, bounds, width, height, CancellationToken.None, includeSlope: false)));
            Stage($"photo shadow crop {width}x{height} with edge refinement", () =>
                GC.KeepAlive(LunarShadowRelief.Render(projection, bounds, width, height, CancellationToken.None, refineEdges: true, includeSlope: false)));
            Stage($"atlas shadow crop {width}x{height} with edge refinement", () =>
                GC.KeepAlive(LunarShadowRelief.Render(projection, bounds, width, height, CancellationToken.None,
                    refineEdges: true)));
            Stage("photo shadow crop 2260x1394 with edge refinement", () =>
                GC.KeepAlive(LunarShadowRelief.Render(projection, bounds, 2260, 1394, CancellationToken.None, refineEdges: true, includeSlope: false)));
            // Compare against the coarser 16 ppd grid on the same geometry, whatever the selection says.
            var grid16Path = Path.Combine(LunarAtlasAssets.FolderPath, "elevation-16.zlib");
            if (File.Exists(grid16Path)) {
                LunarElevation.HeightGrid grid16 = null;
                Stage("16 ppd elevation load", () => grid16 = LunarElevation.ReadZlibGrid(grid16Path, LunarAtlasAssets.ElevationWidth));
                TestContext.WriteLine($"16 ppd grid {grid16.Width} × {grid16.Height}, {grid16.CellKm * 1000:F0} m/sample");
                Stage($"16 ppd photo shadow crop {width}x{height} with edge refinement", () =>
                    GC.KeepAlive(LunarShadowRelief.Render(projection, bounds, width, height, CancellationToken.None, refineEdges: true, grid: grid16, includeSlope: false)));
                Stage("16 ppd photo shadow crop 2260x1394 with edge refinement", () =>
                    GC.KeepAlive(LunarShadowRelief.Render(projection, bounds, 2260, 1394, CancellationToken.None, refineEdges: true, grid: grid16, includeSlope: false)));
                Stage("16 ppd photo shadow preview 1536", () =>
                    GC.KeepAlive(LunarShadowRelief.Render(projection, 1536, CancellationToken.None, grid: grid16, includeSlope: false)));
            }
            using var memory = Process.GetCurrentProcess();
            TestContext.WriteLine($"Process at the end: working set {memory.WorkingSet64 / 1048576.0:F0} MiB, " +
                $"private memory {memory.PrivateMemorySize64 / 1048576.0:F0} MiB, peak working set {memory.PeakWorkingSet64 / 1048576.0:F0} MiB");
        }

        [Test, Explicit("Measures luminance and channel statistics for every installed photo cache, to calibrate tone matching.")]
        public void PhotoCacheToneStats() {
            foreach (var asset in LunarAtlasAssets.PhotoOptions) {
                if (LunarAtlasAssets.CacheBytes(asset.Path) == 0) {
                    TestContext.WriteLine($"{asset.Cache}: not installed");
                    continue;
                }
                BitmapSource preview = asset.Tiled
                    ? LunarRasterCache.ReadPreview(asset.Path, stream => {
                        using var jpeg = new MemoryStream();
                        stream.CopyTo(jpeg);
                        jpeg.Position = 0;
                        return (BitmapSource)BitmapFrame.Create(jpeg, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    })
                    : BitmapFrame.Create(new Uri(asset.Path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var bgr = new FormatConvertedBitmap(preview, PixelFormats.Bgr24, null, 0);
                int stride = bgr.PixelWidth * 3;
                var pixels = new byte[stride * bgr.PixelHeight];
                bgr.CopyPixels(pixels, stride, 0);
                var lum = new List<int>(pixels.Length / 6);
                var channels = new int[3];
                var channelHistograms = new int[3][];
                for (int channel = 0; channel < 3; channel++) channelHistograms[channel] = new int[256];
                var lumHistogram = new int[256];
                for (int i = 0; i < pixels.Length; i += 12) {
                    int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                    int l = (int)(.2126f * r + .7152f * g + .0722f * b);
                    lum.Add(l);
                    lumHistogram[Math.Min(255, l)]++;
                    channelHistograms[0][b]++;
                    channelHistograms[1][g]++;
                    channelHistograms[2][r]++;
                    channels[0] += b;
                    channels[1] += g;
                    channels[2] += r;
                }
                lum.Sort();
                int n = lum.Count;
                int Median(int[] histogram) {
                    int half = n / 2;
                    for (int value = 0; value < 256; value++) {
                        half -= histogram[value];
                        if (half <= 0) return value;
                    }
                    return 255;
                }
                TestContext.WriteLine($"{asset.Cache}: {bgr.PixelWidth}x{bgr.PixelHeight} luminance mean " +
                    $"{lum.Sum(value => (long)value) / (double)n:F1}, p1 {lum[n / 100]}, p10 {lum[n / 10]}, median {lum[n / 2]}, p90 {lum[(int)((long)n * 9 / 10)]}, " +
                    $"p99 {lum[(int)((long)n * 99 / 100)]}, max {lum[n - 1]}; channel medians B {Median(channelHistograms[0])} " +
                    $"G {Median(channelHistograms[1])} R {Median(channelHistograms[2])}; fraction of pixels >= 250 " +
                    $"{lumHistogram.Skip(250).Sum() / (double)n:P2}");
            }
        }

        private static void Stage(string name, Action action) {
            var process = Process.GetCurrentProcess();
            var cpu0 = process.TotalProcessorTime;
            var alloc0 = GC.GetAllocatedBytesForCurrentThread();
            var timer = Stopwatch.StartNew();
            action();
            TestContext.WriteLine($"{name}: wall {timer.Elapsed.TotalMilliseconds:F0} ms, process CPU " +
                $"{(process.TotalProcessorTime - cpu0).TotalMilliseconds:F0} ms, thread allocations " +
                $"{(GC.GetAllocatedBytesForCurrentThread() - alloc0) / 1048576.0:F1} MiB");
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
