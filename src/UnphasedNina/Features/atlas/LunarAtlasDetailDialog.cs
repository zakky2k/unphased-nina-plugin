// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// Modal information window shown when an optional NASA detail button is pressed. It states
    /// what is fetched, from where (with a copyable link), what is kept on disk afterwards, and
    /// what removing an installed cache gives back, and only proceeds on an explicit press.
    /// </summary>
    internal static class LunarAtlasDetailDialog {
        internal static bool Confirm(Window? owner, string title, string message, string url, string primaryText,
            UIElement? option = null) {
            var window = Build(title, message, url, primaryText, option);
            window.Owner = owner;
            return window.ShowDialog() == true;
        }

        internal static Window Build(string title, string message, string url, string primaryText,
            UIElement? option = null) {
            var window = new Window {
                Title = title, SizeToContent = SizeToContent.WidthAndHeight, MinWidth = 380, MaxWidth = 520,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false
            };
            var background = Application.Current?.TryFindResource("BackgroundBrush") as Brush;
            if (background != null) window.Background = background;

            var body = new StackPanel { Margin = new Thickness(14) };
            var foreground = Application.Current?.TryFindResource("PrimaryBrush") as Brush;
            if (foreground != null) body.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, foreground);
            body.Children.Add(new TextBlock {
                Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
            });

            body.Children.Add(new TextBlock {
                Text = "Download source (copy it below to fetch the file yourself):",
                Margin = new Thickness(0, 0, 0, 4)
            });
            body.Children.Add(new TextBox {
                Text = url, IsReadOnly = true, IsReadOnlyCaretVisible = true, TextWrapping = TextWrapping.Wrap,
                BorderThickness = new Thickness(1), Padding = new Thickness(4, 2, 4, 2), Margin = new Thickness(0, 0, 0, 4),
            });
            body.Children.Add(new TextBlock {
                Text = "Local folder: " + LunarAtlasAssets.FolderPath,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Opacity = .75
            });

            if (option != null) body.Children.Add(option);

            var buttons = new StackPanel {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right
            };
            var primary = new Button {
                Content = new TextBlock { Text = primaryText, Margin = new Thickness(5, 0, 5, 0) },
                MinWidth = 110, Height = 32, Margin = new Thickness(0, 0, 8, 0), IsDefault = true,
            };
            primary.Click += (_, _) => window.DialogResult = true;
            buttons.Children.Add(primary);
            buttons.Children.Add(new Button {
                Content = new TextBlock { Text = "Cancel", Margin = new Thickness(5, 0, 5, 0) },
                MinWidth = 70, Height = 32, IsCancel = true,
            });
            body.Children.Add(buttons);

            window.Content = body;
            return window;
        }
    }
}

