// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using NINA.Core.Utility;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Features.settings {
    public partial class LunarAtlasCacheSettings : System.Windows.Controls.UserControl {
        private CancellationTokenSource transfer;

        public LunarAtlasCacheSettings() => InitializeComponent();

        private async void ExportCaches(object sender, RoutedEventArgs e) {
            string root = LunarAtlasAssets.FolderPath;
            var files = LunarAtlasCacheBundle.Installed(root);
            if (files.Length == 0) {
                TransferStatus.Text = "Install a map or overlay in Lunar Atlas before exporting.";
                return;
            }
            var owner = Window.GetWindow(this);
            var picker = new OpenFolderDialog { Title = "Choose a drive or folder for the Lunar Atlas export" };
            if (picker.ShowDialog(owner) != true) return;
            string destination = Path.Combine(picker.FolderName, $"Lunar Atlas caches {DateTime.Now:yyyyMMdd-HHmmss}");
            if (!LunarAtlasDetailDialog.Confirm(owner, "Export Lunar Atlas caches",
                    $"Copy {files.Length} cache files ({Size(files)}) to\n{destination}", "", "Export", showSource: false)) return;
            await RunTransfer((progress, token) => LunarAtlasCacheBundle.ExportAsync(root, destination, files, progress, token),
                "Exporting", $"Export saved to {destination}");
        }

        private async void ImportCaches(object sender, RoutedEventArgs e) {
            var owner = Window.GetWindow(this);
            var picker = new OpenFolderDialog { Title = "Choose the exported Lunar Atlas caches folder" };
            if (picker.ShowDialog(owner) != true) return;
            string root = LunarAtlasAssets.FolderPath, bundle = picker.FolderName;
            LunarAtlasCacheBundle.Entry[] files;
            try {
                files = LunarAtlasCacheBundle.Read(bundle);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) {
                TransferStatus.Text = "Select the folder containing atlas-cache-bundle.json. " + ex.Message;
                return;
            }

            var pending = LunarAtlasCacheBundle.Missing(root, files);
            string message = pending.Length == 0 ? "All caches in this bundle are already installed."
                : $"Verify and copy {pending.Length} cache files ({Size(pending)}). {files.Length - pending.Length} already installed will be skipped.";
            if (!LunarAtlasDetailDialog.Confirm(owner, "Import Lunar Atlas caches",
                    message + "\n\nUse the best installed maps after import, with WAC 304 ppd preferred where available.",
                    "", "Import and activate", showSource: false)) return;
            await RunTransfer((progress, token) => LunarAtlasCacheBundle.ImportAsync(bundle, root, files, progress, token),
                "Importing", "The best installed Lunar Atlas caches are active.", LunarAtlasAssets.UseBestInstalledCaches);
        }

        private void ActivateCaches(object sender, RoutedEventArgs e) {
            if (LunarAtlasCacheBundle.Installed(LunarAtlasAssets.FolderPath).Length == 0) {
                TransferStatus.Text = "Install or import a cache first.";
                return;
            }
            try {
                LunarAtlasAssets.UseBestInstalledCaches();
                TransferStatus.Text = "The best installed Lunar Atlas caches are active.";
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                TransferStatus.Text = ex.Message;
            }
        }

        private void OpenCacheFolder(object sender, RoutedEventArgs e) {
            try {
                Directory.CreateDirectory(LunarAtlasAssets.FolderPath);
                Process.Start(new ProcessStartInfo(LunarAtlasAssets.FolderPath) { UseShellExecute = true })?.Dispose();
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) {
                TransferStatus.Text = ex.Message;
            }
        }

        private async Task RunTransfer(Func<IProgress<double>, CancellationToken, Task> run, string verb, string success,
            Action activate = null) {
            using var job = new CancellationTokenSource();
            transfer = job;
            Actions.IsEnabled = false;
            CancelTransfer.Visibility = Visibility.Visible;
            TransferStatus.Text = verb + "…";
            var progress = new Progress<double>(p => {
                if (transfer == job && !job.IsCancellationRequested)
                    TransferStatus.Text = p >= 1 && activate != null ? "Checking caches…" : $"{verb}… {p:P0}";
            });
            try {
                await Task.Run(() => run(progress, job.Token));
                activate?.Invoke();
                TransferStatus.Text = success;
            } catch (OperationCanceledException) when (job.IsCancellationRequested) {
                TransferStatus.Text = "Cache transfer cancelled.";
            } catch (Exception ex) {
                TransferStatus.Text = ex.Message;
                Logger.Error("Unphased could not transfer the Lunar Atlas caches.", ex);
            } finally {
                transfer = null;
                Actions.IsEnabled = true;
                CancelTransfer.Visibility = Visibility.Collapsed;
            }
        }

        private void Cancel(object sender, RoutedEventArgs e) => transfer?.Cancel();

        private static string Size(LunarAtlasCacheBundle.Entry[] files) {
            long bytes = files.Sum(file => file.Bytes);
            return bytes >= 1L << 30 ? $"{bytes / 1073741824d:F1} GiB" : $"{bytes / 1048576d:F0} MiB";
        }
    }
}
