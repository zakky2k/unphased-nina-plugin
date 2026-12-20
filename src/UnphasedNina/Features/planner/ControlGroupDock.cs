// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Zakfo.Unphased.Features.planner {
    /// <summary>Keeps the real control groups docked around the shared chart and Atlas viewport.</summary>
    public sealed class ControlGroupDock : Grid {
        public static readonly DependencyProperty GroupKeyProperty = DependencyProperty.RegisterAttached(
            "GroupKey", typeof(string), typeof(ControlGroupDock), new PropertyMetadata(null));

        public static string GetGroupKey(DependencyObject element) => (string)element.GetValue(GroupKeyProperty);
        public static void SetGroupKey(DependencyObject element, string key) => element.SetValue(GroupKeyProperty, key);

        private enum DockPosition {
            Left = (int)Dock.Left, Top = (int)Dock.Top, Right = (int)Dock.Right, Bottom = (int)Dock.Bottom,
            TopCenter, TopRight, LeftCenter, LeftBottom, RightCenter, RightBottom
        }

        private readonly Dictionary<DockPosition, (ScrollViewer Host, Panel Groups)> docks = new();
        private readonly Dictionary<string, FrameworkElement> groups = new(StringComparer.Ordinal);
        private Drag drag;
        private DockGuide guide;
        private Window dragWindow;

        private sealed class Drag(FrameworkElement group, Panel originalDock, int originalIndex, Point start) {
            public FrameworkElement Group { get; } = group;
            public Panel OriginalDock { get; } = originalDock;
            public int OriginalIndex { get; } = originalIndex;
            public Point Start { get; } = start;
            public Dictionary<DockPosition, Rect> Targets { get; set; }
            public DockPosition? Target { get; set; }
        }

        public ControlGroupDock() {
            Loaded += OnLoaded;
            Unloaded += (_, _) => EndDocking(false);
            SizeChanged += (_, _) => LimitDockSizes();
            // A host can handle preview input before the route reaches the plug-in. Only our title handles start a drag.
            AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(OnTitlePress), handledEventsToo: true);
            AddHandler(Mouse.PreviewMouseMoveEvent, new MouseEventHandler(OnPointerMove), handledEventsToo: true);
            AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(OnPointerRelease), handledEventsToo: true);
        }

        private void OnLoaded(object sender, RoutedEventArgs e) {
            if (docks.Count != 0) return;
            foreach (var host in Children.OfType<ScrollViewer>()) {
                // In the hosted data template, the dock side comes from the template instead of a local value.
                if (host.Content is not Panel panel ||
                    DependencyPropertyHelper.GetValueSource(host, DockPanel.DockProperty).BaseValueSource == BaseValueSource.Default)
                    continue;
                if (panel is TopDockLayout top) {
                    RegisterDock(DockPosition.Top, host, top.Leading);
                    RegisterDock(DockPosition.TopCenter, host, top.Center);
                    RegisterDock(DockPosition.TopRight, host, top.Right);
                } else if (panel is SideDockLayout rail) {
                    bool leftSide = DockPanel.GetDock(host) == Dock.Left;
                    RegisterDock(leftSide ? DockPosition.Left : DockPosition.Right, host, (Panel)rail.Children[0]);
                    RegisterDock(leftSide ? DockPosition.LeftCenter : DockPosition.RightCenter, host, (Panel)rail.Children[1]);
                    RegisterDock(leftSide ? DockPosition.LeftBottom : DockPosition.RightBottom, host, (Panel)rail.Children[2]);
                } else {
                    RegisterDock((DockPosition)DockPanel.GetDock(host), host, panel);
                }
            }
            if (docks.TryGetValue(DockPosition.Top, out var header) && header.Host.Content is TopDockLayout layout &&
                docks.TryGetValue(DockPosition.Left, out var left) && docks.TryGetValue(DockPosition.Right, out var right)) {
                layout.FollowDocks(header.Host, left.Host, right.Host);
                var mode = (FrameworkElement)layout.Leading.Children[0];
                mode.SizeChanged += (_, _) => AlignSideDocks();
                AlignSideDocks();

                void AlignSideDocks() {
                    double offset = layout.Leading.Margin.Top + mode.Margin.Top + mode.ActualHeight + mode.Margin.Bottom;
                    left.Host.Margin = right.Host.Margin = new Thickness(0, offset, 0, 0);
                }
            }
            LimitDockSizes();
            if (DataContext is not PlannerDockableVM model) return;
            PropertyChangedEventManager.AddHandler(model, OnViewChanged, nameof(PlannerDockableVM.IsAtlasActive));
            ApplyDefaultOrder(model);
            var placed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (side, dock) in docks) {
                if (!model.AtlasSettings.GroupDocks.TryGetValue(side.ToString(), out var order)) continue;
                foreach (var key in order) {
                    if (groups.TryGetValue(key, out var group) && placed.Add(key))
                        Place(group, dock.Groups, dock.Groups.Children.Count);
                }
            }

            void RegisterDock(DockPosition position, ScrollViewer host, Panel panel) {
                docks.Add(position, (host, panel));
                foreach (var child in panel.Children.OfType<FrameworkElement>()) {
                    Register(child);
                    // Atlas Colours starts in the Display Palette footer and can be docked independently.
                    if (child is ControlGroup { FooterContent: Panel nested }) {
                        foreach (var subgroup in nested.Children.OfType<FrameworkElement>()) Register(subgroup);
                    }
                }
            }
        }

        private void OnViewChanged(object sender, PropertyChangedEventArgs args) =>
            ApplyDefaultOrder((PlannerDockableVM)sender);

        private void ApplyDefaultOrder(PlannerDockableVM model) {
            // Moving a title saves the whole layout. Never reorder user placements.
            if (model.AtlasSettings.GroupDocks.Count != 0 || !docks.TryGetValue(DockPosition.Top, out var dock)) return;
            var panel = dock.Groups;
            string[] order = model.IsAtlasActive
                ? ["DATE", "TIME", "ZOOM", "CONSOLE", "ATLAS_OPTIONS", "PALETTE"]
                : ["DATE", "ZOOM", "TIME", "PALETTE", "CONSOLE", "ATLAS_OPTIONS"];
            int index = panel.Children.IndexOf(groups["DATE"]);
            foreach (var key in order) Place(groups[key], panel, index++);
        }

        private void Register(FrameworkElement element) {
            if (GetGroupKey(element) is { } key) groups.Add(key, element);
        }

        internal bool IsRegisteredGroup(FrameworkElement element) =>
            GetGroupKey(element) is { } key && groups.TryGetValue(key, out var registered) && registered == element;

        private void LimitDockSizes() {
            foreach (var (side, dock) in docks) {
                if (IsVertical(side))
                    dock.Host.MaxWidth = Math.Min(380, ActualWidth * .38);
                else
                    dock.Host.MaxHeight = ActualHeight * .42;
            }
        }

        private void OnTitlePress(object sender, MouseButtonEventArgs e) {
            if (e.ChangedButton != MouseButton.Left || FindTitleOwner(e.OriginalSource as DependencyObject) is not { } group ||
                !BeginDocking(group, e.GetPosition(this))) return;
            if (!CaptureMouse() || !IsMouseCaptured) {
                EndDocking(false);
                return;
            }
            dragWindow = Window.GetWindow(this);
            dragWindow?.AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnDragKeyDown), handledEventsToo: true);
            e.Handled = true;
        }

        private void OnPointerMove(object sender, MouseEventArgs e) {
            if (drag == null || !IsMouseCaptured) return;
            PreviewDocking(e.GetPosition(this));
            e.Handled = true;
        }

        private void OnPointerRelease(object sender, MouseButtonEventArgs e) {
            if (e.ChangedButton != MouseButton.Left || drag == null || !IsMouseCaptured) return;
            PreviewDocking(e.GetPosition(this));
            EndDocking(true);
            e.Handled = true;
        }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e) {
            base.OnPreviewMouseWheel(e);
            if (!IsMouseCaptured || drag?.Target is not { } target) return;
            var scroll = docks[target].Host;
            if (e.Delta > 0) scroll.LineUp();
            else scroll.LineDown();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) {
            base.OnLostMouseCapture(e);
            if (e.OriginalSource == this) EndDocking(false);
        }

        private void OnDragKeyDown(object sender, KeyEventArgs e) {
            if (e.Key != Key.Escape) return;
            EndDocking(false);
            e.Handled = true;
        }

        private static ControlGroup FindTitleOwner(DependencyObject element) {
            for (var parent = element; parent != null; parent = GetVisualParent(parent)) {
                if (parent is FrameworkElement { Name: "PART_DockTitle", TemplatedParent: ControlGroup group }) return group;
                if (parent is ControlGroup) break;
            }
            return null;
        }

        private static DependencyObject GetVisualParent(DependencyObject element) => element switch {
            Visual visual => VisualTreeHelper.GetParent(visual),
            FrameworkContentElement content => content.Parent,
            ContentElement content => ContentOperations.GetParent(content),
            _ => null,
        };

        internal bool BeginDocking(ControlGroup group, Point position) {
            if (drag != null || docks.Count != 10) return false;
            for (DependencyObject node = group; node != null && node != this; node = GetVisualParent(node)) {
                if (node is FrameworkElement { Parent: Panel parent } element && IsRegisteredGroup(element)) {
                    drag = new Drag(element, parent, parent.Children.IndexOf(element), position);
                    return true;
                }
            }
            return false;
        }

        internal void PreviewDocking(Point position) {
            if (drag == null) return;
            if (drag.Targets == null) {
                var travel = position - drag.Start;
                if (Math.Abs(travel.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(travel.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                // Keep the drop targets in place as the preview changes the size of the viewport.
                drag.Targets = DockTargets();
                if (guide == null) {
                    guide = new DockGuide { IsHitTestVisible = false };
                    SetRowSpan(guide, RowDefinitions.Count);
                    SetColumnSpan(guide, ColumnDefinitions.Count);
                    SetZIndex(guide, int.MaxValue);
                    Children.Add(guide);
                }
                guide.Visibility = Visibility.Visible;
            }
            drag.Target = TargetAt(position);
            FrameworkElement activeHost = null;
            if (drag.Target is { } side) {
                var panel = docks[side].Groups;
                activeHost = panel;
                var point = TranslatePoint(position, panel);
                if (drag.Group.Parent != panel || !LayoutInformation.GetLayoutSlot(drag.Group).Contains(point))
                    Place(drag.Group, panel, InsertionIndex(panel, point, IsVertical(side)));
            }
            guide.ShowTargets(drag.Targets, drag.Target, activeHost);
        }

        private DockPosition? TargetAt(Point position) {
            if (!new Rect(RenderSize).Contains(position)) return null;
            foreach (var (side, area) in drag.Targets) {
                if (area.Contains(position)) return side;
            }
            // Docked groups can extend beyond the fixed drop guides as their panels wrap or expand.
            foreach (var (side, dock) in docks) {
                if (Contains(dock.Host, position) && Contains(dock.Groups, position)) return side;
            }
            return null;

            bool Contains(FrameworkElement host, Point cursor) =>
                host.ActualWidth > 0 && host.ActualHeight > 0 &&
                new Rect(host.TranslatePoint(new Point(), this), host.RenderSize).Contains(cursor);
        }

        internal void EndDocking(bool accept) {
            if (drag == null) return;
            var finished = drag;
            drag = null;
            if (guide != null) {
                guide.Visibility = Visibility.Collapsed;
                guide.ShowTargets(null, null, null);
            }
            if (dragWindow != null) {
                dragWindow.RemoveHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnDragKeyDown));
                dragWindow = null;
            }
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (!accept || finished.Target == null) {
                // Place uses the destination index before removing the item from its current panel.
                int index = finished.OriginalIndex;
                if (finished.Group.Parent == finished.OriginalDock &&
                    finished.OriginalDock.Children.IndexOf(finished.Group) < index) index++;
                Place(finished.Group, finished.OriginalDock, index);
                return;
            }
            if (finished.Group.Parent == finished.OriginalDock &&
                finished.OriginalDock.Children.IndexOf(finished.Group) == finished.OriginalIndex) return;
            if (DataContext is PlannerDockableVM model)
                model.AtlasSettings.SaveGroupDocks(docks.ToDictionary(dock => dock.Key.ToString(), dock =>
                    dock.Value.Groups.Children.Cast<UIElement>().Select(GetGroupKey).Where(key => key != null).ToArray()));
        }

        private Dictionary<DockPosition, Rect> DockTargets() {
            double width = ActualWidth;
            double height = ActualHeight;
            double top = Math.Min(40, EdgeBand(docks[DockPosition.Top].Host.ActualHeight, height));
            double bottom = EdgeBand(docks[DockPosition.Bottom].Host.ActualHeight, height);
            double left = EdgeBand(docks[DockPosition.Left].Host.ActualWidth, width);
            double right = EdgeBand(docks[DockPosition.Right].Host.ActualWidth, width);
            double centerWidth = Math.Min(240, width / 3);
            var header = (TopDockLayout)docks[DockPosition.Top].Host.Content;
            double centerLeft = header.CenterLine(width) - centerWidth / 2;
            double centerRight = centerLeft + centerWidth;
            double sideStart = Math.Max(top, docks[DockPosition.Left].Host.Margin.Top);
            double sideHeight = Math.Max(0, height - sideStart - bottom) / 3;
            return new() {
                [DockPosition.Top] = new Rect(0, 0, centerLeft, top),
                [DockPosition.TopCenter] = new Rect(centerLeft, 0, centerWidth, top),
                [DockPosition.TopRight] = new Rect(centerRight, 0, width - centerRight, top),
                [DockPosition.Bottom] = new Rect(0, height - bottom, width, bottom),
                [DockPosition.Left] = Side(0, left, 0),
                [DockPosition.LeftCenter] = Side(0, left, 1),
                [DockPosition.LeftBottom] = Side(0, left, 2),
                [DockPosition.Right] = Side(width - right, right, 0),
                [DockPosition.RightCenter] = Side(width - right, right, 1),
                [DockPosition.RightBottom] = Side(width - right, right, 2),
            };

            Rect Side(double x, double railWidth, int band) => new(x, sideStart + band * sideHeight, railWidth, sideHeight);
        }

        private static double EdgeBand(double actual, double extent) => Math.Clamp(actual, Math.Min(30, extent * .25), extent * .44);
        private static bool IsVertical(DockPosition side) => side is
            DockPosition.Left or DockPosition.LeftCenter or DockPosition.LeftBottom or
            DockPosition.Right or DockPosition.RightCenter or DockPosition.RightBottom;

        private int InsertionIndex(Panel panel, Point point, bool vertical) {
            for (int i = 0; i < panel.Children.Count; i++) {
                if (panel.Children[i] is not FrameworkElement { IsVisible: true } child ||
                    child == drag.Group || GetGroupKey(child) == null) continue;
                var slot = LayoutInformation.GetLayoutSlot(child);
                double middle = panel is CenteredDockGroups
                    ? child.TranslatePoint(new Point(child.ActualWidth / 2, 0), panel).X
                    : slot.X + slot.Width / 2;
                bool before = vertical ? point.Y < slot.Y + slot.Height / 2 :
                    point.Y < slot.Y || point.Y <= slot.Bottom && point.X < middle;
                if (before) return i;
            }
            return panel.Children.Count;
        }

        private static void Place(FrameworkElement element, Panel panel, int index) {
            if (element.Parent is Panel old) {
                int previous = old.Children.IndexOf(element);
                if (old == panel) {
                    if (previous < index) index--;
                    if (previous == index) return;
                }
                old.Children.RemoveAt(previous);
            }
            panel.Children.Insert(index, element);
        }

        private sealed class DockGuide : FrameworkElement {
            private Dictionary<DockPosition, Rect> targets;
            private DockPosition? active;
            private FrameworkElement activeHost;

            public void ShowTargets(Dictionary<DockPosition, Rect> targets, DockPosition? active, FrameworkElement host) {
                if (activeHost != host) {
                    if (activeHost != null) activeHost.SizeChanged -= OnHostSizeChanged;
                    activeHost = host;
                    if (activeHost != null) activeHost.SizeChanged += OnHostSizeChanged;
                }
                if (this.targets == targets && this.active == active) return;
                this.targets = targets;
                this.active = active;
                InvalidateVisual();
            }

            private void OnHostSizeChanged(object sender, SizeChangedEventArgs e) => InvalidateVisual();

            protected override void OnRender(DrawingContext dc) {
                if (targets == null) return;
                var brush = TryFindResource("PrimaryBrush") as Brush ?? SystemColors.HighlightBrush;
                foreach (var (side, rect) in targets) {
                    bool selected = side == active;
                    var box = selected && activeHost is { ActualWidth: > 4, ActualHeight: > 4 }
                        ? new Rect(activeHost.TranslatePoint(new Point(), this), activeHost.RenderSize) : rect;
                    if (box.Width < 4 || box.Height < 4) continue;
                    box.Inflate(-2, -2);
                    dc.PushOpacity(selected ? .75 : .30);
                    dc.DrawRoundedRectangle(null, new Pen(brush, selected ? 2 : 1), box, 3, 3);
                    dc.Pop();
                }
            }
        }
    }
}
