// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CosineKitty;
using NINA.Astrometry;
using NUnit.Framework;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Tests.Features.planner {
    [NonParallelizable, Apartment(ApartmentState.STA)]
    public class OverlayGlyphTests {
        private static readonly NOVAS.Body[] Bodies = {
            NOVAS.Body.Mercury, NOVAS.Body.Venus, NOVAS.Body.Mars, NOVAS.Body.Jupiter,
            NOVAS.Body.Saturn, NOVAS.Body.Uranus, NOVAS.Body.Neptune, NOVAS.Body.Moon
        };
        private static readonly (string Code, string Label)[] TargetGlyphs = {
            ("GALXY", "Galaxy"), ("GALCL", "Galaxy group"), ("BRTNB", "Bright nebula"), ("DRKNB", "Dark nebula"),
            ("PLNNB", "Planetary nebula"), ("SNREM", "Supernova remnant"), ("OPNCL", "Open cluster"),
            ("GLOCL", "Globular cluster"), ("CL+NB", "Cluster + nebula"), ("1STAR", "Star"),
            ("2STAR", "Double star"), (null, "Manual target")
        };

        [Test]
        public void ScrubInterpolatesPhaseAcrossTheAngleWrapAndPlacesLabelsAroundOccupiedSpace() {
            var time = new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
            var phases = new Dictionary<DateTimeOffset, BodyIllumination> {
                [time] = new(.3, 170),
                [time.AddHours(1)] = new(.6, -170)
            };
            var track = new OverlayTrack(null, new[] { (time, 0.0) }, string.Empty, phases);
            var midway = track.PhaseAt(time.AddMinutes(30)).Value;
            Assert.That(midway.Fraction, Is.EqualTo(.45).Within(.001));
            Assert.That(midway.BrightSideDegrees, Is.EqualTo(180));
            Assert.That(track.PhaseAt(time.AddMinutes(62)), Is.EqualTo(phases[time.AddHours(1)]));

            var first = NightChartControl.PlaceScrubName(Array.Empty<Rect>(), 100, 50, 200, 100, 35, 16, 17);
            var second = NightChartControl.PlaceScrubName(new[] { first }, 100, 50, 200, 100, 35, 16, 17);
            var atRight = NightChartControl.PlaceScrubName(Array.Empty<Rect>(), 190, 50, 200, 100, 35, 16, 17);
            Assert.That(first.X, Is.GreaterThan(100));
            Assert.That(second.Right, Is.LessThan(100));
            Assert.That(atRight.Right, Is.LessThan(190));
        }

        [Test]
        public void CatalogGlyphsHaveDistinctSilhouettesAtScrubSize() {
            static string Render(string code) {
                const int size = 24;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                    DeepSkyGlyph.Draw(dc, code, new Point(12, 12), DeepSkyGlyph.Radius, Brushes.White, Brushes.Black);
                var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var pixels = new byte[size * size * 4];
                bitmap.CopyPixels(pixels, size * 4, 0);
                Assert.That(pixels.Where((_, index) => index % 4 == 0).Max(), Is.GreaterThan(180), code);
                return Convert.ToBase64String(pixels);
            }
            Assert.That(TargetGlyphs.Select(target => Render(target.Code)).Distinct().Count(), Is.EqualTo(TargetGlyphs.Length));
            Assert.That(Render(" smcdn "), Is.EqualTo(Render("BRTNB")));
            Assert.That(Render("NONEX"), Is.EqualTo(Render(null)));
        }

        [Test]
        public void TheGlyphPickerIncludesPhotorealisticAndDefaultsToPhase() {
            var planner = PlannerFixture.Planner();
            Assert.That(planner.GlyphStyle, Is.EqualTo(PlanetGlyphStyle.Phase));
            Assert.That(planner.GlyphStyles, Is.EqualTo(new[] {
                PlanetGlyphStyle.Basic, PlanetGlyphStyle.Phase, PlanetGlyphStyle.Detailed, PlanetGlyphStyle.Photorealistic
            }));
            foreach (var body in Bodies) {
                var basic = NightChartControl.GlyphRadius(PlanetGlyphStyle.Basic, body);
                var phase = NightChartControl.GlyphRadius(PlanetGlyphStyle.Phase, body);
                var detail = NightChartControl.GlyphRadius(PlanetGlyphStyle.Detailed, body);
                Assert.Multiple(() => {
                    Assert.That(basic, Is.LessThan(phase), body.ToString());
                    Assert.That(phase, Is.EqualTo(9), body.ToString());
                    Assert.That(detail, Is.GreaterThan(phase), body.ToString());
                });
            }
        }

        [Test]
        public void PhotorealisticArtworkRendersForEachTypeAndUsesRedInNightVision() {
            foreach (var body in Bodies.Append(NOVAS.Body.Sun)) {
                var pictures = new DrawingGroup();
                using (var dc = pictures.Open())
                    Assert.That(PhotorealisticGlyphs.DrawBody(dc, body, new Point(16, 16), 11.5,
                        Brushes.White, Brushes.Black, null, night: false), Is.True, body.ToString());
                Assert.That(pictures.Children.Single(), Is.InstanceOf<ImageDrawing>(), body.ToString());
            }
            foreach (var (code, label) in TargetGlyphs.Where(target => target.Code != null)) {
                var pictures = new DrawingGroup();
                using (var dc = pictures.Open())
                    NightChartControl.DrawTargetGlyph(dc, code, new Point(16, 16), 11.5, Brushes.White,
                        Brushes.Black, PlanetGlyphStyle.Photorealistic, ChartScheme.Default);
                Assert.That(pictures.Children.Single(), Is.InstanceOf<ImageDrawing>(), label);
            }
            var day = GlyphPixels(ChartScheme.Default, PlanetGlyphStyle.Photorealistic);
            var night = GlyphPixels(ChartScheme.Night, PlanetGlyphStyle.Photorealistic);
            Assert.That(day.Count(pixel => pixel.G > 45 && pixel.B > 35), Is.GreaterThan(20));
            Assert.That(night.Count(pixel => pixel.R > 60 && pixel.G <= 10 && pixel.B <= 8), Is.GreaterThan(20));
        }

        [Test]
        public void TheRepackedSheetKeepsItsRimsClear() {
            // The artwork ships as an RGB JPEG plus a zlib alpha plane rather than one PNG, so the rims
            // are what a packaging mistake would show first: a dropped or misaligned plane leaves the
            // glyph with a square of colour around it instead of clear corners.
            var pictures = new DrawingGroup();
            using (var dc = pictures.Open())
                Assert.That(PhotorealisticGlyphs.DrawBody(dc, NOVAS.Body.Moon, new Point(16, 16), 11.5,
                    Brushes.White, Brushes.Black, null, night: false), Is.True);
            var sprite = (BitmapSource)((ImageDrawing)pictures.Children.Single()).ImageSource;
            int stride = sprite.PixelWidth * 4;
            var pixels = new byte[stride * sprite.PixelHeight];
            sprite.CopyPixels(pixels, stride, 0);
            int centre = (sprite.PixelHeight / 2 * sprite.PixelWidth + sprite.PixelWidth / 2) * 4;
            Assert.Multiple(() => {
                Assert.That(pixels[3], Is.LessThan(30), "outside the artwork the sheet stays clear");
                Assert.That(pixels[centre + 3], Is.GreaterThan(240), "the middle of the disc is opaque");
            });
        }

        [Test]
        public void APhaseMaskFollowsTheBrightSideAroundTheDisc() {
            var centre = new Point(16, 16);
            var right = NightChartControl.IlluminatedDisc(centre, 10, new BodyIllumination(.5, 0));
            var upper = NightChartControl.IlluminatedDisc(centre, 10, new BodyIllumination(.5, -90));
            Assert.Multiple(() => {
                Assert.That(right.FillContains(new Point(21, 16)), Is.True);
                Assert.That(right.FillContains(new Point(11, 16)), Is.False);
                Assert.That(upper.FillContains(new Point(16, 11)), Is.True);
                Assert.That(upper.FillContains(new Point(16, 21)), Is.False);
                Assert.That(NightChartControl.IlluminatedDisc(centre, 10, new BodyIllumination(0, 60)), Is.Null);
            });
        }

        [TestCase(50.08, 14.42)]
        [TestCase(-33.87, 151.21)]
        public void TheMoonBrightLimbMatchesTheLocalParallacticAngle(double latitude, double longitude) {
            var site = new Site(latitude, longitude);
            var first = new DateTimeOffset(2026, 11, 17, 4, 0, 0, TimeSpan.Zero);
            var second = first.AddHours(4);
            var angles = new[] { first, second }.Select(instant => {
                const double radians = Math.PI / 180;
                var time = new AstroTime(instant.UtcDateTime);
                var observer = new Observer(latitude, longitude, 0);
                var moon = Astronomy.Equator(Body.Moon, time, observer, EquatorEpoch.OfDate, Aberration.Corrected);
                var sun = Astronomy.Equator(Body.Sun, time, observer, EquatorEpoch.OfDate, Aberration.Corrected);
                double moonDec = moon.dec * radians, sunDec = sun.dec * radians;
                double deltaRa = (sun.ra - moon.ra) * 15 * radians;
                double hourAngle = ((Astronomy.SiderealTime(time) - moon.ra) * 15 + longitude) * radians;
                // Use equatorial position angles independently of the renderer's Alt/Az projection.
                // USNO: https://aa.usno.navy.mil/downloads/reports/Tayloretal2011.pdf
                double brightLimb = Math.Atan2(Math.Cos(sunDec) * Math.Sin(deltaRa),
                    Math.Sin(sunDec) * Math.Cos(moonDec) - Math.Cos(sunDec) * Math.Sin(moonDec) * Math.Cos(deltaRa));
                double zenith = Math.Atan2(Math.Sin(hourAngle),
                    Math.Tan(latitude * radians) * Math.Cos(moonDec) - Math.Sin(moonDec) * Math.Cos(hourAngle));
                double screenAngle = -90 - (brightLimb - zenith) / radians;
                var appearance = OverlayEphemeris.Phase(NOVAS.Body.Moon, site, instant).Value;
                Assert.That(Math.IEEERemainder(appearance.BrightSideDegrees - screenAngle, 360), Is.Zero.Within(.001));
                Assert.That(appearance.Fraction, Is.InRange(.3, .7));
                return appearance.BrightSideDegrees;
            }).ToArray();
            Assert.That(Math.Abs(Math.IEEERemainder(angles[1] - angles[0], 360)), Is.GreaterThan(10));
        }

        [Test]
        public void ThePhotorealisticMoonWarmsSmoothlyWithoutChangingNightVision() {
            Color At(double altitude, ChartScheme scheme = ChartScheme.Enhanced) =>
                GlyphPixels(scheme, PlanetGlyphStyle.Photorealistic, NOVAS.Body.Moon, altitude)[16 * 32 + 16];
            var high = At(25);
            var yellow = At(15);
            var orange = At(7);
            var red = At(0);
            var between = At(11);
            Assert.Multiple(() => {
                Assert.That(yellow.R - yellow.B, Is.GreaterThan(35));
                Assert.That(orange.G, Is.LessThan(yellow.G));
                Assert.That(between.G, Is.InRange(orange.G + 1, yellow.G - 1));
                Assert.That(red.G, Is.LessThan(orange.G));
                Assert.That(red.R - red.G, Is.GreaterThan(50));
                Assert.That(yellow.B, Is.LessThan(high.B));
                Assert.That(At(0, ChartScheme.Night), Is.EqualTo(At(25, ChartScheme.Night)));
            });
        }

        [Test]
        public void InnerPlanetIlluminationVariesAndDetailedArtworkUsesTheNightPalette() {
            var site = new Site(50.08, 14.42);
            var time = new DateTimeOffset(2026, 10, 10, 23, 0, 0, TimeSpan.Zero);
            foreach (var body in new[] { NOVAS.Body.Mercury, NOVAS.Body.Venus }) {
                var first = OverlayEphemeris.Phase(body, site, time).Value;
                var later = OverlayEphemeris.Phase(body, site, time.AddDays(18)).Value;
                Assert.Multiple(() => {
                    Assert.That(first.Fraction, Is.InRange(0, 1));
                    Assert.That(later.Fraction, Is.InRange(0, 1));
                    Assert.That(Math.Abs(first.Fraction - later.Fraction), Is.GreaterThan(.02));
                    Assert.That(first.BrightSideDegrees, Is.InRange(-180, 180));
                });
            }
            Assert.That(OverlayEphemeris.Phase(NOVAS.Body.Jupiter, site, time), Is.Null);
            var day = GlyphPixels(ChartScheme.Enhanced);
            var night = GlyphPixels(ChartScheme.Night);
            Assert.That(day.Count(pixel => pixel.G > 45 && pixel.B > 35), Is.GreaterThan(20));
            Assert.That(night.Count(pixel => pixel.R > 60 && pixel.G <= 25 && pixel.B <= 25), Is.GreaterThan(20));
            Assert.That(night.Count(pixel => pixel.G > .65 * pixel.R || pixel.B > .65 * pixel.R), Is.Zero);
        }

        [Test, Explicit("Writes the glyph styles to a PNG for visual review.")]
        public void RenderTheGlyphStyles() {
            const int width = 665, height = 458;
            var visual = new DrawingVisual();
            var chart = new NightChartControl();
            using (var dc = visual.RenderOpen()) {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(19, 31, 49)), null, new Rect(0, 0, width, height));
                var solarSystem = Bodies.Append(NOVAS.Body.Sun).ToArray();
                for (int i = 0; i < solarSystem.Length; i++) Write(dc, solarSystem[i].ToString(), new Point(122 + 60 * i, 12));
                var styles = new[] {
                    (PlanetGlyphStyle.Basic, ChartScheme.Enhanced),
                    (PlanetGlyphStyle.Phase, ChartScheme.Enhanced),
                    (PlanetGlyphStyle.Detailed, ChartScheme.Enhanced),
                    (PlanetGlyphStyle.Photorealistic, ChartScheme.Enhanced),
                    (PlanetGlyphStyle.Photorealistic, ChartScheme.Night)
                };
                for (int row = 0; row < styles.Length; row++) {
                    var (style, scheme) = styles[row];
                    chart.SetScheme(scheme);
                    Write(dc, scheme == ChartScheme.Night ? "Night vision" : style.ToString(), new Point(12, 45 + 35 * row));
                    for (int i = 0; i < solarSystem.Length; i++) {
                        var body = solarSystem[i];
                        var phase = body is NOVAS.Body.Venus or NOVAS.Body.Mercury or NOVAS.Body.Moon
                            ? new BodyIllumination(body == NOVAS.Body.Venus ? .33 : .67, body == NOVAS.Body.Mercury ? -48 : 0)
                            : (BodyIllumination?)null;
                        var ink = OverlayStyle.BrushFor(i, scheme);
                        chart.DrawBodyGlyph(dc, body, new Point(143 + 60 * i, 52 + 35 * row),
                            NightChartControl.GlyphRadius(style, body), ink, style, phase);
                    }
                }
                for (int i = 0; i < TargetGlyphs.Length; i++) {
                    var (code, label) = TargetGlyphs[i];
                    var x = 52 + 109 * (i % 6);
                    var y = 255 + 67 * (i / 6);
                    NightChartControl.DrawTargetGlyph(dc, code, new Point(x - 15, y), 11.5, Brushes.White,
                        Brushes.Transparent, PlanetGlyphStyle.Photorealistic, ChartScheme.Enhanced);
                    NightChartControl.DrawTargetGlyph(dc, code, new Point(x + 15, y), 11.5, Brushes.White,
                        Brushes.Transparent, PlanetGlyphStyle.Photorealistic, ChartScheme.Night);
                    var caption = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"), 11, Brushes.White, 1) { TextAlignment = TextAlignment.Center };
                    dc.DrawText(caption, new Point(x, y + 15));
                }
                chart.SetScheme(ChartScheme.Enhanced);
                Write(dc, "Moon near the horizon", new Point(12, 393));
                var altitudes = new[] { 25, 15, 7, 0 };
                for (int i = 0; i < altitudes.Length; i++) {
                    var centre = new Point(185 + 92 * i, 411);
                    chart.DrawBodyGlyph(dc, NOVAS.Body.Moon, centre, 18, Brushes.LightGray,
                        PlanetGlyphStyle.Photorealistic, new BodyIllumination(.67, -55), altitudes[i]);
                    Write(dc, $"{altitudes[i]}°", new Point(centre.X - 10, 435));
                }
            }
            var preview = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            preview.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(preview));
            using var file = File.Create(Path.Combine(TestEnvironment.Root, "overlay-glyphs.png"));
            encoder.Save(file);
            TestContext.Progress.WriteLine(file.Name);
        }

        private static Color[] GlyphPixels(ChartScheme scheme, PlanetGlyphStyle style = PlanetGlyphStyle.Detailed,
            NOVAS.Body body = NOVAS.Body.Jupiter, double altitude = double.PositiveInfinity) {
            var chart = new NightChartControl();
            chart.SetScheme(scheme);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) {
                chart.DrawBodyGlyph(dc, body, new Point(16, 16), 11.5,
                    OverlayStyle.BrushFor(3, scheme), style, null, altitude);
            }
            var bitmap = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[32 * 32 * 4];
            bitmap.CopyPixels(pixels, 32 * 4, 0);
            return pixels.Chunk(4).Select(channels => Color.FromArgb(channels[3], channels[2], channels[1], channels[0])).ToArray();
        }

        private static void Write(DrawingContext dc, string text, Point point) =>
            dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, Brushes.White, 1), point);
    }
}
