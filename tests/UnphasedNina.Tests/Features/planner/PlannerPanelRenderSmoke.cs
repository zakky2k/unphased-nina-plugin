// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Moq;
using NINA.Profile.Interfaces;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Tests.Features.planner {
    /// <summary>
    /// Visual smoke test, not part of the automated run: renders the whole panel - the real
    /// data template, with the real view model behind it - to PNGs in %TEMP% so the header
    /// can be eyeballed without starting N.I.N.A. The chart-only smoke covers the picture;
    /// this one covers the row above it, which is where the calendar and the night's three
    /// figures live and where a binding that resolves to nothing shows up as blank space
    /// rather than as a failure. Run it by hand after touching planner/Resources.xaml.
    /// </summary>
    [Explicit("Writes PNGs to %TEMP%; run by hand to eyeball the panel header.")]
    [NonParallelizable]
    public class PlannerPanelRenderSmoke {
        [Test]
        public void RenderThePanelAtTwoWidths() {
            var paths = new List<string>();
            var worker = new System.Threading.Thread(() => {
                // Stand-in theme, as the chart smoke uses: inside N.I.N.A. these brushes come
                // from its own theme dictionaries, and without them everything the panel paints
                // with DynamicResource turns transparent.
                var app = Application.Current ?? new Application();
                app.Resources["BackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0x16, 0x1B, 0x24));
                app.Resources["SecondaryBackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0x22, 0x2A, 0x38));
                app.Resources["TertiaryBackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0x0E, 0x16, 0x22));
                app.Resources["PrimaryBrush"] = new SolidColorBrush(Color.FromRgb(0xE8, 0xEE, 0xF6));
                app.Resources["SecondaryBrush"] = new SolidColorBrush(Color.FromRgb(0x9C, 0xAC, 0xC2));
                app.Resources["BorderBrush"] = new SolidColorBrush(Color.FromArgb(0x80, 0x5A, 0x6E, 0x8C));
                // N.I.N.A.'s own button chrome is not available to a test host, so the buttons
                // here are painted by WPF's default style: light grey boxes. Their text therefore
                // has to be dark to be legible in the picture, even though inside N.I.N.A. the same
                // key resolves to a light colour on the navy chrome. The picture shows the layout,
                // not the live colours.
                app.Resources["ButtonForegroundBrush"] = new SolidColorBrush(Color.FromRgb(0x16, 0x1B, 0x24));
                // The cluster frames take the theme's "Button background" element, so the
                // stand-in theme seeds it too; the old hardcoded frame blue keeps the
                // pictures comparable.
                app.Resources["ButtonBackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0x4F, 0xA3, 0xE0));

                var profiles = new Mock<IProfileService>();
                var profile = new Mock<IProfile>();
                profile.SetupGet(p => p.PluginSettings).Returns(new NINA.Profile.PluginSettings());
                // A site on the profile, so the planner can work a window out for itself. The
                // busy render below needs the real compute path, and with no site it never starts.
                var astro = new Mock<IAstrometrySettings>();
                NINA.Core.Model.CustomHorizon horizon = null;
                astro.SetupGet(a => a.Horizon).Returns(() => horizon);
                astro.SetupGet(a => a.Latitude).Returns(50.08804);
                astro.SetupGet(a => a.Longitude).Returns(14.42076);
                profile.SetupGet(p => p.AstrometrySettings).Returns(astro.Object);
                profiles.SetupGet(p => p.ActiveProfile).Returns(profile.Object);
                var panel = new PlannerDockableVM(
                    profiles.Object,
                    new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);

                // The same window the panel prefetches, computed for the real Prague site,
                // so the chips quote numbers a real night produces rather than fixture ones.
                var calc = new NightCalculator(new Site(50.08804, 14.42076));
                var tz = TimeZoneInfo.Local;
                var nights = new List<NightPayload>();
                for (int day = 16; day <= 25; day++) {
                    var noon = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 11, day, 12, 0, 0), tz);
                    nights.Add(calc.Compute(new DateTimeOffset(noon, TimeSpan.Zero)));
                }
                panel.Planner.ShowWindow(nights);
                panel.Planner.SelectedDate = new DateTime(2026, 11, 25);

                // 1200 shows the four clusters on one line; 900 and 620 are where the WrapPanel
                // earns its keep: the clusters size themselves now - DATE 278, ZOOM 173, TIME
                // SCRUB 172, PALETTE 231 DIP, about 855 between them - so a narrower dock drops
                // whole clusters to a second line rather than clipping a button.
                foreach (var width in new[] { 1200, 900, 620 }) paths.Add(Render(panel, width, "planner-panel"));
                panel.Planner.AddFramingTarget(new FramingTarget("M31", "M 31", .7123, 41.269, "GALXY"));
                panel.Planner.AddFramingTarget(new FramingTarget("M33", "M 33", 1.5641, 30.660, "GALXY"));
                panel.Planner.AddFramingTarget(new FramingTarget("M13", "M 13", 16.6949, 36.461, "GLOCL"));
                panel.Planner.SetMouseScrub(364.4);
                PumpUntil(() => panel.Planner.OverlayTracks.Count == 3 || panel.Planner.OverlayNotice.Length > 0,
                    "the target tracks arrived");
                Assert.That(panel.Planner.OverlayTracks.Count, Is.EqualTo(3), panel.Planner.OverlayNotice);
                paths.Add(Render(panel, 900, "planner-scrub-names", 820));
                var planner = panel.Planner;
                planner.ShowCustomHorizon = true;
                Assert.That(planner.HorizonReference.Name, Is.EqualTo("M 31"));
                Assert.That(planner.HorizonStatus, Does.Contain("No custom horizon"));
                Assert.That(planner.HorizonDarkChip, Is.Empty);
                using var horizonData = new System.IO.StringReader("0 16\n40 45\n120 12\n180 8\n245 36\n290 13\n360 16");
                horizon = NINA.Core.Model.CustomHorizon.FromReader_Standard(horizonData);
                profiles.Raise(service => service.HorizonChanged += null, EventArgs.Empty);
                PumpUntil(() => planner.CustomHorizonSamples.Count > 0, "the target horizon arrived");
                var targetHorizon = planner.CustomHorizonSamples;
                Assert.That(targetHorizon[0].Minutes, Is.Zero);
                Assert.That(targetHorizon[^1].Minutes, Is.EqualTo(planner.SelectedNight.Chart.FrameMinutes));
                Assert.That(targetHorizon.Select(sample => sample.Altitude).Distinct().Count(), Is.GreaterThan(1));
                Assert.That(planner.HorizonDarkChip, Does.StartWith("M 31 · Dark & clear "));
                Assert.That(planner.HorizonDarkChip, Is.Not.EqualTo("M 31 · Dark & clear 0 m"));
                Assert.That(planner.HorizonMoonlessChip, Does.StartWith("Moonless & clear "));
                Assert.That(planner.CustomHorizonReadout(364.4), Does.StartWith("M 31 · Az ").And.Contain("Clearance"));
                planner.GlyphStyle = PlanetGlyphStyle.Photorealistic;
                paths.Add(Render(panel, 900, "planner-custom-horizon", 850));
                paths.Add(Render(panel, 620, "planner-custom-horizon", 1000));

                planner.HorizonReference = planner.HorizonReferenceOptions.First(choice => choice.Name == "Lunar");
                PumpUntil(() => planner.CustomHorizonSamples.Count > 0, "the Moon horizon arrived");
                Assert.That(planner.CustomHorizonSamples, Is.Not.EqualTo(targetHorizon));
                Assert.That(planner.CustomHorizonReadout(364.4), Does.StartWith("Moon · Az "));
                var moonDarkTime = planner.HorizonDarkChip;
                var moonlessClearTime = planner.HorizonMoonlessChip;
                Assert.That(moonlessClearTime, Is.EqualTo("Moonless & clear 0 m"));
                planner.SetZoom(2);
                PumpUntil(() => planner.CustomHorizonSamples.Count > 0, "the zoomed horizon arrived");
                Assert.That(planner.CustomHorizonSamples[^1].Minutes, Is.EqualTo(NightChartVM.FrameMinutesAtZoom(2)));
                Assert.That(planner.HorizonDarkChip, Is.EqualTo(moonDarkTime));
                Assert.That(planner.HorizonMoonlessChip, Is.EqualTo(moonlessClearTime));
                horizon = null;
                profiles.Raise(service => service.HorizonChanged += null, EventArgs.Empty);
                Assert.That(planner.CustomHorizonSamples, Is.Empty);
                Assert.That(planner.CustomHorizonReadout(364.4), Is.Empty);
                Assert.That(planner.HorizonDarkChip, Is.Empty);
                Assert.That(planner.HorizonMoonlessChip, Is.Empty);
                planner.ShowDefaultChartElementsCommand.Execute(null);
                Assert.That(planner.ShowCustomHorizon, Is.False);

                planner.AddFramingTarget(new FramingTarget("NGC1499", "California Nebula", 4.055, 36.42166667, "BRTNB"));
                for (int i = 0; i < 7; i++)
                    planner.AddFramingTarget(new FramingTarget($"Fixture{i}", $"A long imported deep-sky target name {i}", i, 45, "GALXY"));
                PumpUntil(() => planner.OverlayTracks.Count == 10, "the ten displayed targets arrived");
                paths.Add(Render(panel, 620, "planner-overlay-limit", 1150, expandOverlays: true));
                planner.ResetTargetsCommand.Execute(null);
                planner.SetZoom(1);
                var memphis = new NightCalculator(new Site(35.15, -90.05));
                planner.ShowWindow(new[] { memphis.Compute(new DateTimeOffset(2026, 10, 5, 17, 0, 0, TimeSpan.Zero)) });
                planner.SelectedDate = planner.Nights.Single().MorningDay;
                planner.ClearScrub();
                var jupiter = planner.Planets.Single(planet => planet.Name == "Jupiter");
                jupiter.Enabled = true;
                planner.ChartVisibility.LunarOccultations.Enabled = true;
                PumpUntil(() => planner.LunarOccultations.Count == 1 && planner.OverlayTracks.Count == 1,
                    "the visible Jupiter occultation and its track arrived");
                Assert.That(planner.LunarOccultations.Single().Details, Does.Contain("Predicted start:").And.Contain("Predicted end:"));
                paths.Add(Render(panel, 900, "planner-occultation", 850));
                planner.ChartVisibility.Groups.Single(group => group.Name == "Planets").Curve.Enabled = false;
                Assert.That(planner.LunarOccultations, Is.Empty);
                paths.Add(RenderWhilePagingGrowsTheWindow(profiles.Object));
            });
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            worker.Join();

            Assert.That(paths, Has.Count.EqualTo(9));
            foreach (var path in paths) Assert.That(new System.IO.FileInfo(path).Length, Is.GreaterThan(2000));
            TestContext.Progress.WriteLine(string.Join(Environment.NewLine, paths));
        }

        /// <summary>
        /// The one round-8 question the live panel never answered: when the calendar walks off
        /// the end of the computed window, does the "computing..." readout ever actually appear,
        /// and for how long? Nothing is faked here - a second panel asks for its own first window,
        /// then pages nineteen nights along it, which is the walk that triggers the extension.
        /// Busy goes up on this thread before the compute task leaves, so the render catches it;
        /// the pump is what a real interface thread does while the answer is on its way, and the
        /// elapsed figure is the honest answer to "did I see it".
        /// </summary>
        private static string RenderWhilePagingGrowsTheWindow(IProfileService profiles) {
            var paging = new PlannerDockableVM(
                profiles, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            paging.Planner.SelectedDate = new DateTime(2026, 11, 25);
            var cold = System.Diagnostics.Stopwatch.StartNew();
            paging.Planner.EnsureComputed();
            PumpUntil(() => !paging.Planner.Busy && paging.Planner.Nights.Count > 0, "the first window arrived");
            cold.Stop();
            TestContext.Progress.WriteLine(
                $"first window, {paging.Planner.Nights.Count} nights from nothing: Busy was up for {cold.ElapsedMilliseconds} ms");

            int before = paging.Planner.Nights.Count;
            paging.Planner.SelectedDate = new DateTime(2026, 11, 25).AddDays(NightPlannerVM.FutureNights - 1);
            var snapshot = Render(paging, 620, "planner-panel-computing");
            Assert.That(paging.Planner.Busy, Is.True, "the walk off the edge left the panel working");

            var clock = System.Diagnostics.Stopwatch.StartNew();
            PumpUntil(() => !paging.Planner.Busy, "the wider window arrived");
            clock.Stop();
            TestContext.Progress.WriteLine(
                $"paging past the edge: {before} nights -> {paging.Planner.Nights.Count} nights, "
                + $"Busy was up for {clock.ElapsedMilliseconds} ms");
            return snapshot;
        }

        /// <summary>Pump this thread's dispatcher queue the way N.I.N.A.'s interface thread does.</summary>
        private static void PumpUntil(Func<bool> ready, string what, int budgetMs = 30000) {
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var deadline = System.Environment.TickCount64 + budgetMs;
            while (System.Environment.TickCount64 < deadline && !ready()) {
                var frame = new System.Windows.Threading.DispatcherFrame();
                ui.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() => frame.Continue = false));
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            Assert.That(ready(), Is.True, $"timed out: {what} did not happen");
        }

        private static string Render(PlannerDockableVM panel, int width, string name, int height = 520,
            bool expandOverlays = false) {
            var path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                name == "planner-panel" ? $"planner-panel-at-{width}.png" : $"{name}-at-{width}.png");

            var dictionary = new Zakfo.Unphased.Features.planner.Resources();
            var key = typeof(PlannerDockableVM).FullName + "_Dockable";
            var root = (FrameworkElement)((DataTemplate)dictionary[key]).LoadContent();
            root.DataContext = panel;
            ((Expander)root.FindName("TargetOverlays")).IsExpanded = expandOverlays;
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();

            var horizonPicker = (ComboBox)root.FindName("HorizonReferencePicker");
            Assert.That(horizonPicker.ReadLocalValue(FrameworkElement.StyleProperty), Is.EqualTo(DependencyProperty.UnsetValue),
                "the horizon picker must inherit the same N.I.N.A. style as the glyph picker");
            Assert.That(((FrameworkElement)horizonPicker.Parent).Visibility,
                Is.EqualTo(panel.Planner.ShowCustomHorizon && panel.Planner.HasCustomHorizon ? Visibility.Visible : Visibility.Collapsed));
            var darkChip = (Border)root.FindName("HorizonDarkChip");
            Assert.That(darkChip.Visibility, Is.EqualTo(string.IsNullOrEmpty(panel.Planner.HorizonDarkChip)
                ? Visibility.Collapsed : Visibility.Visible));
            Assert.That(((Button)root.FindName("ResetPlanets")).Command, Is.SameAs(panel.Planner.ResetPlanetsCommand));
            Assert.That(((Button)root.FindName("ResetTargets")).Command, Is.SameAs(panel.Planner.ResetTargetsCommand));
            Assert.That(((Button)root.FindName("SelectAllPlanets")).Command, Is.SameAs(panel.Planner.SelectAllPlanetsCommand));
            Assert.That(((Button)root.FindName("SelectAllTargets")).Command, Is.SameAs(panel.Planner.SelectAllTargetsCommand));
            var findNext = (Button)root.FindName("FindOccultation");
            Assert.That(((FrameworkElement)findNext.Parent).Visibility, Is.EqualTo(panel.Planner.ChartVisibility.LunarOccultations.Enabled
                ? Visibility.Visible : Visibility.Collapsed));

            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = System.IO.File.Create(path)) enc.Save(fs);
            return path;
        }
    }
}
