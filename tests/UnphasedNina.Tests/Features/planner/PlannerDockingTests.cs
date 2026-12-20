// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Moq;
using NINA.Core.Model;
using NINA.Core.Utility;
using NINA.Profile.Interfaces;
using NUnit.Framework;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner {
    public partial class PlannerPanelWiringTests {
        // The harness checks these observations against the same expectations as the browser.
        // Identify the controls by their visible groups and labels, independently of their commands.
        [Test]
        public void CapturePlannerControls() {
            var profiles = ProfilesWithNoSite();
            using var fixtureSettings = PluginSettings.For(profiles);
            var panel = new PlannerDockableVM(profiles,
                new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object,
                null, fixtureSettings, FixtureOverlayAltitude);
            var planner = panel.Planner;
            var morning = new DateTime(2026, 3, 29);
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
            var calculator = new NightCalculator(new Site(50.0755, 14.4378), zone);
            planner.ShowWindow(Enumerable.Range(0, 7).Select(day =>
                calculator.Compute(NightFrame.NoonForMorning(morning.AddDays(day), zone))).ToArray());
            planner.SetZoom(1);
            var root = Panel(panel);
            OpenGroups(root, "DATE", "ZOOM", "TIME SCRUB");
            var trace = new Dictionary<string, object>();
            var dock = (ControlGroupDock)root.FindName("PlannerView");
            var atlas = (LunarAtlasView)root.FindName("AtlasView");
            var options = (FrameworkElement)root.FindName("AtlasOptionsSlot");
            object[] ObserveToolGroups() => Visual<ControlGroup>(root).Where(group => group.IsVisible)
                .Select(group => {
                    var hostGroup = ReferenceEquals(group, atlas.Options) ? options : (FrameworkElement)group;
                    var id = ControlGroupDock.GetGroupKey(hostGroup) switch {
                        "CHART" => "chart-elements",
                        "ATLAS_OPTIONS" => "options",
                        { } key => key.ToLowerInvariant(),
                        _ => group.Header?.ToString()?.Trim().ToLowerInvariant() ?? "(unnamed)"
                    };
                    return new { id, docked = dock.IsRegisteredGroup(hostGroup) };
                }).ToArray();
            var groups = new Dictionary<string, object[]> { ["planner"] = ObserveToolGroups() };
            trace["surface.toolGroups"] = groups;

            void Settle() {
                host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                host.UpdateLayout();
            }
            Button Find(string group, string label) =>
                Visual<Button>(Group(root, group)).Single(b => b.IsVisible && ContentOf(b) == label);
            void Click(string group, string label) {
                var button = Find(group, label);
                Assert.That(button.IsEnabled, Is.True, $"{group} {label}");
                ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
                Settle();
            }

            var picker = Only<DatePicker>(Group(root, "DATE"));
            Assert.That(picker.IsVisible && picker.IsEnabled, Is.True);
            string Date() {
                Assert.That(picker.SelectedDate, Is.EqualTo(planner.SelectedDateForPicker));
                return planner.SelectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            picker.SetCurrentValue(DatePicker.SelectedDateProperty, morning);
            Settle();
            trace["date.pick"] = Date();
            Click("DATE", "+ day");
            trace["date.next"] = Date();
            Click("DATE", "− day");
            trace["date.previous"] = Date();

            trace["zoom.minimumDisabled"] = !Find("ZOOM", "−").IsEnabled && !Find("ZOOM", "Fit").IsEnabled;
            Click("ZOOM", "+");
            trace["zoom.increase"] = planner.ZoomNights;
            Click("ZOOM", "−");
            trace["zoom.decrease"] = planner.ZoomNights;
            for (int i = 1; i < 7; i++) Click("ZOOM", "+");
            trace["zoom.maximumDisabled"] = planner.ZoomNights == 7 && !Find("ZOOM", "+").IsEnabled;
            Click("ZOOM", "Fit");
            trace["zoom.reset"] = planner.ZoomNights;

            planner.SetScrub(420);
            Click("TIME SCRUB", "+ hr");
            trace["time.forward"] = planner.ScrubMinutes;
            Click("TIME SCRUB", "− hr");
            trace["time.back"] = planner.ScrubMinutes;

            DateTime Today() => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, panel.AtlasSettings.ObservatoryTimeZone).Date;
            var before = Today();
            Click("DATE", "Tonight");
            trace["date.tonight"] = picker.SelectedDate == planner.SelectedDateForPicker &&
                (picker.SelectedDate == before || picker.SelectedDate == Today());
            CheckPlannerTimeControls(panel, root, zone, calculator);
            var chartControls = ObserveChartElementControls(panel, root, Settle);
            trace["surface.chartControls"] = chartControls;
            OpenGroups(root, "DISPLAY PALETTE");
            var settings = panel.AtlasSettings;
            var originalColours = (settings.SunColor, settings.MoonColor, settings.HorizonColor);
            var palettes = new Dictionary<string, object>();
            try {
                settings.ResetColorsCommand.Execute(null);
                static string Hex(Brush brush) => ((SolidColorBrush)brush).Color.ToString()[3..].ToLowerInvariant();
                foreach (var caption in new[] { "Default", "Night", "Enhanced" }) {
                    Click("DISPLAY PALETTE", caption);
                    var id = panel.Planner.Scheme.ToString().ToLowerInvariant();
                    palettes.Add(id, new { label = caption, tintsControls = dock.Resources.Contains("BackgroundBrush"),
                        sun = "#" + Hex(settings.SunColorBrush), moon = "#" + Hex(settings.MoonColorBrush),
                        horizon = "#" + Hex(settings.HorizonColorBrush) });
                }
                settings.SunColor = "#dd9922";
                settings.MoonColor = "#eebbff";
                settings.HorizonColor = "#66ddaa";
                Assert.That(Hex(settings.SunColorBrush), Is.EqualTo("dd9922"));
                Assert.That(Hex(settings.MoonColorBrush), Is.EqualTo("eebbff"));
                Assert.That(Hex(settings.HorizonColorBrush), Is.EqualTo("66ddaa"));
                settings.ResetColorsCommand.Execute(null);
                Assert.That(new[] { settings.SunColor, settings.MoonColor, settings.HorizonColor },
                    Is.All.EqualTo(string.Empty));
                trace["surface.palettes"] = palettes;
            } finally {
                Click("DISPLAY PALETTE", "Default");
                (settings.SunColor, settings.MoonColor, settings.HorizonColor) = originalColours;
            }
            trace["surface.horizon"] = ObserveHorizon(profiles, panel, root, calculator, zone, morning, Settle);
            chartControls["horizon-reference"] = true;
            trace["surface.batchOne"] = ObserveBatchOne(panel, root, Settle);
            chartControls["find-occultation"] = true;
            planner.ShowWindow(Enumerable.Range(0, 7).Select(day =>
                calculator.Compute(NightFrame.NoonForMorning(morning.AddDays(day), zone))).ToArray());
            CaptureMidnight(panel, root, zone, calculator, trace);
            OpenGroups(root, "Display Palette");
            Settle();
            Assert.That(panel.AtlasConsoleTitle, Is.EqualTo("Lunar Console"));
            groups["moon"] = ObserveToolGroups();
            atlas.SwitchBody(true);
            Settle();
            Assert.That(panel.AtlasConsoleTitle, Is.EqualTo("Mars Console"));
            groups["mars"] = ObserveToolGroups();
            if (Environment.GetEnvironmentVariable("UNPHASED_PLANNER_CONTROLS_OUTPUT") is { Length: > 0 } path) {
                Assert.That(Path.IsPathFullyQualified(path), Is.True, "Planner controls output requires an absolute path.");
                using var output = File.Open(path, FileMode.CreateNew, FileAccess.Write);
                JsonSerializer.Serialize(output, trace);
            }
        }

        private object ObserveBatchOne(PlannerDockableVM panel, FrameworkElement root, Action settle) {
            var planner = panel.Planner;
            var settings = panel.AtlasSettings;
            var saved = (settings.SiteLatOverride, settings.SiteLonOverride, settings.ObservatoryTimeZoneId,
                planner.ChartVisibility.Value);
            var site = new Site(35.15, -90.05);
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time");
            try {
                settings.SiteLatOverride = "35.15";
                settings.SiteLonOverride = "-90.05";
                settings.ObservatoryTimeZoneId = zone.Id;
                var october = new DateTime(2026, 10, 6);
                var calculator = new NightCalculator(site, zone);
                planner.ShowWindow(Enumerable.Range(0, 7).Select(day =>
                    calculator.Compute(NightFrame.NoonForMorning(october.AddDays(day), zone))).ToArray());
                planner.SelectedDateForPicker = october;
                planner.SetZoom(1);
                OpenGroups(root, "OVERLAYS", "CHART ELEMENTS");
                for (int i = 0; i < 11; i++)
                    planner.AddFramingTarget(new FramingTarget($"fixture-{i}", $"Fixture target {i}", i, 20));
                Assert.That(planner.Targets.Count, Is.GreaterThanOrEqualTo(11));
                void InvokeOverlay(string binding) {
                    settle();
                    var button = Visual<Button>(Group(root, "OVERLAYS")).Single(item =>
                        item.GetBindingExpression(Button.CommandProperty)?.ParentBinding.Path.Path == "Planner." + binding);
                    Assert.That(button.IsVisible && button.IsEnabled, Is.True, binding);
                    ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
                    settle();
                }
                InvokeOverlay(nameof(planner.ResetTargetsCommand));
                InvokeOverlay(nameof(planner.SelectAllTargetsCommand));
                Assert.That(planner.Targets.Count(t => t.Enabled), Is.EqualTo(10));
                InvokeOverlay(nameof(planner.SelectAllPlanetsCommand));
                Assert.That(planner.Planets.All(t => t.Enabled), Is.True);
                InvokeOverlay(nameof(planner.ResetPlanetsCommand));
                Assert.That(planner.Planets.Any(t => t.Enabled), Is.False);
                Assert.That(planner.Targets.Count(t => t.Enabled), Is.EqualTo(10));
                InvokeOverlay(nameof(planner.ResetTargetsCommand));
                var jupiter = planner.Planets.Single(p => p.Name == "Jupiter");
                planner.ChartVisibility.Value |= ChartElements.PlanetAltitude;
                jupiter.Enabled = true;
                var toggle = Visual<CheckBox>(Group(root, "CHART ELEMENTS")).Single(box => Equals(box.Content, "Lunar occultations"));
                settle();
                if (toggle.IsChecked != true) ((IToggleProvider)new CheckBoxAutomationPeer(toggle)).Toggle();
                settle();
                var find = (Button)root.FindName("FindOccultation");
                Assert.That(find.IsVisible && find.IsEnabled, Is.True);
                var after = new DateTimeOffset(2026, 10, 6, 6, 0, 0, TimeSpan.Zero);
                var expected = LunarOccultationSearch.Find(jupiter, site, after, after.AddHours(5), () => false).Single();
                var chart = (NightChartControl)root.FindName("NightChart");
                Assert.That(SpinWait.SpinUntil(() => {
                    settle();
                    return !planner.Busy && ReferenceEquals(chart.Row, planner.SelectedNight)
                        && planner.OverlayTracks.Any(track => track.Choice == jupiter)
                        && planner.LunarOccultations.Any(item => item.Choice == jupiter);
                }, 10000), Is.True, $"Expected the Jupiter track and occultation for {october:d}. " +
                    $"Selected {planner.SelectedDateForPicker:d}. Busy {planner.Busy}. {planner.OverlayNotice}");
                var alert = planner.LunarOccultations.Single(item => item.Choice == jupiter);
                Assert.That((alert.Closest - expected.Closest).TotalSeconds, Is.Zero.Within(1));
                var original = planner.ScrubMinutes;
                chart.SetScrub((alert.Closest - chart.Row.Payload.FrameNoon).TotalMinutes);
                foreach (bool paper in new[] { true, false }) {
                    var printed = chart.CreatePrintPage(paper);
                    Assert.That(printed.Details, Has.Some.Contains("Time marker"));
                    Assert.That(printed.Legend.Select(item => item.Label), Does.Contain("Jupiter"));
                    Assert.That(printed.Legend.Select(item => item.Label), Does.Contain("Lunar occultation"));
                }
                chart.SetScrub(original);
                return new { targets = true, alerts = true, printing = true,
                    closest = expected.Closest.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) };
            } finally {
                planner.ResetPlanetsCommand.Execute(null);
                planner.ResetTargetsCommand.Execute(null);
                settings.SiteLatOverride = saved.SiteLatOverride;
                settings.SiteLonOverride = saved.SiteLonOverride;
                settings.ObservatoryTimeZoneId = saved.ObservatoryTimeZoneId;
                planner.ChartVisibility.Value = saved.Value;
                settle();
            }
        }

        private object ObserveHorizon(IProfileService profiles, PlannerDockableVM panel, FrameworkElement root,
            NightCalculator calculator, TimeZoneInfo zone, DateTime morning, Action settle) {
            var planner = panel.Planner;
            using var fixture = new StringReader("0 16\n40 45\n120 12\n180 8\n245 36\n290 13\n360 16");
            var astro = new Mock<IAstrometrySettings>();
            var horizon = CustomHorizon.FromReader_Standard(fixture);
            astro.SetupGet(settings => settings.Horizon).Returns(() => horizon);
            Mock.Get(profiles.ActiveProfile).SetupGet(profile => profile.AstrometrySettings).Returns(astro.Object);
            Mock.Get(profiles).Raise(service => service.HorizonChanged += null, EventArgs.Empty);
            planner.ShowWindow(Enumerable.Range(0, 7).Select(day =>
                calculator.Compute(NightFrame.NoonForMorning(morning.AddDays(day), zone))).ToArray());
            planner.SelectedDateForPicker = morning;
            planner.SetZoom(1);
            planner.AddFramingTarget(new FramingTarget("M31", "M31", .7123, 41.269, "GALXY"));
            planner.SetMouseScrub(420);
            OpenGroups(root, "CHART ELEMENTS");
            var group = Group(root, "CHART ELEMENTS");
            var toggle = Visual<CheckBox>(group).Single(box => Equals(box.Content, "Custom horizon"));
            if (toggle.IsChecked != true) ((IToggleProvider)new CheckBoxAutomationPeer(toggle)).Toggle();
            settle();
            var picker = (ComboBox)root.FindName("HorizonReferencePicker");
            Assert.That(picker.IsVisible && picker.IsEnabled, Is.True);
            void WaitForProjection() {
                Assert.That(SpinWait.SpinUntil(() => {
                    settle();
                    return planner.CustomHorizonDirections.Count >= 2;
                }, 10000), Is.True, planner.HorizonStatus);
            }
            double[] Observe(string name) {
                picker.SelectedItem = picker.Items.Cast<OverlayChoice>().Single(item => item.Name == name);
                settle();
                WaitForProjection();
                var sample = PlannerHorizon.SampleAt(planner.CustomHorizonDirections, 420);
                Assert.That(planner.CustomHorizonReadout(420), Does.StartWith(name + " · Az "));
                return [sample.Azimuth, sample.Altitude, sample.Horizon, sample.Clearance,
                    planner.HorizonClearDarkMinutes!.Value, planner.HorizonClearMoonlessMinutes!.Value];
            }
            void Capture(string name) {
                if (Environment.GetEnvironmentVariable("UNPHASED_PLANNER_CONTROLS_OUTPUT") is not { Length: > 0 } path) return;
                bool intro = panel.AtlasSettings.ShowStartupMessages;
                try {
                    panel.AtlasSettings.ShowStartupMessages = false;
                    settle();
                    var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight),
                        96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var output = File.Create(Path.Combine(Path.GetDirectoryName(path)!, name + ".png"));
                    encoder.Save(output);
                } finally { panel.AtlasSettings.ShowStartupMessages = intro; }
            }
            var moon = Observe("Lunar");
            Capture("wpf-horizon-moon");
            var m31 = Observe("M31");
            Assert.That(m31[2], Is.Not.EqualTo(moon[2]));
            planner.SetZoom(7);
            WaitForProjection();
            Assert.That(planner.HorizonClearDarkMinutes, Is.EqualTo(m31[4]));
            var width = host.Width;
            try {
                host.Width = 680;
                Capture("wpf-horizon-m31-seven-narrow");
            } finally { host.Width = width; }
            horizon = null;
            Mock.Get(profiles).Raise(service => service.HorizonChanged += null, EventArgs.Empty);
            settle();
            Assert.That(picker.IsVisible, Is.False);
            Assert.That(planner.CustomHorizonDirections, Is.Empty);
            ((IToggleProvider)new CheckBoxAutomationPeer(toggle)).Toggle();
            settle();
            Mock.Get(profiles.ActiveProfile).SetupGet(profile => profile.AstrometrySettings).Returns((IAstrometrySettings)null);
            return new { moon, m31, controls = true };
        }

        private Dictionary<string, bool> ObserveChartElementControls(PlannerDockableVM panel, FrameworkElement root,
            Action settle) {
            const string caption = "CHART ELEMENTS";
            var group = Group(root, caption);
            var planner = panel.Planner;
            var preset = planner.ChartVisibility;
            var defaults = panel.AtlasSettings.ChartDefaults;
            var original = preset.Value;
            var originalDefaults = defaults.Value;
            OpenGroups(root, caption);
            var observed = new Dictionary<string, bool>();
            var switches = new Dictionary<string, (CheckBox Control, ChartElementToggle Option)>();
            try {
                foreach (var box in Visual<CheckBox>(group).Where(box => box.IsVisible)) {
                    var binding = box.GetBindingExpression(CheckBox.IsCheckedProperty)?.ParentBinding.Path.Path;
                    if (binding == "Planner.MeasureScrub") {
                        observed.Add("measure-scrub", box.IsEnabled);
                        continue;
                    }
                    if (box.DataContext is ChartElementGroup row) {
                        var body = row.Name switch { "Lunar" => "moon", "Planets" => "planet", "Deep sky" => "target",
                            _ => row.Name.ToLowerInvariant() };
                        switch (binding) {
                            case "Curve.Enabled": switches.Add(body + "-curve", (box, row.Curve)); break;
                            case "Glyph.Enabled": switches.Add(body + "-glyph", (box, row.Glyph)); break;
                            case "Label.Enabled": switches.Add(body + "-label", (box, row.Label)); break;
                            default: Assert.Fail($"Unexpected binding on {row.Name} chart switch: {binding}"); break;
                        }
                    } else if (box.DataContext is ChartElementToggle option && binding == "Enabled") {
                        switches.Add(option.Name.ToLowerInvariant(), (box, option));
                    } else {
                        var choice = binding switch {
                            "Planner.ShowCustomHorizon" => ("custom-horizon", preset.CustomHorizon),
                            "Planner.ChartVisibility.LunarOccultations.Enabled" => ("lunar-occultations", preset.LunarOccultations),
                            "Planner.ChartVisibility.DeepSkyProximity.Enabled" => ("deep-sky-proximity", preset.DeepSkyProximity),
                            _ => throw new AssertionException($"Unexpected Chart Elements switch binding: {binding}")
                        };
                        switches.Add(choice.Item1, (box, choice.Item2));
                    }
                }

                void Toggle(string id) {
                    var (control, option) = switches[id];
                    bool before = option.Enabled;
                    Assert.That(control.IsChecked, Is.EqualTo(before), id);
                    ((IToggleProvider)new CheckBoxAutomationPeer(control)).Toggle();
                    settle();
                    Assert.That(option.Enabled, Is.EqualTo(!before), id);
                    Assert.That(control.IsChecked, Is.EqualTo(!before), id);
                }

                foreach (var (id, (control, _)) in switches) {
                    observed.Add(id, control.IsEnabled);
                    Toggle(id);
                    Toggle(id);
                }

                var horizon = (ComboBox)root.FindName("HorizonReferencePicker");
                Assert.That(horizon.GetBindingExpression(ComboBox.SelectedItemProperty)?.ParentBinding.Path.Path,
                    Is.EqualTo("Planner.HorizonReference"));
                if (!preset.CustomHorizon.Enabled) Toggle("custom-horizon");
                Assert.That(planner.HasCustomHorizon, Is.False, "The isolated no-site profile has no horizon file.");
                Assert.That(horizon.IsVisible, Is.False, "A horizon reference requires a custom horizon.");
                observed.Add("horizon-reference", false);

                Button Find(string id) => Visual<Button>(group).Single(button =>
                    button.IsVisible && string.Equals(ContentOf(button), id, StringComparison.OrdinalIgnoreCase));
                void Click(string id) {
                    var button = Find(id);
                    observed.Add(id, button.IsEnabled);
                    Assert.That(button.IsEnabled, Is.True, id);
                    ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
                    settle();
                }

                if (preset.LunarOccultations.Enabled) Toggle("lunar-occultations");
                Click("all");
                Assert.That(preset.Value, Is.EqualTo(ChartElements.All & ~ChartElements.LunarOccultations),
                    "All leaves experimental occultations off.");
                var findOccultation = (Button)root.FindName("FindOccultation");
                Assert.That(findOccultation.Command, Is.SameAs(planner.FindOccultationCommand));
                observed.Add("find-occultation", findOccultation.IsVisible && findOccultation.IsEnabled);
                Click("none");
                Assert.That(preset.Value, Is.EqualTo(ChartElements.None));
                Assert.That(findOccultation.IsVisible, Is.False, "Search is hidden when both alerts are off.");
                defaults.Value = ChartElements.SunAltitude | ChartElements.Moonset;
                Click("default");
                Assert.That(preset.Value, Is.EqualTo(defaults.Value), "Default uses saved choices.");
                foreach (var (control, option) in switches.Values)
                    Assert.That(control.IsChecked, Is.EqualTo(option.Enabled), option.Name);

                var print = Find("print");
                observed.Add("print", print.IsEnabled && print.CommandParameter is NightChartControl { Row: not null });
                Assert.That(observed["print"], Is.True, "Print is available for the displayed chart.");
                // Verify the live menu routes without opening an OS print dialog.
                ((IInvokeProvider)new ButtonAutomationPeer(print)).Invoke();
                settle();
                var menu = PresentationSource.CurrentSources.OfType<PresentationSource>()
                    .Select(source => source.RootVisual).OfType<DependencyObject>()
                    .SelectMany(visual => Visual<ContextMenu>(visual))
                    .Single(menu => menu.IsOpen && ReferenceEquals(menu.PlacementTarget, print));
                try {
                    Assert.That(menu.Items.OfType<MenuItem>().Select(item => item.Header),
                        Is.EqualTo(new[] { "Print on white background…", "Print with screen colors…" }));
                } finally {
                    menu.IsOpen = false;
                }

                Assert.That(observed.Keys, Is.EquivalentTo(PlannerChartControls.DefaultElements
                    .Concat(PlannerChartControls.AdditionalElements).Concat(PlannerChartControls.Actions)));
                return observed;
            } finally {
                preset.Value = original;
                defaults.Value = originalDefaults;
                group.IsExpanded = false;
                settle();
            }
        }

        private void CheckPlannerTimeControls(PlannerDockableVM panel, FrameworkElement root, TimeZoneInfo zone,
            NightCalculator calculator) {
            var morning = new DateTime(2026, 1, 29);
            var planner = panel.Planner;
            planner.ShowWindow([calculator.Compute(NightFrame.NoonForMorning(morning, zone))]);
            planner.SelectedDateForPicker = morning;
            planner.SetMouseScrub(754);
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var group = Group(root, "TIME SCRUB");
            var input = Visual<AtlasTimeBox>(group).Single(box => box.IsVisible);
            var next = Visual<Button>(group).Single(b => ContentOf(b) == "+ min");
            var previous = Visual<Button>(group).Single(b => ContentOf(b) == "− min");
            Assert.That(input.Text, Is.EqualTo("23:34"));
            Assert.That(planner.ScrubUtcDate, Is.EqualTo("2026-01-28"));
            var local = (TextBlock)root.FindName("PlannerLocalClock");
            Assert.That(local.Text, Is.EqualTo("Local: 00:34 (UTC+01:00)"));
            Assert.That(local.FontSize, Is.EqualTo(12));
            Assert.That(local.Foreground, Is.EqualTo(root.FindResource("SecondaryBrush")));
            Assert.That(input.TextAlignment, Is.EqualTo(TextAlignment.Center));
            var field = (Border)root.FindName("PlannerUtcField");
            Assert.That(field.Background, Is.EqualTo(root.FindResource("SecondaryBackgroundBrush")));
            Assert.That(Visual<TextBlock>(field).Any(label => label.Text == "UTC:"), Is.True);
            Assert.That(input.Foreground, Is.EqualTo(root.FindResource("PrimaryBrush")));
            Assert.That(group.Status, Is.Null);
            host.UpdateLayout();
            var groupButtons = Visual<Button>(group).Where(b => b.IsVisible).ToArray();
            double Center(FrameworkElement element) =>
                element.TranslatePoint(new Point(element.ActualWidth / 2, 0), group).X;
            Button Step(string label) => groupButtons.Single(b => ContentOf(b) == label);
            Assert.Multiple(() => {
                Assert.That(field.Padding.Left, Is.InRange(3d, 5d));
                Assert.That(field.Padding.Right, Is.EqualTo(field.Padding.Left));
                Assert.That(input.ActualWidth, Is.InRange(32d, 38d));
                Assert.That(Center(Step("− hr")), Is.EqualTo(Center(previous)).Within(0.5));
                Assert.That(Center(Step("off")), Is.EqualTo(Center(field)).Within(0.5));
                Assert.That(Center(Step("+ hr")), Is.EqualTo(Center(next)).Within(0.5));
            });
            ((IInvokeProvider)new ButtonAutomationPeer(next)).Invoke();
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.That(input.Text, Is.EqualTo("23:35"));
            ((IInvokeProvider)new ButtonAutomationPeer(previous)).Invoke();
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.That(input.Text, Is.EqualTo("23:34"));
            input.SetCurrentValue(TextBox.TextProperty, "22:34");
            input.GetBindingExpression(TextBox.TextProperty).UpdateSource();
            Assert.That(planner.ScrubMinutes, Is.EqualTo(694));
            foreach (var invalid in new[] { "24:00", "10:00" }) {
                input.SetCurrentValue(TextBox.TextProperty, invalid);
                input.GetBindingExpression(TextBox.TextProperty).UpdateSource();
                Assert.That(Validation.GetHasError(input), Is.True);
                Assert.That(planner.ScrubMinutes, Is.EqualTo(694));
            }
            input.GetBindingExpression(TextBox.TextProperty).UpdateTarget();
            Assert.That(input.Text, Is.EqualTo("22:34"));
            planner.ClearScrub();
            Assert.That(input.IsEnabled, Is.False);
        }

        private void CaptureMidnight(PlannerDockableVM panel, FrameworkElement root, TimeZoneInfo zone,
            NightCalculator calculator, Dictionary<string, object> trace) {
            var morning = new DateTime(2026, 1, 29);
            panel.Planner.ShowWindow([calculator.Compute(NightFrame.NoonForMorning(morning, zone))]);
            panel.Planner.SelectedDateForPicker = morning;
            panel.Planner.SetScrub(750.75);
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            trace["nightEnding"] = panel.HeaderDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var atlas = (Button)root.FindName("AtlasTitleButton");
            ((IInvokeProvider)new ButtonAutomationPeer(atlas)).Invoke();
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.That(panel.IsAtlasActive, Is.True);
            static string Utc(DateTimeOffset instant) =>
                instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            static string Clock(DateTimeOffset instant, TimeZoneInfo zone) =>
                TimeZoneInfo.ConvertTime(instant, zone).ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture);

            trace["viewerOnEntry"] = Utc(panel.AtlasInstant);
            // Read the same UTC fixture via the dock's Atlas time property. Planner itself snaps to hours.
            panel.HeaderDate = new DateTime(2026, 1, 28);
            panel.AtlasTimeForEditing = "23:30:45";
            trace["selectedUtc"] = Utc(panel.AtlasInstant);
            trace["pragueClock"] = Clock(panel.AtlasInstant, zone);
            trace["utcClock"] = Clock(panel.AtlasInstant, TimeZoneInfo.Utc);
            trace["viewerAfterApply"] = Utc(panel.AtlasInstant);
        }

        [Test]
        public void AtlasHeaderFollowsTargetAndRestoresPlannerOrder() {
            var model = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = model.AtlasSettings;
            var root = Panel(model);
            var strip = (Panel)root.FindName("HeaderGroups");
            string[] Order() => strip.Children.OfType<FrameworkElement>()
                .Select(ControlGroupDock.GetGroupKey).Where(k => k != null).Take(6).ToArray();
            var planner = Order();
            model.ShowAtlasCommand.Execute(null);
            foreach (var width in new[] { 640, 970, 2000 }) {
                host.Width = width;
                host.UpdateLayout();
                Assert.That(Order(), Is.EqualTo(new[] { "DATE", "TIME", "ZOOM", "CONSOLE", "ATLAS_OPTIONS", "PALETTE" }));
                foreach (var title in new[] { "Date", "Time / Scrub", "Zoom", "Lunar Console", "Display Options", "Display Palette" })
                    Assert.That(Group(root, title), Is.Not.Null);
            }
            var console = Group(root, "Lunar Console");
            foreach (var id in AtlasBodies.All.Keys) {
                model.SelectAtlasBody(id == "mars", id != "lunar" && id != "mars", id);
                string body = id == "lunar" ? "Lunar" : AtlasBodies.All[id].Name;
                host.UpdateLayout();
                Assert.That(console.Header, Is.EqualTo(body + " Console"));
            }
            model.ShowPlannerCommand.Execute(null);
            host.UpdateLayout();
            Assert.That(Order(), Is.EqualTo(planner));
            Assert.That(Group(root, "TIME SCRUB"), Is.Not.Null);
        }

        [TestCase("DATE", false)]
        [TestCase("OPTIONS", false)]
        [TestCase("DATE", true)]
        [TestCase("OPTIONS", true)]
        public void DragStartsFromVisibleTitleInHostedPanel(string name, bool outerPreviewHandled) {
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            host.Width = 1500;
            host.Height = 900;
            panel.ShowAtlasCommand.Execute(null);
            var resources = new Zakfo.Unphased.Features.planner.Resources();
            var template = (DataTemplate)resources[typeof(PlannerDockableVM).FullName + "_Dockable"];
            // Apply the template through its presenter as N.I.N.A. does, so its values have template precedence.
            var presenter = new ContentPresenter { Content = panel, ContentTemplate = template };
            host.Content = presenter;
            host.UpdateLayout();
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var dock = Only<ControlGroupDock>(presenter);
            var group = Group(dock, name == "DATE" ? "Date" : "Display Options");
            var title = (FrameworkElement)group.Template.FindName("PART_DockTitle", group);
            var hit = (UIElement)dock.InputHitTest(title.TranslatePoint(new Point(title.ActualWidth / 2, title.ActualHeight / 2), dock));
            Assert.That(hit == title || title.IsAncestorOf(hit), Is.True, "the visible title is the mouse target");

            if (outerPreviewHandled) {
                host.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((_, args) => args.Handled = true));
                host.AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler((_, args) => args.Handled = true));
            }
            try {
                hit.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
                Assert.That(dock.IsMouseCaptured, Is.True, "pressing the title starts a dock gesture");
                dock.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });
                Assert.That(dock.IsMouseCaptured, Is.False, "releasing the title ends the gesture");
            } finally {
                dock.EndDocking(false);
            }
        }

        [Test]
        public void ControlDocksPreviewMoveCancelAndPersistAcceptedLayout() {
            PluginSettings.Shared?.Dispose();
            var settingsPath = Path.Combine(CoreUtil.APPLICATIONTEMPPATH, "PluginSettings", new Plugin().Identifier, "settings.json");
            var previous = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
            try {
                CheckControlDockLayouts();
            } finally {
                if (previous == null) File.Delete(settingsPath);
                else File.WriteAllBytes(settingsPath, previous);
            }
        }

        [Test]
        public void RightAndSideDocksAlignIndependentlyOfTallHeaderGroups() {
            PluginSettings.Shared?.Dispose();
            var settingsPath = Path.Combine(CoreUtil.APPLICATIONTEMPPATH, "PluginSettings", new Plugin().Identifier, "settings.json");
            var previous = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
            try {
                var telescope = new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object;
                var model = new PlannerDockableVM(ProfilesWithNoSite(), telescope);
                using var settings = model.AtlasSettings;
                settings.SaveGroupDocks(new Dictionary<string, string[]>());
                model.ShowAtlasCommand.Execute(null);
                host.Width = 1500;
                host.Height = 800;
                var root = Panel(model);
                host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var dock = (ControlGroupDock)root.FindName("PlannerView");
                var mode = (FrameworkElement)root.FindName("ViewMode");
                var atlas = Only<LunarAtlasView>(root);
                var date = Group(root, "Date");
                var time = Group(root, "Time / Scrub");
                var zoom = Group(root, "Zoom");
                var palette = Group(root, "Display Palette");
                var console = Group(root, "Lunar Console");
                OpenGroups(root, "Display Palette");
                var colours = Group(root, "ATLAS COLOURS");
                foreach (var group in new[] { date, time, zoom, colours, console, atlas.Options }) group.IsExpanded = false;
                host.UpdateLayout();

                Move(date, "LeftGroups", Side(false, .17));
                Move(time, "LeftCenterGroups", Side(false, .5));
                Move(zoom, "LeftBottomGroups", Side(false, .83));
                Move(colours, "RightCenterGroups", Side(true, .5));
                palette.IsExpanded = false;
                Move(palette, "RightGroups", Side(true, .17));
                Move(console, "RightBottomGroups", Side(true, .83));
                Move(atlas.Options, "TopRightGroups", new Point(dock.ActualWidth - 5, 6));

                var optionsSlot = (FrameworkElement)root.FindName("AtlasOptionsSlot");
                double optionsEnd = optionsSlot.TranslatePoint(new Point(optionsSlot.ActualWidth, 0), dock).X - optionsSlot.Margin.Right;
                double viewportEnd = atlas.TranslatePoint(new Point(atlas.ActualWidth, 0), dock).X;
                Assert.That(optionsEnd, Is.EqualTo(viewportEnd).Within(3), "the top-right group is right justified");

                double modeBottom = mode.TranslatePoint(new Point(0, mode.ActualHeight), dock).Y + mode.Margin.Bottom;
                var left = (Panel)((FrameworkElement)date.Parent).Parent;
                var right = (Panel)((FrameworkElement)palette.Parent).Parent;
                double start = date.TranslatePoint(new Point(), dock).Y;
                Assert.That(start, Is.EqualTo(modeBottom + date.Margin.Top).Within(1));
                atlas.Options.IsExpanded = true;
                host.UpdateLayout();
                Assert.That(dock.RowDefinitions[0].ActualHeight, Is.GreaterThan(modeBottom + 25));
                Assert.That(date.TranslatePoint(new Point(), dock).Y, Is.EqualTo(start).Within(1),
                    "the left rail follows the mode switch, even when the top-right group grows");
                AssertRail(left, time, zoom);
                AssertRail(right, colours, console);

                host.Content = null;
                settings.Dispose();
                var reopened = new PlannerDockableVM(ProfilesWithNoSite(), telescope);
                using var reopenedSettings = reopened.AtlasSettings;
                reopened.ShowAtlasCommand.Execute(null);
                var restored = Panel(reopened);
                host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.That(((Panel)restored.FindName("TopRightGroups")).Children[0], Is.SameAs(restored.FindName("AtlasOptionsSlot")));
                Assert.That(((Panel)restored.FindName("LeftCenterGroups")).Children[0], Is.SameAs(Group(restored, "Time / Scrub")));
                Assert.That(((Panel)restored.FindName("RightBottomGroups")).Children[0], Is.SameAs(Group(restored, "Lunar Console")));

                Point Side(bool rightSide, double fraction) => new(rightSide ? dock.ActualWidth - 5 : 5, dock.ActualHeight * fraction);
                void Move(ControlGroup group, string destination, Point cursor) {
                    Assert.That(dock.BeginDocking(group, group.TranslatePoint(new Point(5, 5), dock)), Is.True);
                    dock.PreviewDocking(cursor);
                    dock.EndDocking(true);
                    host.UpdateLayout();
                    Assert.That(((Panel)root.FindName(destination)).Children.Count, Is.EqualTo(1), destination);
                }

                static void AssertRail(Panel rail, ControlGroup middle, ControlGroup bottom) {
                    var middleGroup = (FrameworkElement)middle.Parent;
                    var bottomGroup = (FrameworkElement)bottom.Parent;
                    Assert.That(middleGroup.TranslatePoint(new Point(0, middleGroup.ActualHeight / 2), rail).Y,
                        Is.EqualTo(rail.ActualHeight / 2).Within(1));
                    Assert.That(bottomGroup.TranslatePoint(new Point(0, bottomGroup.ActualHeight), rail).Y,
                        Is.EqualTo(rail.ActualHeight).Within(1));
                }
            } finally {
                if (previous == null) File.Delete(settingsPath);
                else File.WriteAllBytes(settingsPath, previous);
            }
        }

        [Test]
        public void TopCenterDockCentersItsGroupsAndRestoresTheirOrder() {
            PluginSettings.Shared?.Dispose();
            var settingsPath = Path.Combine(CoreUtil.APPLICATIONTEMPPATH, "PluginSettings", new Plugin().Identifier, "settings.json");
            var previous = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
            try {
                var telescope = new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object;
                var model = new PlannerDockableVM(ProfilesWithNoSite(), telescope);
                using var settings = model.AtlasSettings;
                settings.SaveGroupDocks(new Dictionary<string, string[]>());
                host.Width = 1600;
                var root = Panel(model);
                host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var dock = (ControlGroupDock)root.FindName("PlannerView");
                var top = (Panel)root.FindName("HeaderGroups");
                var centered = (Panel)root.FindName("TopCenterGroups");
                var chart = Only<NightChartControl>(root);
                foreach (var group in top.Children.OfType<ControlGroup>()) group.IsExpanded = false;
                host.UpdateLayout();
                var date = Group(root, "DATE");
                var zoom = Group(root, "ZOOM");
                var selector = (FrameworkElement)root.FindName("ViewMode");
                double headerHeight = dock.RowDefinitions[0].ActualHeight;
                Assert.That(centered.ActualHeight, Is.Zero, "an empty center dock takes no vertical space");

                MoveToCenter(date, accept: false);
                Assert.That(date.Parent, Is.SameAs(top));
                Assert.That(dock.RowDefinitions[0].ActualHeight, Is.EqualTo(headerHeight));

                MoveToCenter(date, accept: true);
                Assert.That(date.Parent, Is.SameAs(centered));
                AssertCentered(date);
                Assert.That(date.TranslatePoint(new Point(), dock).Y,
                    Is.EqualTo(selector.TranslatePoint(new Point(), dock).Y).Within(1));

                MoveToCenter(zoom, accept: true);
                Assert.That(centered.Children, Is.EqualTo(new[] { date, zoom }));
                AssertCentered(date, zoom);
                Assert.That(settings.GroupDocks["TopCenter"], Is.EqualTo(new[] { "DATE", "ZOOM" }));

                var palette = Group(root, "DISPLAY PALETTE");
                Assert.That(dock.BeginDocking(palette, palette.TranslatePoint(new Point(5, 5), dock)), Is.True);
                dock.PreviewDocking(new Point(5, dock.ActualHeight / 6));
                dock.EndDocking(true);
                host.UpdateLayout();
                Assert.That(chart.TranslatePoint(new Point(chart.ActualWidth / 2, 0), dock).X,
                    Is.GreaterThan(dock.ActualWidth / 2), "the left dock shifts the chart midpoint");
                AssertCentered(date, zoom);

                date.IsExpanded = zoom.IsExpanded = true;
                host.Width = 300;
                host.UpdateLayout();
                Assert.That(date.TranslatePoint(new Point(), dock).Y,
                    Is.LessThan(zoom.TranslatePoint(new Point(), dock).Y), "expanded groups wrap at narrow widths");
                AssertCentered(date);
                AssertCentered(zoom);

                host.Content = null;
                settings.Dispose();
                var reopened = new PlannerDockableVM(ProfilesWithNoSite(), telescope);
                using var reopenedSettings = reopened.AtlasSettings;
                var restored = Panel(reopened);
                host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.That(((Panel)restored.FindName("TopCenterGroups")).Children.OfType<ControlGroup>().Select(group => group.Header),
                    Is.EqualTo(new[] { "DATE", "ZOOM" }));

                void MoveToCenter(ControlGroup group, bool accept) {
                    Assert.That(dock.BeginDocking(group, group.TranslatePoint(new Point(5, 5), dock)), Is.True);
                    dock.PreviewDocking(new Point(dock.ActualWidth / 2 + 5, 5));
                    host.UpdateLayout();
                    Assert.That(group.Parent, Is.SameAs(centered));
                    dock.EndDocking(accept);
                    host.UpdateLayout();
                }

                void AssertCentered(params ControlGroup[] groups) {
                    double first = groups.Min(group => group.TranslatePoint(new Point(), dock).X);
                    double last = groups.Max(group => group.TranslatePoint(new Point(group.ActualWidth, 0), dock).X);
                    double chartCenter = chart.TranslatePoint(new Point(chart.ActualWidth / 2, 0), dock).X;
                    Assert.That((first + last) / 2, Is.EqualTo(chartCenter).Within(1));
                }
            } finally {
                if (previous == null) File.Delete(settingsPath);
                else File.WriteAllBytes(settingsPath, previous);
            }
        }

        private void CheckControlDockLayouts() {
            var telescope = new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object;
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), telescope);
            using var settings = panel.AtlasSettings;
            settings.SaveGroupDocks(new Dictionary<string, string[]>());
            panel.Planner.ShowWindow(new[] { PlannerFixture.Night(2026, 11, 24, 691, .99) });
            host.Width = 1100;
            var root = Panel(panel);
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var dock = (ControlGroupDock)root.FindName("PlannerView");
            var top = (WrapPanel)root.FindName("HeaderGroups");
            var left = (StackPanel)root.FindName("LeftGroups");
            var right = (StackPanel)root.FindName("RightGroups");
            var bottom = (WrapPanel)root.FindName("BottomGroups");
            var chart = Only<NightChartControl>(root);
            var date = Group(root, "DATE");
            var zoom = Group(root, "ZOOM");
            double fullWidth = chart.ActualWidth;

            Point Start(ControlGroup group) => group.TranslatePoint(new Point(10, 10), dock);
            void Begin(ControlGroup group) => Assert.That(dock.BeginDocking(group, Start(group)), Is.True);
            void Preview(Point point) {
                dock.PreviewDocking(point);
                host.UpdateLayout();
            }
            Point Left() => new(5, dock.ActualHeight / 6);
            Point Right() => new(dock.ActualWidth - 5, dock.ActualHeight / 6);
            Point Bottom() => new(dock.ActualWidth / 2, dock.ActualHeight - 5);

            Assert.That(top.Children[1], Is.SameAs(date));
            Begin(date);
            Preview(Left());
            Assert.That(left.Children[0], Is.SameAs(date));
            Assert.That(chart.ActualWidth, Is.LessThan(fullWidth), "the preview uses the new viewport width");
            Preview(Right());
            Assert.That(left.Children, Is.Empty);
            Assert.That(right.Children[0], Is.SameAs(date));
            Preview(Bottom());
            Assert.That(bottom.Children[0], Is.SameAs(date));
            Assert.That(settings.GroupDocks, Is.Empty, "hovering does not save the preview");
            dock.EndDocking(false);
            host.UpdateLayout();
            Assert.That(top.Children[1], Is.SameAs(date));
            Assert.That(chart.ActualWidth, Is.EqualTo(fullWidth).Within(1));

            Begin(date);
            Preview(Bottom());
            Preview(new Point(dock.ActualWidth / 4, 6));
            Assert.That(date.Parent, Is.SameAs(top));
            Preview(new Point(-5, -5));
            dock.EndDocking(true);
            host.UpdateLayout();
            Assert.That(top.Children[1], Is.SameAs(date), "releasing outside the docks cancels the preview");

            Begin(date);
            Preview(zoom.TranslatePoint(new Point(zoom.ActualWidth - 2, 8), dock));
            dock.EndDocking(true);
            Assert.That(top.Children.IndexOf(date), Is.GreaterThan(top.Children.IndexOf(zoom)));
            Assert.That(settings.GroupDocks["Top"].Take(2), Is.EqualTo(new[] { "ZOOM", "DATE" }));
            Assert.That(top.Children[0], Is.SameAs(root.FindName("ViewMode")));

            panel.ShowAtlasCommand.Execute(null);
            OpenGroups(root, "Display Palette", "ATLAS COLOURS", "Display Options");
            var colours = Group(root, "ATLAS COLOURS");
            Begin(colours);
            Preview(Right());
            Preview(colours.TranslatePoint(new Point(colours.ActualWidth / 2, 10), dock));
            dock.EndDocking(true);
            var atlas = Only<LunarAtlasView>(root);
            Begin(atlas.Options);
            Preview(Left());
            dock.EndDocking(true);
            Assert.That(right.Children[0], Is.SameAs(colours));
            Assert.That(((ContentPresenter)left.Children[0]).Content, Is.SameAs(atlas.Options));
            Assert.That(atlas.Options.DataContext, Is.SameAs(panel));
            host.Width = 400;
            host.UpdateLayout();
            Assert.That(atlas.Viewport.ActualWidth, Is.GreaterThan(60), "two side docks leave room for the Atlas on a narrow panel");

            host.Content = null;
            settings.Dispose();
            var reopened = new PlannerDockableVM(ProfilesWithNoSite(), telescope);
            using var reopenedSettings = reopened.AtlasSettings;
            var restored = Panel(reopened);
            reopened.ShowAtlasCommand.Execute(null);
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.That(((Panel)restored.FindName("LeftGroups")).Children[0], Is.SameAs(restored.FindName("AtlasOptionsSlot")));
            Assert.That(((Panel)restored.FindName("RightGroups")).Children[0], Is.SameAs(Group(restored, "ATLAS COLOURS")));
            Assert.That(((Panel)restored.FindName("HeaderGroups")).Children[1], Is.SameAs(Group(restored, "Zoom")));
        }
    }
}
