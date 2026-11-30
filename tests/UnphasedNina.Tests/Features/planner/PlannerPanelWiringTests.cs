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
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
    public class PlannerPanelWiringTests {
        private Window host;

        [SetUp]
        public void SetUp() {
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
            host.Width = 260;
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
            var switchToAtlas = Visual<RadioButton>(root).Single(b => Equals(b.Content, "Lunar Atlas"));
            switchToAtlas.Command.Execute(null);
            host.UpdateLayout();
            WaitForAtlas(() => atlas.Status.Text.Contains("observer location"), atlas);
            Assert.Multiple(() => {
                Assert.That(switchToAtlas.IsChecked, Is.True);
                Assert.That(panel.AtlasInstant, Is.EqualTo(instant));
                Assert.That(picker.SelectedDate, Is.EqualTo(instant.UtcDateTime.Date));
                Assert.That(ContentOf(now), Is.EqualTo("Now"));
                Assert.That(atlas.IsVisible, Is.True);
                Assert.That(chart.IsVisible, Is.False);
                Assert.That(PlannerViewGlue.GetKeyboardScope((DependencyObject)root.FindName("PlannerView")), Is.False);
                Assert.That(Visual<ControlGroup>(root).All(group => group.ActualWidth <= atlas.Viewport.ActualWidth + 12), Is.True);
                Assert.That(atlas.Status.Text, Does.Contain("observer location"));
                Assert.That(atlas.Viewport.ActualHeight, Is.GreaterThan(85),
                    "the shared header, whose standard-sized download and overlay controls wrap " +
                    "to their own lines at this width, still leaves room to use the disk; the " +
                    "colour seat has left the toolbar and is hidden here, which is what lifted " +
                    "this floor from 73.6 back above 85 (measured 91.6: five 34 DIP rows and " +
                    "hidden frames leave 2 DIP less than the old 93.6)");
                Assert.That(atlas.Viewport.ActualWidth, Is.LessThan(260));
            });

            picker.SetCurrentValue(DatePicker.SelectedDateProperty, new DateTime(2026, 1, 26));
            Assert.That(panel.AtlasInstant.TimeOfDay, Is.EqualTo(instant.ToUniversalTime().TimeOfDay));
            var timeInput = Only<AtlasTimeBox>(root);
            timeInput.SetCurrentValue(TextBox.TextProperty, "06:00:00");
            timeInput.GetBindingExpression(TextBox.TextProperty).UpdateSource();
            Assert.That(panel.AtlasInstant, Is.EqualTo(new DateTimeOffset(2026, 1, 26, 6, 0, 0, TimeSpan.Zero)));
            panel.ScrubForwardCommand.Execute(null);
            Assert.That(Group(root, "TIME SCRUB").Status, Is.EqualTo("07:00 UTC"));
            var beforeNow = DateTimeOffset.UtcNow;
            now.Command.Execute(null);
            Assert.That(panel.AtlasInstant, Is.InRange(beforeNow, DateTimeOffset.UtcNow));
            panel.ShowPlannerCommand.Execute(null);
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
            atlas.Presentation.SelectedIndex = 1;
            panel.AtlasInstant = instant.AddDays(12);
            panel.AtlasInstant = instant;
            WaitForAtlas(() => atlas.Surface.Source != null, atlas);
            var first = (BitmapSource)atlas.Surface.Source;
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
            Assert.That(atlas.ShadowLevel.Value, Is.EqualTo(.6));
            // Every toolbar slider shares one framed box, and the shadow slider reads out its
            // strength: the percent, with Off at one end and Full at the other.
            Assert.That(Visual<Slider>(atlas.SliderBox).Select(s => s.Name),
                Is.EquivalentTo(new[] { "FeatureDetail", "ShadowLevel", "ImageContrast" }),
                "the detail, shadow and contrast sliders all live inside the slider box, not loose in the toolbar");
            Assert.That(atlas.SliderBox.BorderThickness, Is.EqualTo(new System.Windows.Thickness(2)),
                "the box wears the same 2 DIP frame as the header control groups");
            Assert.That(atlas.ShadowLevelValue.Text, Is.EqualTo("60%"));
            Assert.That(atlas.SlopeSurface.Opacity, Is.EqualTo(.6));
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
            Assert.That(atlas.SlopeDetail.Source, Is.Not.Null);
            Assert.That(((BitmapSource)atlas.Detail.Source).PixelWidth, Is.LessThan((int)atlas.Viewport.ActualWidth + 2));
            WaitForAtlas(() => atlas.Map.ShadowDetail.HasValue, atlas);
            var shadowDetail = atlas.Map.ShadowDetail.Value;
            Assert.That(shadowDetail.Mask.PixelWidth * shadowDetail.Mask.PixelHeight,
                Is.LessThanOrEqualTo(AtlasRenderCoordinator.BalancedShadowPixels));
            atlas.FullShadowResolution.IsChecked = true;
            WaitForAtlas(() => atlas.Map.ShadowDetail is { } full && full.Mask != shadowDetail.Mask, atlas);
            Assert.That(atlas.Map.ShadowDetail.Value.Mask.PixelWidth, Is.EqualTo(((BitmapSource)atlas.Detail.Source).PixelWidth));
            Assert.That(atlas.Map.ShadowDetail.Value.Mask.PixelHeight, Is.EqualTo(((BitmapSource)atlas.Detail.Source).PixelHeight));
            Assert.That(atlas.Surface.Source, Is.SameAs(first), "refining shadows does not rebuild the Photo preview");
            var zoom = Group(root, "ZOOM");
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

            panel.AtlasInstant = instant.AddDays(12);
            var previous = atlas.Surface.Source;
            WaitForAtlas(() => atlas.Surface.Source != null && atlas.Surface.Source != previous, atlas);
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
        public void DetailDialogCarriesCopyableLinkAndConfirmButtons() {
            var window = LunarAtlasDetailDialog.Build("Optional NASA elevation detail",
                "Downloads NASA's elevation map once.", LunarAtlasAssets.ElevationOptions[0].Url, "Download ~33 MB");
            var body = (System.Windows.Controls.StackPanel)window.Content;
            var link = (System.Windows.Controls.TextBox)body.Children[2];
            Assert.That(link.IsReadOnly, Is.True, "the source link is selectable text, not a bare label");
            Assert.That(link.Text, Is.EqualTo(LunarAtlasAssets.ElevationOptions[0].Url));
            var buttons = (System.Windows.Controls.StackPanel)body.Children[4];
            var primary = (System.Windows.Controls.Button)buttons.Children[0];
            var cancel = (System.Windows.Controls.Button)buttons.Children[1];
            Assert.That(primary.Content, Is.EqualTo("Download ~33 MB"));
            Assert.That(primary.IsDefault, Is.True);
            Assert.That(cancel.IsCancel, Is.True);
        }

        private static void WaitForAtlas(Func<bool> condition, LunarAtlasView atlas) {
            var timer = Stopwatch.StartNew();
            while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(8)) {
                atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Thread.Sleep(10);
            }
            Assert.That(condition(), Is.True, atlas.Status.Text);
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
            panel.AtlasInstant = new DateTimeOffset(2026, 1, 31, 18, 0, 0, TimeSpan.Zero);
            WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0, atlas);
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
            var console = Group(root, "LUNAR CONSOLE");
            Assert.That(console.IsVisible, Is.True, "the console opens with the atlas tab");
            // Every console string is a read-only text box so it can be selected and copied,
            // including the captions and the four RA/Dec/Alt/Az labels.
            Assert.That(Visual<TextBox>(console).Select(t => t.Text),
                Is.SupersetOf(new[] { "COORDS", "TARGET", "PHASE", "RA", "Dec", "Alt", "Az" }),
                "three captioned sub-boxes: the Moon's place, the click-selected target, and the cycle");
            var toggles = Visual<CheckBox>(console).ToList();
            Assert.That(toggles.Select(AutomationProperties.GetName), Is.SupersetOf(new[] {
                "Lunar grid", "Names and outlines on the shaded side", "Invert colour on the night side",
                "Landing and impact sites" }),
                "the grid, two night-side toggles and the landings layer all ride the console's status row, beside the cursor box");
            Assert.That(toggles.Single(c => AutomationProperties.GetName(c) == "Invert colour on the night side").IsChecked,
                Is.True, "invert night starts on, straight from the settings");
            Assert.That(toggles.Single(c => AutomationProperties.GetName(c) == "Landing and impact sites").IsChecked,
                Is.True, "the human footprint layer starts on too");
            Assert.That(Visual<Button>(console).Single(b => AutomationProperties.GetName(b) == "Copy console text"),
                Is.Not.Null, "one button copies the whole console, since each box only selects its own words");
            Assert.That(Visual<CheckBox>(atlas), Is.EqualTo(new[] { atlas.FullShadowResolution }));
            Assert.That(atlas.FullShadowResolution.IsChecked, Is.False);

            // The alignment complaint from the screenshot: the console's taller readout boxes
            // stretched the header row and left the other groups' status boxes floating above
            // their frames. Now every box rests on its own frame's bottom border, so the six
            // boxes share one bottom line however tall the controls above them are.
            var headerGroups = Visual<ControlGroup>(root).Where(g => g.IsVisible).ToList();
            Assert.That(headerGroups, Has.Count.EqualTo(6), "four planner clusters, the colour seat and the console");
            var consoleStatus = StatusBox(console);
            Assert.Multiple(() => {
                // The invariant the screenshot asked for: each box hangs from its OWN frame's
                // bottom border - the gap from the box's bottom edge to the group's bottom edge
                // is exactly the frame's 2 DIP line plus 2 DIP of padding, in every group,
                // whatever row the WrapPanel parked it on and whatever the controls above it weigh.
                Assert.That(headerGroups.Select(g => {
                    var box = StatusBox(g);
                    return Math.Round(g.TranslatePoint(new Point(0, g.ActualHeight), root).Y
                                    - box.TranslatePoint(new Point(0, box.ActualHeight), root).Y, 1);
                }).Distinct().ToList(),
                    Is.EquivalentTo(new[] { 4.0 }),
                    "all six readout boxes rest on the bottom border of their own frames");
                // The cursor box is static: measured once, the widest string the coordinate
                // format can ever print - "90.00°N 180.00°W", 96 DIP at the box's 12-point font -
                // plus the box's own padding and outline and a 5 DIP buffer. The box neither
                // stretches across the group nor jitters as the pointer crosses the disc.
                Assert.That(consoleStatus.ActualWidth, Is.EqualTo(115.0),
                    "static cursor box: 96 DIP widest string + 14 of padding and outline + 5 buffer");
                // The accessory panel is the one panel the group's template hosts, not the
                // plumbing inside the N.I.N.A. toggle templates.
                var toggleRow = Visual<StackPanel>(console).Single(p => p.Orientation == Orientation.Horizontal
                    && System.Windows.Media.VisualTreeHelper.GetParent(p) is ContentPresenter);
                var boxOrigin = consoleStatus.TranslatePoint(new Point(0, 0), root);
                Assert.That(Math.Abs(toggleRow.TranslatePoint(new Point(0, toggleRow.ActualHeight), root).Y
                                  - (boxOrigin.Y + consoleStatus.ActualHeight)),
                    Is.LessThanOrEqualTo(0.5),
                    "the toggles share the status row: they sit as low as the cursor box");
                Assert.That(toggleRow.TranslatePoint(new Point(0, 0), root).X
                            - (boxOrigin.X + consoleStatus.ActualWidth),
                    Is.GreaterThanOrEqualTo(5.0),
                    "at least a 5 DIP gap between the cursor box border and the first toggle label");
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
                    Is.EqualTo(Visual<TextBox>(StatusBox(Group(root, "DATE"))).Single().Foreground),
                    "and the cursor text wears the same status red as every other group");
                Assert.That(Visual<TextBox>(consoleStatus).Single().Focusable, Is.True,
                    "the cursor readout can be clicked into and copied like the console figures");
            });
            Assert.That(atlas.DownloadElevation.Visibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(atlas.DownloadColor.Visibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(atlas.OverlayDetailValue.Text, Is.EqualTo("30%"),
                "the detail slider now opens at 30 %, three steps up from Off");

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
            atlas.FeatureDetail.Value = 0;
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            Assert.That(atlas.OverlayDetailValue.Text, Is.EqualTo("Off"));
            target.Render(atlas.Viewport);
            Assert.That(atlas.Map.Select(location), Is.Null, "the left stop hides even Copernicus");
            atlas.FeatureDetail.Value = 1;
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            Assert.That(atlas.OverlayDetailValue.Text, Is.EqualTo("All"));
            target.Render(atlas.Viewport);
            Assert.That(atlas.Map.Select(location)?.Name, Is.EqualTo("Copernicus"), "the right stop keeps major features");

            atlas.Presentation.SelectedIndex = 1;
            WaitForAtlas(() => atlas.Surface.Source != null, atlas);
            Assert.That(atlas.DownloadElevation.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(atlas.DownloadColor.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(atlas.DownloadElevation.Content, Is.EqualTo("Elevation map ▾"));
            Assert.That(atlas.DownloadColor.Content, Is.EqualTo("Base photo ▾"));
            atlas.DownloadElevation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(atlas.DownloadElevation.ContextMenu.Items.OfType<MenuItem>()
                .Select(item => item.Header.ToString()), Has.Some.Contains("506.3 MiB"));
            atlas.DownloadElevation.ContextMenu.IsOpen = false;
            atlas.DownloadColor.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var photoChoices = atlas.DownloadColor.ContextMenu.Items.OfType<MenuItem>().Select(item => item.Header.ToString());
            Assert.That(photoChoices, Has.Some.Contains("178.3 MiB"));
            Assert.That(photoChoices, Has.Some.Contains("494.1 MiB"));
            Assert.That(photoChoices, Has.Some.Contains("2.4 GiB"));
            atlas.DownloadColor.ContextMenu.IsOpen = false;
            // The photo presentation brings the Contrast slider into the toolbar, which re-fits
            // the disc a few pixels differently - so the click point is recomputed against the
            // geometry the photo frame is actually showing, not the vector frame's cached pixels.
            var photoPoint = new Point(atlas.DiskPosition.X + atlas.Disk.Width / 2 * (1 + point.X),
                atlas.DiskPosition.Y + atlas.Disk.Width / 2 * (1 + point.Y));
            target.Render(atlas.Viewport);
            Assert.That(atlas.Map.Select(photoPoint)?.Name, Is.EqualTo("Copernicus"),
                "photo mode keeps the same named feature under the same selenographic point");

            atlas.Presentation.SelectedIndex = 0;
            atlas.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            Assert.That(atlas.DownloadElevation.Visibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(atlas.DownloadColor.Visibility, Is.EqualTo(Visibility.Collapsed));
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
            atlas.Presentation.SelectedIndex = 1;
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

            atlas.Presentation.SelectedIndex = 0;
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
            // The stock DatePicker brings its own popup button in its template, and that one is
            // N.I.N.A.'s business, not this panel's - so it is excluded before anything is
            // counted or measured.
            var buttons = Visual<ControlGroup>(root).SelectMany(Visual<Button>)
                .Except(Visual<Button>(Only<DatePicker>(root)))
                .ToList();

            // Two night arrows, Tonight, three scrub buttons, three zoom buttons (`-`, `Fix`,
            // `+`), three palettes.
            Assert.That(buttons, Has.Count.EqualTo(12));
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
            var modifiers = new[] { "\u2039", "\u203A", "-", "+", "< hr", "hr >" };
            var central = new[] { "Tonight", "Fit", "off" };
            var trio = new[] { "Default", "Night", "Enhanced" };
            Assert.Multiple(() => {
                Assert.That(buttons.Count(b => modifiers.Contains(ContentOf(b))), Is.EqualTo(6),
                    "both night arrows, both zoom symbols, and both hour buttons are the modifier class");
                Assert.That(buttons.Count(b => central.Contains(ContentOf(b))), Is.EqualTo(3),
                    "and Tonight, Fit and the scrub on/off button are the central control of their cluster");
                Assert.That(buttons.Count(b => trio.Contains(ContentOf(b))), Is.EqualTo(3));
                var modifierButtons = buttons.Where(b => modifiers.Contains(ContentOf(b))).ToList();
                var modifierWidth = modifierButtons.First().ActualWidth;
                Assert.That(modifierButtons.Select(b => Math.Round(b.ActualWidth, 2)).Distinct().ToList(),
                    Has.Count.EqualTo(1), "the modifier class renders one shared width in every cluster it appears in");
                var hourLabel = Visual<TextBlock>(modifierButtons.Single(b => ContentOf(b) == "< hr"))
                    .Single(t => t.Text == "< hr");
                Assert.That(LabelWidth(hourLabel) + 10.0, Is.LessThanOrEqualTo(modifierWidth + 0.5),
                    "the width reference, `< hr`, carries the 5 DIP minimum of side room");
                Assert.That(LabelWidth(hourLabel) + 14.0, Is.GreaterThanOrEqualTo(modifierWidth + 0.5),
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
            var minus = buttons.Single(b => ContentOf(b) == "-");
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
            // The atlas colour seat lives in the same strip but is collapsed while this tab is
            // showing, so the planner grammar below counts the clusters this tab actually draws.
            var clusters = Visual<ControlGroup>(root).Where(g => g.IsVisible).ToList();
            Assert.That(clusters, Has.Count.EqualTo(4), "one visible cluster per thing the planner header can change");
            var existingRed = Visual<TextBlock>(root)
                .Single(t => TextSource(t) == "Planner.StatusText").Foreground;

            Assert.Multiple(() => {
                Assert.That(clusters.Select(g => (string)g.Header),
                    Is.EquivalentTo(new[] { "DATE", "ZOOM", "TIME SCRUB", "DISPLAY PALETTE" }),
                    "and each is captioned, so the arrows say what they step through");
                Assert.That(clusters.Select(StatusBox).Select(b => b.ActualHeight).Distinct(),
                    Is.EquivalentTo(new[] { 26.0 }), "every readout box is the same 26 DIP tall");
                Assert.That(clusters.Select(StatusBox).Select(b => b.BorderThickness.Left).Distinct(),
                    Is.EquivalentTo(new[] { 1.0 }), "with the same thin outline, on all four");
                Assert.That(clusters.Select(StatusBox).SelectMany(b => Visual<TextBox>(b))
                        .Select(t => t.Foreground).Distinct(),
                    Is.EquivalentTo(new[] { existingRed }),
                    "and their text is the colour of the panel's existing status line, which is the red "
                    + "the brief asks for - not a colour this plugin invented");
                Assert.That(clusters.Select(StatusBox).SelectMany(b => Visual<TextBox>(b))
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
                Assert.That(clusters.Select(c => Math.Round(StatusBox(c).TranslatePoint(
                            new System.Windows.Point(0, 0), c).Y)).Distinct().ToList(),
                    Has.Count.EqualTo(1),
                    "and every readout box starts at the same height inside its frame: each rests on "
                    + "its frame's bottom border, and these frames are the same height, so the boxes are level");
            });
            // The pairing itself, on the resolved text rather than a binding path: a readout that
            // belongs to the wrong cluster would look perfectly laid out.
            Assert.Multiple(() => {
                Assert.That(Group(root, "ZOOM").Status, Is.EqualTo("3 nights"),
                    "the zoom box answers the zoom buttons");
                Assert.That(Group(root, "DATE").Status, Is.EqualTo(panel.Planner.SelectedDateLabel),
                    "the date box answers the calendar and the arrows");
                Assert.That(Group(root, "TIME SCRUB").Status, Is.EqualTo(panel.Planner.ScrubLabel),
                    "the scrub box answers the hour buttons");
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
                Assert.That(strip.Children, Has.Count.EqualTo(6),
                    "the clusters wrap as whole clusters - the four planner ones plus the atlas "
                    + "colour seat and the LUNAR CONSOLE, which only open on the Lunar Atlas tab");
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
                Assert.That(((Grid)root.FindName("PlannerView")).RowDefinitions, Has.Count.EqualTo(3),
                    "clusters, figures, chart - the header is one band now, not three rows of loose controls");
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
        /// header: open while the Lunar Atlas tab is active and the header is wide enough to
        /// seat them on the palette's line, closed otherwise - so a narrow dock never lets
        /// them take a whole header row away from the disc. The 620 DIP host is one where the
        /// wrapped rows end with palette and seat sharing a line; the old 470 host now wraps
        /// the palette off that line and the gate would strand the seat alone on its own.
        /// </summary>
        [Test]
        public void TheAtlasColourSeatOpensBesideThePaletteOnlyWhenThereIsRoom() {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            host.Width = 620;
            var root = Panel(panel);
            var seat = Group(root, "ATLAS COLOURS");
            Assert.That(seat.IsVisible, Is.False, "the seat belongs to the atlas tab, not the planner tab");

            Visual<RadioButton>(root).Single(b => Equals(b.Content, "Lunar Atlas")).Command.Execute(null);
            host.UpdateLayout();
            var palette = Group(root, "DISPLAY PALETTE");
            var pickers = Visual<Button>(seat).ToList();
            var seatTop = seat.TranslatePoint(new System.Windows.Point(0, 0), root).Y;
            var paletteTop = palette.TranslatePoint(new System.Windows.Point(0, 0), root).Y;
            Assert.Multiple(() => {
                Assert.That(seat.IsVisible, Is.True, "a 620 DIP panel has room for the palette and the seat on one line");
                Assert.That(seatTop, Is.EqualTo(paletteTop).Within(1.0), "the seat shares the palette row instead of starting its own");
                Assert.That(pickers, Has.Count.EqualTo(2), "one solid rectangle per colour, each labelled in the cluster");
                Assert.That(pickers.Select(b => b.Command),
                    Is.EquivalentTo(new[] { settings.PickAtlasOverlayColorCommand, settings.PickAtlasGridColorCommand }),
                    "each rectangle opens its own colour dialog");
                Assert.That(pickers.Select(b => ((FrameworkElement)b.Content).ActualHeight).Distinct(),
                    Is.EquivalentTo(new[] { 12.0 }), "the same 44x12 rectangle the options page pickers use");
                Assert.That(seat.Status, Is.EqualTo(settings.AtlasColoursReadout),
                    "and the readout box under the rectangles repeats both current colours, like every other header cluster");
            });

            host.Width = 260;
            host.UpdateLayout();
            Assert.That(seat.IsVisible, Is.False,
                "at this width there is no seat left beside the clamped palette, and the pickers "
                + "hide rather than costing the disc a whole header row");
        }

        /// <summary>
        /// Every group is collapsible (turn 55). Closing one takes its control row away and
        /// keeps the frame, caption and status readout, so the header still tells you what it
        /// knows while closed. The chevron writes back through the persisted per-group state,
        /// and a state written on the settings side reopens the group - the path the first
        /// start-up screen-size default travels. The two planner blocks close the same way.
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
            foreach (string key in new[] { "DATE", "ZOOM", "TIME", "PALETTE", "COLOURS", "CONSOLE", "OVERLAYS", "CHART" })
                settings.Groups[key] = true;
            var root = Panel(panel);
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);

            // The four clusters the planner tab always shows. ATLAS COLOURS and LUNAR CONSOLE
            // come later, with the atlas tab: while hidden they are never measured, so their
            // templates - chevrons included - do not exist yet.
            var clusters = new[] { "DATE", "ZOOM", "TIME SCRUB", "DISPLAY PALETTE" }
                .Select(caption => Group(root, caption)).ToList();
            foreach (var cluster in clusters) {
                var chevron = Chevron(cluster);
                Assert.That(chevron, Is.Not.Null, $"{(string)cluster.Header} carries a chevron in its caption row");
                Assert.That(chevron.IsChecked, Is.True, "pinned open, so the chevron sits checked");
            }

            var date = Group(root, "DATE");
            var dateBody = Visual<ContentPresenter>(date).First();
            Assert.That(dateBody.Visibility, Is.EqualTo(Visibility.Visible), "open first");
            var dateStatus = StatusBox(date);
            Assert.That(dateStatus.IsVisible, Is.True);

            Chevron(date).IsChecked = false;
            host.UpdateLayout();
            Assert.Multiple(() => {
                Assert.That(date.IsExpanded, Is.False, "the chevron wrote through the template binding to the group");
                Assert.That(dateBody.Visibility, Is.EqualTo(Visibility.Collapsed), "the control row stepped out");
                Assert.That(dateStatus.IsVisible, Is.True, "the readout stays: a closed DATE still says how many nights");
                Assert.That(settings.Groups["DATE"], Is.False, "and the choice landed in the persisted state");
            });

            // The remaining planner clusters, and both planner blocks.
            foreach (var cluster in clusters.Where(c => c != date)) {
                Chevron(cluster).IsChecked = false;
            }
            var overlays = (System.Windows.Controls.Primitives.ToggleButton)root.FindName("OverlaysCollapse");
            var overlayBody = (StackPanel)root.FindName("OverlaysBody");
            var planetList = (Expander)root.FindName("PlanetOverlays");
            Assert.That(planetList.IsVisible, Is.True, "the Overlays list is showing while the block is open");
            overlays.IsChecked = false;
            var chart = (System.Windows.Controls.Primitives.ToggleButton)root.FindName("ChartElementsCollapse");
            var chartBody = (StackPanel)root.FindName("ChartElementsBody");
            chart.IsChecked = false;
            host.UpdateLayout();
            Assert.Multiple(() => {
                foreach (var cluster in clusters) {
                    Assert.That(Visual<ContentPresenter>(cluster).First().Visibility, Is.EqualTo(Visibility.Collapsed),
                        $"{(string)cluster.Header} closed to its caption and status row");
                    Assert.That(StatusBox(cluster).IsVisible, Is.True, $"{(string)cluster.Header} keeps its readout box");
                }
                Assert.That(overlayBody.Visibility, Is.EqualTo(Visibility.Collapsed), "the Overlays list stepped out");
                Assert.That(planetList.IsVisible, Is.False);
                Assert.That(Visual<TextBlock>(root).Any(t => t.Text == "Overlays" && t.IsVisible), Is.True,
                    "the block itself stays, name and all");
                Assert.That(chartBody.Visibility, Is.EqualTo(Visibility.Collapsed), "and the same for Chart elements");
                Assert.That(settings.Groups["OVERLAYS"], Is.False);
                Assert.That(settings.Groups["CHART"], Is.False);
            });

            // The other direction, the one a start-up default uses: state first, chrome follows.
            settings.Groups["DATE"] = true;
            host.UpdateLayout();
            Assert.Multiple(() => {
                Assert.That(date.IsExpanded, Is.True, "a group opened from the settings opens in the panel");
                Assert.That(dateBody.Visibility, Is.EqualTo(Visibility.Visible));
            });

            // The two clusters that only exist while the atlas tab is open.
            panel.ShowAtlasCommand.Execute(null);
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            var atlasClusters = new[] { "ATLAS COLOURS", "LUNAR CONSOLE" }
                .Select(caption => Group(root, caption)).ToList();
            foreach (var cluster in atlasClusters) {
                var chevron = Chevron(cluster);
                Assert.That(chevron, Is.Not.Null, $"{(string)cluster.Header} carries a chevron in its caption row");
                Assert.That(chevron.IsChecked, Is.True);
                chevron.IsChecked = false;
            }
            host.UpdateLayout();
            Assert.Multiple(() => {
                foreach (var cluster in atlasClusters) {
                    Assert.That(Visual<ContentPresenter>(cluster).First().Visibility, Is.EqualTo(Visibility.Collapsed),
                        $"{(string)cluster.Header} closed to its caption and status row");
                    Assert.That(StatusBox(cluster).IsVisible, Is.True, $"{(string)cluster.Header} keeps its readout box");
                }
                Assert.That(settings.Groups["COLOURS"], Is.False);
                Assert.That(settings.Groups["CONSOLE"], Is.False);
            });
        }

        /// <summary>The cluster with this caption, as the template built it.</summary>
        private static ControlGroup Group(DependencyObject root, string caption) =>
            Visual<ControlGroup>(root).Single(g => (string)g.Header == caption);

        /// <summary>
        /// The outlined readout box a cluster is built with. Found by its height because it comes
        /// from the cluster's own template, and it is the only box in a cluster at that height.
        /// </summary>
        private static Border StatusBox(ControlGroup cluster) =>
            Visual<Border>(cluster).Single(b => b.ActualHeight == 26.0);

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
