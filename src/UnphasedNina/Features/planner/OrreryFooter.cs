// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using System.Windows;
using System.Windows.Controls;

namespace Zakfo.Unphased.Features.planner;

// DockPanel measures the footer first. Reserve at least half the available
// height for the scene even under extreme font or dock constraints.
public sealed class OrreryFooterScroll : ScrollViewer {
    protected override Size MeasureOverride(Size available) =>
        base.MeasureOverride(new Size(available.Width, available.Height / 2));
}

public sealed class OrreryFooter : Panel {
    private const double Gap = 12;
    private bool compact;

    protected override Size MeasureOverride(Size available) {
        var stamp = Children[0];
        var atlas = Children[1];
        var readout = (Button)Children[2];
        var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
        stamp.Measure(unlimited);
        atlas.Measure(unlimited);
        double ends = stamp.DesiredSize.Width + atlas.DesiredSize.Width + Gap;
        // Changing status text must not move the controls on every frame.
        compact = ends + 16 * readout.FontSize > available.Width;
        if (compact) {
            double height = 0;
            foreach (UIElement child in Children) {
                child.Measure(available);
                height += child.DesiredSize.Height;
            }
            return new Size(available.Width, height);
        }
        readout.Measure(new Size(available.Width - ends, available.Height));
        return new Size(ends + readout.DesiredSize.Width, Math.Max(readout.DesiredSize.Height,
            Math.Max(stamp.DesiredSize.Height, atlas.DesiredSize.Height)));
    }

    protected override Size ArrangeOverride(Size size) {
        if (compact) {
            double top = 0;
            foreach (UIElement child in Children) {
                child.Arrange(new Rect(0, top, size.Width, child.DesiredSize.Height));
                top += child.DesiredSize.Height;
            }
        } else {
            double left = Children[0].DesiredSize.Width;
            double right = size.Width - Children[1].DesiredSize.Width;
            Children[0].Arrange(new Rect(0, 0, left, size.Height));
            Children[1].Arrange(new Rect(right, 0, Children[1].DesiredSize.Width, size.Height));
            Children[2].Arrange(new Rect(left + Gap, 0, Math.Max(0, right - left - Gap), size.Height));
        }
        return size;
    }
}
