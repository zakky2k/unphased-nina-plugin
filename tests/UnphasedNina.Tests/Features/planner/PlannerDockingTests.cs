// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Moq;
using NINA.Core.Utility;
using NUnit.Framework;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner {
    public partial class PlannerPanelWiringTests {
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
            Point Left() => new(5, dock.ActualHeight / 2);
            Point Right() => new(dock.ActualWidth - 5, dock.ActualHeight / 2);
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
            Preview(new Point(dock.ActualWidth - 5, 6));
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
