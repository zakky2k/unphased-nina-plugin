// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Windows;
using System.Windows.Media;

namespace Zakfo.Unphased.Features.planner;

// Listen to N.I.N.A. resources without shadowing them. Only native control text and
// selection fills consume the local aliases. Charts and map pixels keep their colours.
public static class PluginContrast {
    private static readonly DependencyProperty[] Inputs = {
        Watch("BackgroundBrush"), Watch("PrimaryBrush"), Watch("SecondaryBrush"),
        Watch("SecondaryBackgroundBrush"), Watch("ButtonBackgroundBrush"), Watch("ButtonForegroundBrush")
    };
    private static DependencyProperty Watch(string name) =>
        DependencyProperty.RegisterAttached(name, typeof(Brush), typeof(PluginContrast),
            new FrameworkPropertyMetadata(null, (d, _) => Refresh((FrameworkElement)d)));

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(PluginContrast), new PropertyMetadata(false, (d, e) => {
            var root = (FrameworkElement)d;
            foreach (var input in Inputs) {
                if ((bool)e.NewValue) root.SetResourceReference(input, input.Name);
                else root.ClearValue(input);
            }
        }));
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void Refresh(FrameworkElement root) =>
        Apply(root.Resources, key => root.TryFindResource(key) as Brush);

    internal static void Apply(ResourceDictionary resources, Func<string, Brush> find) {
        var paper = find("BackgroundBrush") as SolidColorBrush;
        var primary = find("PrimaryBrush") as SolidColorBrush;
        var accent = find("SecondaryBrush") as SolidColorBrush ?? primary;
        var selection = find("SecondaryBackgroundBrush") as SolidColorBrush ?? paper;
        var button = find("ButtonBackgroundBrush") as SolidColorBrush ?? paper;
        var caption = find("ButtonForegroundBrush") as SolidColorBrush ?? primary;
        if (paper == null || primary == null) return;

        // N.I.N.A. Dark is also the planner's local night vision override.
        bool night = paper.Color == Color.FromRgb(2, 1, 10) && primary.Color == Color.FromRgb(85, 12, 24);
        var normal = Readable(primary, paper, night);
        var label = Readable(accent, paper, night);
        resources["PluginText"] = normal;
        resources["PluginAccent"] = label;
        resources["PluginCaption"] = Readable(caption, button, night);
        // Some light themes use a very dark secondary background. Tint the row
        // towards the panel instead of inverting text as the pointer moves.
        resources["PluginSelection"] = BlendUntil(selection, paper.Color,
            fill => Contrast(normal, fill) >= 3.8 && Contrast(label, fill) >= 3.8);
    }

    private static SolidColorBrush Readable(SolidColorBrush ink, SolidColorBrush paper, bool night) {
        if (night) return Brushes.Tomato;
        // Preserve the Navy accent (4.49:1) and other readable custom colours.
        return BlendUntil(ink, Luminance(paper.Color) > .179 ? Colors.Black : Colors.White,
            candidate => Contrast(candidate, paper) >= 4.49);
    }

    private static SolidColorBrush BlendUntil(SolidColorBrush start, Color end, Func<SolidColorBrush, bool> ok) {
        if (ok(start)) return start;
        var c = start.Color;
        for (int step = 1; step <= 32; step++) {
            byte Mix(byte a, byte b) => (byte)(a + (b - a) * step / 32);
            var brush = new SolidColorBrush(Color.FromRgb(Mix(c.R, end.R), Mix(c.G, end.G), Mix(c.B, end.B)));
            if (ok(brush) || step == 32) {
                brush.Freeze();
                return brush;
            }
        }
        return start;
    }

    private static double Contrast(SolidColorBrush ink, SolidColorBrush paper) {
        var bg = paper.Color;
        double alpha = ink.Opacity * ink.Color.A / 255;
        byte Over(byte a, byte b) => (byte)Math.Round(a * alpha + b * (1 - alpha));
        var fg = ink.Color;
        double a = Luminance(Color.FromRgb(Over(fg.R, bg.R), Over(fg.G, bg.G), Over(fg.B, bg.B)));
        double b = Luminance(bg);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }

    private static double Luminance(Color c) => .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB;
}
