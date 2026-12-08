// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Controls;

namespace Zakfo.Unphased.Features.planner;

/// <summary>Arranges three independent groups in a shared scrollable side rail.</summary>
internal sealed class SideDockLayout : Panel {
    protected override Size MeasureOverride(Size available) {
        double width = 0, height = 0;
        foreach (UIElement groups in Children) {
            groups.Measure(new Size(available.Width, double.PositiveInfinity));
            width = Math.Max(width, groups.DesiredSize.Width);
            height += groups.DesiredSize.Height;
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize) {
        double top = Children[0].DesiredSize.Height;
        double middle = Children[1].DesiredSize.Height;
        double bottom = Children[2].DesiredSize.Height;
        double bottomStart = Math.Max(top + middle, finalSize.Height - bottom);
        double middleStart = Math.Clamp((finalSize.Height - middle) / 2, top, bottomStart - middle);
        Children[0].Arrange(new Rect(0, 0, finalSize.Width, top));
        Children[1].Arrange(new Rect(0, middleStart, finalSize.Width, middle));
        Children[2].Arrange(new Rect(0, bottomStart, finalSize.Width, bottom));
        return finalSize;
    }
}
