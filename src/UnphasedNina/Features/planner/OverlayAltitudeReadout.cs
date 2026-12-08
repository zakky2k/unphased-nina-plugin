// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Zakfo.Unphased.Features.planner;

/// <summary>Reserves the width of the widest formatted altitude so scrubbing cannot reflow the legend.</summary>
internal sealed class OverlayAltitudeReadout : Decorator {
    private readonly record struct Metrics(Typeface Typeface, double FontSize, double PixelsPerDip,
        FlowDirection Direction, TextFormattingMode Formatting, CultureInfo TextCulture, string Minus, string Separator);

    private static readonly ConcurrentDictionary<Metrics, double> Widths = new();

    protected override Size MeasureOverride(Size constraint) {
        if (Child is not TextBlock text) return base.MeasureOverride(constraint);
        var culture = CultureInfo.CurrentCulture;
        var metrics = new Metrics(new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize, VisualTreeHelper.GetDpi(text).PixelsPerDip, text.FlowDirection,
            TextOptions.GetTextFormattingMode(text), text.Language.GetSpecificCulture(),
            culture.NumberFormat.NegativeSign, culture.NumberFormat.NumberDecimalSeparator);
        double width = Widths.GetOrAdd(metrics, static (key, formatCulture) => MaximumWidth(key, formatCulture), culture);
        double available = Math.Min(width, constraint.Width);
        var desired = base.MeasureOverride(new Size(available, constraint.Height));
        return new Size(available, desired.Height);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateMeasure();
    }

    private static double MaximumWidth(Metrics metrics, CultureInfo culture) {
        double width = 0;
        // Include every displayed tenth because the theme can use proportional digits.
        for (int tenths = -900; tenths <= 900; tenths++) {
            string value = OverlayLegendEntry.FormatAltitude(tenths / 10d, culture);
            var measured = new FormattedText(value, metrics.TextCulture, metrics.Direction, metrics.Typeface,
                metrics.FontSize, Brushes.Transparent, null, metrics.Formatting, metrics.PixelsPerDip);
            width = Math.Max(width, measured.WidthIncludingTrailingWhitespace);
        }
        return Math.Ceiling(width);
    }
}
