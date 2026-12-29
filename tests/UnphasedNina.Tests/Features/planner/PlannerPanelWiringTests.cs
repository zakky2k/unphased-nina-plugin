// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Moq;
using NINA.Core.Utility;
using NINA.Profile.Interfaces;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Zakfo.Unphased.Features;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner {
    /// <summary>
    /// The panel as N.I.N.A. will actually instantiate it: the real data template, loaded,
    /// given the real view model, and laid out in a window. The night list used to be the
    /// thing that handed the chart its row and the thing that kicked off the first
    /// computation; with a calendar in its place, those wires are now attached properties on
    /// a different element, and a broken ElementName binding fails silently in the live app -
    /// the chart simply paints an empty rectangle. So this loads the markup and looks.
    /// </summary>
    [NonParallelizable, Apartment(ApartmentState.STA)]
    public partial class PlannerPanelWiringTests {
        private Window host;
        private string previousCacheFolder;

        [TestCase(1.0, 12)]
        [TestCase(1.5, 18)]
        public void OrreryFooterKeepsTheSceneAndLongDetailsReachable(double scale, double font) {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(),
                new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            var root = Panel(panel);
            panel.ShowOrreryCommand.Execute(null);
            var view = (OrreryView)root.FindName("Orrery");
            var stamp = (TextBlock)root.FindName("OrreryTime");
            var atlas = (Button)root.FindName("OrreryHandoff");
            var details = (Button)root.FindName("OrreryDetails");
            var footer = (OrreryFooter)stamp.Parent;
            footer.LayoutTransform = new ScaleTransform(scale, scale);
            TextBlock.SetFontSize(footer, font);
            stamp.Text = "Wednesday 30 September 2026 UTC 23:59:59";
            string text = string.Join(" · ", Enumerable.Repeat("Long observing site and status", 10));
            panel.Orrery.Receive(System.Text.Json.JsonSerializer.SerializeToElement(new {
                revision = 0, state = new { utc = 1741976100000L, selected = "Jupiter", status = text,
                    layers = Array.Empty<string>(), overlays = Array.Empty<string>(),
                    zoom = new { offer = true, value = 0 } }
            }));
            host.Height = 480;
            foreach (int width in new[] { 178, 190, 900, 178 }) {
                host.Width = width;
                host.UpdateLayout();
                Assert.That(view.ActualHeight, Is.GreaterThan(40), $"width {width}");
                Assert.That(details.ActualWidth, Is.Positive);
                Assert.That(atlas.IsVisible && atlas.IsEnabled, Is.True);
                Assert.That(atlas.CommandParameter, Is.EqualTo("atlas-handoff"));
                Assert.That(atlas.Command, Is.SameAs(panel.Orrery.ActionCommand));
                Assert.That(AutomationProperties.GetName(details), Does.Contain(text));
                Assert.That(details.Focusable && details.IsTabStop, Is.True);
                Assert.That(new ButtonAutomationPeer(details).GetPattern(PatternInterface.Invoke), Is.Not.Null);
                if (width <= 190) {
                    Assert.That(details.ActualWidth, Is.EqualTo(footer.ActualWidth).Within(1));
                    Assert.That(atlas.TranslatePoint(new Point(), footer).Y, Is.GreaterThanOrEqualTo(stamp.ActualHeight - 1));
                    Assert.That(details.TranslatePoint(new Point(), footer).Y,
                        Is.GreaterThanOrEqualTo(stamp.ActualHeight + atlas.ActualHeight - 1));
                } else if (scale == 1) {
                    Assert.That(details.TranslatePoint(new Point(), footer).X, Is.GreaterThan(stamp.ActualWidth));
                }
            }
            ((IInvokeProvider)new ButtonAutomationPeer(details)).Invoke();
            host.Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            var popup = PresentationSource.CurrentSources.Cast<PresentationSource>()
                .Where(source => source.RootVisual != null && source.RootVisual.Dispatcher.CheckAccess())
                .SelectMany(source => Visual<ContextMenu>(source.RootVisual))
                .Single(menu => menu.PlacementTarget == details);
            try {
                Assert.That(Only<TextBox>(popup).Text, Is.EqualTo(AutomationProperties.GetName(details)));
            } finally {
                popup.IsOpen = false;
            }
        }

        [Test]
        public void StartupIntroductionShowsClosesAndCanBeShownAgain() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(),
                new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            bool originalChoice = settings.ShowStartupMessages;
            try {
                settings.ShowStartupMessages = true;
                var root = Panel(panel);
                var intro = (Border)root.FindName("StartupIntro");
                var close = (Button)root.FindName("DismissStartupIntro");
                Assert.That(intro.IsVisible, Is.True);
                var body = Only<ScrollViewer>(intro);
                var reminder = ((StackPanel)body.Content).Children.OfType<TextBlock>().Last();
                foreach (var width in new[] { 490, 640, 970, 2000 }) {
                    host.Width = width;
                    host.Height = 400;
                    host.UpdateLayout();
                    Assert.That(body.ComputedVerticalScrollBarVisibility, Is.EqualTo(Visibility.Collapsed), $"Width {width}");
                    Assert.That(body.ScrollableHeight, Is.Zero, $"Width {width}");
                    Assert.That(reminder.ActualHeight, Is.Positive);
                    Assert.That(reminder.TranslatePoint(new Point(0, reminder.ActualHeight), body).Y,
                        Is.LessThanOrEqualTo(body.ActualHeight + 1), $"Final line at width {width}");
                    Assert.That(intro.ActualWidth, Is.LessThanOrEqualTo(root.ActualWidth));
                }
                // If the dock itself is shorter than the message, keep the text and Close reachable.
                host.Width = 490;
                host.Height = 160;
                host.UpdateLayout();
                Assert.That(body.ScrollableHeight, Is.Positive);
                Assert.That(close.IsVisible, Is.True);
                close.Command.Execute(null);
                Assert.That(intro.Visibility, Is.EqualTo(Visibility.Collapsed));
                settings.ShowStartupMessages = true;
                Assert.That(intro.IsVisible, Is.True);
            } finally {
                settings.ShowStartupMessages = originalChoice;
            }
        }

        [Test]
        public void ScrubbingKeepsOverlayLegendAndChartElementsInPlace() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(),
                new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            var planner = panel.Planner;
            planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            planner.SelectedDate = PlannerFixture.Local(2026, 11, 25, 0, 0);
            var root = Panel(panel);
            OpenGroups(root, "OVERLAYS", "CHART ELEMENTS");
            var legend = (ItemsControl)root.FindName("OverlayLegend");
            var overlays = Group(root, "OVERLAYS");
            var controls = Group(root, "CHART ELEMENTS");
            var times = new[] { 0, 60, 120, 180, 240 };
            double[] altitudes = { -89.9, -9.1, 0, 9.9, 10 };
            var choices = planner.Planets.Where(choice => choice.Planet.HasValue).Take(5)
                .Concat(new[] { new OverlayChoice("California Nebula", 7), new OverlayChoice("M 31", 8) }).ToArray();
            var tracks = choices.Select((choice, index) => new OverlayTrack(choice,
                times.Select((minutes, i) => (planner.SelectedNight.Chart.TimeAtMinutes(minutes),
                    altitudes[(i + index) % altitudes.Length])).ToArray(),
                string.Empty, new Dictionary<DateTimeOffset, BodyIllumination>())).ToArray();
            typeof(NightPlannerVM).GetMethod("PublishTracks", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(planner, new object[] { tracks });

            var entries = planner.OverlayLegend.ToArray();
            foreach (double dockWidth in new[] { 1250, 560 }) {
                host.Width = dockWidth;
                planner.ClearScrub();
                host.UpdateLayout();
                var chartPosition = controls.TranslatePoint(new Point(), root);
                var overlayWidth = overlays.ActualWidth;
                var rows = Visual<OverlayAltitudeReadout>(legend).ToArray();
                Assert.That(rows, Has.Length.EqualTo(choices.Length));
                var positions = rows.Select(row => row.TranslatePoint(new Point(), legend)).ToArray();
                var widths = rows.Select(row => row.ActualWidth).ToArray();
                if (dockWidth == 560)
                    Assert.That(positions.Select(position => position.Y).Distinct().Count(), Is.GreaterThan(1),
                        "the narrow dock wraps the legend into multiple rows");
                foreach (var time in times) {
                    planner.SetMouseScrub(time);
                    host.UpdateLayout();
                    Assert.That(entries[0].Altitude, Is.EqualTo(OverlayLegendEntry.FormatAltitude(
                        altitudes[Array.IndexOf(times, time)], System.Globalization.CultureInfo.CurrentCulture)));
                    Assert.That(((TextBlock)rows[0].Child).Text, Is.EqualTo(entries[0].Altitude));
                    Assert.That(planner.OverlayLegend.SequenceEqual(entries), Is.True, "scrubbing updates the existing legend entries");
                    Assert.That(Visual<OverlayAltitudeReadout>(legend), Is.EqualTo(rows), "scrubbing retains the existing controls");
                    Assert.That(controls.TranslatePoint(new Point(), root), Is.EqualTo(chartPosition));
                    Assert.That(overlays.ActualWidth, Is.EqualTo(overlayWidth));
                    Assert.That(rows.Select(row => row.TranslatePoint(new Point(), legend)), Is.EqualTo(positions));
                    Assert.That(rows.Select(row => row.ActualWidth), Is.EqualTo(widths));
                }
            }
        }

        [SetUp]
        public void SetUp() {
            previousCacheFolder = LunarAtlasAssets.FolderPath;
            LunarAtlasAssets.FolderPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures");
            LunarAtlasRenderer.InvalidateColor();
            WpfHost.Ensure();
            // An off-screen window, because template bindings, the visual tree and layout all
            // need the content to be hosted; 8x8 would squeeze the panel's star-sized rows.
            host = new Window {
                Left = -32000, Top = -32000, Width = 900, Height = 700,
                ShowInTaskbar = false, Opacity = 0, ShowActivated = false,
            };
            host.Show();
            // The stand-in theme, the same keys the render smoke seeds: inside N.I.N.A. these
            // brushes come from the user's theme, and a bare test window has none of them. Left
            // unset, every DynamicResource in the panel comes back unresolved - which is how a
            // trigger that recolours the live panel looks here like a trigger that never fired.
            host.Resources["BackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0x16, 0x1B, 0x24));
            host.Resources["SecondaryBackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0x22, 0x2A, 0x38));
            host.Resources["PrimaryBrush"] = new SolidColorBrush(Color.FromRgb(0xE8, 0xEE, 0xF6));
            host.Resources["SecondaryBrush"] = new SolidColorBrush(Color.FromRgb(0x9C, 0xAC, 0xC2));
            host.Resources["BorderBrush"] = new SolidColorBrush(Color.FromArgb(0x80, 0x5A, 0x6E, 0x8C));
            host.Resources["ButtonForegroundBrush"] = new SolidColorBrush(Color.FromRgb(0xE8, 0xEE, 0xF6));
            // The cluster frames are painted with N.I.N.A.'s "Button background" element,
            // so the stand-in theme has to define that key too - the same blue the frames
            // used to hardcode, which keeps the point of the frame test measurable.
            host.Resources["ButtonBackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0x4F, 0xA3, 0xE0));
        }

        [TearDown]
        public void TearDown() {
            host.Close();
            host = null;
            if (resizeSettingsPath != null) {
                File.Delete(resizeSettingsPath);
                resizeSettingsPath = null;
            }
            LunarAtlasAssets.FolderPath = previousCacheFolder;
            LunarAtlasRenderer.InvalidateColor();
        }

        [Test]
        public void ThePanelIsTitledByTheManifestTitle() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);

            // This caption is what the panel tab and N.I.N.A.'s panel menu show, and the plugin list, the
            // caption above its Options and the store page show the same string read from the assembly.
            // Taking it from Plugin instead of repeating a literal is what keeps a rename down to one edit
            // in Plugin.props; the layout N.I.N.A. saves per profile keys this panel on its class name, so
            // the caption can change without moving anybody's docked panel.
            Assert.That(panel.Title, Is.EqualTo(new Plugin().Name), "the panel is titled with the manifest title");
            Assert.That(panel.Title, Is.EqualTo("Unphased Nights"), "which is no longer the old name");
        }

        [Test]
        public void ThePanelBringsItsOwnMarkToTheImagingTabStrip() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);

            // N.I.N.A.'s Imaging tab builds one show/hide button per exported panel and binds the
            // artwork on it straight to ImageGeometry, which its base class has already filled with a
            // stock puzzle piece. Here that default is null rather than a jigsaw, so this fails the
            // moment the assignment goes away - and in the app it would mean the generic piece again.
            var icon = panel.ImageGeometry;
            Assert.That(icon, Is.Not.Null, "the panel has to bring its own geometry, or N.I.N.A. draws its default");
            Assert.Multiple(() => {
                Assert.That(icon.FillContains(new Point(50, 2)), Is.True, "the badge rim the artwork is built on shows");
                Assert.That(icon.FillContains(new Point(5, 5)), Is.False, "outside the badge the corner stays clear");
                Assert.That(icon.FillContains(new Point(33, 34)), Is.True, "the Moon is a full disc, outlined");
                Assert.That(icon.FillContains(new Point(44, 28)), Is.False, "its left side stays dark");
                Assert.That(icon.FillContains(new Point(63, 30)), Is.True, "the crescent is lit on the right");
                Assert.That(icon.FillContains(new Point(50, 34)), Is.True, "the arc crosses the Moon's centre");
                Assert.That(icon.FillContains(new Point(24, 57.25)), Is.True, "the thin arc rises on the left");
                Assert.That(icon.FillContains(new Point(76, 57.25)), Is.True, "the thin arc descends on the right");
                Assert.That(icon.FillContains(new Point(51, 79)), Is.True, "the widened horizon rises in the middle");
                Assert.That(icon.FillContains(new Point(51, 94)), Is.True, "the reflected horizon extends below it");
                Assert.That(icon.FillContains(new Point(77, 25)), Is.True, "the star stays to the right of the Moon");
            });

            // N.I.N.A. composes a plugin's parts on a background thread and paints the button on the
            // UI thread, so an unfrozen geometry faults in the live app while passing here.
            Assert.That(icon.IsFrozen, Is.True, "the geometry crosses from the composing thread to the UI thread");

            // The button stretches it uniformly into a 20 DIP square, so a silhouette that is much
            // taller than it is wide comes out as a stripe instead of a mark.
            Assert.That(icon.Bounds.Width, Is.GreaterThan(0), "a geometry with no drawing in it draws nothing");
            Assert.That(icon.Bounds.Width / icon.Bounds.Height, Is.EqualTo(1).Within(.25),
                "roughly square, so the mark fills the button");
        }

        [Test]
        public void TheCalendarHandsTheChartTheSelectedNight() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            panel.Planner.ShowWindow(new[] {
                PlannerFixture.Night(2026, 11, 24, 691, 0.99),
                PlannerFixture.Night(2026, 11, 25, 692, 0.97),
                PlannerFixture.Night(2026, 11, 26, 694, 0.92),
            });
            panel.Planner.SelectedDate = PlannerFixture.Local(2026, 11, 26, 0, 0);

            var root = Panel(panel);
            var chart = Only<NightChartControl>(root);

            Assert.That(chart.Row, Is.SameAs(panel.Planner.SelectedNight),
                "the chart must be drawing the night the calendar has selected");

            // And it has to keep following, not just start in the right place.
            panel.Planner.NextNight();
            host.UpdateLayout();
            Assert.That(chart.Row, Is.SameAs(panel.Planner.SelectedNight),
                "changing the night from any direction has to redraw the chart");
        }

        [Test]
        public void AtlasTakesTheExactScrubInstantAndKeepsPlannerStateAtNarrowWidth() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            var planner = panel.Planner;
            planner.SetZoom(2);
            planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            planner.SelectedDate = PlannerFixture.Local(2026, 11, 25, 0, 0);
            planner.SetMouseScrub(383.456789);
            planner.ShowCustomHorizon = true;
            var selected = planner.SelectedNight;
            var scrub = planner.ScrubMinutes;
            var instant = selected.Chart.TimeAtMinutes(scrub.Value);
            var root = Panel(panel);
            var chart = Only<NightChartControl>(root);
            var atlas = Only<LunarAtlasView>(root);
            var picker = Only<DatePicker>(root);
            var now = Visual<Button>(Group(root, "DATE")).Single(b => ContentOf(b) == "Tonight");
            var modeSelector = (StackPanel)root.FindName("ViewMode");
            var modes = modeSelector.Children.OfType<Button>().ToArray();
            Assert.That(modes.Select(button => button.Content), Is.EqualTo(new[] { "Night Planner", "▼", "Lunar Atlas", "▼" }));
            Assert.That(modes.Select(Selector.GetIsSelected), Is.EqualTo(new[] { true, false, false, false }));
            Assert.That(((WrapPanel)root.FindName("HeaderGroups")).Children[0], Is.SameAs(modeSelector));
            var modeCaption = Visual<TextBlock>(modes[0]).Single(label => label.Text == "Night Planner");
            var dateCaption = Visual<TextBlock>(Group(root, "DATE")).Single(label => label.Text == "DATE");
            Assert.That(modeCaption.Foreground, Is.EqualTo(dateCaption.Foreground));
            Assert.That(modes[0].TranslatePoint(new Point(), root).Y,
                Is.EqualTo(Group(root, "DATE").TranslatePoint(new Point(), root).Y).Within(1));
            ChooseViewMode(root, "Lunar Atlas");
            host.UpdateLayout();
            WaitForAtlas(() => atlas.Status.Text.Contains("observer location"), atlas);
            var timeInput = (AtlasTimeBox)root.FindName("AtlasUtcTimeInput");
            host.Width = 260;
            host.UpdateLayout();
            Assert.Multiple(() => {
                Assert.That(modes.Select(Selector.GetIsSelected), Is.EqualTo(new[] { false, false, true, false }));
                Assert.That(modes.Select(button => button.IsVisible), Is.All.True);
                Assert.That(modeSelector.ActualWidth, Is.LessThan(260));
                Assert.That(modes[0].TranslatePoint(new Point(), root).Y,
                    Is.EqualTo(modes[2].TranslatePoint(new Point(), root).Y));
                Assert.That(((Border)modes[0].Template.FindName("Frame", modes[0])).BorderBrush, Is.EqualTo(Brushes.Transparent));
                Assert.That(((Border)modes[2].Template.FindName("Frame", modes[2])).BorderBrush,
                    Is.EqualTo(modes[2].FindResource("PrimaryBrush")));
                Assert.That(panel.AtlasInstant, Is.EqualTo(instant));
                Assert.That(picker.SelectedDate, Is.EqualTo(instant.UtcDateTime.Date));
                Assert.That(ContentOf(now), Is.EqualTo("Now"));
                Assert.That(atlas.IsVisible, Is.True);
                Assert.That(chart.IsVisible, Is.False);
                Assert.That(PlannerViewGlue.GetKeyboardScope((DependencyObject)root.FindName("PlannerView")), Is.False);
                Assert.That(Visual<ControlGroup>(root).All(group => group.ActualWidth <= atlas.Viewport.ActualWidth + 12), Is.True);
                Assert.That(atlas.Status.Text, Does.Contain("observer location"));
                Assert.That(PlannerViewGlue.GetIsCompactDock(root), Is.True);
                Assert.That(Visual<ControlGroup>(root).Where(group => group.IsVisible).Select(group => group.IsExpanded),
                    Is.All.False, "unconfigured groups collapse in a small dock");
                Assert.That(atlas.Viewport.ActualHeight, Is.GreaterThan(85),
                    "collapsed groups leave room for the lunar disk");
                Assert.That(atlas.Viewport.ActualWidth, Is.LessThan(260));
            });

            picker.SetCurrentValue(DatePicker.SelectedDateProperty, new DateTime(2026, 1, 26));
            Assert.That(panel.AtlasInstant.TimeOfDay, Is.EqualTo(instant.ToUniversalTime().TimeOfDay));
            timeInput.SetCurrentValue(TextBox.TextProperty, "06:00:00");
            timeInput.GetBindingExpression(TextBox.TextProperty).UpdateSource();
            Assert.That(panel.AtlasInstant, Is.EqualTo(new DateTimeOffset(2026, 1, 26, 6, 0, 0, TimeSpan.Zero)));
            panel.ScrubForwardCommand.Execute(null);
            Assert.That(Group(root, "Time / Scrub").Status, Is.EqualTo("UTC: 07:00"));
            var beforeNow = DateTimeOffset.UtcNow;
            now.Command.Execute(null);
            Assert.That(panel.AtlasInstant, Is.InRange(beforeNow, DateTimeOffset.UtcNow));
            ChooseViewMode(root, "Night Planner");
            host.UpdateLayout();
            Assert.Multiple(() => {
                Assert.That(atlas.IsVisible, Is.False);
                Assert.That(chart.IsVisible, Is.True);
                Assert.That(Only<DatePicker>(root), Is.SameAs(picker));
                Assert.That(picker.SelectedDate, Is.EqualTo(planner.SelectedDateForPicker));
                Assert.That(ContentOf(now), Is.EqualTo("Tonight"));
                Assert.That(Only<NightChartControl>(root), Is.SameAs(chart));
                Assert.That(planner.SelectedNight, Is.SameAs(selected));
                Assert.That(planner.ScrubMinutes, Is.EqualTo(scrub));
                Assert.That(planner.ZoomNights, Is.EqualTo(2));
                Assert.That(planner.ShowCustomHorizon, Is.True);
            });
            planner.ClearScrub();
            var before = DateTimeOffset.UtcNow;
            panel.ShowAtlasCommand.Execute(null);
            Assert.That(panel.AtlasInstant, Is.InRange(before, DateTimeOffset.UtcNow));
        }

        [Test]
        public void ObservatoryClockKeepsLocalNoonAcrossDst() {
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
            var before = NightPlannerVM.FrameNoonFor(new DateTime(2026, 3, 8), zone);
            var after = NightPlannerVM.FrameNoonFor(new DateTime(2026, 3, 9), zone);
            Assert.That(after - before, Is.EqualTo(TimeSpan.FromHours(23)));
            Assert.That(TimeZoneInfo.ConvertTime(after, zone).Hour, Is.EqualTo(12));
            var payload = new Core.NightCalculator(new Core.Site(40.7, -74), zone).Compute(after);
            Assert.That(payload.ClockTime(payload.FrameNoon).Hour, Is.EqualTo(12));
        }

        [Test]
        public void AtlasUsesLatestTimeAndFollowsProfileAndOverrideChanges() {
            PluginSettings.Shared?.Dispose();
            var profiles = Mock.Get(ProfilesWithNoSite());
            var profile = Mock.Get(profiles.Object.ActiveProfile);
            var astro = new Mock<IAstrometrySettings>();
            astro.SetupProperty(a => a.Latitude, 50.0755);
            astro.SetupProperty(a => a.Longitude, 14.4378);
            astro.SetupProperty(a => a.Elevation, 250);
            profile.SetupGet(p => p.AstrometrySettings).Returns(astro.Object);
            var panel = new PlannerDockableVM(profiles.Object, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            var instant = new DateTimeOffset(2026, 1, 19, 18, 0, 0, TimeSpan.Zero);
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            panel.ShowAtlasCommand.Execute(null);
            SelectDisplayMode(atlas, "Photo");
            panel.AtlasInstant = instant.AddDays(12);
            panel.AtlasInstant = instant;
            WaitForAtlas(() => atlas.Surface.Source != null, atlas);
            var first = (BitmapSource)atlas.Surface.Source;
            Assert.That(atlas.PhotoPassthrough.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(Visual<Slider>(atlas.PhotoPassthrough).Select(AutomationProperties.GetName), Is.EqualTo(new[] {
                "Colour passthrough", "Luminosity passthrough", "Detail passthrough"
            }));
            settings.AtlasColourPassthrough = .65;
            Assert.That(atlas.ColourPassthrough.Value, Is.EqualTo(.65));
            atlas.LuminosityPassthrough.SetCurrentValue(Slider.ValueProperty, .55);
            Assert.That(settings.AtlasLuminosityPassthrough, Is.EqualTo(.55));
            settings.AtlasColourPassthrough = 1;
            settings.AtlasLuminosityPassthrough = .35;
            var lit = atlas.SlopeSurface.Source;
            Assert.That(lit, Is.Not.Null);
            var center = new byte[4];
            WaitForAtlas(() => atlas.Map.ShadowMask != null, atlas);
            var mask = atlas.Map.ShadowMask;
            Assert.That(mask, Is.Not.Null);
            mask.CopyPixels(new Int32Rect(mask.PixelWidth / 2, mask.PixelHeight / 2, 1, 1), center, 4, 0);
            Assert.That(center, Is.EqualTo(new byte[] { 0, 0, 0, 255 }), "latest request is the thin crescent");
            double detailBefore = atlas.FeatureDetail.Value;
            atlas.FeatureDetail.Value = 0;
            Assert.That(atlas.ShadowLevel.Value, Is.EqualTo(.7));
            // Every toolbar slider shares one framed box, and the shadow slider reads out its
            // strength: the percent, with Off at one end and Full at the other.
            Assert.That(Visual<Slider>(atlas.ImageDrawer).Select(s => s.Name),
                Is.EqualTo(new[] { "ImageContrast", "ImageBrightness", "ImageSaturation", "ShadowLevel", "MercurySolar" }));
            Assert.That(Visual<Slider>(atlas.LightingDrawer).Select(s => s.Name),
                Is.EquivalentTo(new[] { "MarsNight", "ColourPassthrough", "LuminosityPassthrough", "DetailPassthrough", "MarsColour" }));
            Assert.That(Visual<Slider>(atlas.LabelsDrawer).Select(s => s.Name),
                Is.EqualTo(new[] { "FeatureDetail", "AtlasLabelSize" }));
            Assert.That(atlas.ViewTools.Children.OfType<Border>().Select(frame => frame.Child),
                Is.EqualTo(new[] { atlas.DisplayMode, atlas.Orientation, atlas.ImageCache, atlas.OverlayOptions }));
            Assert.That(atlas.ViewTools.Children.Contains(atlas.MarsTools), Is.True);
            Assert.That(atlas.ViewTools.Children.Contains(atlas.ResetAtlasOptions), Is.True);
            Assert.That(Visual<CheckBox>(atlas.LabelsDrawer), Does.Contain(atlas.HighContrastLabels));
            Assert.That(Visual<CheckBox>(atlas.TerrainDrawer), Does.Contain(atlas.MarsBoundaries));
            Assert.That(Visual<ComboBox>(atlas.TerrainDrawer), Does.Contain(atlas.MarsTiles));
            Assert.That(atlas.ImageBrightness.Value, Is.Zero);
            Assert.That(atlas.ImageSaturation.Value, Is.EqualTo(1));
            Assert.That(atlas.SliderBox.BorderThickness, Is.EqualTo(new System.Windows.Thickness(2)),
                "the box wears the same 2 DIP frame as the header control groups");
            Assert.That(atlas.SliderBox.Padding, Is.EqualTo(new Thickness(4)));
            Assert.That(atlas.SliderBox.Margin.Bottom, Is.EqualTo(4));
            Assert.That(atlas.SliderBox.Margin.Top, Is.EqualTo(4));
            Assert.That(atlas.ShadowLevelValue.Text, Is.EqualTo("70%"));
            Assert.That(atlas.SlopeSurface.Opacity, Is.EqualTo(.7));
            int strength60 = CompositeCenter();
            atlas.ShadowLevel.Value = 1;
            Assert.That(atlas.ShadowLevelValue.Text, Is.EqualTo("Full"));
            int strength100 = CompositeCenter();
            Assert.That(atlas.SlopeSurface.Opacity, Is.EqualTo(1));
            Assert.That(strength100, Is.Zero, "the fully shadowed side is black at 100%");
            atlas.ShadowLevel.Value = .5;
            Assert.That(atlas.ShadowLevelValue.Text, Is.EqualTo("50%"));
            Assert.That(atlas.Surface.Source, Is.SameAs(first));
            Assert.That(atlas.Map.ShadowMask, Is.SameAs(mask));
            int strength50 = CompositeCenter();
            Assert.That(atlas.SlopeSurface.Source, Is.SameAs(lit));
            Assert.That(atlas.SlopeSurface.Opacity, Is.EqualTo(.5));
            atlas.ShadowLevel.Value = 0;
            Assert.That(atlas.ShadowLevelValue.Text, Is.EqualTo("Off"));
            Assert.That(atlas.Surface.Source, Is.SameAs(first), "disabling shading keeps Photo available");
            int strength0 = CompositeCenter();
            Assert.That(atlas.SlopeSurface.Opacity, Is.Zero, "the fully visible disk has no directional lighting at 0%");
            Assert.That(strength100, Is.LessThan(strength50));
            Assert.That(strength60, Is.GreaterThan(strength100).And.LessThan(strength50));
            Assert.That(strength50, Is.LessThan(strength0));
            atlas.ShadowLevel.Value = 1;
            atlas.FeatureDetail.Value = detailBefore;

            int CompositeCenter() {
                host.UpdateLayout();
                atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                var viewport = atlas.Viewport;
                var target = new RenderTargetBitmap((int)viewport.ActualWidth, (int)viewport.ActualHeight,
                    96, 96, PixelFormats.Pbgra32);
                target.Render(viewport);
                target.CopyPixels(new Int32Rect(target.PixelWidth / 2, target.PixelHeight / 2, 1, 1), center, 4, 0);
                return center[2];
            }

            host.Width = 1024;
            host.Height = 1100;
            host.UpdateLayout();
            Assert.That(atlas.Viewport.ActualWidth, Is.InRange(960, 1024));
            atlas.Viewport.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(
                System.Windows.Input.Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.MouseWheelEvent });
            Assert.That(atlas.DiskScale.ScaleX, Is.GreaterThan(1));
            Assert.That(atlas.Surface.Source, Is.SameAs(first), "zoom is a transform of the rendered bitmap");
            WaitForAtlas(() => atlas.Detail.Source != null, atlas);
            var detailProjection = new LunarProjection(Core.LunarAtlasGeometry.Calculate(instant,
                settings.EffectiveAtlasSite().Value), true);
            double radius = atlas.Disk.Width * atlas.DiskScale.ScaleX / 2;
            var detailCrop = new Rect((Canvas.GetLeft(atlas.Detail) - atlas.DiskPosition.X) / radius - 1,
                (Canvas.GetTop(atlas.Detail) - atlas.DiskPosition.Y) / radius - 1,
                atlas.Detail.Width / radius, atlas.Detail.Height / radius);
            Assert.That(atlas.SlopeDetail.Source != null, Is.EqualTo(detailProjection.MayContainDaylight(detailCrop)),
                "a fully dark viewport has only the overview photo");
            Assert.That(((BitmapSource)atlas.Detail.Source).PixelWidth, Is.LessThan((int)atlas.Viewport.ActualWidth + 2));
            WaitForAtlas(() => atlas.Map.ShadowDetail.HasValue, atlas);
            var shadowDetail = atlas.Map.ShadowDetail.Value;
            Assert.That(shadowDetail.Mask.PixelWidth * shadowDetail.Mask.PixelHeight,
                Is.LessThanOrEqualTo(AtlasRenderCoordinator.BalancedShadowPixels));
            Visual<CheckBox>(atlas.OptionsGroup)
                .Single(toggle => AutomationProperties.GetName(toggle) == "Full-resolution shadows").IsChecked = true;
            Assert.That(panel.AtlasFullShadowResolution, Is.True);
            Assert.That(atlas.Map.ShadowDetail?.Mask, Is.SameAs(shadowDetail.Mask),
                "the completed crop stays visible during a quality change");
            WaitForAtlas(() => atlas.Map.ShadowDetail is { } full && full.Mask != shadowDetail.Mask, atlas);
            Assert.That(atlas.Map.ShadowDetail.Value.Mask.PixelWidth, Is.EqualTo(((BitmapSource)atlas.Detail.Source).PixelWidth));
            Assert.That(atlas.Map.ShadowDetail.Value.Mask.PixelHeight, Is.EqualTo(((BitmapSource)atlas.Detail.Source).PixelHeight));
            Assert.That(atlas.Surface.Source, Is.SameAs(first), "refining shadows does not rebuild the Photo preview");
            var fullShadow = atlas.Map.ShadowDetail.Value.Mask;
            atlas.Viewport.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(
                System.Windows.Input.Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.MouseWheelEvent });
            Assert.That(atlas.Map.ShadowDetail?.Mask, Is.SameAs(fullShadow),
                "the crop remains anchored while zooming to a new shadow scale");
            // The switch is kept between runs now, so a test that turned it on leaves it on for the
            // next panel unless it puts it back the way a fresh install has it.
            Visual<CheckBox>(atlas.OptionsGroup)
                .Single(toggle => AutomationProperties.GetName(toggle) == "Full-resolution shadows").IsChecked = false;
            Assert.That(panel.AtlasFullShadowResolution, Is.False);
            var zoom = Group(root, "Zoom");
            Assert.That(zoom.Status, Is.EqualTo(panel.AtlasZoomLabel));
            Visual<Button>(zoom).Single(b => ContentOf(b) == "Fit").Command.Execute(null);
            Assert.That(atlas.DiskScale.ScaleX, Is.EqualTo(1));
            Assert.That(atlas.Map.ShadowDetail, Is.Null, "returning to fit disc drops the zoomed crop");

            astro.Object.Elevation = 425;
            astro.Raise(a => a.PropertyChanged += null, new System.ComponentModel.PropertyChangedEventArgs(nameof(IAstrometrySettings.Elevation)));
            WaitForAtlas(() => atlas.Surface.Source != null && atlas.Surface.Source != first, atlas);
            Assert.That(panel.AtlasSettings.EffectiveAtlasSite()?.Elev, Is.EqualTo(425));
            var second = atlas.Surface.Source;
            panel.AtlasSettings.SiteLatOverride = "-33.8688";
            panel.AtlasSettings.SiteLonOverride = "151.2093";
            WaitForAtlas(() => atlas.Surface.Source != null && atlas.Surface.Source != second, atlas);
            Assert.That(panel.AtlasSettings.EffectiveAtlasSite()?.Lat, Is.EqualTo(-33.8688));

            var previous = atlas.Surface.Source;
            var previousShadow = atlas.Map.ShadowMask;
            Assert.That(previousShadow, Is.Not.Null);
            panel.AtlasInstant = instant.AddDays(12);
            Assert.That(atlas.Map.ShadowMask, Is.SameAs(previousShadow));
            WaitForAtlas(() => atlas.Surface.Source != null && atlas.Surface.Source != previous, atlas);
            Assert.That(atlas.Map.ShadowMask, Is.Not.Null.And.Not.SameAs(previousShadow),
                "the new lunar frame and its own shadow preview are published together");
            var color = atlas.Surface.Source;
            panel.NightSchemeCommand.Execute(null);
            WaitForAtlas(() => atlas.Surface.Source != null && atlas.Surface.Source != color, atlas);
            ((BitmapSource)atlas.Surface.Source).CopyPixels(new Int32Rect(first.PixelWidth / 2, first.PixelHeight / 2, 1, 1), center, 4, 0);
            Assert.That(center[0], Is.Zero);
            Assert.That(center[1], Is.Zero);
            Assert.That(center[2], Is.GreaterThan(0));
            panel.DefaultSchemeCommand.Execute(null);

            var replacement = ProfilesWithNoSite().ActiveProfile;
            profiles.SetupGet(s => s.ActiveProfile).Returns(replacement);
            profiles.Raise(s => s.ProfileChanged += null, EventArgs.Empty);
            WaitForAtlas(() => atlas.Surface.Source == null && atlas.Status.Text.Contains("observer location"), atlas);
        }

        [Test]
        public void PrintButtonsUseTheDisplayedChartAndAtlasCrop() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            settings.SiteLatOverride = "50.0755";
            settings.SiteLonOverride = "14.4378";
            settings.AtlasGrid = true;
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            panel.Planner.SelectedDate = PlannerFixture.Local(2026, 11, 25, 0, 0);
            host.Width = 1080;
            var root = Panel(panel);
            var chart = Only<NightChartControl>(root);
            Assert.That(chart.Row, Is.Not.Null, "printing prints the night the calendar has selected");
            var atlas = Only<LunarAtlasView>(root);
            var plannerPrint = (Button)root.FindName("PrintPlanner");
            var atlasPrint = (Button)root.FindName("PrintAtlas");
            Assert.That(plannerPrint.CommandParameter, Is.SameAs(chart));
            Assert.That(atlasPrint.CommandParameter, Is.SameAs(atlas));
            var plannerActions = (WrapPanel)plannerPrint.Parent;
            Assert.That(ContentOf((Button)plannerActions.Children[plannerActions.Children.IndexOf(plannerPrint) - 1]),
                Is.EqualTo("Default"));

            panel.EnhancedSchemeCommand.Execute(null);
            chart.SetScrub(60);
            var paper = chart.CreatePrintPage(paper: true);
            var screen = chart.CreatePrintPage(paper: false);
            Assert.That(paper.Details, Has.Some.Contains("Chart window"));
            Assert.That(paper.Details, Has.Some.Contains("Time marker"));
            Assert.That(paper.Legend.Select(item => item.Label), Does.Contain("Astronomical night"));
            Assert.That(paper.Legend.Select(item => item.Label), Does.Contain("Moon altitude"));
            Assert.That(panel.Planner.Scheme, Is.EqualTo(ChartScheme.Enhanced));
            SavePage(paper, "planner-white.png");
            SavePage(screen, "planner-screen.png");

            panel.ShowAtlasCommand.Execute(null);
            OpenGroups(root, "Lunar Console");
            var consoleActions = (StackPanel)atlasPrint.Parent;
            Assert.That(AutomationProperties.GetName((Button)consoleActions.Children[1]), Is.EqualTo("Copy console text"));
            var instant = new DateTimeOffset(2026, 1, 31, 18, 0, 0, TimeSpan.Zero);
            panel.AtlasInstant = instant;
            WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0 && atlas.Map.ShadowMask != null, atlas);
            var fit = atlas.CreatePrintPage();
            Assert.That(fit.Details, Has.Some.Contains("UTC: 18:00:00"));
            Assert.That(fit.Details, Has.Some.Contains("RA " + panel.AtlasConsoleRa));
            Assert.That(fit.Legend.Select(item => item.Label), Does.Contain("Latitude and longitude"));
            panel.SetAtlasZoom(3);
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            var zoomed = atlas.CreatePrintPage();
            Assert.That(zoomed.Details, Has.Some.Contains(panel.AtlasZoom.ToString("P0")));
            var fullDisc = PageMap(fit);
            var crop = PageMap(zoomed);
            Assert.Multiple(() => {
                Assert.That(fullDisc.PixelWidth / (double)fullDisc.PixelHeight, Is.EqualTo(1.5).Within(.01));
                Assert.That(crop.PixelWidth / (double)crop.PixelHeight, Is.EqualTo(1.5).Within(.01));
            });
            SavePage(fit, "lunar-atlas-fit.png");
            SavePage(zoomed, "lunar-atlas-crop.png");

            static BitmapSource PageMap(ChartPrintPage page) {
                var chart = new DrawingGroup();
                using (var dc = chart.Open()) page.DrawChart(dc, new Rect(0, 0, 900, 600));
                return (BitmapSource)((ImageDrawing)chart.Children.Single()).ImageSource;
            }

            static void SavePage(ChartPrintPage page, string file) {
                var output = Environment.GetEnvironmentVariable("UNPHASED_PRINT_PREVIEW_DIR");
                var drawing = ChartPrint.DrawPage(page, new Rect(8, 8, 1106, 778));
                Assert.That(drawing.ContentBounds.Width, Is.GreaterThan(700));
                if (string.IsNullOrEmpty(output)) return;
                Directory.CreateDirectory(output);
                var surface = new DrawingVisual();
                using (var dc = surface.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1122, 794));
                var bitmap = new RenderTargetBitmap(1122, 794, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                bitmap.Render(drawing);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(output, file));
                png.Save(stream);
            }
        }

        [Test]
        public void PrintedChartsReachThePrinterAsFrozenPictures() {
            // The print queue reads the page back on its own worker thread, and a live drawing that
            // borrows the brushes the on-screen chart is painting with does not survive that trip:
            // WPF will not freeze or share a brush in use, the worker thread finds nothing it can use,
            // and the job prints nothing at all - a blank sheet, a zero-byte file, no error anywhere.
            // Both views therefore hand over a frozen bitmap for the picture, and the text around it
            // stays as ink.
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            settings.SiteLatOverride = "50.0755";
            settings.SiteLonOverride = "14.4378";
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            panel.Planner.SelectedDate = PlannerFixture.Local(2026, 11, 25, 0, 0);
            host.Width = 1080;
            var root = Panel(panel);
            var chart = Only<NightChartControl>(root);
            var area = new Rect(0, 0, 792, 612);

            foreach (bool paper in new[] { true, false }) {
                string mode = paper ? "white background" : "screen colors";
                var page = chart.CreatePrintPage(paper);
                var picture = PageImage(page)?.ImageSource as BitmapSource;
                Assert.Multiple(() => {
                    Assert.That(picture, Is.Not.Null, $"the {mode} chart did not reach the printer as a picture");
                    Assert.That(picture.IsFrozen, Is.True,
                        $"the {mode} chart picture was still a live drawing when the print thread read it");
                    // The chart box is 1000 by 400 design units; three times that in pixels keeps the
                    // printed chart near 300 dpi instead of soft.
                    Assert.That(picture.PixelWidth, Is.GreaterThanOrEqualTo(2000), $"the {mode} chart printed soft");
                });

                Assert.That(Glyphs(ChartPrint.PageContent(page, area)), Is.GreaterThan(0),
                    $"the {mode} page lost the text around the chart");
            }

            static ImageDrawing PageImage(ChartPrintPage page) {
                var recorded = new DrawingGroup();
                using (var dc = recorded.Open()) page.DrawChart(dc, new Rect(0, 0, 900, 600));
                return Find(recorded);

                static ImageDrawing Find(Drawing drawing) {
                    if (drawing is ImageDrawing image) return image;
                    if (drawing is DrawingGroup group && group.Children != null)
                        foreach (Drawing child in group.Children) {
                            var found = Find(child);
                            if (found != null) return found;
                        }
                    return null;
                }
            }

            static int Glyphs(Drawing drawing) {
                int count = drawing is GlyphRunDrawing ? 1 : 0;
                if (drawing is DrawingGroup group && group.Children != null)
                    foreach (Drawing child in group.Children) count += Glyphs(child);
                return count;
            }
        }

        [Test]
        public void AtlasPrintExtendsTheViewAroundItsCenterAtTheSameScale() {
            var reference = new Rect(-.1, .2, .8, .4);
            var tall = LunarAtlasView.ExpandPrintBounds(reference, new Size(800, 600));
            var wide = LunarAtlasView.ExpandPrintBounds(reference, new Size(1200, 400));
            Assert.Multiple(() => {
                Assert.That(tall.X, Is.EqualTo(reference.X).Within(1e-10));
                Assert.That(tall.Width, Is.EqualTo(reference.Width).Within(1e-10));
                Assert.That(tall.Y, Is.EqualTo(.1).Within(1e-10));
                Assert.That(tall.Height, Is.EqualTo(.6).Within(1e-10));
                Assert.That(wide.Y, Is.EqualTo(reference.Y).Within(1e-10));
                Assert.That(wide.Height, Is.EqualTo(reference.Height).Within(1e-10));
                Assert.That(wide.X, Is.EqualTo(-.3).Within(1e-10));
                Assert.That(wide.Width, Is.EqualTo(1.2).Within(1e-10));
            });
        }

        [Test]
        public void PrintOptionsLightenThePictureAndEnlargeTheLabels() {
            // Paper is lit by the room rather than from behind, so the moon comes off the printer darker
            // than it looked - a photograph most of all, but the flat map's grey fills do the same - and
            // labels sized for a monitor come out too small once the picture has been scaled down to fit
            // the page. Both are print-only corrections: the screen keeps what it shows, and the printer
            // is still handed one frozen picture.
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            settings.SiteLatOverride = "50.0755";
            settings.SiteLonOverride = "14.4378";
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            panel.Planner.SelectedDate = PlannerFixture.Local(2026, 11, 25, 0, 0);
            host.Width = 1080;
            var root = Panel(panel);
            var chart = Only<NightChartControl>(root);
            var atlas = Only<LunarAtlasView>(root);
            panel.ShowAtlasCommand.Execute(null);
            WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0, atlas);
            SelectDisplayMode(atlas, "Atlas");
            panel.AtlasInstant = new DateTimeOffset(2026, 1, 31, 18, 0, 0, TimeSpan.Zero);
            WaitForAtlas(() => atlas.Surface.Source == null && atlas.CapturePrintJob() != null &&
                panel.AtlasConsoleRa.Length > 0 && atlas.Map.ShadowMask != null, atlas);
            // Zoomed in, the printed crop is the whole viewport, which is the case where labels that are
            // fine on screen come out too small on paper.
            panel.SetAtlasZoom(3);
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);

            var asSeenPage = atlas.CreatePrintPage();
            var lighterPage = atlas.CreatePrintPage(new PrintOptions(PrintBrighten.Medium, false));
            var before = atlas.Map.Targets.Where(mark => !mark.Label.IsEmpty)
                .Select(mark => (mark.Feature.Name, mark.Label)).ToArray();
            Assert.That(before, Is.Not.Empty);
            atlas.HighContrastLabels.IsChecked = true;
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.That(settings.AtlasHighContrastLabels, Is.True);
            Assert.That(atlas.Map.Targets.Where(mark => !mark.Label.IsEmpty)
                .Select(mark => (mark.Feature.Name, mark.Label)), Is.EqualTo(before),
                "at size zero the checkbox changes colors without moving or resizing label boxes");
            atlas.AtlasLabelSize.Value = 2;
            Assert.That(settings.AtlasLabelSize, Is.EqualTo(2));
            Assert.That(atlas.AtlasLabelSize.Maximum, Is.EqualTo(PluginSettings.MaxAtlasLabelSize),
                "the slider reaches every size the settings will remember, including the two small ones");
            var labelledPage = atlas.CreatePrintPage();
            var asSeen = PageImage(asSeenPage).ImageSource as BitmapSource;
            var lighter = PageImage(lighterPage).ImageSource as BitmapSource;
            var labelled = PageImage(labelledPage).ImageSource as BitmapSource;
            Assert.Multiple(() => {
                Assert.That(lighter.PixelWidth, Is.EqualTo(asSeen.PixelWidth), "the lightened picture changed size");
                Assert.That(lighter.IsFrozen, Is.True,
                    "a lightened picture still has to survive the trip to the print thread");
                Assert.That(Mean(lighter), Is.GreaterThan(Mean(asSeen) * 1.02),
                    "the flat atlas has grey fills of its own, and they are what the paper was missing");
                // The lightening itself, checked where it can be measured exactly.
                Assert.That(atlas.PrintIsPhoto, Is.False);
                Assert.That(atlas.DefaultPrintOptions().Brighten, Is.EqualTo(PrintBrighten.None),
                    "the flat Atlas goes to paper as drawn; only a photograph opens on a gain");
                // Lightening happens to the ground alone - the photograph, or the disc and mare fills and
                // the shadow - so the map's ink: grid, outlines, markers and labels, comes back on top at
                // full contrast. With the override off its marks land where they were; with it on, the
                // lettering is bigger and covers more of the picture.
                Assert.That(Mean(labelled), Is.GreaterThan(Mean(asSeen) * .5),
                    "redrawing the map for print lost the map");
                Assert.That(labelled.PixelWidth, Is.EqualTo(asSeen.PixelWidth));
                Assert.That(Differences(asSeen, labelled),
                    Is.GreaterThan(asSeen.PixelWidth * asSeen.PixelHeight * .005),
                    "printed labels should use the current on-screen styling");
            });

            // The case that was actually printed: a photograph under the overlays. The lightening has to
            // reach the ground it stands on while the map above it keeps its contrast.
            SelectDisplayMode(atlas, "Photo");
            panel.AtlasInstant = new DateTimeOffset(2026, 12, 1, 13, 24, 4, TimeSpan.Zero);
            WaitForAtlas(() => atlas.Surface.Source != null && panel.AtlasConsolePhase.Contains("Last Quarter"), atlas);
            atlas.ShadowLevel.Value = .7;
            Assert.Multiple(() => {
                Assert.That(atlas.PrintIsPhoto, Is.True);
                Assert.That(atlas.DefaultPrintOptions().Brighten, Is.EqualTo(PrintBrighten.Light),
                    "a photo starts at +12%");
            });
            var photoPage = atlas.CreatePrintPage();
            var lighterPhotoPage = atlas.CreatePrintPage(new PrintOptions(PrintBrighten.Medium, false));
            var photo = PageImage(photoPage).ImageSource as BitmapSource;
            var lighterPhoto = PageImage(lighterPhotoPage).ImageSource as BitmapSource;
            var labelledPhotoPage = atlas.CreatePrintPage(new PrintOptions(PrintBrighten.Light, false));
            var labelledPhoto = (BitmapSource)PageImage(labelledPhotoPage).ImageSource;
            double shadowStrength = atlas.ShadowLevel.Value;
            atlas.ShadowLevel.Value = 0;
            var unshadedPage = atlas.CreatePrintPage(new PrintOptions(PrintBrighten.Light, false));
            var unshaded = (BitmapSource)PageImage(unshadedPage).ImageSource;
            atlas.ShadowLevel.Value = shadowStrength;
            Save(labelledPhotoPage, "lunar-atlas-photo-12-percent.png");
            Save(unshadedPage, "lunar-atlas-photo-unshaded.png");
            Assert.Multiple(() => {
                Assert.That(lighterPhoto.PixelWidth, Is.EqualTo(photo.PixelWidth));
                Assert.That(lighterPhoto.IsFrozen, Is.True,
                    "a lightened photo still has to survive the trip to the print thread");
                Assert.That(Mean(lighterPhoto), Is.GreaterThan(Mean(photo) * 1.05),
                    "the lightening never reached the printed photo");
                // Nothing on the sheet may rise faster than the percentage the dialog offered - that is
                // what erased the terminator: the curve lifted the shadowed side far harder than the lit
                // ground beside it, while a gain moves both by the same proportion.
                Assert.That(Mean(lighterPhoto), Is.LessThanOrEqualTo(Mean(photo) * 1.25 + 1),
                    "the page rose faster than the percentage it offered");
                Assert.That(DarkMean(lighterPhoto), Is.LessThanOrEqualTo(DarkMean(photo) * 1.25 + 1),
                    "the shadowed side of the moon rose faster than the percentage it offered");
                Assert.That(StronglyShadedFraction(labelledPhoto, unshaded), Is.GreaterThan(.15),
                    "the night-side mask stays in the photo with brightening and high-contrast labels");
            });
            Save(photoPage, "lunar-atlas-photo.png");
            Save(atlas.CreatePrintPage(PrintOptions.AsSeen), "lunar-atlas-photo-as-seen.png");
            Save(lighterPhotoPage, "lunar-atlas-lighter.png");
            Save(atlas.CreatePrintPage(new PrintOptions(PrintBrighten.Medium, false)), "lunar-atlas-photo-labels.png");

            var job = atlas.CapturePrintJob();
            var popup = PrintOptionsDialog.Build(host, true, atlas.DefaultPrintOptions(), job.Preview);
            popup.Window.WindowStartupLocation = WindowStartupLocation.Manual;
            popup.Window.Left = -32000;
            popup.Window.Top = -32000;
            popup.Window.ShowActivated = false;
            popup.Window.Show();
            try {
                var preview = Visual<Image>(popup.Window).Single(image =>
                    AutomationProperties.GetName(image) == "Lunar Atlas print preview");
                WaitForAtlas(() => preview.Source != null, atlas);
                var firstPreview = (BitmapSource)preview.Source;
                popup.Plus25.IsChecked = true;
                WaitForAtlas(() => preview.Source != firstPreview, atlas);
                var brighterPreview = (BitmapSource)preview.Source;
                Assert.That(Mean(brighterPreview), Is.GreaterThan(Mean(firstPreview)));
                Assert.That(Differences(firstPreview, brighterPreview), Is.GreaterThan(100));
                Assert.That(popup.Chosen(), Is.EqualTo(new PrintOptions(PrintBrighten.Medium, false)));
                // The first stop is the picture exactly as drawn, so it comes out darker than the +12 %
                // the dialog opened on, and the preview changes rather than sitting on its first render.
                popup.AsIs.IsChecked = true;
                WaitForAtlas(() => preview.Source != brighterPreview, atlas);
                var asSeenPreview = (BitmapSource)preview.Source;
                Assert.Multiple(() => {
                    Assert.That(popup.Chosen().Brighten, Is.EqualTo(PrintBrighten.None));
                    Assert.That(Mean(asSeenPreview), Is.LessThan(Mean(firstPreview)),
                        "0% prints the tones as drawn, with no gain at all");
                });
                // The page shape is a choice the preview has to honour, because the crop follows the sheet.
                popup.Portrait.IsChecked = true;
                WaitForAtlas(() => preview.Source != asSeenPreview, atlas);
                var portraitPreview = (BitmapSource)preview.Source;
                Assert.That(portraitPreview.PixelHeight, Is.GreaterThan(portraitPreview.PixelWidth),
                    "the preview turns with the chosen paper");
                popup.Landscape.IsChecked = true;
                WaitForAtlas(() => preview.Source != portraitPreview, atlas);
                var landscapeAgain = (BitmapSource)preview.Source;
                Assert.That(landscapeAgain.PixelWidth, Is.GreaterThan(landscapeAgain.PixelHeight),
                    "the preview rebuilds in the shape asked for instead of keeping the first one");
                var folder = Environment.GetEnvironmentVariable("UNPHASED_PRINT_PREVIEW_DIR");
                if (!string.IsNullOrEmpty(folder)) {
                    Directory.CreateDirectory(folder);
                    void SavePopup(string name) {
                        var content = (UIElement)popup.Window.Content;
                        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.RenderSize.Width),
                            (int)Math.Ceiling(content.RenderSize.Height), 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(content);
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(bitmap));
                        using var stream = File.Create(Path.Combine(folder, name));
                        png.Save(stream);
                    }
                    SavePopup("atlas-print-popup.png");
                    void SavePreview(string name, BitmapSource source) {
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(source));
                        using var stream = File.Create(Path.Combine(folder, name));
                        png.Save(stream);
                    }
                    SavePreview("atlas-print-preview-landscape.png", landscapeAgain);
                    popup.Portrait.IsChecked = true;
                    WaitForAtlas(() => preview.Source != landscapeAgain, atlas);
                    SavePreview("atlas-print-preview-portrait.png", (BitmapSource)preview.Source);
                    SavePopup("atlas-print-popup-portrait.png");
                }
            } finally {
                popup.Window.Close();
            }

            var plainChart = PageImage(chart.CreatePrintPage(true)).ImageSource as BitmapSource;
            var enlargedChart = PageImage(chart.CreatePrintPage(true, new PrintOptions(PrintBrighten.None, true)))
                .ImageSource as BitmapSource;
            Assert.That(Differences(plainChart, enlargedChart),
                Is.GreaterThan(plainChart.PixelWidth * plainChart.PixelHeight * .001),
                "the label override left the chart lettering the size it is on screen");
            Save(labelledPage, "lunar-atlas-labels.png");
            Save(asSeenPage, "lunar-atlas-vector.png");
            Save(lighterPage, "lunar-atlas-vector-lighter.png");

            static void Save(ChartPrintPage page, string file) {
                var output = Environment.GetEnvironmentVariable("UNPHASED_PRINT_PREVIEW_DIR");
                if (string.IsNullOrEmpty(output)) return;
                Directory.CreateDirectory(output);
                var surface = new DrawingVisual();
                using (var dc = surface.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1122, 794));
                var bitmap = new RenderTargetBitmap(1122, 794, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                bitmap.Render(ChartPrint.DrawPage(page, new Rect(8, 8, 1106, 778)));
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(output, file));
                png.Save(stream);
            }

            static ImageDrawing PageImage(ChartPrintPage page) {
                var recorded = new DrawingGroup();
                using (var dc = recorded.Open()) page.DrawChart(dc, new Rect(0, 0, 900, 600));
                return Find(recorded);

                static ImageDrawing Find(Drawing drawing) {
                    if (drawing is ImageDrawing image) return image;
                    if (drawing is DrawingGroup group && group.Children != null)
                        foreach (Drawing child in group.Children) {
                            var found = Find(child);
                            if (found != null) return found;
                        }
                    return null;
                }
            }

            static double Mean(BitmapSource source) {
                var bytes = Pixels(source, out int stride);
                double sum = 0;
                for (int i = 0; i < bytes.Length; i += stride)
                    for (int column = 0; column < stride; column += 4) {
                        byte alpha = bytes[i + column + 3];
                        sum += (bytes[i + column] + bytes[i + column + 1] + bytes[i + column + 2]) / 3.0 * alpha / 255;
                    }
                return sum / (source.PixelWidth * source.PixelHeight);
            }

            // The darkest tenth of the opaque pixels captures the shadowed side in the quarter-moon case.
            static double DarkMean(BitmapSource source) {
                var bytes = Pixels(source, out int stride);
                var tones = new List<double>();
                for (int i = 0; i < bytes.Length; i += stride)
                    for (int column = 0; column < stride; column += 4)
                        if (bytes[i + column + 3] > 250)
                            tones.Add((bytes[i + column] + bytes[i + column + 1] + bytes[i + column + 2]) / 3.0);
                tones.Sort();
                int darkest = Math.Max(1, tones.Count / 10);
                double sum = 0;
                for (int i = 0; i < darkest; i++) sum += tones[i];
                return sum / darkest;
            }

            static int Differences(BitmapSource left, BitmapSource right) {
                Assert.That(right.PixelWidth, Is.EqualTo(left.PixelWidth));
                Assert.That(right.PixelHeight, Is.EqualTo(left.PixelHeight));
                var a = Pixels(left, out int stride);
                var b = Pixels(right, out _);
                int different = 0;
                for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) different++;
                return different / 4;
            }

            static double StronglyShadedFraction(BitmapSource shaded, BitmapSource unshaded) {
                var dark = Pixels(shaded, out _);
                var bright = Pixels(unshaded, out _);
                int opaque = 0, darkened = 0;
                for (int i = 0; i < dark.Length; i += 4) {
                    if (dark[i + 3] < 250 || bright[i + 3] < 250) continue;
                    opaque++;
                    if (bright[i + 1] - dark[i + 1] >= 45) darkened++;
                }
                return darkened / (double)opaque;
            }

            static byte[] Pixels(BitmapSource source, out int stride) {
                var straight = source.Format == PixelFormats.Bgra32
                    ? source
                    : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                stride = straight.PixelWidth * 4;
                var bytes = new byte[stride * straight.PixelHeight];
                straight.CopyPixels(bytes, stride, 0);
                return bytes;
            }
        }

        [Test]
        public void PrintedPhotosAreLightenedWithoutTouchingTransparency() {
            // A printed moon comes off the paper darker than it looked on screen, because paper reflects
            // light instead of emitting it. The lift is a gain, so the percentage the dialog offers is the
            // percentage the sheet gets: every tone rises by the same proportion and only the already-white
            // highlands run out of room. A gamma lift raised the dark end by far more than the bright end,
            // which flattened the terminator. Alpha is left alone: the edge of the disc is transparent, and
            // lifting a channel that already has alpha multiplied into it would darken that edge rather
            // than lighten it.
            var pixels = new byte[] {
                60, 90, 120, 100,   // a mid-tone with partial alpha
                60, 90, 255, 255,   // a channel that is already bright
                0, 0, 0, 255,       // the lunar night
                128, 128, 128, 255  // flat grey
            };
            var source = BitmapSource.Create(4, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 16);
            var lifted = (BitmapSource)PrintPicture.Lighten(source, .5);
            var stride = lifted.PixelWidth * 4;
            var bytes = new byte[stride * lifted.PixelHeight];
            lifted.CopyPixels(bytes, stride, 0);
            Assert.Multiple(() => {
                Assert.That(bytes[0], Is.EqualTo(90), "60 did not go up by half again");
                Assert.That(bytes[1], Is.EqualTo(135), "90 did not go up by half again");
                Assert.That(bytes[2], Is.EqualTo(180), "the mid-tones that carry the craters were not lifted");
                Assert.That(bytes[12], Is.EqualTo(192), "grey was left where it was");
                Assert.That(bytes[6], Is.EqualTo(255), "the lightening blew past white");
                Assert.That(bytes[8], Is.Zero, "the lunar night turned into grey haze");
                Assert.That(bytes[3], Is.EqualTo(100), "the lightening changed how transparent the pixel is");
            });

            // What the gain buys: the shadowed side and the lit side keep the ratio between them, so
            // brightening the page does not decide how deep the terminator looks.
            var terminator = new byte[] { 40, 40, 40, 255, 160, 160, 160, 255 };
            var both = (BitmapSource)PrintPicture.Lighten(
                BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, terminator, 8), .5);
            var sides = new byte[8];
            both.CopyPixels(sides, 8, 0);
            Assert.That(sides[0] / (double)sides[4], Is.EqualTo(40 / 160.0).Within(.01),
                "brightening flattened the difference between the dark side and the lit ground");
        }

        [Test, Explicit("Renders the Lunar Atlas option rows at a wide and a narrow width.")]
        public void RenderAtlasOptionRows() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 12, 1, 691, .47) });
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            panel.ShowAtlasCommand.Execute(null);
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            var folder = Environment.GetEnvironmentVariable("UNPHASED_PRINT_PREVIEW_DIR");
            if (string.IsNullOrWhiteSpace(folder)) return;
            Directory.CreateDirectory(folder);
            DependencyObject node = atlas.HighContrastLabels;
            ControlGroup group = null;
            while (node != null && group == null) {
                node = VisualTreeHelper.GetParent(node);
                group = node as ControlGroup;
            }
            if (group == null) throw new InvalidOperationException("no options group around the label toggle");
            foreach (var width in new[] { 1080, 700 }) {
                host.Width = width;
                atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                var bitmap = new RenderTargetBitmap((int)group.ActualWidth, (int)group.ActualHeight, 96, 96,
                    PixelFormats.Pbgra32);
                bitmap.Render(group);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(folder, $"atlas-options-{width}.png"));
                encoder.Save(stream);
            }
        }

        private static void RenderDialog(Window window, string path) {
            var body = (System.Windows.Controls.StackPanel)window.Content;
            // Outside N.I.N.A. the theme brushes are absent, so the render names its own colours and the
            // copy glyph falls back to its neutral ink.
            body.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,
                System.Windows.Media.Brushes.Gainsboro);
            body.Background = System.Windows.Media.Brushes.Black;
            // Shapes only paint inside a connected, laid-out tree, so the window is shown rather than
            // measured by hand; an unshown window renders text but silently drops the glyph.
            window.Show();
            try {
                window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
                var bitmap = new RenderTargetBitmap((int)body.ActualWidth, (int)body.ActualHeight, 96, 96,
                    System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(body);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                using var stream = File.Create(path);
                encoder.Save(stream);
            } finally {
                window.Close();
            }
        }

        [Test]
        public void PrintPreviewOffersFitFullDiskAndThePageFollowsTheView() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            settings.SiteLatOverride = "50.0755";
            settings.SiteLonOverride = "14.4378";
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            host.Width = 1024;   // wide enough that the header stays on one row and the disc keeps its height
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            panel.ShowAtlasCommand.Execute(null);
            WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0, atlas);
            SelectDisplayMode(atlas, "Atlas");
            OpenGroups(root, "Zoom");
            panel.AtlasInstant = new DateTimeOffset(2026, 1, 31, 18, 0, 0, TimeSpan.Zero);
            WaitForAtlas(() => atlas.Surface.Source == null && atlas.CapturePrintJob() != null &&
                panel.AtlasConsoleRa.Length > 0 && atlas.Map.Targets.Count(mark => !mark.Label.IsEmpty) > 20, atlas);

            // The state that prompted the button: deep in, printing a patch smaller than the disc. That
            // patch is measured in the map's own units, where the disc runs from -1 to 1, so whether the
            // page holds the whole disc is a number rather than an impression.
            panel.SetAtlasZoom(3.45);
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var current = atlas.CapturePrintJob();
            Assert.That(current, Is.Not.Null, "a zoomed Atlas view still hands over a print job");
            Assert.That(HoldsTheDisc(current.Reference), Is.False,
                "zoomed in, the page really was cut to a patch of the disc");
            var options = atlas.DefaultPrintOptions();
            var popup = PrintOptionsDialog.Build(host, true, options,
                (chosen, token) => current.Preview(chosen, token),
                () => current = atlas.FitForPrint(current));
            popup.Window.WindowStartupLocation = WindowStartupLocation.Manual;
            popup.Window.Left = -32000;
            popup.Window.Top = -32000;
            popup.Window.ShowActivated = false;
            popup.Window.Show();
            try {
                var preview = Visual<Image>(popup.Window).Single(image =>
                    AutomationProperties.GetName(image) == "Lunar Atlas print preview");
                WaitForAtlas(() => preview.Source != null, atlas);
                var zoomed = (BitmapSource)preview.Source;
                var fit = Visual<Button>(popup.Window).Single(button =>
                    AutomationProperties.GetName(button) == "Fit full disk for printing");
                Assert.That(ContentOf(fit), Is.EqualTo("Fit full disk"),
                    "the zoom group's Fit appears here under the name that says what it does for a page");
                fit.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                WaitForAtlas(() => preview.Source != zoomed, atlas);
                var fitted = (BitmapSource)preview.Source;
                var folder = Environment.GetEnvironmentVariable("UNPHASED_PRINT_PREVIEW_DIR");
                if (!string.IsNullOrEmpty(folder)) {
                    Directory.CreateDirectory(folder);
                    void Save(string name, BitmapSource source) {
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(source));
                        using var stream = File.Create(Path.Combine(folder, name));
                        png.Save(stream);
                    }
                    Save("atlas-print-before-fit.png", zoomed);
                    Save("atlas-print-after-fit.png", fitted);
                    var content = (UIElement)popup.Window.Content;
                    var sheet = new RenderTargetBitmap((int)Math.Ceiling(content.RenderSize.Width),
                        (int)Math.Ceiling(content.RenderSize.Height), 96, 96, PixelFormats.Pbgra32);
                    sheet.Render(content);
                    Save("atlas-print-popup-fit.png", sheet);
                }
                Assert.Multiple(() => {
                    Assert.That(Visual<RadioButton>(popup.Window).Single(radio =>
                        (string)radio.Content == "0%").IsChecked, Is.True,
                        "the flat Atlas popup opens asking for no gain at all");
                    Assert.That(panel.AtlasZoom, Is.EqualTo(1),
                        "Fit full disk is the zoom group's button, so the live view goes back to one as well");
                    Assert.That(((BitmapSource)preview.Source).PixelWidth, Is.EqualTo(zoomed.PixelWidth),
                        "the sheet did not change shape");
                    Assert.That(HoldsTheDisc(current.Reference), Is.True,
                        "the popup refits the view and recaptures the job, so preview and page follow the disc");
                });
            } finally {
                popup.Window.Close();
            }

            // And the same thing without the popup: the print crop is the live view, so the zoom
            // group's own Fit is what re-centres a page for printing.
            panel.SetAtlasZoom(4);
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.That(HoldsTheDisc(atlas.CapturePrintJob().Reference), Is.False);
            panel.ResetZoomCommand.Execute(null);
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Multiple(() => {
                Assert.That(panel.AtlasZoom, Is.EqualTo(1));
                Assert.That(HoldsTheDisc(atlas.CapturePrintJob().Reference), Is.True,
                    "the zoom group's Fit re-centres what the printer is handed");
            });

            static bool HoldsTheDisc(Rect crop) =>
                crop.X <= -1 + 1e-6 && crop.Y <= -1 + 1e-6 &&
                crop.Right >= 1 - 1e-6 && crop.Bottom >= 1 - 1e-6;
        }

        [Test]
        public void PrintOptionsDialogOffersBrightnessForTheAtlasAndLabelsForBothViews() {
            var photo = PrintOptionsDialog.Build(null, true, new PrintOptions(PrintBrighten.Light, false),
                (_, _) => System.Threading.Tasks.Task.FromResult<BitmapSource>(null));
            var planner = PrintOptionsDialog.Build(null, false, PrintOptions.AsSeen);
            Assert.Multiple(() => {
                // Both atlas modes ask, because a photograph and the flat map's grey fills both print
                // darker than they look on a monitor.
                Assert.That(photo.Brightness.Visibility, Is.EqualTo(Visibility.Visible));
                Assert.That(photo.Plus12.IsChecked, Is.True);
                Assert.That(Visual<Slider>(photo.Window), Is.Empty);
                Assert.That(photo.LabelOverride.Visibility, Is.EqualTo(Visibility.Collapsed));
                // Three brightness stops, and the first one is the picture exactly as it sits on the
                // screen. +12 % stays the default, because paper that comes out dark is the common case.
                Assert.That(photo.AsIs.Content, Is.EqualTo("0%"));
                Assert.That(photo.AsIs.IsChecked, Is.False);
                Assert.That(photo.Plus12.Content, Is.EqualTo("+12%"));
                Assert.That(photo.Plus12.IsChecked, Is.True);
                Assert.That(photo.Plus25.Content, Is.EqualTo("+25%"));
                // The page shape is offered where a preview proves the crop follows the paper.
                Assert.That(photo.Paper.Visibility, Is.EqualTo(Visibility.Visible));
                Assert.That(photo.Landscape.IsChecked, Is.True);
                // The view change belongs with the preview it changes, so no preview, no button.
                Assert.That(photo.Fit, Is.Not.Null);
                Assert.That(planner.Fit, Is.Null, "the planner chart has no live view to fit");
                // One row under the sheet, and the fit is the leftmost of the three buttons.
                var buttonRow = VisualTreeHelper.GetParent(photo.Fit) as Panel;
                Assert.That(buttonRow, Is.Not.Null);
                Assert.That(VisualTreeHelper.GetParent(photo.Print), Is.SameAs(buttonRow),
                    "Fit full disk shares the row with Print and Cancel, under the preview");
                Assert.That(buttonRow.Children.IndexOf(photo.Fit), Is.LessThan(buttonRow.Children.IndexOf(photo.Print)));
                // The night chart is dark line work on white paper, so it is not offered a lightening
                // that would only wash it out; it still gets the label size, and one page layout.
                Assert.That(planner.Brightness.Visibility, Is.EqualTo(Visibility.Collapsed));
                Assert.That(planner.Paper.Visibility, Is.EqualTo(Visibility.Collapsed));
                Assert.That(planner.LabelOverride.Content, Is.EqualTo(PrintOptionsDialog.LabelOverrideText));
                Assert.That(planner.Chosen(), Is.EqualTo(PrintOptions.AsSeen));
            });
            photo.Plus25.IsChecked = true;
            Assert.That(photo.Chosen().Level, Is.EqualTo(.25));
            photo.AsIs.IsChecked = true;
            Assert.That(photo.Chosen().Brighten, Is.EqualTo(PrintBrighten.None));
            Assert.That(photo.Chosen().Level, Is.Zero, "0% leaves the printed tones exactly as drawn");
            photo.Plus12.IsChecked = true;
            Assert.That(photo.Chosen().Level, Is.EqualTo(.12));
            photo.Portrait.IsChecked = true;
            Assert.Multiple(() => {
                Assert.That(photo.Chosen().Orientation, Is.EqualTo(PrintOrientation.Portrait));
                Assert.That(photo.Chosen().Paper, Is.EqualTo(new Size(794, 1122)),
                    "portrait is the same A4 sheet stood up, not a different sheet");
                Assert.That(PrintOptionsDialog.PreviewNote(photo.Chosen().Orientation),
                    Does.StartWith("A4 portrait"), "the caption says which sheet is being previewed");
            });
            photo.Landscape.IsChecked = true;
            Assert.That(photo.Chosen().Paper, Is.EqualTo(new Size(1122, 794)));
            // Stops 2 to 7 are the ladder the map has always drawn; 0 and 1 were added below it,
            // so a deep-zoom view can ask for names smaller than 11 units.
            Assert.That(LunarVectorMap.LabelMetrics(0), Is.EqualTo((8d, 10d, 1d, 0d)));
            Assert.That(LunarVectorMap.LabelMetrics(1), Is.EqualTo((9d, 12d, 2d, .1d)));
            Assert.That(LunarVectorMap.LabelMetrics(2), Is.EqualTo((11d, 13d, 3d, 0d)));
            Assert.That(LunarVectorMap.LabelMetrics(7), Is.EqualTo((16.5, 19.5, 4.25, 1d)));
            var ladder = Enumerable.Range(0, PluginSettings.MaxAtlasLabelSize + 1)
                .Select(LunarVectorMap.LabelMetrics).ToList();
            Assert.That(ladder.Select(m => m.Normal), Is.Ordered,
                "every stop draws larger names than the one below it");
            Assert.That(LunarVectorMap.LabelMetrics(PluginSettings.MaxAtlasLabelSize),
                Is.EqualTo(LunarVectorMap.LabelMetrics(9)), "a size past the last stop clamps, not wraps");
        }

        [Test]
        public void LabelAllowanceIsCountedPerSideOfTheTerminator() {
            // Up to 70 % detail the allowance is what it always was. The crowding is in the last three
            // stops, so those climb to 150 - and the number now means per side of the terminator, with
            // the lit half and the unlit half queueing separately.
            Assert.That(LunarVectorMap.OverlayFloors(1, 12).LabelBudgetPerSide, Is.EqualTo(150), "All gives 150 names to each side");
            Assert.That(LunarVectorMap.OverlayFloors(.9, 12).LabelBudgetPerSide, Is.EqualTo(130));
            Assert.That(LunarVectorMap.OverlayFloors(.8, 12).LabelBudgetPerSide, Is.EqualTo(110));
            Assert.That(LunarVectorMap.OverlayFloors(.7, 12).LabelBudgetPerSide, Is.EqualTo(90));
            Assert.That(LunarVectorMap.OverlayFloors(.4, 12).LabelBudgetPerSide, Is.EqualTo(59));
            var allowance = new[] { .1, .4, .7, .8, .9, 1 }
                .Select(d => LunarVectorMap.OverlayFloors(d, 12).LabelBudgetPerSide).ToList();
            Assert.That(Enumerable.Range(0, allowance.Count - 1).All(i => allowance[i] < allowance[i + 1]),
                Is.True, "the allowance only ever grows as the slider rises");
            // Zoom and viewport area are deliberately not in the count, and the printed page asks for
            // the same number as the screen: that is what keeps every displayed name on the paper.
            Assert.That(LunarVectorMap.OverlayFloors(1, 26).LabelBudgetPerSide,
                Is.EqualTo(LunarVectorMap.OverlayFloors(1, 12).LabelBudgetPerSide),
                "the allowance ignores how large the map is being drawn");
            // Which features are eligible does follow the size, and both views ask that question of the
            // same helper, so a deep-zoom screen and its printout agree about the candidate list.
            Assert.Multiple(() => {
                Assert.That(LunarVectorMap.MinorFloor(350, 350), Is.EqualTo(26), "the whole disc on screen");
                Assert.That(LunarVectorMap.MinorFloor(397, 397), Is.EqualTo(26), "the whole disc on an A4 sheet");
                Assert.That(LunarVectorMap.MinorFloor(1050, 350), Is.EqualTo(12), "a 3x zoom leaves the whole-disc floor behind");
            });
        }

        [Test]
        public void PageLayoutFollowsThePaperShape() {
            // The orientation choice has to reach the layout, not only the printer: the preview draws
            // this page, so a portrait sheet gives the map a taller area rather than a rotated moon.
            Rect OnPaper(Size paper) {
                Rect chart = Rect.Empty;
                var page = new ChartPrintPage("Lunar Atlas", new[] { "a line" },
                    Array.Empty<PrintLegendItem>(), (_, bounds) => chart = bounds);
                var area = new Rect(new Point(0, 0), paper);
                area.Inflate(-8, -8);
                ChartPrint.PageContent(page, area);
                return chart;
            }
            var landscape = OnPaper(new PrintOptions(PrintBrighten.None, false).Paper);
            var portrait = OnPaper(new PrintOptions(PrintBrighten.None, false, PrintOrientation.Portrait).Paper);
            Assert.Multiple(() => {
                Assert.That(landscape.Width, Is.GreaterThan(landscape.Height));
                Assert.That(portrait.Height, Is.GreaterThan(portrait.Width));
                Assert.That(portrait.Height, Is.GreaterThan(landscape.Height),
                    "portrait gives the map more height on the same A4 sheet");
            });
        }

        private static void WaitForAtlas(Func<bool> condition, LunarAtlasView atlas, int timeoutSeconds = 8,
            [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string expected = null) {
            var timer = Stopwatch.StartNew();
            while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(timeoutSeconds)) {
                atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                if (condition()) break;
                Thread.Sleep(10);
            }
            Assert.That(condition(), Is.True, $"Waited {timer.Elapsed.TotalSeconds:F1}s for {expected}. Status: {atlas.Status.Text}");
        }

        [TestCase(false, Explicit = true)]
        [TestCase(true, Explicit = true)]
        public void AtlasGpuRestoresOverscannedViewWhenZoomingBack(bool shadows) {
            string previousFolder = LunarAtlasAssets.FolderPath;
            LunarAtlasAssets.FolderPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unphased", "lunar-atlas");
            try {
                PluginSettings.Shared?.Dispose();
                var panel = new PlannerDockableVM(ProfilesWithNoSite(),
                    new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
                using var settings = panel.AtlasSettings;
                settings.SiteLatOverride = "50.0755";
                settings.SiteLonOverride = "14.4378";
                settings.AtlasGpuPhoto = true;
                settings.AtlasGpuRelief = shadows;
                settings.AtlasShadowIntensity = shadows ? .5 : 0;
                panel.AtlasFullShadowResolution = shadows;
                var previousPreparation = LunarGpuPhoto.Warm();
                previousPreparation.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
                Assume.That(LunarGpuPhoto.AvailableMemoryMiB, Is.GreaterThanOrEqualTo(2048));
                if (shadows) {
                    LunarGpuRelief.Warm();
                    Assert.That(SpinWait.SpinUntil(() => LunarGpuRelief.ReadyTwilightIncidence.HasValue,
                        TimeSpan.FromSeconds(35)), Is.True, "Prepare the installed GPU elevation data.");
                }
                var root = Panel(panel);
                var atlas = Only<LunarAtlasView>(root);
                panel.ShowAtlasCommand.Execute(null);
                SelectDisplayMode(atlas, "Photo");
                panel.AtlasInstant = new DateTimeOffset(2026, 1, 29, 10, 0, 0, TimeSpan.Zero);
                WaitForAtlas(() => atlas.Surface.Source != null, atlas);
                var freshPreparation = LunarGpuPhoto.Warm();
                Assert.That(freshPreparation, Is.Not.SameAs(previousPreparation), "Switching into Photo starts a fresh GPU session.");
                freshPreparation.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
                if (shadows) {
                    Assert.That(SpinWait.SpinUntil(() => LunarGpuRelief.ReadyTwilightIncidence.HasValue,
                        TimeSpan.FromSeconds(35)), Is.True, "Prepare fresh GPU elevation data after switching modes.");
                }
                panel.SetAtlasZoom(16);
                WaitForAtlas(() => atlas.Detail.Source != null, atlas);
                var first = atlas.Detail.Source;
                Assert.That(atlas.Detail.Width, Is.GreaterThan(atlas.Viewport.ActualWidth + 5));
                TestContext.Progress.WriteLine($"GPU viewport {atlas.Viewport.ActualWidth:F0} DIP, rendered {atlas.Detail.Width:F0} DIP wide.");
                BitmapSource firstShadow = null;
                if (shadows) {
                    WaitForAtlas(() => atlas.Map.ShadowDetail.HasValue, atlas);
                    firstShadow = atlas.Map.ShadowDetail.Value.Mask;
                    double visiblePixels = atlas.Viewport.ActualWidth * VisualTreeHelper.GetDpi(atlas.Viewport).DpiScaleX;
                    Assert.That(firstShadow.PixelWidth, Is.GreaterThan(visiblePixels + 5));
                    TestContext.Progress.WriteLine($"GPU shadow {firstShadow.PixelWidth}px across a {visiblePixels:F0}px viewport.");
                }
                panel.SetAtlasZoom(22);
                WaitForAtlas(() => atlas.Detail.Source != null && !ReferenceEquals(atlas.Detail.Source, first), atlas);
                if (shadows) WaitForAtlas(() => atlas.Map.ShadowDetail.HasValue && !ReferenceEquals(atlas.Map.ShadowDetail.Value.Mask, firstShadow), atlas);
                panel.SetAtlasZoom(16);
                WaitForAtlas(() => ReferenceEquals(atlas.Detail.Source, first), atlas);
                if (shadows) WaitForAtlas(() => ReferenceEquals(atlas.Map.ShadowDetail?.Mask, firstShadow), atlas);

                SelectDisplayMode(atlas, "Atlas");
                WaitForAtlas(() => atlas.Surface.Source == null && LunarGpuPhoto.AvailableMemoryMiB == 0 &&
                    LunarGpuRelief.ReadyTwilightIncidence == null, atlas);
                Assert.That(LunarGpuPhoto.LastFrame, Is.EqualTo(default(LunarGpuPhotoStatistics)));
            } finally {
                host.Content = null;
                LunarGpuPhoto.Clear();
                LunarGpuRelief.Clear();
                LunarAtlasAssets.FolderPath = previousFolder;
            }
        }

        [Test, Explicit("Checks live photo sliders using the locally installed WAC and native Kaguya caches.")]
        public void AtlasPhotoPassthroughRedrawsTheVisibleCrop() {
            string previousFolder = LunarAtlasAssets.FolderPath;
            LunarAtlasAssets.FolderPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unphased", "lunar-atlas");
            try {
                Assert.That(LunarWacPhoto.Enabled, Is.True);
                Assert.That(LunarRegionalPhoto.Selected()?.IsNativeKaguya, Is.True);
                PluginSettings.Shared?.Dispose();
                var panel = new PlannerDockableVM(ProfilesWithNoSite(),
                    new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
                using var settings = panel.AtlasSettings;
                settings.SiteLatOverride = "50.0755";
                settings.SiteLonOverride = "14.4378";
                settings.AtlasShadowIntensity = 0;
                var root = Panel(panel);
                var atlas = Only<LunarAtlasView>(root);
                panel.ShowAtlasCommand.Execute(null);
                SelectDisplayMode(atlas, "Photo");
                panel.AtlasInstant = new DateTimeOffset(2026, 1, 29, 10, 0, 0, TimeSpan.Zero);
                WaitForAtlas(() => atlas.Surface.Source != null, atlas);
                panel.SetAtlasZoom(16);
                WaitForAtlas(() => atlas.Detail.Source != null, atlas);
                var overview = atlas.Surface.Source;
                CheckSlider(atlas.ColourPassthrough, .0);
                CheckSlider(atlas.LuminosityPassthrough, 1);
                CheckSlider(atlas.DetailPassthrough, 1);
                Assert.That(atlas.Surface.Source, Is.SameAs(overview), "Photo blend only redraws the visible crop.");

                void CheckSlider(Slider slider, double value) {
                    Assert.That(slider.IsEnabled, Is.True, AutomationProperties.GetName(slider));
                    var previous = (BitmapSource)atlas.Detail.Source;
                    slider.SetCurrentValue(Slider.ValueProperty, value);
                    WaitForAtlas(() => atlas.Detail.Source is BitmapSource next && next != previous, atlas);
                    Assert.That(Pixels((BitmapSource)atlas.Detail.Source), Is.Not.EqualTo(Pixels(previous)),
                        AutomationProperties.GetName(slider));
                }

                static byte[] Pixels(BitmapSource bitmap) {
                    int stride = bitmap.PixelWidth * 4;
                    var pixels = new byte[stride * bitmap.PixelHeight];
                    bitmap.CopyPixels(pixels, stride, 0);
                    return pixels;
                }
            } finally {
                host.Content = null;
                LunarAtlasAssets.FolderPath = previousFolder;
                LunarAtlasRenderer.InvalidateColor();
                LunarElevation.Invalidate();
            }
        }

        [Test]
        public void MoonWithoutImageryStartsInEarthFacingAtlas() {
            LunarAtlasAssets.FolderPath = Path.Combine(TestEnvironment.Root, "no-moon-" + Guid.NewGuid().ToString("N"));
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            settings.SiteLatOverride = "50.0755";
            settings.SiteLonOverride = "14.4378";
            var atlas = Only<LunarAtlasView>(Panel(panel));
            panel.ShowAtlasCommand.Execute(null);
            WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0, atlas);
            Assert.That(((TextBlock)atlas.DisplayMode.Content).Text, Is.EqualTo("View from Earth · Atlas ▾"));
            Assert.That(atlas.Surface.Source, Is.Null);
        }

        [Test]
        public void GlobeFitPreservesRotationAndResetRestoresTheEarthFacingView() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            settings.SiteLatOverride = "50.0755";
            settings.SiteLonOverride = "14.4378";
            var atlas = Only<LunarAtlasView>(Panel(panel));
            panel.ShowAtlasCommand.Execute(null);
            var instant = new DateTimeOffset(2026, 1, 31, 18, 0, 0, TimeSpan.Zero);
            panel.AtlasInstant = instant;
            atlas.ShadowLevel.Value = .7;
            WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0, atlas);
            Assert.That(((TextBlock)atlas.DisplayMode.Content).Text, Is.EqualTo("View from Earth · Photo ▾"));
            WaitForAtlas(() => atlas.Surface.Source != null, atlas);
            SelectDisplayMode(atlas, "Atlas");
            WaitForAtlas(() => atlas.Surface.Source == null && atlas.CapturePrintJob() != null, atlas);
            Assert.That(atlas.Surface.Source, Is.Null);
            string phase = panel.AtlasConsolePhase;

            SelectDisplayMode(atlas, "Globe view");
            WaitForAtlas(() => atlas.CapturePrintJob() != null && atlas.Map.ShadowMask?.PixelWidth == LunarAtlasView.GlobeShadowSize, atlas);
            var litGlobe = atlas.Map.ShadowMask;
            Assert.Multiple(() => {
                Assert.That(ContentOf(atlas.DisplayMode), Is.EqualTo("Globe view · Atlas ▾"));
                Assert.That(atlas.Orientation.IsEnabled, Is.False);
                Assert.That(atlas.Surface.Source, Is.Null);
                Assert.That(atlas.SlopeSurface.Source, Is.Null);
                Assert.That(atlas.ShadowLevel.IsEnabled, Is.True);
                Assert.That(CentreShadow(litGlobe), Is.LessThan(32));
                Assert.That(panel.AtlasConsolePhase, Is.EqualTo(phase));
            });

            SelectDisplayMode(atlas, "Globe photo");
            WaitForAtlas(() => atlas.Surface.Source != null && atlas.CapturePrintJob() != null, atlas);
            Assert.That(ContentOf(atlas.DisplayMode), Is.EqualTo("Globe view · Photo ▾"));
            Assert.That(atlas.Map.ShadowMask, Is.SameAs(litGlobe));

            panel.AtlasInstant = instant.AddDays(14);
            WaitForAtlas(() => atlas.Map.ShadowMask is { PixelWidth: LunarAtlasView.GlobeShadowSize } next && next != litGlobe, atlas);
            var darkGlobe = atlas.Map.ShadowMask;
            Assert.That(CentreShadow(darkGlobe), Is.GreaterThan(220));

            panel.SetAtlasZoom(3);
            Assert.That(atlas.Map.ShadowMask, Is.SameAs(darkGlobe));
            panel.ResetZoomCommand.Execute(null);
            Assert.That(panel.AtlasZoom, Is.EqualTo(1));
            Assert.That(ContentOf(atlas.DisplayMode), Is.EqualTo("Globe view · Photo ▾"));
            atlas.ResetAtlasOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.AtlasInstant = instant;
            WaitForAtlas(() => atlas.Surface.Source != null && atlas.CapturePrintJob() != null, atlas);
            Assert.Multiple(() => {
                Assert.That(panel.AtlasZoom, Is.EqualTo(1));
                Assert.That(ContentOf(atlas.DisplayMode), Is.EqualTo("View from Earth · Photo ▾"));
                Assert.That(atlas.Orientation.IsEnabled, Is.True);
                Assert.That(atlas.ShadowLevel.IsEnabled, Is.True);
                Assert.That(panel.AtlasConsolePhase, Is.EqualTo(phase));
            });

            static byte CentreShadow(BitmapSource mask) {
                var pixel = new byte[4];
                mask.CopyPixels(new Int32Rect(mask.PixelWidth / 2, mask.PixelHeight / 2, 1, 1), pixel, 4, 0);
                return pixel[3];
            }
        }

        [Test]
        public void VectorAtlasProjectsTheNamedFeaturesWithoutLoadingPhoto() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            settings.SiteLatOverride = "50.0755";
            settings.SiteLonOverride = "14.4378";
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            // With the header buttons on their 5 DIP label margins, the six clusters need about
            // 950 DIP of header width. The default 900 DIP dock stacks the header into a third
            // row, which shortens the viewport and crowds the disc's labels into each other -
            // fine to test in the wrap test, but this test is about the disc, so it asks for a
            // dock the header fits without stacking.
            host.Width = 1024;
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            panel.ShowAtlasCommand.Execute(null);
            WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0, atlas);
            SelectDisplayMode(atlas, "Atlas");
            OpenGroups(root, "Date", "Zoom", "Time / Scrub", "Display Palette", "ATLAS COLOURS", "Lunar Console", "Display Options");
            // The opening frame can already have populated RA. Only a full frame updates the console.
            var scrubInstant = new DateTimeOffset(2026, 1, 31, 18, 0, 0, TimeSpan.Zero);
            DateTimeOffset? consoleInstant = null;
            atlas.FramePublication = (outcome, accepted) => {
                if (accepted && !outcome.Request.Preview) consoleInstant = outcome.Request.Instant;
            };
            try {
                panel.AtlasInstant = scrubInstant;
                WaitForAtlas(() => consoleInstant == scrubInstant, atlas);
            } finally {
                atlas.FramePublication = null;
            }
            Assert.That(atlas.Surface.Source, Is.Null);
            Assert.Multiple(() => {
                Assert.That(panel.AtlasConsoleRa, Does.Contain("h"), "right ascension as its own cell");
                Assert.That(panel.AtlasConsoleDec, Does.Contain("°"), "declination as its own cell");
                Assert.That(panel.AtlasConsoleAlt, Does.Contain("°"));
                Assert.That(panel.AtlasConsoleAz, Does.Contain("°"));
            });
            Assert.That(panel.AtlasConsolePhase, Does.Contain("% lit · Full Moon"),
                "the scrub instant sits inside the full-moon name bin, the day before the fixtures' full moon");
            Assert.That(panel.AtlasConsoleTarget, Is.EqualTo("Click atlas to select"),
                "the console prompts before the disc is clicked instead of sitting empty");
            var console = Group(root, "Lunar Console");
            Assert.That(console.IsVisible, Is.True, "the console opens with the atlas tab");
            // Every console string is a read-only text box so it can be selected and copied,
            // including the captions and the four RA/Dec/Alt/Az labels.
            Assert.That(Visual<TextBox>(console).Select(t => t.Text),
                Is.SupersetOf(new[] { "COORDS", "TARGET", "PHASE", "RA", "Dec", "Alt", "Az" }),
                "three captioned sub-boxes: the Moon's place, the click-selected target, and the cycle");
            Assert.That(atlas.MarsTools.Visibility, Is.EqualTo(Visibility.Collapsed));
            var toggles = Visual<CheckBox>(atlas.OptionsGroup).Where(c => c != atlas.MarsBoundaries).ToList();
            Assert.That(toggles.Select(AutomationProperties.GetName), Is.SupersetOf(new[] {
                "Lunar grid", "Names and outlines on the shaded side", "Invert colour on the night side",
                "Landing and impact sites", "Full-resolution shadows" }),
                "the Atlas modifiers live in Options");
            Assert.That(toggles.Single(c => AutomationProperties.GetName(c) == "Invert colour on the night side").IsChecked,
                Is.True, "invert night starts on, straight from the settings");
            Assert.That(toggles.Single(c => AutomationProperties.GetName(c) == "Landing and impact sites").IsChecked,
                Is.True, "the human footprint layer starts on too");
            Assert.That(Visual<Button>(console).Single(b => AutomationProperties.GetName(b) == "Copy console text"),
                Is.Not.Null, "one button copies the whole console, since each box only selects its own words");
            Assert.That(Visual<CheckBox>(console), Is.Empty);
            Assert.That(toggles.Single(c => AutomationProperties.GetName(c) == "Full-resolution shadows").IsChecked,
                Is.False, "the expensive full-resolution pass stays off until it is asked for");
            Assert.That(toggles.Any(c => AutomationProperties.GetName(c) == "Smooth shadow relief"),
                Is.False, "averaging the relief at sample time cost close to a minute per deep zoom "
                    + "redraw without a comparable visible improvement");
            Assert.That(Visual<CheckBox>(atlas.LightingDrawer), Does.Contain(atlas.FullShadowControl));
            Assert.That(Visual<CheckBox>(atlas.LabelsDrawer).Select(AutomationProperties.GetName),
                Is.SupersetOf(new[] { "Landing and impact sites", "High-contrast Atlas labels" }));
            Assert.That(Visual<TextBlock>(atlas.OptionsGroup).Select(t => t.Text),
                Does.Contain("High contrast labels"),
                "the label switch is spelled out beside its toggle: the switch style shows only ON or OFF, "
                    + "so words set on the control itself never reach the screen");
            Assert.That(toggles.All(HasWordsBeside), Is.True,
                "no option is left as a bare switch");

            static bool HasWordsBeside(System.Windows.Controls.CheckBox toggle) =>
                System.Windows.Media.VisualTreeHelper.GetParent(toggle) is System.Windows.Controls.Panel row
                    && row.Children.OfType<System.Windows.Controls.TextBlock>()
                        .Any(t => !string.IsNullOrWhiteSpace(t.Text));
            Assert.That(Visual<ComboBox>(atlas.OptionsGroup).Where(c => c.IsVisible),
                Is.Empty, "Body selection belongs in the Atlas header.");

            var headerGroups = Visual<ControlGroup>(root).Where(g => g.IsVisible && g.Status != null).ToList();
            Assert.That(headerGroups, Has.Count.EqualTo(6), "four planner clusters, the colour seat and the console");
            var consoleStatus = StatusBox(console);
            Assert.Multiple(() => {
                Assert.That(headerGroups.Where(g => g.FooterContent == null).Select(g => {
                    var box = StatusBox(g);
                    return Math.Round(g.TranslatePoint(new Point(0, g.ActualHeight), root).Y
                                    - box.TranslatePoint(new Point(0, box.ActualHeight), root).Y, 1);
                }).Distinct().ToList(),
                    Is.EquivalentTo(new[] { 4.0 }),
                    "groups without a footer keep their readouts along the bottom of the frame");
                // The cursor box is static: measured once, the widest string the coordinate
                // format can ever print - "90.00°N 180.00°W", 96 DIP at the box's 12-point font -
                // plus the box's own padding and outline and a 5 DIP buffer. The box neither
                // stretches across the group nor jitters as the pointer crosses the disc.
                Assert.That(consoleStatus.ActualWidth, Is.EqualTo(115.0),
                    "static cursor box: 96 DIP widest string + 14 of padding and outline + 5 buffer");
                var copy = Visual<Button>(console).Single(b => AutomationProperties.GetName(b) == "Copy console text");
                // The box itself, not the group's frame Border: only the sub-box has its caption
                // as a direct child stack.
                var phaseBox = Visual<Border>(console).Single(b => b.Child is StackPanel stack
                    && Visual<TextBox>(stack).Any(t => t.Text == "PHASE"));
                Assert.That(Math.Abs(copy.TranslatePoint(new Point(0, copy.ActualHeight), root).Y
                                  - phaseBox.TranslatePoint(new Point(0, phaseBox.ActualHeight), root).Y),
                    Is.LessThanOrEqualTo(0.5),
                    "Copy stands on the readouts' row, bottom-aligned with the box row it follows");
                Assert.That(copy.TranslatePoint(new Point(0, 0), root).X,
                    Is.GreaterThan(phaseBox.TranslatePoint(new Point(phaseBox.ActualWidth, 0), root).X),
                    "and it is parked right after the PHASE box, not down by the toggles");
                Assert.That(Visual<TextBox>(consoleStatus).Single().Foreground,
                    Is.EqualTo(Visual<TextBox>(StatusBox(Group(root, "Date"))).Single().Foreground),
                    "and the cursor text wears the same status red as every other group");
                Assert.That(Visual<TextBox>(consoleStatus).Single().Focusable, Is.True,
                    "the cursor readout can be clicked into and copied like the console figures");
            });
            Assert.That(atlas.ImageCache.IsVisible, Is.True);
            Assert.That(atlas.ImageContrast.IsVisible, Is.False);
            Assert.That(ContentOf(atlas.Orientation), Is.EqualTo("Orientation ▾"));
            atlas.Orientation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var orientation = atlas.Orientation.ContextMenu;
            AssertMenuTooltips(orientation);
            Assert.That(orientation.Items.OfType<MenuItem>().Single(item => item.IsChecked).Header, Is.EqualTo("Horizon Up"));
            orientation.IsOpen = false;
            atlas.OverlayOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AssertMenuTooltips(atlas.OverlayOptions.ContextMenu);
            var overlayItems = atlas.OverlayOptions.ContextMenu.Items.OfType<MenuItem>().ToArray();
            var overlayChoices = overlayItems.Select(item => item.Header.ToString()).ToList();
            Assert.That(overlayChoices, Is.EqualTo(new[] {
                LunarCatalogues.Name("iau-features") + " (bundled)", "Landing and impact sites (bundled)"
            }));
            Assert.That(overlayItems.Take(2).Select(item => item.IsEnabled), Is.All.True);
            foreach (var item in overlayItems) {
                var lines = ((TextBlock)item.ToolTip).Text.Split('\n');
                Assert.That(lines, Has.Length.EqualTo(4));
                Assert.That(lines[1..3], Is.EqualTo(new[] { "Adjust the Overlay Details slider.", "Off hides this layer." }));
            }
            atlas.OverlayOptions.ContextMenu.IsOpen = false;
            var originalNightLabels = settings.AtlasNightLabels;
            foreach (bool nightLabels in new[] { false, true }) {
                settings.AtlasNightLabels = nightLabels;
                atlas.OverlayOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(atlas.OverlayOptions.ContextMenu.Items.OfType<MenuItem>()
                    .Select(item => ((TextBlock)item.ToolTip).Text),
                    Is.All.Contains(nightLabels ? "Night-side labels are on." : "Night-side labels are off."));
                atlas.OverlayOptions.ContextMenu.IsOpen = false;
            }
            settings.AtlasNightLabels = originalNightLabels;
            Assert.That(atlas.OverlayDetailValue.Text, Is.EqualTo("20%"),
                "the detail slider opens two steps up from Off");

            var geometry = Core.LunarAtlasGeometry.Calculate(panel.AtlasInstant, settings.EffectiveAtlasSite().Value);
            // true: the view now opens in its Horizon Up default, so the expected click point is
            // computed in the same frame the disc is drawn in.
            var projection = new LunarProjection(geometry, true);
            Assert.That(projection.TryProject(LunarProjection.Direction(9.62, -20.08), out var point), Is.True);
            double radius = atlas.Disk.Width / 2;
            var location = new Point(atlas.DiskPosition.X + radius * (1 + point.X),
                atlas.DiskPosition.Y + radius * (1 + point.Y));
            var target = new RenderTargetBitmap((int)atlas.Viewport.ActualWidth, (int)atlas.Viewport.ActualHeight,
                96, 96, PixelFormats.Pbgra32);
            target.Render(atlas.Viewport);
            var copernicus = atlas.Map.Select(location);
            Assert.That(copernicus?.Name, Is.EqualTo("Copernicus"));
            Assert.That(atlas.Map.CoordinatesAt(location)?.Latitude, Is.EqualTo(9.62).Within(.02));
            Assert.That(atlas.Map.CoordinatesAt(location)?.Longitude, Is.EqualTo(-20.08).Within(.02));

            // The detail slider's far-left stop hides names and outlines completely,
            // replacing the old checkboxes: nothing is left to hit, even for a major
            // crater. A feature the user has selected stays drawn, so clear that first.
            atlas.Map.Select(new Point(-1000, -1000));
            settings.AtlasLandings = false;
            atlas.FeatureDetail.Value = 0;
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            Assert.That(atlas.OverlayDetailValue.Text, Is.EqualTo("Off"));
            target.Render(atlas.Viewport);
            Assert.That(atlas.Map.Select(location), Is.Null, "the left stop hides even Copernicus");
            settings.AtlasLandings = true;
            atlas.FeatureDetail.Value = 1;
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            Assert.That(atlas.OverlayDetailValue.Text, Is.EqualTo("All"));
            target.Render(atlas.Viewport);
            Assert.That(atlas.Map.Select(location)?.Name, Is.EqualTo("Copernicus"), "the right stop keeps major features");

            SelectDisplayMode(atlas, "Photo");
            WaitForAtlas(() => atlas.Surface.Source != null, atlas);
            Assert.That(atlas.ImageContrast.IsVisible, Is.False);
            atlas.ImageSection.IsChecked = true;
            atlas.ImageSection.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            host.UpdateLayout();
            Assert.That(atlas.ImageContrast.IsVisible, Is.True);
            Assert.That(atlas.ImageCache.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(ContentOf(atlas.ImageCache), Is.EqualTo("Image Cache ▾"));
            Assert.That(new[] { atlas.DisplayMode, atlas.Orientation, atlas.ImageCache, atlas.OverlayOptions }
                    .Select(button => ((TextBlock)button.Content).Margin),
                Is.All.EqualTo(new Thickness(5, 0, 5, 0)));
            atlas.ImageCache.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var imageCache = atlas.ImageCache.ContextMenu;
            AssertMenuTooltips(imageCache);
            AssertBriefTooltips(imageCache);
            var groups = imageCache.Items.OfType<MenuItem>().Where(item => item.HasItems).ToArray();
            Assert.That(groups.Select(item => item.Header), Is.EqualTo(new[] { "Base photo", "Detail layer", "Elevation map" }));
            Assert.That(imageCache.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Import…")).IsEnabled, Is.True);
            Assert.That(groups[0].Items.OfType<MenuItem>().Select(item => item.Header.ToString()), Has.Some.Contains("8,192 × 4,096"));
            Assert.That(groups[2].Items.OfType<MenuItem>().Select(item => item.Header.ToString()), Does.Contain("No elevation map installed"));
            imageCache.IsOpen = false;
            // The photo presentation brings the Contrast slider into the toolbar, which re-fits
            // the disc a few pixels differently - so the click point is recomputed against the
            // geometry the photo frame is actually showing, not the vector frame's cached pixels.
            var photoPoint = new Point(atlas.DiskPosition.X + atlas.Disk.Width / 2 * (1 + point.X),
                atlas.DiskPosition.Y + atlas.Disk.Width / 2 * (1 + point.Y));
            target.Render(atlas.Viewport);
            Assert.That(atlas.Map.Select(photoPoint)?.Name, Is.EqualTo("Copernicus"),
                "photo mode keeps the same named feature under the same selenographic point");

            atlas.Orientation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            orientation = atlas.Orientation.ContextMenu;
            orientation.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Lunar North Up"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            orientation.IsOpen = false;
            atlas.ShadowLevel.Value = .1;
            atlas.ImageContrast.Value = 1.2;
            settings.AtlasGrid = true;
            settings.AtlasNightInvert = false;
            settings.AtlasMareColor = "#123456";
            atlas.ResetAtlasOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            Assert.That(atlas.ImageCache.IsVisible, Is.True);
            Assert.That(atlas.ImageContrast.IsVisible, Is.True,
                "Reset All leaves the presentation alone, so photo mode and its slider stay put");
            Assert.Multiple(() => {
                Assert.That(atlas.ImageContrast.Value, Is.EqualTo(1), "back to the recorded default contrast");
                Assert.That(atlas.FeatureDetail.Value, Is.EqualTo(.2), "back to the recorded default detail");
                Assert.That(atlas.ShadowLevel.Value, Is.EqualTo(.7), "back to the recorded default intensity");
                Assert.That(settings.AtlasGrid, Is.False);
                Assert.That(settings.AtlasNightInvert, Is.True);
                Assert.That(settings.AtlasMareColor, Is.Empty);
            });
            atlas.Orientation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(atlas.Orientation.ContextMenu.Items.OfType<MenuItem>().Single(item => item.IsChecked).Header,
                Is.EqualTo("Horizon Up"), "Reset All restores the Earth-facing horizon");
            atlas.Orientation.ContextMenu.IsOpen = false;
        }

        [Test, Explicit("Compares full redraws with resize previews in the WPF panel.")]
        public void ProfileInteractiveDockResize() {
            PluginSettings.Shared?.Dispose();
            var profiles = Mock.Get(ProfilesWithNoSite());
            var profile = Mock.Get(profiles.Object.ActiveProfile);
            var astro = new Mock<IAstrometrySettings>();
            astro.SetupGet(a => a.Latitude).Returns(50.0755);
            astro.SetupGet(a => a.Longitude).Returns(14.4378);
            profile.SetupGet(p => p.AstrometrySettings).Returns(astro.Object);
            var panel = new PlannerDockableVM(profiles.Object, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            panel.Planner.SetMouseScrub(384);
            host.Width = 1160;
            host.Height = 850;
            var root = Panel(panel);
            var chart = Only<NightChartControl>(root);
            var atlas = Only<LunarAtlasView>(root);

            Measure("Night Planner", chart, chart.RequestRerender);
            panel.ShowAtlasCommand.Execute(null);
            panel.AtlasInstant = new DateTimeOffset(2026, 1, 19, 18, 0, 0, TimeSpan.Zero);
            WaitForAtlas(() => atlas.Map.ShadowMask != null, atlas);
            atlas.FeatureDetail.Value = 1;
            Measure("Lunar Atlas, all detail", atlas.Viewport, () => {
                double radius = atlas.Disk.Width * atlas.DiskScale.ScaleX / 2;
                atlas.Map.SetViewport(new Point(atlas.DiskPosition.X + radius, atlas.DiskPosition.Y + radius), radius);
            });
            SelectDisplayMode(atlas, "Photo");
            WaitForAtlas(() => atlas.Surface.Source != null, atlas);
            Measure("Lunar Atlas, Photo", atlas.Viewport, () => {
                double radius = atlas.Disk.Width * atlas.DiskScale.ScaleX / 2;
                atlas.Map.SetViewport(new Point(atlas.DiskPosition.X + radius, atlas.DiskPosition.Y + radius), radius);
            });

            double horizontalChrome = host.ActualWidth - root.ActualWidth;
            double verticalChrome = host.ActualHeight - root.ActualHeight;
            host.Width = horizontalChrome + 639;
            host.Height = verticalChrome + 399;
            host.UpdateLayout();
            TestContext.WriteLine($"Compact reference: {root.ActualWidth:F0} × {root.ActualHeight:F0} DIP dock, lunar viewport "
                + $"{atlas.Viewport.ActualWidth:F0} × {atlas.Viewport.ActualHeight:F0} DIP.");

            void Measure(string mode, FrameworkElement viewport, Action forceFullRedraw) {
                Run(forceFullRedraw);
                Run(null);
                var baseline = Enumerable.Range(0, 3).Select(_ => Run(forceFullRedraw)).Order().ElementAt(1);
                var preview = Enumerable.Range(0, 3).Select(_ => Run(null)).Order().ElementAt(1);
                TestContext.WriteLine($"{mode}: {baseline:F0} ms full redraws, {preview:F0} ms resize previews (median of 3).");

                double Run(Action fullRedraw) {
                    host.Width = 1160;
                    host.Height = 850;
                    host.UpdateLayout();
                    forceFullRedraw();
                    var bitmap = new RenderTargetBitmap(1200, 900, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(viewport);
                    var timer = Stopwatch.StartNew();
                    for (int i = 1; i <= 32; i++) {
                        host.Width = 1160 - i * 9;
                        host.Height = 850 - i * 5;
                        host.UpdateLayout();
                        fullRedraw?.Invoke();
                        bitmap.Clear();
                        bitmap.Render(viewport);
                    }
                    return timer.Elapsed.TotalMilliseconds;
                }
            }
        }

        [Test, Explicit("Profiles WPF viewport redraws at around 1,000 pixels.")]
        public void ProfileAtlasPanAndZoom() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            settings.SiteLatOverride = "50.0755";
            settings.SiteLonOverride = "14.4378";
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            host.Width = 1024;
            host.Height = 1060;
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            panel.ShowAtlasCommand.Execute(null);
            SelectDisplayMode(atlas, "Photo");
            panel.AtlasInstant = new DateTimeOffset(2026, 1, 31, 18, 0, 0, TimeSpan.Zero);
            WaitForAtlas(() => atlas.Surface.Source != null, atlas);
            var source = atlas.Surface.Source;
            var viewport = atlas.Viewport;
            var target = new RenderTargetBitmap((int)viewport.ActualWidth, (int)viewport.ActualHeight,
                96, 96, PixelFormats.Pbgra32);
            var times = new List<double>();
            for (int frame = 0; frame < 130; frame++) {
                var timer = Stopwatch.StartNew();
                double scale = 1.6 + .5 * Math.Sin(frame * .09);
                atlas.DiskScale.ScaleX = atlas.DiskScale.ScaleY = scale;
                atlas.DiskPosition.X = (viewport.ActualWidth - atlas.Disk.Width * scale) / 2 + 110 * Math.Sin(frame * .1);
                atlas.DiskPosition.Y = (viewport.ActualHeight - atlas.Disk.Height * scale) / 2 + 75 * Math.Cos(frame * .1);
                target.Clear();
                target.Render(viewport);
                if (frame >= 10) times.Add(timer.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            Assert.That(atlas.Surface.Source, Is.SameAs(source));
            TestContext.WriteLine($"{target.PixelWidth} × {target.PixelHeight}, WPF tier {RenderCapability.Tier >> 16}, " +
                $"software raster captures, {times.Count} frames, median {times[times.Count / 2]:F2} ms, p95 {times[113]:F2} ms.");

            SelectDisplayMode(atlas, "Atlas");
            WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0, atlas);
            host.UpdateLayout();
            var preview = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            preview.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(preview));
            var folder = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory, "lunar-atlas");
            System.IO.Directory.CreateDirectory(folder);
            using var stream = System.IO.File.Create(System.IO.Path.Combine(folder, "vector-atlas-dock.png"));
            encoder.Save(stream);
        }

        [Test]
        public void ThePanelCarriesACalendarAndNoScrollingNightList() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, 0.99) });
            panel.Planner.SelectedDate = PlannerFixture.Local(2026, 11, 26, 0, 0);

            var root = Panel(panel);
            var picker = Only<DatePicker>(root);

            Assert.Multiple(() => {
                Assert.That(picker.SelectedDate, Is.EqualTo(panel.Planner.SelectedDateForPicker),
                    "the calendar has to show the night that is highlighted, not the day it opened on");
                Assert.That(Visual<ListBox>(root), Is.Empty,
                    "the night list is gone: the calendar and the chips replaced it");
                Assert.That(PlannerViewGlue.GetChart(picker), Is.SameAs(Only<NightChartControl>(root)),
                    "the picker is what carries the chart wire now the list is gone");
            });
        }

        [Test]
        public void TheHeaderShowsTheSelectedNightsThreeFigures() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            panel.Planner.ShowWindow(new[] {
                PlannerFixture.Night(2026, 11, 24, 691, 0.99),
                PlannerFixture.Night(2026, 11, 25, 692, 0.97),
            });
            panel.Planner.SelectedDate = PlannerFixture.Local(2026, 11, 26, 0, 0);

            var root = Panel(panel);
            var row = panel.Planner.SelectedNight;
            var texts = Visual<TextBlock>(root).Select(t => t.Text).ToList();

            Assert.Multiple(() => {
                Assert.That(texts, Does.Contain(row.SunsetChip));
                Assert.That(texts, Does.Contain(row.SunriseChip));
                Assert.That(texts, Does.Contain(row.DarkChip), "the dark-hours chip is not on the panel");
                Assert.That(texts, Does.Contain(row.MoonlessChip));
            });
        }

        /// <summary>
        /// Round 8, T5: the palette is three buttons sitting on one setting. Both halves of
        /// that matter and neither is visible in a unit test of the drawing code - three
        /// buttons that do not reach the shared commands are decoration, and a NightPalette
        /// property that recoloured the panel under Enhanced would leave this panel wearing a
        /// look no other tab shares, which is the reason Enhanced is chart-only.
        /// </summary>
        [Test]
        public void ThePanelOffersThreePalettesAndOnlyNightRecoloursTheChrome() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, 0.99) });

            var root = Panel(panel);
            var plannerView = (FrameworkElement)root.FindName("PlannerView");
            var paletteButtons = Visual<Button>(root)
                .Where(b => (b.GetBindingExpression(System.Windows.Controls.Primitives.ButtonBase.CommandProperty)
                        ?.ParentBinding?.Path?.Path ?? string.Empty)
                    .EndsWith("SchemeCommand", StringComparison.Ordinal))
                .ToList();

            Assert.Multiple(() => {
                Assert.That(paletteButtons, Has.Count.EqualTo(3), "one button per palette");
                Assert.That(Visual<CheckBox>(Group(root, "DISPLAY PALETTE")), Is.Empty, "a palette has no off");
                Assert.That(plannerView.GetValue(PlannerViewGlue.NightPaletteProperty), Is.EqualTo(ChartScheme.Default),
                    "the panel opens on the theme palette");
                Assert.That(plannerView.Resources.Contains("BackgroundBrush"), Is.False,
                    "and it installs no chrome of its own while it is there");
                Assert.That(Group(root, "DISPLAY PALETTE").Status, Is.EqualTo("palette: N.I.N.A. theme"),
                    "the cluster's own status box spells out the scheme in effect in the words the "
                    + "options page and the description use, so the outline below is a shortcut rather "
                    + "than the only answer");
                Assert.That(paletteButtons.Select(ContentOf), Is.EquivalentTo(new[] { "Default", "Night", "Enhanced" }),
                    "the buttons themselves keep the short forms, capitalised as labels - they size "
                    + "to `Enhanced`, which does not hold \"N.I.N.A. theme\" - and their tooltips give "
                    + "the full names, so there is one name per palette with the abbreviation pointing back at it");
                Assert.That(paletteButtons.Select(OutlineOf).Count(Outlined), Is.EqualTo(1),
                    "exactly one palette button is outlined, and it is the one in effect");
                Assert.That(Outlined(OutlineOf(paletteButtons.Single(b => ContentOf(b) == "Default"))), Is.True,
                    "which at the start is the theme palette");
            });

            Press(paletteButtons, "Night");
            Assert.Multiple(() => {
                Assert.That(panel.Planner.Scheme, Is.EqualTo(ChartScheme.Night), "the button drives the shared setting");
                Assert.That(plannerView.GetValue(PlannerViewGlue.NightPaletteProperty), Is.EqualTo(ChartScheme.Night));
                Assert.That(plannerView.Resources.Contains("BackgroundBrush"), Is.True,
                    "night puts the red palette in the planner view's resources");
                Assert.That(plannerView.Resources.Contains("ButtonBackgroundBrush"), Is.True,
                    "including the button background element, so night mode has its own alternate value "
                    + "for the buttons and the cluster frames to follow");
                Assert.That(((SolidColorBrush)Group(root, "DATE").GetValue(ControlGroup.BorderBrushProperty)).Color,
                    Is.EqualTo(Color.FromRgb(0x55, 0x0C, 0x18)),
                    "the frame is painted from the theme's button-background element, so it turns to the "
                    + "night scheme's red along with the buttons - the blue was never the point, the "
                    + "matching the buttons was");
                Assert.That(PanelTexts(root), Does.Contain("palette: Night vision"),
                    "and the readout beside the buttons says so");
                Assert.That(Outlined(OutlineOf(paletteButtons.Single(b => ContentOf(b) == "Night"))), Is.True,
                    "the outline follows the scheme: it moved off `Default` and onto `Night`");
                Assert.That(paletteButtons.Select(OutlineOf).Count(Outlined), Is.EqualTo(1),
                    "and only ever one button wears it");
            });

            Press(paletteButtons, "Enhanced");
            Assert.Multiple(() => {
                Assert.That(panel.Planner.Scheme, Is.EqualTo(ChartScheme.Enhanced));
                Assert.That(plannerView.Resources.Contains("BackgroundBrush"), Is.False,
                    "Enhanced is a chart-only palette: the panel keeps the user's N.I.N.A. colours");
            });

            Press(paletteButtons, "Default");
            Assert.Multiple(() => {
                Assert.That(panel.Planner.Scheme, Is.EqualTo(ChartScheme.Default), "and the theme palette comes back");
                Assert.That(((SolidColorBrush)Group(root, "DATE").GetValue(ControlGroup.BorderBrushProperty)).Color,
                    Is.EqualTo(Color.FromRgb(0x4F, 0xA3, 0xE0)),
                    "and the frames revert to the theme's own button background, proving the swap is live");
            });
        }

        [Test]
        public void ThePanelSaysWhenItIsWorkingOutNights() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(),
                new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            var root = Panel(panel);

            var computing = Visual<TextBlock>(root).Where(t => t.Text == "computing...").ToList();
            Assert.That(computing, Has.Count.EqualTo(1),
                "one small readout, on the status row where the rest of the panel's news goes");

            var trigger = computing[0].Style.Triggers.OfType<DataTrigger>().Single();
            var binding = (System.Windows.Data.Binding)trigger.Binding;
            Assert.Multiple(() => {
                Assert.That(binding.Path.Path, Is.EqualTo("Planner.Busy"),
                    "it follows the flag the compute path puts up while nights are being worked out");
                Assert.That(trigger.Value, Is.EqualTo("True"),
                    "compared against the string True, which is how a DataTrigger matches a bool binding");
                Assert.That(computing[0].Visibility, Is.EqualTo(Visibility.Collapsed),
                    "and while nothing is running it takes up no room, because a trigger hides it rather than an empty string");
            });
        }

        [Test]
        public void ThePanelHasNoRefreshButtonBecauseItAsksForItsOwnNights() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(),
                new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            var root = Panel(panel);

            var labels = Visual<Button>(root).Select(ContentOf).ToList();
            Assert.Multiple(() => {
                Assert.That(labels, Does.Not.Contain("Refresh"),
                    "the button is gone: the panel widens its own window when the calendar nears an edge");
                Assert.That(typeof(PlannerDockableVM).GetProperty("RefreshCommand"), Is.Null,
                    "and the command went with it, so nothing can quietly bind to it again");
                Assert.That(typeof(NightPlannerVM).GetMethod("RequestRecompute",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public), Is.Null,
                    "recompute is the view model's decision now, not something a view can press");
            });
        }

        /// <summary>
        /// The panel's sizing grammar, measured on the panel N.I.N.A. actually builds. Round 9 made
        /// every pressable thing the same height; round 10 raised that to 32 DIP and found that a
        /// shared *minimum* width does not survive contact with the chrome - MinWidth is a floor, so
        /// word buttons grew past it with their labels while symbol buttons stayed put, and the
        /// review came back with "symbols &lt; &gt; + - used as the size of the button instead of
        /// design we agreed". Round 11 fixes it the other way round: explicit widths in two classes,
        /// 48 DIP modifier and 126 DIP central control, plus one exception for the three-way palette
        /// where no button is a modifier of another. Every number here is asserted on ActualWidth and
        /// ActualHeight after a real layout pass, because an attribute the chrome then ignores is
        /// exactly the failure that was visible on screen - and the text inside each button is
        /// measured too, since a fixed width that clips its own label is not a design, it is a bug
        /// of a different colour.
        /// </summary>
        [Test]
        public void ThePrimaryHeaderButtonsAreTheAgreedSizeAndSayWhatTheyDo() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, 0.99) });
            panel.Planner.SelectedDate = PlannerFixture.Local(2026, 11, 26, 0, 0);

            var root = Panel(panel);
            OpenGroups(root, "DATE", "ZOOM", "TIME SCRUB", "DISPLAY PALETTE");
            // The stock DatePicker brings its own popup button in its template, and that one is
            // N.I.N.A.'s business, not this panel's - so it is excluded before anything is
            // counted or measured.
            var buttons = Visual<ControlGroup>((WrapPanel)root.FindName("HeaderGroups"))
                .Where(group => group.Status != null || Equals(group.Header, "TIME SCRUB")).SelectMany(Visual<Button>)
                .Where(button => button.IsVisible)
                .Except(Visual<Button>(Only<DatePicker>(root)))
                .ToList();

            // Two night arrows, Tonight, five scrub buttons, three zoom buttons (`-`, `Fit`,
            // `+`), three palettes.
            Assert.That(buttons, Has.Count.EqualTo(14));
            Assert.That(buttons.Count(b => ContentOf(b) is "− min" or "+ min"), Is.EqualTo(2));
            Assert.Multiple(() => {
                Assert.That(buttons.Select(b => b.ActualHeight), Is.All.EqualTo(32.0),
                    "every button renders exactly 32 DIP tall, whatever is written in it");
                Assert.That(buttons.Select(b => b.FontSize), Is.All.EqualTo(13.0),
                    "one text size across the panel, the size the design settled on");
                Assert.That(buttons.Select(b => b.FontWeight),
                    Is.All.EqualTo(System.Windows.FontWeights.SemiBold));
                Assert.That(buttons.All(b => !string.IsNullOrWhiteSpace(b.ToolTip as string)), Is.True,
                    "tooltip on every control, including the symbols");
                Assert.That(buttons.Select(b => b.Style), Is.All.Null,
                    "the size is carried by attributes: a Style on a Button replaces N.I.N.A.'s "
                    + "implicit template and the button loses its chrome");
            });

            // The two classes, and the one cluster that has no modifier relationship: the palette.
            var modifiers = new[] { "− day", "+ day", "−", "+", "− hr", "+ hr", "− min", "+ min" };
            var central = new[] { "Tonight", "Fit", "off" };
            var trio = new[] { "Default", "Night", "Enhanced" };
            Assert.Multiple(() => {
                Assert.That(buttons.Count(b => modifiers.Contains(ContentOf(b))), Is.EqualTo(8),
                    "the day, zoom, hour and minute step buttons share the same width");
                Assert.That(buttons.Count(b => central.Contains(ContentOf(b))), Is.EqualTo(3),
                    "and Tonight, Fit and the scrub on/off button are the central control of their cluster");
                Assert.That(buttons.Count(b => trio.Contains(ContentOf(b))), Is.EqualTo(3));
                var modifierButtons = buttons.Where(b => modifiers.Contains(ContentOf(b))).ToList();
                var modifierWidth = modifierButtons.First().ActualWidth;
                Assert.That(modifierButtons.Select(b => Math.Round(b.ActualWidth, 2)).Distinct().ToList(),
                    Has.Count.EqualTo(1), "the modifier class renders one shared width in every cluster it appears in");
                var requiredWidth = modifierButtons.Select(b => Visual<TextBlock>(b)
                    .Single(t => t.Text == ContentOf(b))).Max(LabelWidth);
                Assert.That(requiredWidth + 10.0, Is.LessThanOrEqualTo(modifierWidth + 0.5),
                    "the longest label carries the 5 DIP minimum of side room");
                Assert.That(modifierWidth, Is.LessThanOrEqualTo(requiredWidth + 14.5),
                    "and the reference is nothing wider than that 5 DIP a side plus chrome: the dead "
                    + "space of the old fixed 48 DIP boxes is gone, the one-character buttons wear this width too");

                // The two action buttons are one shared shape, not a 126 DIP grid cell: Fit is
                // exactly as wide as Tonight/Now, whatever that text needs.
                var tonight = buttons.Single(b => ContentOf(b) == "Tonight");
                var fit = buttons.Single(b => ContentOf(b) == "Fit");
                Assert.That(fit.ActualWidth, Is.EqualTo(tonight.ActualWidth).Within(0.5),
                    "Fit is the same width as Tonight - the shared action size across the date and zoom clusters");
                var tonightLabel = Visual<TextBlock>(tonight).Single(t => t.Text == "Tonight");
                Assert.That(LabelWidth(tonightLabel) + 10.0, Is.LessThanOrEqualTo(tonight.ActualWidth + 0.5),
                    "and the action button gives its word 5 DIP either side plus chrome - the single "
                    + "figure the whole header runs on");

                // The palette trio sizes itself off `Enhanced` with 5 DIP of label margin each,
                // and the other two stretch to match; capitalised so the words read as labels.
                var trioButtons = buttons.Where(b => trio.Contains(ContentOf(b))).ToList();
                Assert.That(trioButtons.Select(b => b.ActualWidth).Distinct().ToList(), Has.Count.EqualTo(1),
                    "the palette trio is equal to itself, however narrow the words are");
                var enhancedLabel = Visual<TextBlock>(trioButtons.Single(b => ContentOf(b) == "Enhanced"))
                    .Single(t => t.Text == "Enhanced");
                Assert.That(trioButtons.Max(b => b.ActualWidth),
                    Is.EqualTo(LabelWidth(enhancedLabel) + 12.0).Within(1.0),
                    "the reference button is `Enhanced` with 5 DIP each side - plus the 1 DIP chrome "
                    + "border a side N.I.N.A.'s button template adds - and nothing wider");

                Assert.That(Only<DatePicker>(root).ActualWidth, Is.InRange(88.0, 129.0),
                    "the calendar keeps a usable width but no longer carries the dead space the "
                    + "old fixed columns added");
                Assert.That(Only<DatePicker>(root).ActualHeight, Is.EqualTo(32.0),
                    "and it sits on the same line as the buttons beside it");
            });

            // A fixed width that the label overflows is invisible in XAML and obvious on screen, so
            // the text is measured inside the button that carries it. 10 DIP (5 DIP a side) is the
            // room the design runs on: text must never sit near the button's boundary. The room
            // lives on the label as a margin rather than on the button as Padding - pixel
            // measurements of the live dock proved the theme's button template ignores Padding,
            // while a margin is part of the content every template must host.
            // Nothing wider than its own words plus that room appears here either: the modifier
            // class is pinned to the `< hr` reference above, the trio to `Enhanced`, and Tonight/
            // Fit and off grow only from their labels - no dead space anywhere.
            foreach (var button in buttons) {
                var label = Visual<TextBlock>(button).SingleOrDefault(t => t.Text == ContentOf(button));
                Assert.That(label, Is.Not.Null, $"the {ContentOf(button)} button has no label of its own to measure");
                Assert.That(LabelWidth(label) + 10.0, Is.LessThanOrEqualTo(button.ActualWidth + 0.5),
                    $"`{ContentOf(button)}` does not fit the box the design gives it");
            }

            // The two non-button controls the panel asks you to use are labelled too.
            Assert.Multiple(() => {
                Assert.That(Only<DatePicker>(root).ToolTip, Is.Not.Null.And.Not.Empty);
                Assert.That(Only<NightChartControl>(root).ToolTip, Is.Not.Null.And.Not.Empty,
                    "the chart is a control you press too, and it is where Shift + wheel applies");
            });
        }

        /// <summary>
        /// Pull the palette button the markup wired to a command, and run that command.
        /// Running the binding rather than synthesising a mouse click is deliberate: what the
        /// panel template can get wrong is which lever the button pulls, and a synthetic
        /// click would be testing WPF's input routing instead.
        /// </summary>
        private void Press(IEnumerable<Button> buttons, string label) {
            var button = buttons.Single(b => string.Equals(ContentOf(b), label, StringComparison.Ordinal));
            var command = (System.Windows.Input.ICommand)button.GetValue(
                System.Windows.Controls.Primitives.ButtonBase.CommandProperty);
            Assert.That(command, Is.Not.Null, $"the {label} palette button is not bound to a command");
            command.Execute(null);
            host.UpdateLayout();
        }

        /// <summary>
        /// The word a header button carries. Since the padding fix the header buttons hold their
        /// word in a TextBlock with a 5 DIP margin - room the theme's button template cannot
        /// ignore, unlike the Padding property it measured as ignored - rather than as a bare
        /// string, so the tests read the label from whichever form the button uses.
        /// </summary>
        private static string ContentOf(Button button) =>
            (button.Content as TextBlock)?.Text ?? button.Content as string;

        /// <summary>
        /// The width of a label's word on its own: TextBlock.DesiredSize includes the margin the
        /// header labels hang beside themselves, and the width assertions want just the word.
        /// </summary>
        private static double LabelWidth(TextBlock label) =>
            label.DesiredSize.Width - label.Margin.Left - label.Margin.Right;

        /// <summary>
        /// Round 10: `Fit`, sitting between `-` and `+`. Seven presses of `-` to get home
        /// from a week is a chore rather than a reset, so one button does it. It runs through the
        /// button's own binding, because what the markup can get wrong is which lever a button
        /// pulls, and the enabled state is checked too: the button shares Planner.CanZoomIn with
        /// `-`, and in a dockable pane that is a binding rather than a command's CanExecute.
        /// </summary>
        [Test]
        public void ResetZoomGoesStraightBackToOneNight() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            panel.Planner.ShowWindow(new[] {
                PlannerFixture.Night(2026, 11, 22, 686, 0.99),
                PlannerFixture.Night(2026, 11, 23, 688, 0.98),
                PlannerFixture.Night(2026, 11, 24, 691, 0.99),
                PlannerFixture.Night(2026, 11, 25, 692, 0.97),
                PlannerFixture.Night(2026, 11, 26, 694, 0.92),
                PlannerFixture.Night(2026, 11, 27, 697, 0.88),
                PlannerFixture.Night(2026, 11, 28, 701, 0.80),
            });
            panel.Planner.SelectedDate = PlannerFixture.Local(2026, 11, 26, 0, 0);
            panel.Planner.SetZoom(5);

            var root = Panel(panel);
            var buttons = Visual<Button>(root).Except(Visual<Button>(Only<DatePicker>(root))).ToList();
            var reset = buttons.Single(b => ContentOf(b) == "Fit");
            var minus = buttons.Single(b => ContentOf(b) == "−");
            Assert.Multiple(() => {
                Assert.That(reset.IsEnabled, Is.True, "at five nights there is something left to shrink");
                Assert.That(reset.IsEnabled, Is.EqualTo(minus.IsEnabled), "and it is live exactly when `-` is");
            });

            Press(buttons, "Fit");
            Assert.Multiple(() => {
                Assert.That(panel.Planner.ZoomNights, Is.EqualTo(1), "one press, one night, from five");
                Assert.That(PanelTexts(root), Does.Contain("1 night"),
                    "the readout beside the group follows, as it does for `-` and `+`");
                Assert.That(reset.IsEnabled, Is.False, "at one night it greys itself instead of doing nothing");
            });
        }

        /// <summary>
        /// Round 11's grammar: four labelled clusters side by side, each with its readout directly
        /// below its own buttons rather than scattered across the header. The review asked for
        /// "a reusable, symmetrical control-group template" because of "the inconsistent sizing,
        /// alignment, spacing and relationship between controls and their associated status text",
        /// so this test is mostly about the relationship: which readout belongs to which cluster,
        /// and that the readout is the same shape in every cluster. The geometry of the old round-10
        /// header still matters - the night figures still share a line with the status readout, and
        /// the chart still gets the rest of the panel - so those travel here.
        /// </summary>
        [Test]
        public void EachClusterCarriesItsOwnReadoutBelowItsOwnButtons() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, 0.99) });
            panel.Planner.SelectedDate = PlannerFixture.Local(2026, 11, 26, 0, 0);
            panel.Planner.SetZoom(3);
            panel.Planner.SetScrub(20 * 60);
            // The trim of the modifier buttons (48 DIP boxes down to one width fitted to `< hr`)
            // made the four planner clusters narrower, so the default 900 DIP host now fits them on
            // one line. This test is about wrapping, so it asks for the dock width that overflows.
            host.Width = 840;

            var root = Panel(panel);
            OpenGroups(root, "DATE", "ZOOM", "TIME SCRUB", "DISPLAY PALETTE");
            // The atlas colour seat lives in the same strip but is collapsed while this tab is
            // showing, so the planner grammar below counts the clusters this tab actually draws.
            var clusters = Visual<ControlGroup>((WrapPanel)root.FindName("HeaderGroups"))
                .Where(g => g.IsVisible && (g.Status != null || Equals(g.Header, "TIME SCRUB"))).ToList();
            var statusClusters = clusters.Where(g => g.Status != null).ToList();
            Assert.That(clusters, Has.Count.EqualTo(4), "one visible cluster per thing the planner header can change");
            var existingRed = Visual<TextBlock>(root)
                .Single(t => TextSource(t) == "Planner.StatusText").Foreground;

            Assert.Multiple(() => {
                Assert.That(clusters.Select(g => (string)g.Header),
                    Is.EquivalentTo(new[] { "DATE", "ZOOM", "TIME SCRUB", "DISPLAY PALETTE" }),
                    "and each is captioned, so the arrows say what they step through");
                Assert.That(statusClusters.Select(StatusBox).Select(b => b.ActualHeight).Distinct(),
                    Is.EquivalentTo(new[] { 26.0 }), "every readout box is the same 26 DIP tall");
                Assert.That(statusClusters.Select(StatusBox).Select(b => b.BorderThickness.Left).Distinct(),
                    Is.EquivalentTo(new[] { 1.0 }), "with the same thin outline, on all four");
                Assert.That(statusClusters.Select(StatusBox).SelectMany(b => Visual<TextBox>(b))
                        .Select(t => t.Foreground).Distinct(),
                    Is.EquivalentTo(new[] { existingRed }),
                    "and their text is the colour of the panel's existing status line, which is the red "
                    + "the brief asks for - not a colour this plugin invented");
                Assert.That(statusClusters.Select(StatusBox).SelectMany(b => Visual<TextBox>(b))
                        .Select(t => t.Focusable).Distinct(),
                    Is.EquivalentTo(new[] { false }),
                    "but the planner readouts stay plain: only the console's cursor box asks for the tab stop");
            });

            // Each group of related controls is surrounded by a thick line, so the header
            // reads as five groups rather than a strip of loose widgets - and the line is
            // the theme's "Button background" brush, the same colour the buttons themselves
            // wear, not a colour this plugin invented.
            Assert.Multiple(() => {
                Assert.That(clusters.Select(g => g.BorderThickness.Left).Distinct(),
                    Is.EquivalentTo(new[] { 2.0 }), "every cluster wears a 2 DIP frame");
                Assert.That(clusters.Select(g => ((System.Windows.Media.SolidColorBrush)
                        g.GetValue(ControlGroup.BorderBrushProperty)).Color).Distinct(),
                    Is.EquivalentTo(new[] { System.Windows.Media.Color.FromRgb(0x4F, 0xA3, 0xE0) }),
                    "and it resolves to the theme's ButtonBackgroundBrush, exactly as seeded");
                Assert.That(statusClusters.Select(group => {
                    var box = StatusBox(group);
                    return group.ActualHeight - box.TranslatePoint(new Point(0, box.ActualHeight), group).Y;
                }), Is.All.EqualTo(4.0).Within(0.5), "each readout rests on its own frame's bottom inset");
            });
            // The pairing itself, on the resolved text rather than a binding path: a readout that
            // belongs to the wrong cluster would look perfectly laid out.
            Assert.Multiple(() => {
                Assert.That(Group(root, "ZOOM").Status, Is.EqualTo("3 nights"),
                    "the zoom box answers the zoom buttons");
                Assert.That(Group(root, "DATE").Status, Is.EqualTo(panel.Planner.SelectedDateLabel),
                    "the date box answers the calendar and the arrows");
                Assert.That(Group(root, "TIME SCRUB").Status, Is.Null);
                Assert.That(StatusBox(Group(root, "TIME SCRUB")).IsVisible, Is.False);
                var localClock = ((TextBlock)root.FindName("PlannerLocalClock")).Text;
                if (panel.Planner.CanEditScrubTime)
                    Assert.That(localClock, Does.StartWith("Local: " + panel.Planner.ScrubLabel + " (UTC"));
                else
                    Assert.That(localClock, Is.EqualTo("Local: —"));
                Assert.That(Group(root, "DISPLAY PALETTE").Status, Is.EqualTo(panel.Planner.SchemeLabel),
                    "and the palette box answers the palette buttons");
            });

            // Where the readout sits relative to the buttons it belongs to. Asserted on rendered
            // geometry: "directly below" is the part of the request a template attribute cannot show.
            var zoom = Group(root, "ZOOM");
            var zoomBox = StatusBox(zoom);
            Assert.Multiple(() => {
                Assert.That(zoomBox.ActualWidth, Is.EqualTo(zoom.ActualWidth - 12).Within(0.5),
                    "the readout is trimmed to its cluster's content column - it ends where the "
                    + "frame's 2 DIP line and 4 DIP of padding begin, and stops trailing the "
                    + "buttons' right edge with empty space");
                Assert.That(zoomBox.TranslatePoint(new System.Windows.Point(0, 0), zoom).Y,
                    Is.GreaterThan(32.0), "and it sits below the buttons, not beside them");
            });

            // The clusters are the wrap unit, so a narrow dock gets 2x2 rather than a clipped
            // `Fix`. Since the clusters now size themselves to their content, "does it fit in a
            // row" is measured at render time rather than summed from agreed fixed widths.
            var strip = (WrapPanel)zoom.Parent;
            var rows = clusters
                .Select(g => Math.Round(g.TranslatePoint(new System.Windows.Point(0, 0), root).Y))
                .Distinct()
                .ToList();
            Assert.Multiple(() => {
                Assert.That(strip.Children, Has.Count.EqualTo(11),
                    "the shared, Atlas-only, Planner-only and Orrery-only groups use one wrapping strip");
                foreach (var caption in new[] { "CAMERA", "GUIDES AND LIGHTING" }) {
                    var group = Group(root, caption);
                    Assert.That(group.Parent, Is.SameAs(strip));
                    Assert.That(group.IsVisible, Is.False, "Orrery controls stay hidden in Planner");
                }
                Assert.That(clusters.Sum(g => g.ActualWidth + g.Margin.Left + g.Margin.Right),
                    Is.GreaterThan(strip.ActualWidth),
                    "the four clusters still ask for more than one row at this width, which is "
                    + "what pushes at least one of them onto a second line");
                Assert.That(rows, Has.Count.GreaterThanOrEqualTo(2),
                    "and in a panel this width they wrap onto a second line instead of shrinking");
                Assert.That(clusters.Select(g => g.ActualWidth).Max(), Is.AtMost(root.ActualWidth),
                    "no cluster is wider than the panel holding it, which is what a clipped button starts as");
            });

            var figures = new[] { "Planner.SelectedNight.SunsetChip", "Planner.SelectedNight.SunriseChip",
                "Planner.SelectedNight.DarkChip", "Planner.SelectedNight.MoonlessChip" };
            var chipBoxes = Visual<Border>(root)
                .Where(b => Visual<TextBlock>(b).Any(t => figures.Contains(TextSource(t))))
                .ToList();
            var status = Visual<TextBlock>(root).Single(t => TextSource(t) == "Planner.StatusText");
            var chipStrip = (FrameworkElement)chipBoxes.Select(b => b.Parent).Distinct().Single();
            Assert.Multiple(() => {
                Assert.That(Grid.GetRow((UIElement)((WrapPanel)root.FindName("HeaderGroups")).Parent), Is.Zero,
                    "the default groups share the dock above the night summary and chart");
                Assert.That(Grid.GetRow(Only<NightChartControl>(root)), Is.EqualTo(2),
                    "and the chart still gets the rest of the panel");
                Assert.That(chipBoxes, Has.Count.EqualTo(3), "Sun times, total dark and moonless dark each have a chip");
                Assert.That(chipStrip, Is.TypeOf<WrapPanel>(), "the chips can wrap without clipping");
                Assert.That(chipStrip.Parent, Is.SameAs(status.Parent),
                    "the summary and status messages share the band above the chart");
                Assert.That(status.TextWrapping, Is.EqualTo(System.Windows.TextWrapping.Wrap),
                    "a status message stays readable in a narrow dock");
            });
        }

        /// <summary>
        /// The atlas colour pickers keep their seat beside the display palette in the shared
        /// header: visible in Atlas mode, with compact docks using the collapsed caption.
        /// </summary>
        [Test]
        public void AtlasColourPickersAreAnAlignedSubgroupOfDisplayPalette() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            host.Width = 700;
            var root = Panel(panel);
            var seat = Group(root, "ATLAS COLOURS");
            var palette = Group(root, "DISPLAY PALETTE");
            Assert.That(Visual<ControlGroup>(palette), Does.Contain(seat));
            Assert.That(seat.IsVisible, Is.False, "the seat belongs to the atlas tab, not the planner tab");

            ChooseViewMode(root, "Lunar Atlas");
            var paletteBinding = BindingOperations.GetBinding(palette, ControlGroup.IsExpandedProperty);
            var seatBinding = BindingOperations.GetBinding(seat, ControlGroup.IsExpandedProperty);
            OpenGroups(root, "Display Palette", "ATLAS COLOURS");
            var reset = (Button)seat.StatusAction;
            var pickers = Visual<Button>(seat).Where(button => button != reset).ToList();
            Assert.Multiple(() => {
                Assert.That(seat.IsVisible, Is.True);
                var paletteStatus = StatusBox(palette);
                Assert.That(seat.TranslatePoint(new Point(), palette).Y,
                    Is.GreaterThan(paletteStatus.TranslatePoint(new Point(0, paletteStatus.ActualHeight), palette).Y));
                Assert.That(Visual<TextBlock>(seat).Select(label => label.Text), Is.SupersetOf(new[] { "Overlay", "Grid", "Surface", "Mare" }));
                Assert.That(pickers, Has.Count.EqualTo(4), "one solid rectangle per colour");
                Assert.That(pickers.Select(b => b.Command),
                    Is.EqualTo(new[] { settings.PickAtlasSurfaceColorCommand, settings.PickAtlasMareColorCommand,
                        settings.PickAtlasOverlayColorCommand, settings.PickAtlasGridColorCommand }),
                    "each rectangle opens its own colour dialog");
                var positions = pickers.Select(button => button.TranslatePoint(new Point(), seat)).ToArray();
                Assert.That(positions[0].X, Is.EqualTo(positions[1].X));
                Assert.That(positions[2].X, Is.EqualTo(positions[3].X));
                Assert.That(positions[2].X, Is.GreaterThan(positions[0].X));
                Assert.That(positions[2].Y, Is.EqualTo(positions[0].Y));
                Assert.That(positions[3].Y, Is.EqualTo(positions[1].Y));
                Assert.That(pickers.Select(b => ((FrameworkElement)b.Content).ActualHeight).Distinct(),
                    Is.EquivalentTo(new[] { 12.0 }), "the same 44x12 rectangle the options page pickers use");
                Assert.That(seat.Status, Is.EqualTo(settings.AtlasColoursReadout),
                    "the status box shows the last picked colour");
                Assert.That(reset.Command, Is.SameAs(settings.ResetAtlasColoursCommand));
                Assert.That(reset.TranslatePoint(new Point(reset.ActualWidth, 0), seat).X,
                    Is.LessThan(StatusBox(seat).TranslatePoint(new Point(), seat).X));
            });

            BindingOperations.SetBinding(palette, ControlGroup.IsExpandedProperty, paletteBinding);
            BindingOperations.SetBinding(seat, ControlGroup.IsExpandedProperty, seatBinding);
            host.Width = 260;
            host.UpdateLayout();
            Assert.That(palette.IsExpanded, Is.False);
            Assert.That(seat.IsVisible, Is.False);
            Assert.That(seat.IsExpanded, Is.False);
            Assert.That(pickers.Any(button => button.IsVisible), Is.False);
        }

        /// <summary>
        /// Each header group closes to its caption independently and writes its choice to
        /// settings. Changing that choice from settings also updates the panel.
        /// </summary>
        [Test]
        public void EveryGroupClosesToItsCaptionAndTheChoiceReachesTheSettings() {
            PluginSettings.Shared?.Dispose();
            // This test is a serialiser: every toggle it flips lands in the shared settings file
            // under the temporary test root. Later tests read that same file and expect the
            // untouched screen-size default, so hand it back exactly as found, the way
            // FeatureTests' WithSettingsFile does.
            var settingsPath = Path.Combine(CoreUtil.APPLICATIONTEMPPATH, "PluginSettings", new Plugin().Identifier, "settings.json");
            var previous = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
            try {
                RunGroupCollapseChecks();
            } finally {
                if (previous == null) File.Delete(settingsPath);
                else File.WriteAllBytes(settingsPath, previous);
            }
        }

        private void RunGroupCollapseChecks() {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            // Pin every group open first: which way an untouched group falls is this machine's
            // monitor's business, and this test is about the mechanism, not the fallback.
            foreach (string key in new[] { "DATE", "ZOOM", "TIME", "PALETTE", "COLOURS", "CONSOLE", "OVERLAYS", "CHART", "ATLAS_OPTIONS" })
                settings.Groups[key] = true;
            var root = Panel(panel);
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);

            var overlays = Group(root, "OVERLAYS");
            var chart = Group(root, "CHART ELEMENTS");
            foreach (var (cluster, neighbour, key) in new[] { (overlays, chart, "OVERLAYS"), (chart, overlays, "CHART") }) {
                var chevron = Chevron(cluster);
                var caption = (FrameworkElement)cluster.Template.FindName("Caption", cluster);
                var body = (ContentPresenter)cluster.Template.FindName("Body", cluster);
                var status = (FrameworkElement)cluster.Template.FindName("StatusRow", cluster);
                var title = Visual<TextBlock>(caption).Single(t => Equals(t.Text, cluster.Header));
                var frame = (Border)VisualTreeHelper.GetChild(cluster, 0);
                Assert.That(body.IsVisible, Is.True, key);
                Assert.That(status.Visibility, Is.EqualTo(Visibility.Collapsed), key);

                chevron.IsChecked = false;
                host.UpdateLayout();
                Assert.Multiple(() => {
                    Assert.That(settings.Groups[key], Is.False, key);
                    Assert.That(body.Visibility, Is.EqualTo(Visibility.Collapsed), key);
                    Assert.That(neighbour.IsExpanded, Is.True, key);
                    Assert.That(title.Foreground, Is.SameAs(Group(root, "DATE").FindResource("SecondaryBrush")), key);
                    Assert.That(chevron.FontSize, Is.EqualTo(Chevron(Group(root, "DATE")).FontSize), key);
                    Assert.That(frame.Background, Is.EqualTo(Brushes.Transparent), key);
                    Assert.That(frame.BorderThickness, Is.EqualTo(new Thickness(2)), key);
                    Assert.That(cluster.ActualHeight, Is.EqualTo(caption.ActualHeight + 8).Within(0.5), key);
                    Assert.That(cluster.ActualWidth, Is.EqualTo(caption.DesiredSize.Width + 12).Within(0.5), key);
                });
                if (key == "PALETTE") Assert.That(Group(root, "ATLAS COLOURS").IsVisible, Is.False);

                settings.Groups[key] = true;
                host.UpdateLayout();
                Assert.That(body.IsVisible, Is.True, key);
            }

            settings.Groups.OVERLAYS = false;
            settings.Groups.CHART = false;
            CheckPlannerGroupWrapping(root, settings);

            host.Width = 260;
            host.UpdateLayout();
            var glyphStyle = (ComboBox)root.FindName("GlyphStylePicker");
            var shortcuts = Visual<Button>(chart).Where(b => b.IsVisible).ToList();
            Assert.Multiple(() => {
                Assert.That(glyphStyle.IsVisible, Is.True);
                Assert.That(glyphStyle.Items.Count, Is.GreaterThan(1));
                Assert.That(shortcuts.Select(ContentOf), Is.EqualTo(new[] { "All", "None", "Default", "Print" }));
                Assert.That(shortcuts.Select(b => ((TextBlock)b.Content).Margin), Is.All.EqualTo(new Thickness(5, 0, 5, 0)));
                Assert.That(shortcuts.Select(b => b.Command), Is.EqualTo(new[] {
                    panel.Planner.ShowAllChartElementsCommand, panel.Planner.HideAllChartElementsCommand,
                    panel.Planner.ShowDefaultChartElementsCommand, null,
                }), "the print button opens a menu from its click handler, so it carries no command");
                Assert.That(overlays.ActualWidth, Is.LessThanOrEqualTo(root.ActualWidth));
                Assert.That(chart.ActualWidth, Is.LessThanOrEqualTo(root.ActualWidth));
            });

            host.Width = 900;
            panel.ShowAtlasCommand.Execute(null);
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            var groups = new[] {
                ("Date", "DATE"), ("Zoom", "ZOOM"), ("Time / Scrub", "TIME"),
                ("Display Palette", "PALETTE"), ("ATLAS COLOURS", "COLOURS"), ("Lunar Console", "CONSOLE"),
                ("Display Options", "ATLAS_OPTIONS"),
            }.Select(pair => (Cluster: Group(root, pair.Item1), Key: pair.Item2)).ToList();

            foreach (var (cluster, key) in groups) {
                var chevron = Chevron(cluster);
                var caption = (FrameworkElement)cluster.Template.FindName("Caption", cluster);
                var body = (ContentPresenter)cluster.Template.FindName("Body", cluster);
                var status = (FrameworkElement)cluster.Template.FindName("StatusRow", cluster);
                Assert.That(chevron.IsChecked, Is.True);
                Assert.That(status.IsVisible, Is.EqualTo(cluster.Status != null));

                chevron.IsChecked = false;
                host.UpdateLayout();
                Assert.Multiple(() => {
                    Assert.That(cluster.IsExpanded, Is.False, key);
                    Assert.That(settings.Groups[key], Is.False, key);
                    Assert.That(body.Visibility, Is.EqualTo(Visibility.Collapsed), key);
                    Assert.That(status.Visibility, Is.EqualTo(Visibility.Collapsed), key);
                    Assert.That(caption.IsVisible, Is.True, key);
                    Assert.That(cluster.BorderThickness, Is.EqualTo(new Thickness(2)), key);
                    Assert.That(cluster.ActualHeight, Is.EqualTo(caption.ActualHeight + 8).Within(0.5), key);
                    Assert.That(cluster.ActualWidth, Is.EqualTo(caption.DesiredSize.Width + 12).Within(0.5), key);
                    Assert.That(groups.Where(group => group.Cluster != cluster).Select(group => group.Cluster.IsExpanded),
                        Is.All.True, key);
                });

                settings.Groups[key] = true;
                host.UpdateLayout();
                Assert.That(body.IsVisible, Is.True, key);
                Assert.That(status.IsVisible, Is.EqualTo(cluster.Status != null), key);
            }

            // Zoom must still size its buttons when neither of its former width references is visible.
            foreach (var (_, key) in groups.Where(group => group.Key != "ZOOM"))
                settings.Groups[key] = false;
            host.UpdateLayout();
            var zoomButtons = Visual<Button>(Group(root, "Zoom")).ToList();
            Assert.That(zoomButtons, Has.Count.EqualTo(3));
            foreach (var button in zoomButtons) {
                var label = (TextBlock)button.Content;
                Assert.That(button.ActualWidth, Is.GreaterThanOrEqualTo(LabelWidth(label) + 9.5), label.Text);
            }

            settings.Groups.ZOOM = false;
            host.UpdateLayout();
            var strip = (WrapPanel)root.FindName("HeaderGroups");
            double firstRowWidth = strip.Children.OfType<FrameworkElement>().Where(child => child.IsVisible)
                .Take(4).Sum(child => child.DesiredSize.Width);
            host.Width = host.ActualWidth - strip.ActualWidth + firstRowWidth + 4;
            host.UpdateLayout();
            var console = Group(root, "Lunar Console");
            var options = Group(root, "Display Options");
            var consolePosition = console.TranslatePoint(new Point(), strip);
            var optionsPosition = options.TranslatePoint(new Point(), strip);
            Assert.That(optionsPosition.Y, Is.EqualTo(consolePosition.Y).Within(0.5),
                "collapsed Options joins the Console on the same row at a compact dock width");
            Assert.That(optionsPosition.X, Is.GreaterThan(consolePosition.X));

            // Exercise the compact scroll limit independently of translated caption widths.
            host.Width = 480;
            host.UpdateLayout();
            Chevron(options).IsChecked = true;
            host.UpdateLayout();
            Assert.That(PlannerViewGlue.GetIsCompactDock(options), Is.True);
            Assert.That(settings.Groups.ATLAS_OPTIONS, Is.True, "an explicit expansion works in the compact dock");
            var compactAtlas = Only<LunarAtlasView>(root);
            Assert.That(compactAtlas.SliderBox.Visibility, Is.EqualTo(Visibility.Collapsed));
            compactAtlas.LabelsSection.IsChecked = true;
            compactAtlas.LabelsSection.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            host.UpdateLayout();
            Assert.That(((ScrollViewer)options.Content).ScrollableHeight, Is.GreaterThan(0));
        }

        private void CheckPlannerGroupWrapping(FrameworkElement root, PluginSettings settings) {
            var strip = (WrapPanel)root.FindName("HeaderGroups");
            var groups = strip.Children.OfType<ControlGroup>().Where(g => g.IsVisible).ToList();
            Assert.That(groups.Select(g => g.Header), Is.EqualTo(new[] {
                "DATE", "ZOOM", "TIME SCRUB", "DISPLAY PALETTE", "OVERLAYS", "CHART ELEMENTS",
            }));
            string[] sharedKeys = { "DATE", "ZOOM", "TIME", "PALETTE" };
            foreach (string key in sharedKeys)
                settings.Groups[key] = false;
            host.UpdateLayout();

            double[] widths = groups.Select(g => g.DesiredSize.Width).ToArray();
            double modeWidth = ((UIElement)root.FindName("ViewMode")).DesiredSize.Width;
            Point Position(ControlGroup group) => group.TranslatePoint(new Point(), strip);

            for (int firstRowCount = groups.Count; firstRowCount >= groups.Count - 2; firstRowCount--) {
                strip.Width = modeWidth + widths.Take(firstRowCount).Sum() + 4;
                host.UpdateLayout();
                var firstRow = groups.Where(g => Math.Abs(Position(g).Y - Position(groups[0]).Y) < 0.5).ToList();
                Assert.That(firstRow, Is.EqualTo(groups.Take(firstRowCount)), "only the groups at the right wrap");
                Assert.That(firstRow.Select(g => Position(g).X), Is.Ordered.Ascending);
            }

            strip.Width = modeWidth + widths.Sum() + 4;
            Chevron(groups[0]).IsChecked = true;
            host.UpdateLayout();
            Assert.That(Position(groups[^1]).Y, Is.GreaterThan(Position(groups[0]).Y),
                "opening a group pushes the rightmost group to the next line");
            foreach (string key in sharedKeys)
                settings.Groups[key] = true;
            strip.ClearValue(FrameworkElement.WidthProperty);
        }

        private static void ChooseViewMode(FrameworkElement root, string mode) {
            var selector = (StackPanel)root.FindName("ViewMode");
            var modes = selector.Children.OfType<Button>().ToArray();
            var choice = modes.Single(button => Equals(button.Content, mode));
            var invoker = (IInvokeProvider)new ButtonAutomationPeer(choice).GetPattern(PatternInterface.Invoke);
            invoker.Invoke();
            root.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.That(modes.Single(Selector.GetIsSelected), Is.SameAs(choice));
        }

        private static void SelectDisplayMode(LunarAtlasView atlas, string mode) {
            var button = atlas.DisplayMode;
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu = button.ContextMenu;
            AssertMenuTooltips(menu);
            var options = menu.Items.OfType<MenuItem>().ToList();
            // Keep the benchmark mode identifiers independent of the visible menu labels.
            string[] labels = { "View from Earth · Atlas", "View from Earth · Photo", "Globe view · Atlas", "Globe view · Photo" };
            Assert.That(options.Select(item => item.Header), Is.EqualTo(labels));
            mode = labels[Array.IndexOf(new[] { "Atlas", "Photo", "Globe view", "Globe photo" }, mode)];
            options.Single(item => Equals(item.Header, mode)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;

            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            menu = button.ContextMenu;
            Assert.That(menu.Items.OfType<MenuItem>().Single(item => item.IsChecked).Header, Is.EqualTo(mode));
            menu.IsOpen = false;
        }

        /// <summary>
        /// The owner's rule for the map and cache menus: a tooltip names the row, the confirm dialog
        /// carries the size, free space and usage. Long tooltips hid the one line that mattered.
        /// </summary>
        private static void AssertBriefTooltips(ItemsControl menu, int limit = 110) {
            foreach (var item in menu.Items.OfType<MenuItem>()) {
                var text = ((System.Windows.Controls.TextBlock)item.ToolTip)?.Text;
                Assert.That(text.Length, Is.LessThan(limit),
                    $"{item.Header}: the tooltip names the row, the dialog carries the detail");
            }
        }

        private static void AssertMenuTooltips(ItemsControl menu) {
            foreach (var item in menu.Items.OfType<MenuItem>()) {
                Assert.That((item.ToolTip as TextBlock)?.Text ?? item.ToolTip as string,
                    Is.Not.Null.And.Not.Empty, item.Header.ToString());
                Assert.That(ToolTipService.GetShowOnDisabled(item), Is.True, item.Header.ToString());
                AssertMenuTooltips(item);
            }
        }

        /// <summary>The cluster with this caption, as the template built it.</summary>
        private static ControlGroup Group(DependencyObject root, string caption) =>
            Visual<ControlGroup>(root).Single(g => (string)g.Header == caption);

        private void OpenGroups(FrameworkElement root, params string[] captions) {
            // Pin the presentation for geometry checks without writing the profile or depending on the display.
            host.UpdateLayout();
            foreach (string caption in captions) {
                var group = Group(root, caption);
                BindingOperations.ClearBinding(group, ControlGroup.IsExpandedProperty);
                group.IsExpanded = true;
                host.UpdateLayout();
            }
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            host.UpdateLayout();
        }

        /// <summary>The readout box from this cluster's own template.</summary>
        private static Border StatusBox(ControlGroup cluster) =>
            (Border)cluster.Template.FindName("PART_StatusBox", cluster);

        /// <summary>
        /// The chevron a cluster's own template draws next to the caption. Found by its glyph
        /// rather than by name: template parts of a Control are reached with GetTemplateChild,
        /// which is private, and FindName on the control does not see them. The date picker in
        /// the DATE group has its own toggle button, but that one carries a path icon, not ▾.
        /// </summary>
        private static System.Windows.Controls.Primitives.ToggleButton Chevron(ControlGroup cluster) =>
            Visual<System.Windows.Controls.Primitives.ToggleButton>(cluster)
                .FirstOrDefault(t => Visual<TextBlock>(t).Any(x => x.Text == "\u25be"));

        /// <summary>
        /// Every piece of text the panel shows, labels and text boxes alike: the cluster
        /// readouts are read-only boxes now so they can be selected, and an assertion about a
        /// readout should not care which of the two carries it.
        /// </summary>
        private static List<string> PanelTexts(DependencyObject root) =>
            Visual<TextBlock>(root).Select(t => t.Text).Concat(Visual<TextBox>(root).Select(t => t.Text)).ToList();

        /// <summary>The Border a palette button is wrapped in: the active-scheme outline.</summary>
        private static Border OutlineOf(Button button) => button.Parent as Border;

        /// <summary>
        /// Whether that outline is drawn. The untouched case is the style's own transparent brush;
        /// a theme brush is the active case, and a null brush - a theme key this host never defined
        /// - counts as drawn too, because what is being checked is that the trigger replaced
        /// "transparent", not that a colour happens to exist to be seen.
        /// </summary>
        private static bool Outlined(Border outline) =>
            outline != null
            && !(outline.BorderBrush is SolidColorBrush paint && paint.Color == Colors.Transparent);

        /// <summary>The path a TextBlock's Text is bound to, or empty when it is a literal.</summary>
        private static string TextSource(TextBlock text) =>
            text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding?.Path?.Path ?? string.Empty;

        /// <summary>Load the real dockable template, bind it, host it, and lay it out.</summary>
        private FrameworkElement Panel(PlannerDockableVM panel) {
            var dictionary = new Zakfo.Unphased.Features.planner.Resources();
            var key = typeof(PlannerDockableVM).FullName + "_Dockable";
            var root = (FrameworkElement)((DataTemplate)dictionary[key]).LoadContent();
            root.DataContext = panel;
            host.Content = root;
            host.UpdateLayout();
            return root;
        }

        private static T Only<T>(DependencyObject root) where T : DependencyObject {
            var found = Visual<T>(root).ToList();
            Assert.That(found, Has.Count.EqualTo(1), $"the panel must contain exactly one {typeof(T).Name}");
            return found[0];
        }

        private static IEnumerable<T> Visual<T>(DependencyObject root) where T : DependencyObject {
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++) {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) yield return match;
                foreach (var deeper in Visual<T>(child)) yield return deeper;
            }
        }

        /// <summary>A profile with no astrometry settings, so the panel has no site to compute for.</summary>
        [Test]
        public void DisplayPreferencesReformatWithoutChangingObservation() {
            PluginSettings.Shared?.Dispose();
            var profiles = ProfilesWithNoSite();
            var panel = new PlannerDockableVM(profiles, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            var planner = panel.Planner;
            planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            planner.SelectedDate = PlannerFixture.Local(2026, 11, 25, 0, 0);
            var root = Panel(panel);
            planner.SetScrub(300);
            var row = planner.SelectedNight;
            var utc = planner.ScrubUtcTime;
            var draft = Visual<AtlasTimeBox>((Border)root.FindName("PlannerUtcField")).Single();
            draft.SetCurrentValue(TextBox.TextProperty, "13:4");
            var instant = panel.AtlasInstant;
            Assert.That(settings.DisplayPreview, Is.EqualTo("2026-12-31   ·   Local: 22:53 (UTC+01:00)   ·   UTC: 21:53"));
            settings.DateOrder = 1;
            settings.ClockStyle = 1;
            settings.ClockLayout = 1;
            Assert.That(settings.DisplayPreview, Is.EqualTo("31/12/2026   ·   10:53 PM Local (UTC+01:00)   ·   09:53 PM UTC"));
            Assert.That(planner.SelectedNight, Is.SameAs(row));
            Assert.That(planner.ScrubUtcTime, Is.EqualTo(utc));
            Assert.That(draft.Text, Is.EqualTo("13:4"));
            Assert.That(planner.ScrubUtcClock, Does.EndWith(" UTC"));
            Assert.That(panel.AtlasInstant, Is.EqualTo(instant));
            Assert.That(panel.AtlasTimeLabel, Does.EndWith(" UTC"));
            Assert.That(panel.OrreryTimeLabel, Does.EndWith(" UTC"));
            Assert.That(row.SunsetChip, Does.EndWith(" PM"));
            Assert.That(Group(root, "DATE").Status, Does.Contain("/11/2026"));
            Assert.That(planner.ScrubLocalClock, Does.Contain(" PM Local (UTC"));
            using var reopened = new PluginSettings(profiles);
            Assert.That(reopened.Display, Is.EqualTo(settings.Display));
            using var other = new PluginSettings(ProfilesWithNoSite());
            Assert.That(other.Display, Is.EqualTo(new Zakfo.Unphased.Core.DisplayFormat()));
            settings.ResetDisplayCommand.Execute(null);
            Assert.That(settings.Display, Is.EqualTo(other.Display));
        }

        private static IProfileService ProfilesWithNoSite() {
            var profiles = new Mock<IProfileService>();
            var profile = new Mock<IProfile>();
            profile.SetupGet(p => p.PluginSettings).Returns(new NINA.Profile.PluginSettings());
            profile.SetupGet(p => p.AstrometrySettings).Returns((IAstrometrySettings)null);
            profiles.SetupGet(p => p.ActiveProfile).Returns(profile.Object);
            return profiles.Object;
        }
    }
}
