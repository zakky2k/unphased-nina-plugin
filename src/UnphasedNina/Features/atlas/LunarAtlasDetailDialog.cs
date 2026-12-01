// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Zakfo.Unphased.Features.atlas {
    /// <summary>
    /// Modal information window shown when an optional NASA detail button is pressed. It states
    /// what is fetched, from where, what is kept on disk afterwards, and what removing an installed
    /// cache gives back, and only proceeds on an explicit press. The source link and the local
    /// folder are selectable boxes with a copy button beside each, because the manual route asks
    /// the observer to carry both values into a browser and into File Explorer.
    /// <para>
    /// The two rows are optional, because the same window now fronts three different decisions. A
    /// download shows both. A hand-fetched file that is already on disk shows neither: by then the
    /// body names the exact file, and a link to fetch it again next to a "Verify and install" button
    /// only invites doubt. A removal shows both as before.
    /// </para>
    /// </summary>
    internal static class LunarAtlasDetailDialog {
        internal static bool Confirm(Window? owner, string title, string message, string url,
            string primaryText, bool showSource = true, string folderLabel = "Local folder:") {
            var window = Build(title, message, url, primaryText, showSource, folderLabel);
            window.Owner = owner;
            return window.ShowDialog() == true;
        }

        internal static Window Build(string title, string message, string url, string primaryText,
            bool showSource = true, string folderLabel = "Local folder:") {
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

            if (!showSource) {
                Buttons(window, body, primaryText);
                window.Content = body;
                return window;
            }

            body.Children.Add(new TextBlock {
                Text = "Download source (copy it below to fetch the file yourself):",
                Margin = new Thickness(0, 0, 0, 4)
            });
            body.Children.Add(CopyRow(url,
                "Copies the download link. Paste it into your browser to fetch the file yourself.",
                new Thickness(0, 0, 0, 8)));

            body.Children.Add(new TextBlock {
                Text = folderLabel, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4)
            });
            body.Children.Add(CopyRow(LunarAtlasAssets.FolderPath,
                "Copies the folder where this map is kept, to paste into File Explorer.",
                new Thickness(0, 0, 0, 10)));

            Buttons(window, body, primaryText);
            window.Content = body;
            return window;
        }

        private static void Buttons(Window window, StackPanel body, string primaryText) {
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
        }

        /// <summary>
        /// A read-only box that can still be selected and dragged over, with a copy button docked to
        /// its right. The box is there so the value stays readable and selectable when the clipboard
        /// is unavailable; the button is there so nobody has to drag-select a two-hundred-character URL.
        /// </summary>
        private static DockPanel CopyRow(string text, string tip, Thickness margin) {
            var box = new TextBox {
                Text = text, IsReadOnly = true, IsReadOnlyCaretVisible = true, TextWrapping = TextWrapping.Wrap,
                BorderThickness = new Thickness(1), Padding = new Thickness(4, 2, 4, 2),
            };
            var button = CopyButton(text, tip, box);
            DockPanel.SetDock(button, Dock.Right);
            button.Margin = new Thickness(6, 0, 0, 0);
            var row = new DockPanel { LastChildFill = true, Margin = margin };
            row.Children.Add(button);
            row.Children.Add(box);
            return row;
        }

        // Drawn, not an icon font: the glyph has to look the same on a MeLE with no Segoe MDL2 assets.
        private const string BackData = "M6.5 3.5 H14.5 V11.5";
        private const string FrontData = "M3.5 6.5 H11.5 V14.5 H3.5 Z";
        private const string TickData = "M4 9.5 L7.5 13 L14 5";

        private static Button CopyButton(string text, string tip, TextBox box) {
            var ink = Opaque(Application.Current?.TryFindResource("PrimaryBrush"), Colors.Gainsboro);
            var paper = Opaque(Application.Current?.TryFindResource("BackgroundBrush"), Colors.Transparent);
            var sheets = new Canvas {
                Width = 18, Height = 18,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            sheets.Children.Add(Stroke(BackData, ink, null));
            sheets.Children.Add(Stroke(FrontData, ink, paper));
            var button = new Button {
                Content = sheets, Width = 30, Height = 26, Tag = text,
                // The stock button paints a light plate, which swallows a mid-tone glyph on any theme, so
                // the button takes the dialog's own surface and keeps only an outline as the affordance.
                Background = paper, BorderBrush = ink, BorderThickness = new Thickness(1),
                ToolTip = new TextBlock { Text = tip, TextWrapping = TextWrapping.Wrap, MaxWidth = 300 },
            };
            ToolTipService.SetInitialShowDelay(button, 350);
            button.Click += (_, _) => {
                try {
                    Clipboard.SetText(text);
                } catch (ExternalException) {
                    // Another process is holding the clipboard. Selecting the text keeps the manual
                    // route working with Ctrl+C instead of leaving the press looking like it did nothing.
                    box.Focus();
                    box.SelectAll();
                    return;
                }
                // A copy with no feedback is indistinguishable from a dead button, so the glyph
                // answers with a tick for a moment and then returns.
                button.Content = Stroke(TickData, ink, null);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.1) };
                timer.Tick += (_, _) => { button.Content = sheets; timer.Stop(); };
                timer.Start();
            };
            return button;
        }

        private static Path Stroke(string data, Brush ink, Brush? fill) => new Path {
            Data = Geometry.Parse(data), Stroke = ink, StrokeThickness = 1.3, Fill = fill,
            StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.None,
        };

        /// <summary>
        /// A theme resource can exist and still carry no alpha, which leaves anything drawn with it
        /// invisible - that is what hid this glyph in the test host. Only a genuinely opaque brush is
        /// accepted; a neutral one stands in otherwise, so the glyph is always able to be seen.
        /// </summary>
        private static Brush Opaque(object? resource, Color fallback) {
            if (resource is SolidColorBrush brush && brush.Color.A > 32 && brush.Opacity > .2) return brush;
            var neutral = new SolidColorBrush(fallback);
            neutral.Freeze();
            return neutral;
        }
    }
}
