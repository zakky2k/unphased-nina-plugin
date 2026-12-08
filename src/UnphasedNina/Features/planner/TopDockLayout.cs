// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Zakfo.Unphased.Features.planner;

/// <summary>Arranges the top docks while leaving room for the rails beneath the mode switch.</summary>
internal sealed class TopDockLayout : Panel {
    private static readonly DependencyProperty LeftDockWidthProperty = DependencyProperty.Register(
        "LeftDockWidth", typeof(double), typeof(TopDockLayout),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    private static readonly DependencyProperty RightDockWidthProperty = DependencyProperty.Register(
        "RightDockWidth", typeof(double), typeof(TopDockLayout),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    private static readonly DependencyProperty HeaderWidthProperty = DependencyProperty.Register(
        "HeaderWidth", typeof(double), typeof(TopDockLayout),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    internal LeadingDockGroups Leading => (LeadingDockGroups)Children[0];
    internal Panel Center => (Panel)Children[1];
    internal Panel Right => (Panel)Children[2];

    private double LeftWidth => (double)GetValue(LeftDockWidthProperty);
    private double RightWidth => (double)GetValue(RightDockWidthProperty);
    private bool centerBelowLeading, rightBelowLeading;

    internal void FollowDocks(FrameworkElement header, FrameworkElement left, FrameworkElement right) {
        SetBinding(HeaderWidthProperty, new Binding(nameof(ActualWidth)) { Source = header });
        SetBinding(LeftDockWidthProperty, new Binding(nameof(ActualWidth)) { Source = left });
        SetBinding(RightDockWidthProperty, new Binding(nameof(ActualWidth)) { Source = right });
    }

    internal double CenterLine(double width) {
        // A vertical header scrollbar reduces the available layout width, but the chart midpoint stays put.
        double paneWidth = Math.Max(width, (double)GetValue(HeaderWidthProperty));
        return Math.Clamp((paneWidth + LeftWidth - RightWidth) / 2, 0, width);
    }

    protected override Size MeasureOverride(Size available) {
        double width = available.Width;
        double centerLine = CenterLine(width);
        double rightEdge = RightEdge(width);
        double leftEdge = Math.Min(LeftWidth, rightEdge);
        double chartWidth = Math.Max(0, rightEdge - leftEdge);
        double symmetricWidth = double.IsFinite(width)
            ? 2 * Math.Max(0, Math.Min(centerLine - leftEdge, rightEdge - centerLine)) : width;
        Center.Measure(new Size(symmetricWidth, available.Height));
        Right.Measure(new Size(chartWidth, available.Height));
        Leading.MeasureWithInset(new Size(rightEdge, available.Height), leftEdge);
        double centerX = CenterX(width);
        double rightX = RightX(width);
        double minimumLeading = Leading.MinimumBandWidth;
        centerBelowLeading = Center.DesiredSize.Height > 0 && centerX < minimumLeading;
        rightBelowLeading = Right.DesiredSize.Height > 0 && rightX < minimumLeading;
        double leadingWidth = LeadingWidth(width);
        Leading.MeasureWithInset(new Size(leadingWidth, available.Height), leftEdge);
        var (centerY, rightY) = RowOffsets(width);
        double height = Math.Max(Leading.DesiredSize.Height, Math.Max(
            centerY + Center.DesiredSize.Height, rightY + Right.DesiredSize.Height));
        return new Size(double.IsFinite(width) ? width :
            Leading.DesiredSize.Width + Center.DesiredSize.Width + Right.DesiredSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize) {
        var (centerY, rightY) = RowOffsets(finalSize.Width);
        Leading.Arrange(new Rect(0, 0, LeadingWidth(finalSize.Width), Leading.DesiredSize.Height));
        Center.Arrange(new Rect(new Point(CenterX(finalSize.Width), centerY), Center.DesiredSize));
        Right.Arrange(new Rect(new Point(RightX(finalSize.Width), rightY), Right.DesiredSize));
        return finalSize;
    }

    private double LeadingWidth(double width) {
        double edge = RightEdge(width);
        if (Center.DesiredSize.Height > 0 && !centerBelowLeading) edge = Math.Min(edge, CenterX(width));
        if (Right.DesiredSize.Height > 0 && !rightBelowLeading) edge = Math.Min(edge, RightX(width));
        return edge;
    }

    private (double CenterY, double RightY) RowOffsets(double width) {
        if (Center.DesiredSize.Height == 0 && Right.DesiredSize.Height == 0) return (0, 0);
        double top = Leading.Margin.Top;
        double centerY = centerBelowLeading ? Leading.DesiredSize.Height + top : top;
        double rightY = rightBelowLeading ? Leading.DesiredSize.Height + top : top;
        if (Center.DesiredSize.Height > 0 && Right.DesiredSize.Height > 0 &&
            CenterX(width) + Center.DesiredSize.Width > RightX(width) &&
            centerY < rightY + Right.DesiredSize.Height)
            rightY = Math.Max(rightY, centerY + Center.DesiredSize.Height);
        return (Center.DesiredSize.Height == 0 ? 0 : centerY, Right.DesiredSize.Height == 0 ? 0 : rightY);
    }

    private double RightEdge(double width) =>
        Math.Min(width, Math.Max(0, Math.Max(width, (double)GetValue(HeaderWidthProperty)) - RightWidth));
    private double CenterX(double width) => Math.Max(0, CenterLine(width) - Center.DesiredSize.Width / 2);
    private double RightX(double width) => Math.Max(0, RightEdge(width) - Right.DesiredSize.Width);
}

/// <summary>Positions the mode switch at the left edge and wraps movable groups clear of the left rail.</summary>
internal sealed class LeadingDockGroups : WrapPanel {
    private double inset;

    internal double MinimumBandWidth {
        get {
            double groups = Children.Cast<UIElement>().Skip(1).Select(child => child.DesiredSize.Width).DefaultIfEmpty().Max();
            return Margin.Left + Margin.Right + Math.Max(Children[0].DesiredSize.Width, inset + groups);
        }
    }

    internal void MeasureWithInset(Size available, double leftEdge) {
        double nextInset = Math.Max(0, leftEdge - Margin.Left);
        if (inset != nextInset) {
            inset = nextInset;
            InvalidateMeasure();
        }
        Measure(available);
    }

    protected override Size MeasureOverride(Size available) {
        Children[0].Measure(available);
        var groupSpace = new Size(Math.Max(0, available.Width - inset), available.Height);
        foreach (UIElement child in Children.Cast<UIElement>().Skip(1)) child.Measure(groupSpace);
        return Layout(available.Width, arrange: false);
    }

    protected override Size ArrangeOverride(Size finalSize) {
        Layout(finalSize.Width, arrange: true);
        return finalSize;
    }

    private Size Layout(double width, bool arrange) {
        var mode = Children[0].DesiredSize;
        if (arrange) Children[0].Arrange(new Rect(new Point(), mode));
        double y = 0, height = mode.Height, used = mode.Width;
        double x = Math.Max(inset, mode.Width);
        foreach (UIElement child in Children.Cast<UIElement>().Skip(1)) {
            var size = child.DesiredSize;
            if (size.Height == 0) continue;
            if (height > 0 && x + size.Width > width + .01) {
                y += height;
                height = 0;
                x = inset;
            }
            if (arrange) child.Arrange(new Rect(new Point(x, y), size));
            x += size.Width;
            used = Math.Max(used, x);
            height = Math.Max(height, size.Height);
        }
        return new Size(used, y + height);
    }
}

/// <summary>Centers each row of the top dock, including when its groups wrap.</summary>
internal class CenteredDockGroups : WrapPanel {
    protected virtual double AlignRow(double spare, double leading, double trailing) =>
        (spare + trailing - leading) / 2;

    protected override Size ArrangeOverride(Size finalSize) {
        int first = 0;
        double y = 0, width = 0, height = 0;
        for (int i = 0; i < InternalChildren.Count; i++) {
            var size = InternalChildren[i].DesiredSize;
            if (width > 0 && width + size.Width > finalSize.Width) {
                PlaceRow(first, i);
                first = i;
            }
            width += size.Width;
            height = Math.Max(height, size.Height);
        }
        PlaceRow(first, InternalChildren.Count);
        return finalSize;

        void PlaceRow(int start, int end) {
            // Existing toolbar groups add right-hand spacing. Exclude the outer gaps when centering the visible row.
            double leading = 0, trailing = 0;
            bool hasVisible = false;
            for (int i = start; i < end; i++) {
                if (InternalChildren[i] is not FrameworkElement { Visibility: not Visibility.Collapsed } child) continue;
                if (!hasVisible) leading = child.Margin.Left;
                trailing = child.Margin.Right;
                hasVisible = true;
            }
            double x = Math.Max(0, AlignRow(finalSize.Width - width, leading, trailing));
            for (int i = start; i < end; i++) {
                var child = InternalChildren[i];
                child.Arrange(new Rect(x, y, child.DesiredSize.Width, height));
                x += child.DesiredSize.Width;
            }
            y += height;
            width = height = 0;
        }
    }
}

internal sealed class RightDockGroups : CenteredDockGroups {
    protected override double AlignRow(double spare, double leading, double trailing) => spare + trailing;
}
