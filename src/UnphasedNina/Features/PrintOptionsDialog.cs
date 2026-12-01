// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, you can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Zakfo.Unphased.Features {
    internal sealed record PrintOptionsControls(Window Window, StackPanel Brightness,
        RadioButton AsScreen, RadioButton Plus25, RadioButton Plus50, CheckBox LabelOverride, Button Print) {
        internal PrintOptions Chosen() => new(
            Brightness.Visibility != Visibility.Visible ? PrintBrighten.None
                : Plus50.IsChecked == true ? PrintBrighten.Medium
                : Plus25.IsChecked == true ? PrintBrighten.Light : PrintBrighten.None,
            LabelOverride.IsChecked == true);
    }

    /// <summary>
    /// The per-job print choices. Brightness belongs here rather than on the screen sliders because
    /// the same picture has to look right on a monitor and on paper, and only one of them glows.
    /// </summary>
    internal static class PrintOptionsDialog {
        internal const string LabelOverrideText =
            "Label override - increase size and contrast of the feature labels.";

        internal static PrintOptions? Show(Window? owner, bool offerBrightness, PrintOptions initial) {
            var built = Build(owner, offerBrightness, initial);
            return built.Window.ShowDialog() == true ? built.Chosen() : null;
        }

        internal static PrintOptionsControls Build(Window? owner, bool offerBrightness, PrintOptions initial) {
            var window = new Window {
                Title = "Print options", SizeToContent = SizeToContent.WidthAndHeight, MinWidth = 380,
                MaxWidth = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Owner = owner
            };
            var background = Application.Current?.TryFindResource("BackgroundBrush") as Brush;
            var foreground = Application.Current?.TryFindResource("PrimaryBrush") as Brush;
            if (background != null) window.Background = background;
            if (foreground != null) window.Foreground = foreground;

            var body = new StackPanel { Margin = new Thickness(14) };
            var brightness = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            brightness.Children.Add(Header("Brightness on paper"));
            var asScreen = Radio("Print as on screen", PrintBrighten.None == initial.Brighten);
            var plus25 = Radio("Lighten by 25 %", PrintBrighten.Light == initial.Brighten);
            var plus50 = Radio("Lighten by 50 %", PrintBrighten.Medium == initial.Brighten);
            foreach (var radio in new[] { asScreen, plus25, plus50 }) brightness.Children.Add(radio);
            brightness.Children.Add(new TextBlock {
                Text = "Paper is lit by the room, not from behind, so the moon prints darker than it "
                    + "looks - a photograph most of all, but the flat map's grey fills do the same. "
                    + "Lightening lifts the ground the picture stands on by exactly that much: every "
                    + "tone rises by the same proportion, so the day/night difference stays as deep as "
                    + "the shadow slider sets it. The outlines, grid and labels are drawn back on top "
                    + "exactly as they are.",
                TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 6, 0, 0),
                Opacity = .75
            });
            brightness.Visibility = offerBrightness ? Visibility.Visible : Visibility.Collapsed;
            body.Children.Add(brightness);

            var labels = new CheckBox {
                Content = LabelOverrideText, IsChecked = initial.LabelOverride,
                FontSize = 12, Margin = new Thickness(0, 0, 0, 4)
            };
            body.Children.Add(labels);
            body.Children.Add(new TextBlock {
                Text = "A printed picture is scaled down to fit the page, so labels drawn for a monitor "
                    + "come out too small. This draws them larger, with the padding, border and solid "
                    + "background the night chart uses, above the crater outlines.",
                TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 0, 0, 12),
                Opacity = .75
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var print = new Button { Content = "Print", IsDefault = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 4, 14, 4) };
            print.Click += (_, _) => window.DialogResult = true;
            actions.Children.Add(print);
            actions.Children.Add(cancel);
            body.Children.Add(actions);

            window.Content = body;
            return new PrintOptionsControls(window, brightness, asScreen, plus25, plus50, labels, print);
        }

        private static TextBlock Header(string text) => new() {
            Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4)
        };

        private static RadioButton Radio(string text, bool isChecked) => new() {
            Content = text, IsChecked = isChecked, FontSize = 12, Margin = new Thickness(0, 2, 0, 2)
        };
    }
}
