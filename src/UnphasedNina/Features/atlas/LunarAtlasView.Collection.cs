// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    private void ShowCollectionImport(Window owner, string zipPath) {
        var dialog = CreateCollectionDialog(owner, zipPath);
        dialog.ShowDialog();
    }

    internal Window CreateCollectionDialog(Window owner, string zipPath) {
        var dialog = new Window {
            Owner = owner, Title = "Import Image Cache bundle", ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Min(610, SystemParameters.WorkArea.Width), SizeToContent = SizeToContent.Height,
            MaxHeight = SystemParameters.WorkArea.Height * .9,
            Background = TryFindResource("BackgroundBrush") as Brush ?? SystemColors.WindowBrush,
            Foreground = TryFindResource("PluginText") as Brush ?? TryFindResource("PrimaryBrush") as Brush ?? SystemColors.WindowTextBrush
        };
        var layout = new DockPanel { Margin = new Thickness(18) };
        dialog.Content = layout;
        TextBlock Text(string value) => new() { Text = value, Foreground = dialog.Foreground,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var intro = Text("Choose the image caches to import. Installed caches start unchecked. Selecting one replaces it and keeps a backup.");
        intro.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(intro, Dock.Top);
        layout.Children.Add(intro);
        var bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        layout.Children.Add(bottom);
        var status = Text("");
        status.Margin = new Thickness(0, 12, 0, 12);
        bottom.Children.Add(status);
        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var accept = new Button { Content = "Import selected", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 5, 12, 5) };
        buttons.Children.Add(accept);
        buttons.Children.Add(cancel);
        bottom.Children.Add(buttons);
        var rows = new StackPanel();
        layout.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var targets = new Dictionary<string, GoldenSampleCollection.Destination>();
        var checks = new Dictionary<string, CheckBox>();
        var packs = GoldenSampleCollection.Packs;
        GoldenSampleCollection.Pack[] Selected() => packs.Where(p => checks[p.Body].IsChecked == true).ToArray();
        void Update() {
            var selected = Selected();
            accept.IsEnabled = selected.Length > 0;
            status.Text = selected.Length == 0 ? "Select at least one cache." :
                $"{selected.Length} of {packs.Length} selected · {SizeLabel(selected.Sum(p => p.Expanded))} installed · " +
                $"{SizeLabel(GoldenSampleCollection.RequiredSpace(selected))} free space needed";
        }
        foreach (var pack in packs) {
            var id = pack.Body;
            var folder = id switch { "lunar" => LunarAtlasAssets.InstalledFolder, "mars" => marsFolder, _ => RasterFolder(id) };
            bool existing = Directory.Exists(folder);
            targets.Add(id, new(folder, existing));
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var check = new CheckBox { Content = BodyName(id), Width = 128, Foreground = dialog.Foreground,
                IsChecked = !existing, VerticalAlignment = VerticalAlignment.Center };
            checks.Add(id, check);
            check.Checked += (_, _) => Update();
            check.Unchecked += (_, _) => Update();
            row.Children.Add(check);
            var size = Text(SizeLabel(pack.Bytes));
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            var label = Text(pack.Description + (existing ? " · Installed" : ""));
            label.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(label);
            rows.Children.Add(row);
        }
        Update();
        CancellationTokenSource running = null;
        void RequestCancel() {
            running?.Cancel();
            cancel.IsEnabled = false;
            status.Text = "Cancelling import…";
        }
        dialog.Closing += (_, e) => {
            if (running == null) return;
            e.Cancel = true;
            RequestCancel();
        };
        cancel.Click += (_, _) => { if (running != null) RequestCancel(); };
        accept.Click += async (_, _) => {
            if (changingCache || running != null) return;
            var selection = Selected().ToDictionary(p => p.Body, p => targets[p.Body]);
            using var source = new CancellationTokenSource();
            running = source;
            rows.IsEnabled = accept.IsEnabled = cancel.IsCancel = false;
            var progress = new Progress<string>(message => {
                if (running == source && !source.IsCancellationRequested) status.Text = message;
            });
            List<GoldenSampleCollection.Receipt> receipts = null;
            BeginCacheChange("Verifying Image Cache bundle…");
            try {
                receipts = await ChangeCache(() => GoldenSampleCollection.Install(zipPath, selection, progress, source.Token));
            } catch (OperationCanceledException) when (source.IsCancellationRequested) {
                status.Text = "Cancelled. No installed cache was changed.";
            } catch (Exception error) when (IsCacheError(error)) {
                ReportCacheError(dialog, "Image Cache bundle import failed", error);
                status.Text = "Could not import the collection. Check the reported error before retrying.";
            } finally {
                running = null;
                rows.IsEnabled = accept.IsEnabled = cancel.IsCancel = cancel.IsEnabled = true;
                EndCacheChange(refreshCache: receipts != null);
            }
            if (receipts == null) return;
            dialog.DialogResult = true;
            var backups = receipts.Where(r => r.Backup != null).Select(r => r.Backup).ToArray();
            string message = "Imported " + string.Join(", ", receipts.Select(r => BodyName(r.Body))) + ".";
            if (backups.Length > 0) message += "\n\nPrevious caches saved at:\n" + string.Join("\n", backups);
            ShowCacheMessage(owner, message, "Image Cache bundle", MessageBoxImage.Information);
        };
        return dialog;
    }
}
