// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, you can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NINA.Core.Utility;

namespace Zakfo.Unphased.Features {
    internal sealed record PrintOptionsControls(Window Window, StackPanel Brightness,
        RadioButton Plus12, RadioButton Plus25, CheckBox LabelOverride, Button Print) {
        internal PrintOptions Chosen() {
            var brighten = Brightness.Visibility != Visibility.Visible ? PrintBrighten.None
                : Plus25.IsChecked == true ? PrintBrighten.Medium : PrintBrighten.Light;
            return new PrintOptions(brighten, LabelOverride.Visibility == Visibility.Visible && LabelOverride.IsChecked == true);
        }
    }

    /// <summary>
    /// The per-job print choices. Brightness belongs here rather than on the screen sliders because
    /// the same picture has to look right on a monitor and on paper, and only one of them glows.
    /// </summary>
    internal static class PrintOptionsDialog {
        internal const string LabelOverrideText =
            "Label override - increase size and contrast of the feature labels.";

        internal static PrintOptions? Show(Window? owner, bool offerBrightness, PrintOptions initial,
            Func<PrintOptions, CancellationToken, Task<BitmapSource>> preview = null) {
            var built = Build(owner, offerBrightness, initial, preview);
            return built.Window.ShowDialog() == true ? built.Chosen() : null;
        }

        internal static PrintOptionsControls Build(Window? owner, bool offerBrightness, PrintOptions initial,
            Func<PrintOptions, CancellationToken, Task<BitmapSource>> preview = null) {
            var window = new Window {
                Title = "Print options", SizeToContent = SizeToContent.WidthAndHeight, MinWidth = 380,
                MaxWidth = preview == null ? 520 : 570, MaxHeight = SystemParameters.WorkArea.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Owner = owner
            };
            var background = (owner?.TryFindResource("BackgroundBrush") ?? Application.Current?.TryFindResource("BackgroundBrush"))
                as Brush ?? SystemColors.WindowBrush;
            var foreground = (owner?.TryFindResource("PrimaryBrush") ?? Application.Current?.TryFindResource("PrimaryBrush"))
                as Brush ?? SystemColors.WindowTextBrush;
            window.Background = background;
            window.Foreground = foreground;

            var body = new StackPanel { Margin = new Thickness(14) };
            var brightness = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            brightness.Children.Add(Header("Brightness on paper"));
            var plus12 = Radio("+12%", initial.Brighten != PrintBrighten.Medium);
            var plus25 = Radio("+25%", initial.Brighten == PrintBrighten.Medium);
            var brightnessChoices = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var radio in new[] { plus12, plus25 }) {
                radio.Margin = new Thickness(0, 2, 20, 2);
                radio.Foreground = foreground;
                brightnessChoices.Children.Add(radio);
            }
            brightness.Children.Add(brightnessChoices);
            brightness.Visibility = offerBrightness ? Visibility.Visible : Visibility.Collapsed;
            body.Children.Add(brightness);

            var labels = new CheckBox {
                Content = LabelOverrideText, IsChecked = initial.LabelOverride,
                FontSize = 12, Margin = new Thickness(0, 0, 0, 12),
                Visibility = offerBrightness ? Visibility.Collapsed : Visibility.Visible
            };
            body.Children.Add(labels);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var print = new Button { Content = "Print", IsDefault = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 4, 14, 4) };
            print.Click += (_, _) => window.DialogResult = true;
            actions.Children.Add(print);
            actions.Children.Add(cancel);
            actions.Margin = new Thickness(14, 0, 14, 14);
            var layout = new DockPanel { Background = background };
            DockPanel.SetDock(actions, Dock.Bottom);
            layout.Children.Add(actions);
            layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            window.Content = layout;
            var controls = new PrintOptionsControls(window, brightness, plus12, plus25, labels, print);
            if (preview != null) AddPreview(body, controls, preview);
            return controls;
        }

        private static void AddPreview(Panel body, PrintOptionsControls controls,
            Func<PrintOptions, CancellationToken, Task<BitmapSource>> render) {
            body.Children.Add(Header("Print preview"));
            var image = new Image { Stretch = Stretch.Uniform };
            AutomationProperties.SetName(image, "Lunar Atlas print preview");
            var status = new TextBlock {
                Text = "Preparing preview…", Foreground = Brushes.DimGray,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            var sheet = new Grid { Background = Brushes.White };
            sheet.Children.Add(image);
            sheet.Children.Add(status);
            body.Children.Add(new Border {
                Child = sheet, Width = 516, Height = 365, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1)
            });
            body.Children.Add(new TextBlock {
                Text = "A4 landscape preview. Labels follow Atlas Options. The final crop follows the selected paper.",
                TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = .75, Margin = new Thickness(0, 6, 0, 0)
            });

            var lifetime = new CancellationTokenSource();
            var token = lifetime.Token;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(85) };
            bool rendering = false, pending = false;
            void Schedule() {
                pending = true;
                if (rendering || token.IsCancellationRequested) return;
                timer.Stop();
                timer.Start();
            }
            timer.Tick += async (_, _) => {
                timer.Stop();
                pending = false;
                rendering = true;
                try {
                    var preview = await render(controls.Chosen(), token);
                    if (!token.IsCancellationRequested && !pending) {
                        image.Source = preview;
                        status.Visibility = Visibility.Collapsed;
                    }
                } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                    // Closing the dialog cancels the initial terrain render.
                } catch (Exception ex) {
                    Logger.Error("Unphased could not render the Atlas print preview.", ex);
                    if (!token.IsCancellationRequested) {
                        image.Source = null;
                        status.Text = "Preview unavailable.";
                        status.Visibility = Visibility.Visible;
                    }
                } finally {
                    rendering = false;
                    if (pending && !token.IsCancellationRequested) Schedule();
                }
            };
            controls.Window.Loaded += (_, _) => Schedule();
            controls.Window.Closed += (_, _) => {
                lifetime.Cancel();
                timer.Stop();
                lifetime.Dispose();
            };
            foreach (var radio in new[] { controls.Plus12, controls.Plus25 })
                radio.Checked += (_, _) => Schedule();
        }

        private static TextBlock Header(string text) => new() {
            Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4)
        };

        private static RadioButton Radio(string text, bool isChecked) => new() {
            Content = text, IsChecked = isChecked, FontSize = 12, Margin = new Thickness(0, 2, 0, 2)
        };
    }
}
