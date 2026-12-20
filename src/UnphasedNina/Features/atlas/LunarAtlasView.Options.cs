// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    private (ToggleButton Button, FrameworkElement Body)[] sections;

    private void InitializeSections() {
        sections = [
            (ImageSection, ImageDrawer), (LightingSection, LightingDrawer),
            (LabelsSection, LabelsDrawer), (TerrainSection, TerrainDrawer),
            (RingsSection, RingsDrawer), (SourcesSection, MercuryCredit)
        ];
        UpdateSections();
    }

    private void UpdateSections() {
        LightingSection.Visibility = LabelsSection.Visibility = !mercury ? Visibility.Visible : Visibility.Collapsed;
        TerrainSection.Visibility = mars ? Visibility.Visible : Visibility.Collapsed;
        RingsSection.Visibility = mercury && rasterId == "saturn" ? Visibility.Visible : Visibility.Collapsed;
        SourcesSection.Visibility = mercury ? Visibility.Visible : Visibility.Collapsed;
        ResetAtlasOptions.Visibility = !mercury ? Visibility.Visible : Visibility.Collapsed;
        if (switchingBody) ShowSection(null);
    }

    private void OnSectionClick(object sender, RoutedEventArgs e) {
        var button = (ToggleButton)sender;
        ShowSection(button.IsChecked == true ? button : null);
    }

    private void ShowSection(ToggleButton selected) {
        foreach (var (button, body) in sections) {
            button.IsChecked = button == selected;
            body.Visibility = button == selected ? Visibility.Visible : Visibility.Collapsed;
        }
        SliderBox.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnOptionKey(object sender, KeyEventArgs e) {
        if (e.Key != Key.Escape || SliderBox.Visibility != Visibility.Visible) return;
        var active = sections.First(s => s.Button.IsChecked == true).Button;
        ShowSection(null);
        active.Focus();
        e.Handled = true;
    }
}

// Use the available dock width, not the width of the monitor. A set of four
// editors wraps as two balanced rows instead of leaving the last one alone.
public sealed class ImageAdjustmentPanel : Panel {
    private int columns;
    private double height;

    protected override Size MeasureOverride(Size availableSize) {
        int count = InternalChildren.Cast<UIElement>().Count(c => c.Visibility != Visibility.Collapsed);
        if (count == 0) return default;
        double width = Math.Min(availableSize.Width, count * 500d);
        columns = Math.Clamp((int)(width / 218), 1, count);
        if (count == 4 && columns == 3) columns = 2;
        height = 0;
        foreach (UIElement child in InternalChildren) {
            if (child.Visibility == Visibility.Collapsed) continue;
            child.Measure(new Size(width / columns, double.PositiveInfinity));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(width, height * ((count + columns - 1) / columns));
    }

    protected override Size ArrangeOverride(Size finalSize) {
        if (columns == 0) return finalSize;
        double width = Math.Min(finalSize.Width / columns, 500);
        int i = 0;
        foreach (UIElement child in InternalChildren) {
            if (child.Visibility == Visibility.Collapsed) continue;
            child.Arrange(new Rect(i % columns * width, i / columns * height, width, height));
            i++;
        }
        return finalSize;
    }
}
