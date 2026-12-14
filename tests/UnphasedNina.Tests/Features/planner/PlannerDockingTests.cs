// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Moq;
using NINA.Core.Utility;
using NUnit.Framework;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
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
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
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
            CaptureMidnight(panel, root, zone, calculator, trace);
            if (Environment.GetEnvironmentVariable("UNPHASED_PLANNER_CONTROLS_OUTPUT") is { Length: > 0 } path) {
                Assert.That(Path.IsPathFullyQualified(path), Is.True, "Planner controls output requires an absolute path.");
                using var output = File.Open(path, FileMode.CreateNew, FileAccess.Write);
                JsonSerializer.Serialize(output, trace);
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
            var group = Group(dock, name);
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
                var date = Group(root, "DATE");
                var time = Group(root, "TIME SCRUB");
                var zoom = Group(root, "ZOOM");
                var palette = Group(root, "DISPLAY PALETTE");
                var console = Group(root, "LUNAR CONSOLE");
                OpenGroups(root, "DISPLAY PALETTE");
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
                Assert.That(((Panel)restored.FindName("LeftCenterGroups")).Children[0], Is.SameAs(Group(restored, "TIME SCRUB")));
                Assert.That(((Panel)restored.FindName("RightBottomGroups")).Children[0], Is.SameAs(Group(restored, "LUNAR CONSOLE")));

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
            OpenGroups(root, "DISPLAY PALETTE", "ATLAS COLOURS", "OPTIONS");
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
            Assert.That(((Panel)restored.FindName("HeaderGroups")).Children[1], Is.SameAs(Group(restored, "ZOOM")));
        }
    }
}
