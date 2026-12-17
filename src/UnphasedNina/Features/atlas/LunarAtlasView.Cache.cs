// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    private bool changingCache;
    private string ActiveBodyId => mercury ? rasterId : mars ? "mars" : "moon";
    private static string BodyName(string id) => Zakfo.Unphased.Core.AtlasBodies.All[id].Name;

    internal void OpenBodyMenu(Button button) {
        if (changingCache) return;
        var menu = new ContextMenu();
        foreach (var body in Zakfo.Unphased.Core.AtlasBodies.All.Values) {
            var (isMars, isRaster, folder) = body.Adapter switch {
                "lunar" => (false, false, LunarAtlasAssets.FolderPath),
                "martian" => (true, false, MarsFolder),
                _ when body.UsesRasterWorkspace() => (false, true, RasterFolder(body.Id)),
                _ => throw new InvalidDataException($"Missing Atlas reader for {body.Id}")
            };
            string label = AtlasCachePackage.CacheLabel(folder, isMars, isRaster, body.Id);
            var row = MenuAction(body.Title, label, () => ShowBody(isMars, isRaster, body.Id));
            row.IsCheckable = true;
            row.IsChecked = mars == isMars && mercury == isRaster && (!isRaster || rasterId == body.Id);
            System.Windows.Automation.AutomationProperties.SetName(row, $"{body.Title}, {label}");
            var header = new StackPanel { MaxWidth = 300, Margin = new Thickness(0, 3, 0, 3) };
            header.Children.Add(new TextBlock { Text = body.Title, FontWeight = FontWeights.SemiBold });
            header.Children.Add(new TextBlock { Text = label, FontSize = 11, Opacity = .8,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 18 });
            row.Header = header;
            menu.Items.Add(row);
        }
        menu.Items.Add(new Separator());
        AddImport(menu);
        menu.Closed += (_, _) => button.ContextMenu = null;
        OpenMenu(button, menu);
    }

    private void ShowBody(bool next, bool nextRaster, string id) {
        if (changingCache || DataContext is not PlannerDockableVM panel) return;
        panel.ShowAtlasCommand.Execute(null);
        Connect();
        SwitchBody(next, nextRaster, nextRaster ? id : "mercury");
    }

    private static string SizeLabel(long bytes) => bytes switch {
        >= 1L << 30 => $"{bytes / 1073741824d:N2} GiB",
        >= 1L << 20 => $"{bytes / 1048576d:N2} MiB",
        _ => $"{bytes:N0} bytes"
    };

    private AtlasCachePackage.ImportChoice ConfirmImport(Window owner, AtlasCachePackage.ImportRequest request) {
        bool switching = ActiveBodyId != request.BodyId;
        if (!switching && request.PreviousBytes == null) return AtlasCachePackage.ImportChoice.Replace;
        var dialog = CreateImportDialog(owner, request, out var keep);
        if (dialog.ShowDialog() != true) return AtlasCachePackage.ImportChoice.Cancel;
        return keep.IsChecked == true ? AtlasCachePackage.ImportChoice.KeepBackup : AtlasCachePackage.ImportChoice.Replace;
    }

    internal Window CreateImportDialog(Window owner, AtlasCachePackage.ImportRequest request, out CheckBox keep) {
        bool switching = ActiveBodyId != request.BodyId;
        string body = BodyName(request.BodyId);
        string current = mercury ? RasterBody.Name : mars ? "Mars" : "the Moon";
        var dialog = new Window {
            Owner = owner, Title = $"Import {body} cache?", ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Width = 440, SizeToContent = SizeToContent.Height,
            Background = TryFindResource("BackgroundBrush") as Brush ?? SystemColors.WindowBrush,
            Foreground = TryFindResource("PrimaryBrush") as Brush ?? SystemColors.WindowTextBrush
        };
        var layout = new StackPanel { Margin = new Thickness(20) };
        dialog.Content = layout;
        void Line(string text) => layout.Children.Add(new TextBlock {
            Text = text, TextWrapping = TextWrapping.Wrap, Foreground = dialog.Foreground,
            Margin = new Thickness(0, 0, 0, 10), MaxHeight = 80, TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (switching) Line($"You are currently viewing {current}. Import this cache and switch to {body}?");
        Line($"New cache: {request.Label}");
        keep = new CheckBox { IsChecked = false, Foreground = dialog.Foreground };
        if (request.PreviousBytes is long bytes) {
            Line($"Existing cache: {request.PreviousLabel}");
            Line("The existing cache will be removed after successful import unless you keep a backup.");
            keep.Content = $"Keep previous cache as backup (+{SizeLabel(bytes)})";
            layout.Children.Add(keep);
        }
        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0) };
        var accept = new Button { Content = switching ? $"Import and switch to {body}" : "Import",
            Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        accept.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(accept);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 5, 12, 5) });
        layout.Children.Add(buttons);
        return dialog;
    }

    private async void OnImportCache(object sender, RoutedEventArgs args) {
        if (changingCache) return;
        var picker = new Microsoft.Win32.OpenFileDialog {
            Title = "Import an Unphased image cache",
            Filter = "Unphased cache ZIP (*.zip)|*.zip",
            CheckFileExists = true
        };
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrEmpty(documents)) {
            var exports = System.IO.Path.Combine(documents, "UnphasedAtlasCacheBuilder", "Exports");
            if (System.IO.Directory.Exists(exports)) picker.InitialDirectory = exports;
        }
        var owner = Window.GetWindow(this);
        if ((owner == null ? picker.ShowDialog() : picker.ShowDialog(owner)) != true) return;
        AtlasCachePackage.Result result;
        try {
            result = await ImportZipAsync(picker.FileName, request => ConfirmImport(owner, request));
        } catch (Exception error) when (IsCacheError(error)) {
            ReportCacheError(owner, "Image cache import failed", error);
            return;
        }
        if (result == null) return;
        string message = $"“{result.Label}” is now the active {BodyName(result.BodyId)} cache.";
        if (result.PreviousCache != null)
            message += $"\n\nThe previous cache was saved at:\n{result.PreviousCache}";
        if (result.CleanupWarning != null) message += "\n\n" + result.CleanupWarning;
        ShowCacheMessage(owner, message, "Import image cache",
            result.CleanupWarning == null ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    internal async Task<AtlasCachePackage.Result> ImportZipAsync(string zipPath,
        Func<AtlasCachePackage.ImportRequest, AtlasCachePackage.ImportChoice> confirm) {
        if (changingCache) return null;
        BeginCacheChange("Verifying image cache ZIP…");
        var progress = new Progress<string>(name => {
            void UpdateStatus() {
                if (changingCache) Status.Text = $"Verifying cache file {name}…";
            }
            if (Dispatcher.CheckAccess()) UpdateStatus();
            else Dispatcher.InvokeAsync(UpdateStatus);
        });
        AtlasCachePackage.Result result = null;
        try {
            result = await ChangeCache(() => AtlasCachePackage.Install(zipPath, LunarAtlasAssets.InstalledFolder,
                marsFolder, progress, request => Dispatcher.Invoke(() => confirm(request)), MercuryFolder, RasterFolder));
        } finally {
            await Dispatcher.InvokeAsync(() => {
                EndCacheChange(refreshCache: result != null);
                if (result != null) ShowBody(result.Mars, result.RasterId != null, result.RasterId);
            });
        }
        return result;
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
            estimate = SizeLabel(deletion.Bytes);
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
        dock?.Observation?.CacheChanged();
        SelectEvidence();
        changingCache = true;
        ImageCache.IsEnabled = false;
        ReleaseMercury();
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
        ImageCache.IsEnabled = true;
        if (refreshCache) {
            clearGpuOnFrame = true;
            globeShadow = null;
            shadowProjection = null;
            shadowPreviewCurrent = false;
            Map.SetShadowMask(null);
            ClearDetail();
            if (!mercury && !mars && IsPhoto && !LunarAtlasAssets.HasPhotoCache) SetDisplayMode(globe, photo: false);
            UpdateSaturation();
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
