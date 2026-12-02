// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Zakfo.Unphased.Features.atlas {
    public partial class LunarAtlasView {
        private MenuItem CacheTransferMenu(Button button) {
            var group = MenuEntry("Cache transfer", "Move prebuilt Lunar Atlas maps and overlays between computers.");
            var export = MenuAction("Export all built caches…", "Save a Lunar Atlas cache folder to a drive you choose.",
                () => ExportAtlasCaches(button));
            export.IsEnabled = LunarAtlasCacheBundle.Installed(LunarAtlasAssets.FolderPath).Length > 0;
            group.Items.Add(export);
            group.Items.Add(MenuAction("Import built caches…", "Choose an exported folder to verify and copy its caches.",
                () => ImportAtlasCaches(button)));
            return group;
        }

        private void ExportAtlasCaches(Button button) {
            string root = LunarAtlasAssets.FolderPath;
            var files = LunarAtlasCacheBundle.Installed(root);
            if (files.Length == 0) return;
            var owner = Window.GetWindow(this);
            var picker = new OpenFolderDialog { Title = "Choose a drive or folder for the Lunar Atlas export" };
            if (picker.ShowDialog(owner) != true) return;

            var destination = Path.Combine(picker.FolderName, $"Lunar Atlas caches {DateTime.Now:yyyyMMdd-HHmmss}");
            var message = $"Export {files.Length} prebuilt cache files ({FormatBytes(files.Sum(file => file.Bytes))}) to\n{destination}\n\n"
                + "Copy the whole exported folder to move these caches to another N.I.N.A. installation.";
            if (!LunarAtlasDetailDialog.Confirm(owner, "Export Lunar Atlas caches", message, "", "Export", showSource: false)) return;
            StartDownload<double>(button, (progress, token) => LunarAtlasCacheBundle.ExportAsync(root, destination, files, progress, token),
                () => System.Windows.MessageBox.Show($"Export saved to\n{destination}", "Lunar Atlas caches exported",
                    MessageBoxButton.OK, MessageBoxImage.Information),
                "Could not export Lunar Atlas caches.", fraction => $"Exporting… {fraction:P0}", showDetails: true);
        }

        private void ImportAtlasCaches(Button button) {
            var owner = Window.GetWindow(this);
            var picker = new OpenFolderDialog { Title = "Choose the exported Lunar Atlas caches folder" };
            if (picker.ShowDialog(owner) != true) return;

            string root = LunarAtlasAssets.FolderPath;
            LunarAtlasCacheBundle.Entry[] files;
            try {
                files = LunarAtlasCacheBundle.Read(picker.FolderName);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) {
                System.Windows.MessageBox.Show("Select the exported folder containing atlas-cache-bundle.json.\n\n" + ex.Message,
                    "Could not open Lunar Atlas bundle", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var pending = LunarAtlasCacheBundle.Missing(root, files);
            if (pending.Length == 0) {
                System.Windows.MessageBox.Show("All caches in this bundle are already installed.", "Lunar Atlas",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var message = $"Verify and copy {pending.Length} cache files ({FormatBytes(pending.Sum(file => file.Bytes))}) "
                + $"from\n{picker.FolderName}\n\nto\n{root}\n\n"
                + $"{files.Length - pending.Length} already installed will be skipped. Choose which maps to use from the Atlas menus.";
            if (!LunarAtlasDetailDialog.Confirm(owner, "Import Lunar Atlas caches", message, "", "Verify and import",
                    showSource: false)) return;
            StartDownload<double>(button, (progress, token) => LunarAtlasCacheBundle.ImportAsync(picker.FolderName, root, files, progress, token),
                RefreshImportedCaches, "Could not import Lunar Atlas caches.",
                fraction => fraction >= 1 ? "Checking caches…" : $"Importing… {fraction:P0}", showDetails: true);
        }

        private void RefreshImportedCaches() {
            LunarElevation.Invalidate();
            LunarAtlasRenderer.InvalidateColor();
            if (craterCatalog == null && File.Exists(LunarAtlasAssets.RobbinsCachePath)) RefreshCraterCatalog();
            UpdateZoomCap();
            InvalidateScene();
            Status.Text = "Lunar Atlas caches imported.";
        }
    }
}
