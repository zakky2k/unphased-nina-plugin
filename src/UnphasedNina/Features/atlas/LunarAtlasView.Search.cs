// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    private AtlasSearchTarget[] featureIndex;
    private bool updatingQuery;

    private void ResetFeatures() {
        featureIndex = null;
        FeaturePopup.IsOpen = false;
        FeatureResults.ItemsSource = null;
        SetQuery("");
    }

    private void SetQuery(string name) {
        updatingQuery = true;
        try { FeatureQuery.Text = name; FeatureQuery.SelectAll(); }
        finally { updatingQuery = false; }
    }

    private AtlasSearchTarget[] ReadFeatures() {
        if (mars && marsRenderer?.Cache == null) return [];
        return featureIndex ??= AtlasFeatureSearch.Index(mars
            ? marsRenderer.Cache.Overlays.SelectMany(layer => layer.Features)
                .Select(f => new AtlasFeature(f.Name, f.Kind, f.Latitude, f.Longitude, f.Diameter, f.Major))
            : LunarVectorMap.SearchFeatures.Select(f =>
                new AtlasFeature(f.Name, f.Kind, f.Latitude, f.Longitude, f.Diameter, f.Major)), mars);
    }

    private void OpenFeatures(object sender, RoutedEventArgs e) {
        if (!FeaturePopup.IsOpen) ShowMatches(FeatureQuery.Text);
    }

    private void CloseFeatures(object sender, RoutedEventArgs e) => FeaturePopup.IsOpen = false;

    private void ToggleFeatures(object sender, RoutedEventArgs e) {
        if (FeaturePopup.IsOpen) { FeaturePopup.IsOpen = false; return; }
        SetQuery("");
        FeatureQuery.Focus();
        if (!FeaturePopup.IsOpen) ShowMatches("");
    }

    private void FilterFeatures(object sender, TextChangedEventArgs e) {
        if (!updatingQuery && (FeaturePopup.IsOpen || FeatureQuery.IsKeyboardFocused)) ShowMatches(FeatureQuery.Text);
    }

    private void ShowMatches(string text) {
        if (mercury || changingCache) return;
        string key = AtlasFeatureSearch.Key(text);
        try {
            var rows = ReadFeatures();
            var matches = key.Length == 0 ? rows.Take(10) :
                rows.Where(f => f.Key.Contains(key, StringComparison.Ordinal))
                    .OrderBy(f => f.Key == key ? 0 : f.Key.StartsWith(key, StringComparison.Ordinal) ? 1 : 2);
            FeatureResults.ItemsSource = matches.ToArray();
            FeatureMessage.Text = rows.Length == 0 ? "No named overlays available" : "No matching features";
        } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) {
            FeatureResults.ItemsSource = null;
            FeatureMessage.Text = "Unable to read overlay data";
        }
        bool empty = FeatureResults.Items.Count == 0;
        FeatureMessage.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        FeatureResults.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        FeatureResults.SelectedIndex = empty ? -1 : 0;
        if (!empty) FeatureResults.ScrollIntoView(FeatureResults.SelectedItem);
        FeaturePopup.IsOpen = true;
    }

    private void FeatureKey(object sender, KeyEventArgs e) {
        if (e.Key is not (Key.Down or Key.Up or Key.Enter or Key.Escape)) return;
        e.Handled = true;
        if (e.Key == Key.Escape) { FeaturePopup.IsOpen = false; return; }
        if (!FeaturePopup.IsOpen) { ShowMatches(FeatureQuery.Text); return; }
        if (FeatureResults.SelectedItem is not AtlasSearchTarget target) return;
        if (e.Key == Key.Enter) { NavigateFeature(target); return; }
        FeatureResults.SelectedIndex = Math.Clamp(FeatureResults.SelectedIndex + (e.Key == Key.Down ? 1 : -1),
            0, FeatureResults.Items.Count - 1);
        FeatureResults.ScrollIntoView(FeatureResults.SelectedItem);
    }

    private void ChooseFeature(object sender, MouseButtonEventArgs e) {
        if (sender is ListBoxItem { Content: AtlasSearchTarget target }) {
            e.Handled = true;
            NavigateFeature(target);
        }
    }

    private void NavigateFeature(AtlasSearchTarget target) {
        FeaturePopup.IsOpen = false;
        if (dock == null || mercury || changingCache) return;
        SetQuery(target.Name);
        pan = default;
        if (mars) MarsTiles.SelectedIndex = 0;
        Map.SetSelection(new LunarFeature(target.Name, target.Kind, target.Latitude, target.Longitude,
            target.Diameter, target.Major));
        ShowFeature(Map.Selected);
        SetDisplayMode(new(target.Latitude, target.Longitude), mars || LunarAtlasAssets.HasPhotoCache);
        dock.SetAtlasZoom(dock.BoundAtlasZoom(target.Zoom ?? double.MaxValue));
        RequestFrame();
    }
}
