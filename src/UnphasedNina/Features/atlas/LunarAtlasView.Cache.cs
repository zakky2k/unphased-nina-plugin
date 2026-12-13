// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Text.Json;
using System.Windows;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    private bool changingCache;

    private async void OnImportCache(object sender, RoutedEventArgs args) {
        if (changingCache) return;
        var picker = new Microsoft.Win32.OpenFileDialog {
            Title = "Import an Unphased image cache",
            Filter = "Unphased cache ZIP (*.zip)|*.zip",
            CheckFileExists = true
        };
        var owner = Window.GetWindow(this);
        if ((owner == null ? picker.ShowDialog() : picker.ShowDialog(owner)) != true) return;
        string zipPath = picker.FileName;

        BeginCacheChange("Verifying image cache ZIP…");
        var progress = new Progress<string>(name => {
            if (changingCache) Status.Text = $"Verifying cache file {name}…";
        });
        AtlasCachePackage.Result result;
        try {
            result = await ChangeCache(() => AtlasCachePackage.Install(zipPath, LunarAtlasAssets.InstalledFolder,
                MarsCache.InstalledFolder, progress));
        } catch (Exception error) when (IsCacheError(error)) {
            ReportCacheError(owner, "Image cache import failed", error);
            return;
        } finally {
            EndCacheChange(refreshCache: true);
        }
        string message = result.Mars
            ? $"Imported “{result.Label}” into the Mars cache. Choose Mars in Atlas Options to view it."
            : $"“{result.Label}” is now the active image cache.";
        if (result.PreviousCache != null)
            message += $"\n\nThe previous cache was saved at:\n{result.PreviousCache}";
        ShowCacheMessage(owner, message, "Import image cache", MessageBoxImage.Information);
    }

    private async void OnDeleteCache(object sender, RoutedEventArgs args) {
        if (changingCache) return;
        var owner = Window.GetWindow(this);
        const string title = "Delete installed image cache";
        string label = LunarImageCache.ReadInstalled()?.Label;
        BeginCacheChange("Calculating recoverable cache space…");
        bool confirmed = false;
        string estimate;
        try {
            using var deletion = await Task.Run(() => LunarCacheStorage.PrepareDeletion(LunarAtlasAssets.InstalledFolder));
            string cache = string.IsNullOrWhiteSpace(label) ? "the installed image cache" : $"“{label}”";
            estimate = deletion.Bytes switch {
                >= 1L << 30 => $"{deletion.Bytes / 1073741824d:N2} GiB",
                >= 1L << 20 => $"{deletion.Bytes / 1048576d:N2} MiB",
                _ => $"{deletion.Bytes:N0} bytes"
            };
            confirmed = ShowCacheMessage(owner,
                $"Permanently delete {cache}?\n\nEstimated space to recover: {estimate}.", title,
                MessageBoxImage.Warning, MessageBoxButton.YesNo, MessageBoxResult.No) == MessageBoxResult.Yes;
            if (!confirmed) return;
            Status.Text = "Deleting installed image cache…";
            await ChangeCache(() => {
                deletion.Delete();
                return true;
            });
        } catch (Exception error) when (IsCacheError(error)) {
            ReportCacheError(owner, "Could not delete the installed image cache", error);
            return;
        } finally {
            EndCacheChange(refreshCache: confirmed);
        }
        ShowCacheMessage(owner, $"Installed cache deleted.\n\nEstimated space recovered: {estimate}.",
            title, MessageBoxImage.Information);
    }

    private void BeginCacheChange(string status) {
        changingCache = true;
        ImageCache.IsEnabled = AtlasBodyChoice.IsEnabled = false;
        ReleaseMars();
        pending?.Cancel();
        detailPending?.Cancel();
        shadowPending?.Cancel();
        imagePending?.Cancel();
        Status.Text = status;
    }

    private Task<T> ChangeCache<T>(Func<T> change) => renders.RunAsync(() => {
        // Release the cache's readers before Windows renames its directory.
        LunarElevation.Invalidate();
        LunarGpuPhoto.Clear();
        LunarGpuRelief.Clear();
        try {
            return change();
        } finally {
            LunarAtlasAssets.FolderPath = LunarAtlasAssets.ResolveActiveCacheFolder();
            LunarVectorMap.InvalidateOverlays();
            LunarLayerRecipe.Invalidate();
            LunarAtlasRenderer.InvalidateColor();
            LunarElevation.Invalidate();
            LunarPhotoCalibration.Invalidate();
        }
    }, CancellationToken.None);

    private void EndCacheChange(bool refreshCache) {
        changingCache = false;
        ImageCache.IsEnabled = AtlasBodyChoice.IsEnabled = true;
        if (refreshCache) {
            clearGpuOnFrame = true;
            globeShadow = null;
            shadowProjection = null;
            shadowPreviewCurrent = false;
            Map.SetShadowMask(null);
            ClearDetail();
            if (!mars && IsPhoto && !LunarAtlasAssets.HasPhotoCache) SetDisplayMode(globe, photo: false);
            if (dock != null) UpdateZoomCap();
            RefreshCraterCatalog();
        }
        InvalidateScene();
    }

    private static bool IsCacheError(Exception error) => error is IOException or InvalidDataException
        or UnauthorizedAccessException or JsonException or NotSupportedException;

    private static void ReportCacheError(Window owner, string title, Exception error) {
        LunarRasterDiagnostics.Error(title, error);
        ShowCacheMessage(owner, error is JsonException ? "A cache metadata file contains invalid JSON." : error.Message,
            title, MessageBoxImage.Error);
    }

    private static MessageBoxResult ShowCacheMessage(Window owner, string message, string title, MessageBoxImage icon,
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxResult defaultChoice = MessageBoxResult.OK) =>
        owner == null ? MessageBox.Show(message, title, buttons, icon, defaultChoice)
            : MessageBox.Show(owner, message, title, buttons, icon, defaultChoice);
}
