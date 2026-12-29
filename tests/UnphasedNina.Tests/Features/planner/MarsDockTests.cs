// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Media;
using System.Diagnostics;
using System.Windows.Threading;
using Zakfo.Unphased.Features;
using Moq;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner;

public partial class PlannerPanelWiringTests {
    private void SelectAtlasBody(Button arrow, string id) {
        var menu = arrow.ContextMenu;
        menu.UpdateLayout();
        var choices = menu.Items.OfType<MenuItem>().Where(item => item.IsCheckable).ToArray();
        var target = choices.Single(item => Equals(item.Tag, id));
        if (!target.IsVisible) {
            var parent = id is "enceladus" or "titan" ? "saturn" : "jupiter";
            var disclosure = Only<Button>(choices.Single(item => Equals(item.Tag, parent)));
            disclosure.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            menu.UpdateLayout();
        }
        Assert.That(target.IsVisible, Is.True, id);
        Assert.That(target.InputGestureText, Is.Not.Empty);
        target.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
        host.UpdateLayout();
        arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        menu = arrow.ContextMenu;
        menu.UpdateLayout();
        var active = menu.Items.OfType<MenuItem>().Single(item => item.IsChecked);
        Assert.That(active.Tag, Is.EqualTo(id));
        Assert.That(active.IsVisible, Is.True, "Active moon must remain visible");
        menu.IsOpen = false;
    }

    private static void SelectOption(Button button, string name) {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var popup = button.ContextMenu;
        var entry = popup.Items.OfType<MenuItem>().Single(i => Equals(i.Header, name));
        Assert.That(entry.IsEnabled, Is.True, name);
        entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        popup.IsOpen = false;
    }

    private static void CheckBundledMap(LunarAtlasView atlas, string body) {
        WaitForAtlas(() => atlas.Detail.Source != null && atlas.CapturePrintJob(true) != null, atlas);
        Assert.That(atlas.MercuryCredit.Text, Does.StartWith(MercuryCache.BundledLabel(body)));
        atlas.DisplayMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var modes = atlas.DisplayMode.ContextMenu;
        Assert.That(modes.Items.OfType<MenuItem>().Select(item => item.Header),
            Is.EqualTo(new[] { "View from Earth", "Globe view" }), body);
        modes.IsOpen = false;
        Assert.That(atlas.OpalBand.Visibility, Is.EqualTo(Visibility.Collapsed));
        Assert.That(atlas.MercuryRelief.Visibility, Is.EqualTo(Visibility.Collapsed));
        Assert.That(atlas.SaturnControls.Visibility == Visibility.Visible, Is.EqualTo(body == "saturn"));
        if (body is "venus" or "saturn") {
            var preview = atlas.CapturePrintJob(true).Preview(atlas.DefaultPrintOptions(), CancellationToken.None);
            WaitForAtlas(() => preview.IsCompleted, atlas);
            Assert.That(preview.GetAwaiter().GetResult().PixelWidth, Is.Positive);
        }
        Assert.That(Directory.Exists(atlas.RasterFolder(body)), Is.False);
        using var map = MercuryCache.OpenViewer(atlas.RasterFolder(body), body);
        Assert.That(map.Bundled && !map.CacheUnavailable, Is.True);
        Assert.That(map.Read(0, -180), Is.EqualTo(map.Read(0, 180)));
        Assert.That(map.Read(90, 0).Valid && map.Read(-90, 0).Valid, Is.True);
        Assert.That(map.Read(0, 0).Height, Is.NaN);
    }

    private static void DeleteDockFixture(DirectoryInfo folder) {
        // The last cancelled raster read can briefly hold a ZIP after switching back to Planner.
        var timer = Stopwatch.StartNew();
        while (true) {
            try {
                folder.Delete(true);
                return;
            } catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33
                    && timer.Elapsed < TimeSpan.FromSeconds(3)) {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Thread.Sleep(25);
            }
        }
    }

    [Test, Explicit("Supply local Inventory roots and an empty scratch output folder")]
    public void RenderMoonAndMarsInventory() {
        string mars = Environment.GetEnvironmentVariable("UNPHASED_MARS_ROOT");
        string moon = Environment.GetEnvironmentVariable("UNPHASED_MOON_ROOT");
        string output = Environment.GetEnvironmentVariable("UNPHASED_VIEW_OUTPUT");
        var site = new Site(50.0755, 14.4378, 200);
        var instant = new DateTimeOffset(2026, 12, 13, 2, 36, 0, TimeSpan.Zero);
        var geometry = LunarAtlasGeometry.CalculateMars(instant, site, out var solar);
        var local = LunarAtlasGeometry.CalculateMars(instant, site, out var localSolar, true);
        var globe = new LunarProjection(local, false, new LunarGlobeView(-5, 137.5), MarsRenderer.Radius);
        var earth = new LunarProjection(geometry, true, null, MarsRenderer.Radius);
        var tile = new LunarProjection(local, false, new LunarGlobeView(18.38, 77.45), MarsRenderer.Radius);
        var options = new MarsRenderer.Options(1, .6, .78, new(1,1,1), false, true, true, []);
        var sets = Directory.GetDirectories(mars).Where(d => File.Exists(Path.Combine(d, MarsCache.ManifestName))).Order().ToList();
        Assert.That(sets.Count, Is.Positive);
        foreach (var folder in sets) {
            using var trace = AtlasRasterTrace.Begin();
            var clock = Stopwatch.StartNew();
            using var renderer = new MarsRenderer(folder);
            string id = Path.GetFileName(folder)[..8];
            var surface = renderer.Render(globe, LunarAtlasScene.FullDisc, 384, 384, (float)localSolar, options, default);
            Save("globe-" + id, surface.Image);
            var photo = renderer.Render(earth, LunarAtlasScene.FullDisc, 384, 384, (float)solar, options, default);
            Save("photo-" + id, photo.Image);
            var fallback = renderer.Render(earth, LunarAtlasScene.FullDisc, 384, 384, (float)solar, options with { Gpu = false }, default);
            var cpu = Pixels(fallback.Image);
            var gpu = Pixels(photo.Image);
            double diff = cpu.Zip(gpu, (a,b) => Math.Abs(a-b)).Average();
            Assert.That(diff, Is.LessThan(5));
            var area = new Rect(-.02, -.02, .04, .04);
            var detail = renderer.Render(tile, area, 256, 256, (float)localSolar, options with { Zoom = 50, Shadow = 0 }, default);
            Save("jezero-" + id, detail.Image);
            var noCtx = renderer.Render(tile, area, 256, 256, (float)localSolar,
                options with { Zoom = 50, Shadow = 0, Hidden = ["mars-ctx-jezero"] }, default);
            Assert.That(Pixels(detail.Image), Is.Not.EqualTo(Pixels(noCtx.Image)));
            SaveTileTrace(trace, "mars-" + id, Path.GetFileName(folder));
            TestContext.Progress.WriteLine($"{id}: {renderer.Cache.Layers.Count} layers, GPU {surface.UsedGpu}, mean delta {diff:F3}, {clock.ElapsedMilliseconds} ms");
        }
        var previousFolder = LunarAtlasAssets.FolderPath;
        try {
            var lunar = LunarAtlasGeometry.Calculate(instant, site);
            var folders = Directory.GetDirectories(moon).Where(d => File.Exists(Path.Combine(d, "atlas-cache-set.json"))).ToArray();
            Assert.That(folders.Length, Is.Positive);
            foreach (var folder in folders) {
                using var trace = AtlasRasterTrace.Begin();
                LunarAtlasAssets.FolderPath = folder;
                LunarLayerRecipe.Invalidate();
                LunarAtlasRenderer.InvalidateColor();
                LunarElevation.Invalidate();
                if (!LunarAtlasAssets.HasPhotoCache) continue;
                foreach (var camera in new LunarGlobeView?[] { null, new LunarGlobeView(9.62, -20.08) }) {
                    var projection = new LunarProjection(lunar, true, camera);
                    var frame = LunarAtlasScene.RenderPhoto(projection, LunarAtlasScene.FullDisc, 256, 256,
                        default, false, false, null, 1, LunarPhotoBlend.AtZoom(1), slopeLighting: false);
                    Save((camera.HasValue ? "moon-globe-" : "moon-photo-") + Path.GetFileName(folder), frame.Unlit);
                }
                SaveTileTrace(trace, "moon-" + Path.GetFileName(folder), Path.GetFileName(folder));
                TestContext.Progress.WriteLine("Moon: " + Path.GetFileName(folder));
            }
        } finally {
            LunarAtlasAssets.FolderPath = previousFolder;
            LunarLayerRecipe.Invalidate();
            LunarAtlasRenderer.InvalidateColor();
            LunarElevation.Invalidate();
        }

        void SaveTileTrace(AtlasRasterTrace trace, string name, string cacheId) {
            if (trace == null) return;
            File.WriteAllText(Path.Combine(output, name + "-tiles.json"),
                System.Text.Json.JsonSerializer.Serialize(new { cacheId, tileSelection = trace.Snapshot() }));
        }

        static byte[] Pixels(BitmapSource image) {
            var raw = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(raw, image.PixelWidth * 4, 0);
            return raw;
        }
        void Save(string name, BitmapSource image) {
            Assert.That(image, Is.Not.Null);
            Assert.That(Pixels(image).Distinct().Count(), Is.GreaterThan(15));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Open(Path.Combine(output, name + ".png"), FileMode.CreateNew);
            encoder.Save(stream);
        }
    }

    [Test, Explicit("Supply a scratch Mars ZIP with the six local overlay layers and Jezero CTX tiles")]
    public void MarsInventoryDockAndPrint() {
        var root = Directory.CreateTempSubdirectory("mars-dock-");
        try {
            string target = Path.Combine(root.FullName, "mars-atlas");
            var result = AtlasCachePackage.Install(Environment.GetEnvironmentVariable("UNPHASED_MARS_DOCK_ZIP"),
                Path.Combine(root.FullName, "lunar-atlas"), target);
            Assert.That(result.Mars, Is.True);
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            settings.SiteLatOverride = "50.0755";
            settings.SiteLonOverride = "14.4378";
            var atlas = Only<LunarAtlasView>(Panel(panel));
            atlas.MarsFolder = target;
            panel.ShowAtlasCommand.Execute(null);
            panel.AtlasInstant = new DateTimeOffset(2026, 12, 13, 6, 0, 0, TimeSpan.Zero);
            WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0, atlas);
            atlas.SwitchBody(true);
            WaitForAtlas(() => atlas.CapturePrintJob() != null, atlas);
            Assert.That(atlas.MarsTiles.Items.Count, Is.EqualTo(3));
            atlas.OverlayOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var overlays = atlas.OverlayOptions.ContextMenu;
            Assert.That(overlays.Items.OfType<MenuItem>().Count(i => i.IsEnabled && i.IsChecked), Is.EqualTo(6));
            overlays.IsOpen = false;
            atlas.MarsBoundaries.IsChecked = true;
            atlas.MarsBoundaries.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            atlas.MarsTiles.SelectedIndex = 2;
            WaitForAtlas(() => atlas.CapturePrintJob() != null, atlas);
            Assert.That(panel.AtlasZoom, Is.GreaterThan(10));
            var image = atlas.Detail.Source;
            atlas.MarsColour.Value = 1;
            WaitForAtlas(() => atlas.Detail.Source != image && atlas.CapturePrintJob() != null, atlas);
            var page = atlas.CreatePrintPage();
            Assert.That(page.Title, Is.EqualTo("Mars Atlas"));
            Assert.That(page.Legend.Select(x => x.Label), Does.Contain("Tile boundaries"));
            Assert.That(page.Legend.Select(x => x.Label), Does.Contain("Rover tracks"));
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen()) page.DrawChart(dc, new Rect(0, 0, 540, 540));
            var print = new RenderTargetBitmap(540, 540, 96, 96, PixelFormats.Pbgra32);
            print.Render(drawing);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(print));
            using var stream = File.Open(Path.Combine(Environment.GetEnvironmentVariable("UNPHASED_VIEW_OUTPUT"),
                "mars-dock-print.png"), FileMode.CreateNew);
            encoder.Save(stream);
            atlas.SwitchBody(false);
            WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0 && !panel.AtlasConsolePhase.Contains("MSD"), atlas);
            Assert.That(atlas.CreatePrintPage().Title, Is.EqualTo("Lunar Atlas"));
        } finally {
            host.Content = null;
            DeleteDockFixture(root);
        }
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void ImportPromptCombinesBodyAndBackupChoices(bool toMars, bool replacing) {
        var atlas = new LunarAtlasView();
        var request = new AtlasCachePackage.ImportRequest(toMars, "New", replacing ? "Old" : null,
            replacing ? 2L << 30 : null);
        var dialog = atlas.CreateImportDialog(host, request, out var backup);
        try {
            var content = ((StackPanel)dialog.Content).Children;
            Assert.That(content.Contains(backup), Is.EqualTo(replacing));
            Assert.That(backup.IsChecked, Is.False);
            if (replacing) Assert.That(backup.Content.ToString(), Does.Contain("GiB"));
            var actions = content.OfType<StackPanel>().Single().Children.OfType<Button>().ToArray();
            Assert.That(actions[0].Content, Is.EqualTo(toMars ? "Import and switch to Mars" : "Import"));
            Assert.That(actions[1].IsCancel, Is.True);
        } finally { dialog.Close(); }
    }

    [Test]
    public void ImportFromPlannerSwitchesOnlyAfterSuccessfulActivation() {
        var temp = Directory.CreateTempSubdirectory("atlas-header-");
        try {
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            atlas.MarsFolder = Path.Combine(temp.FullName, "mars-atlas");
            var (zip, _) = Zakfo.Unphased.Tests.Features.atlas.MarsCacheTests.Package(temp.FullName, "mars-viking");
            var cancelled = atlas.ImportZipAsync(zip, request => {
                Assert.That(request.Mars, Is.True);
                Assert.That(request.PreviousBytes, Is.Null);
                return AtlasCachePackage.ImportChoice.Cancel;
            });
            WaitForAtlas(() => cancelled.IsCompleted, atlas);
            Assert.That(cancelled.GetAwaiter().GetResult(), Is.Null);
            Assert.That(panel.IsPlannerActive, Is.True);
            Assert.That(Directory.Exists(atlas.MarsFolder), Is.False);
            string bad = Path.Combine(temp.FullName, "invalid.zip");
            File.WriteAllText(bad, "Not a ZIP");
            var invalid = atlas.ImportZipAsync(bad, _ => throw new InvalidOperationException());
            WaitForAtlas(() => invalid.IsCompleted, atlas);
            Assert.Throws<InvalidDataException>(() => invalid.GetAwaiter().GetResult());
            Assert.That(panel.IsPlannerActive, Is.True);
            Assert.That(Directory.Exists(atlas.MarsFolder), Is.False);
            var imported = atlas.ImportZipAsync(zip, request => {
                Assert.That(panel.IsPlannerActive, Is.True);
                return AtlasCachePackage.ImportChoice.Replace;
            });
            WaitForAtlas(() => imported.IsCompleted, atlas);
            var result = imported.GetAwaiter().GetResult();
            Assert.That(panel.IsAtlasActive, Is.True);
            Assert.That(panel.AtlasTitle, Is.EqualTo("Mars Atlas"));
            Assert.That(AtlasCachePackage.CacheLabel(atlas.MarsFolder, true), Is.EqualTo(result.Label));
            panel.ShowPlannerCommand.Execute(null);
            host.UpdateLayout();
        } finally { DeleteDockFixture(temp); }
    }

    [Test]
    public void FeatureSearchUsesInstalledMarsSitesWithoutObservingLocation() {
        var temp = Directory.CreateTempSubdirectory("mars-search-");
        try {
            var (zip, _) = Zakfo.Unphased.Tests.Features.atlas.MarsCacheTests.Package(temp.FullName, "mars-viking");
            string folder = Path.Combine(temp.FullName, "mars-atlas");
            AtlasCachePackage.Install(zip, Path.Combine(temp.FullName, "lunar-atlas"), folder);
            PluginSettings.Shared?.Dispose();
            var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
            using var settings = panel.AtlasSettings;
            var atlas = Only<LunarAtlasView>(Panel(panel));
            atlas.MarsFolder = folder;
            panel.ShowAtlasCommand.Execute(null);
            atlas.OptionsGroup.IsExpanded = true;
            host.UpdateLayout();
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            atlas.SwitchBody(true);
            WaitForAtlas(() => atlas.MarsTiles.Items.Count > 0, atlas);
            atlas.BrowseFeatures.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(atlas.FeatureResults.Items.Count, Is.GreaterThan(1));
            atlas.FeatureQuery.Text = "Test site";
            Assert.That(atlas.FeatureResults.Items.Count, Is.EqualTo(1));
            Assert.That(((AtlasSearchTarget)atlas.FeatureResults.SelectedItem).Name, Is.EqualTo("Test site"));
            atlas.FeatureResults.UpdateLayout();
            var item = (ListBoxItem)atlas.FeatureResults.ItemContainerGenerator.ContainerFromIndex(0);
            item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
                RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent
            });
            Assert.That(panel.AtlasZoom, Is.EqualTo(192));
            Assert.That(atlas.Map.Selected?.Latitude, Is.EqualTo(18));
            atlas.SwitchBody(false);
        } finally {
            host.Content = null;
            DeleteDockFixture(temp);
        }
    }

    [Test]
    public void FeatureSearchNavigatesTheGlobeAndClearsWhenChangingBodies() {
        PluginSettings.Shared?.Dispose();
        var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
        using var settings = panel.AtlasSettings;
        var root = Panel(panel);
        root.Width = 480;
        panel.ShowAtlasCommand.Execute(null);
        host.UpdateLayout();
        var atlas = Only<LunarAtlasView>(root);
        atlas.MarsFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        atlas.OptionsGroup.IsExpanded = true;
        host.UpdateLayout();
        host.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        Assert.That(atlas.FeatureQuery.IsVisible, Is.True);
        Assert.That(atlas.FeaturePopup.IsLoaded, Is.True);
        void Open() {
            atlas.BrowseFeatures.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(atlas.FeaturePopup.IsOpen, Is.True);
        }
        void Press(Key key) => atlas.FeatureQuery.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(root), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Open();
        Assert.That(atlas.FeatureResults.Items.Count, Is.EqualTo(10));
        Press(Key.Down);
        Assert.That(atlas.FeatureResults.SelectedIndex, Is.EqualTo(1));
        atlas.FeatureQuery.Text = "zzzzzz";
        Assert.That(atlas.FeatureResults.Items, Is.Empty);
        atlas.FeatureQuery.Text = "imbrium";
        Press(Key.Enter);
        Assert.That(panel.AtlasZoom, Is.InRange(2.77, 2.80));
        Assert.That(atlas.FeatureQuery.Text, Is.EqualTo("Mare Imbrium"));
        Assert.That(atlas.FeaturePopup.IsOpen, Is.False);
        Open();
        atlas.FeatureQuery.Text = "apollo 11";
        Press(Key.Enter);
        Assert.That(panel.AtlasZoom, Is.EqualTo(panel.BoundAtlasZoom(double.MaxValue)));
        Assert.That(atlas.Map.Selected?.Longitude, Is.EqualTo(23.4731).Within(.0001));
        atlas.SwitchBody(true);
        Assert.That(atlas.FeatureQuery.Text, Is.Empty);
        Open();
        Assert.That(atlas.FeatureResults.Items, Is.Empty);
        Press(Key.Escape);
        atlas.SwitchBody(false, true);
        Assert.That(atlas.FeatureSearch.Visibility, Is.EqualTo(Visibility.Collapsed));
    }

    [TestCase(480)]
    [TestCase(1100)]
    public void AtlasHeaderMenuOpensFromPlannerAndAtlas(int width) {
        PluginSettings.Shared?.Dispose();
        var panel = new PlannerDockableVM(ProfilesWithNoSite(), new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
        using var settings = panel.AtlasSettings;
        var root = Panel(panel);
        root.Width = width;
        host.UpdateLayout();
        var atlas = Only<LunarAtlasView>(root);
        atlas.MarsFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var arrow = (Button)root.FindName("AtlasBodyMenu");
        Assert.That(arrow.Focusable, Is.True);
        Assert.That(arrow.IsVisible, Is.True);
        foreach (bool toMars in new[] { true, false }) {
            arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu = arrow.ContextMenu;
            Assert.That(menu.IsOpen, Is.True);
            menu.UpdateLayout();
            var entries = menu.Items.OfType<MenuItem>().Where(item => item.IsCheckable).ToArray();
            Assert.That(entries.Select(item => item.Tag), Is.EquivalentTo(AtlasBodies.All.Keys));
            Assert.That(entries.Single(item => item.IsChecked).Tag, Is.EqualTo(toMars ? "lunar" : "mars"));
            MenuItem Body(string id) => entries.Single(item => Equals(item.Tag, id));
            Assert.That(Body("mars").InputGestureText, Is.EqualTo("No cache installed"));
            Assert.That(menu.Items[^1], Is.TypeOf<MenuItem>());
            Assert.That(((MenuItem)menu.Items[^1]).Header, Is.EqualTo("Import…"));
            Assert.That(Body("io").Visibility, Is.EqualTo(width < 640 ? Visibility.Visible : Visibility.Collapsed));
            if (toMars) {
                var jupiter = Body("jupiter");
                root.Width = 639;
                host.UpdateLayout();
                menu.UpdateLayout();
                Assert.That(entries.All(item => item.IsVisible), Is.True);
                root.Width = 640;
                host.UpdateLayout();
                menu.UpdateLayout();
                Assert.That(Body("io").Visibility, Is.EqualTo(Visibility.Collapsed));
                void Press(Key key) {
                    var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(menu), 0, key) {
                        RoutedEvent = Keyboard.PreviewKeyDownEvent
                    };
                    jupiter.RaiseEvent(args);
                    Assert.That(args.Handled, Is.True);
                }
                Press(Key.Right);
                Assert.That(Body("io").Visibility, Is.EqualTo(Visibility.Visible));
                Press(Key.Left);
                Assert.That(Body("io").Visibility, Is.EqualTo(Visibility.Collapsed));
                foreach (var id in new[] { "jupiter", "saturn" }) {
                    var selector = Only<Button>(Body(id));
                    Assert.That(Visual<TextBlock>(selector).Any(text => text.Text == "Moons"), Is.True);
                    Assert.That(selector.Content, Is.EqualTo(id == "jupiter" ? "4 ▸" : AtlasBodies.All.ContainsKey("titan") ? "2 ▸" : "1 ▸"));
                }
                var toggle = Only<Button>(jupiter);
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(menu.IsOpen && Body("callisto").Visibility == Visibility.Visible, Is.True);
                Assert.That(Body("enceladus").Visibility, Is.EqualTo(Visibility.Collapsed));
                if (Environment.GetEnvironmentVariable("UNPHASED_MENU_EVIDENCE") is { Length: > 0 } path) {
                    root.Width = width;
                    host.UpdateLayout();
                    menu.UpdateLayout();
                    var capture = new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),
                        (int)Math.Ceiling(menu.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    capture.Render(menu);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(capture));
                    using var stream = File.Create(Path.Combine(path, $"atlas-menu-{width}.png"));
                    encoder.Save(stream);
                    root.Width = 640;
                    host.UpdateLayout();
                }
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                root.Width = width;
                host.UpdateLayout();
                menu.UpdateLayout();
            }
            Body(toMars ? "mars" : "lunar").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            host.UpdateLayout();
            Assert.That(panel.IsAtlasActive, Is.True);
            Assert.That(panel.AtlasTitle, Is.EqualTo(toMars ? "Mars Atlas" : "Lunar Atlas"));
            if (toMars) {
                panel.ShowPlannerCommand.Execute(null);
                ChooseViewMode(root, "Mars Atlas");
                Assert.That(panel.IsAtlasActive, Is.True);
                Assert.That(panel.AtlasTitle, Is.EqualTo("Mars Atlas"));
            }
        }
    }

    [Test]
    public void EnceladusDockRoundTrip() {
        var temp = Directory.CreateTempSubdirectory("cassini-dock-");
        try {
            PluginSettings.Shared?.Dispose();
            var profiles = ProfilesWithNoSite();
            using var settings = new PluginSettings(profiles, Path.Combine(temp.FullName, "viewer.json"));
            settings.Initialize();
            settings.SiteLatOverride = "51.4773207";
            settings.SiteLonOverride = "0";
            var panel = new PlannerDockableVM(profiles, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            atlas.MercuryFolder = Path.Combine(temp.FullName, "mercury-atlas");
            var arrow = (Button)root.FindName("AtlasBodyMenu");
            arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            SelectAtlasBody(arrow, "enceladus");
            CheckBundledMap(atlas, "enceladus");
            string Fixture(string fault = null) => Zakfo.Unphased.Tests.Features.atlas.MercuryCacheTests.Package(
                temp.FullName, true, fault, "enceladus");
            var external = Environment.GetEnvironmentVariable("UNPHASED_ENCELADUS_ZIP");
            var zip = external ?? Fixture();
            var import = atlas.ImportZipAsync(zip, request => AtlasCachePackage.ImportChoice.Replace);
            WaitForAtlas(() => import.IsCompleted, atlas);
            Assert.That(import.GetAwaiter().GetResult().RasterId, Is.EqualTo("enceladus"));
            if (external == null) File.Delete(zip);
            WaitForAtlas(() => atlas.Detail.Source != null && atlas.CapturePrintJob(true) != null, atlas);
            Assert.That(panel.AtlasTitle, Is.EqualTo("Enceladus Atlas"));
            Assert.That(atlas.MercuryCredit.Text, Does.Contain("Cassini"));
            Assert.That(atlas.MercuryRelief.IsEnabled, Is.True);
            Assert.That(atlas.ImageSaturation.IsEnabled, Is.False);
            Assert.That(atlas.PhotoSaturation.Visibility, Is.EqualTo(Visibility.Visible));
            atlas.ImageBrightness.Value = .25;
            panel.SetAtlasZoom(2);
            atlas.SwitchBody(false, true);
            CheckBundledMap(atlas, "mercury");
            Assert.That(panel.AtlasTitle, Is.EqualTo("Mercury Atlas"));
            Assert.That(atlas.ImageBrightness.Value, Is.Zero);
            atlas.SwitchBody(false, true, "enceladus");
            WaitForAtlas(() => atlas.Detail.Source != null, atlas);
            Assert.That(panel.AtlasZoom, Is.EqualTo(2));
            Assert.That(atlas.ImageBrightness.Value, Is.EqualTo(.25));
            atlas.DisplayMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu = atlas.DisplayMode.ContextMenu;
            menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "View from Earth"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            WaitForAtlas(() => panel.AtlasConsolePhase.Contains("Saturn") && atlas.Detail.Source != null, atlas);
            Assert.That(atlas.Orientation.IsEnabled, Is.True);
            var folder = atlas.RasterFolder("enceladus");
            using var opened = MercuryCache.Open(folder, "enceladus");
            Assert.Throws<InvalidDataException>(() => AtlasCachePackage.Install(Fixture("digest"),
                temp.FullName, temp.FullName, rasterFolder: atlas.RasterFolder));
            using var retained = MercuryCache.Open(folder, "enceladus");
            Assert.That(retained.Id, Is.EqualTo(opened.Id));
            Assert.That(Directory.Exists(atlas.MercuryFolder), Is.False);
            panel.ShowPlannerCommand.Execute(null);
            host.UpdateLayout();
        } finally { DeleteDockFixture(temp); }
    }

    [Test]
    public void IoDockRoundTrip() {
        var temp = Directory.CreateTempSubdirectory("galileo-dock-");
        try {
            PluginSettings.Shared?.Dispose();
            var profiles = ProfilesWithNoSite();
            using var settings = new PluginSettings(profiles, Path.Combine(temp.FullName, "viewer.json"));
            settings.Initialize();
            settings.SiteLatOverride = "51.4773207";
            settings.SiteLonOverride = "0";
            var panel = new PlannerDockableVM(profiles, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            atlas.MercuryFolder = Path.Combine(temp.FullName, "mercury-atlas");
            var arrow = (Button)root.FindName("AtlasBodyMenu");
            arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            SelectAtlasBody(arrow, "io");
            CheckBundledMap(atlas, "io");
            string Fixture(string fault = null) => Zakfo.Unphased.Tests.Features.atlas.MercuryCacheTests.Package(
                temp.FullName, false, fault, "io");
            var external = Environment.GetEnvironmentVariable("UNPHASED_IO_ZIP");
            var zip = external ?? Fixture();
            var import = atlas.ImportZipAsync(zip, request => AtlasCachePackage.ImportChoice.Replace);
            WaitForAtlas(() => import.IsCompleted, atlas);
            Assert.That(import.GetAwaiter().GetResult().RasterId, Is.EqualTo("io"));
            if (external == null) File.Delete(zip);
            WaitForAtlas(() => atlas.Detail.Source != null && atlas.CapturePrintJob(true) != null, atlas);
            Assert.That(panel.AtlasTitle, Is.EqualTo("Io Atlas"));
            Assert.That(atlas.MercuryCredit.Text, Does.Contain("Galileo"));
            host.UpdateLayout();
            // Wrapped credits must not stretch the controls sharing their row.
            foreach (var control in new Control[] { atlas.RasterImport, atlas.RasterReset, atlas.IoObservation }) {
                if (control.Visibility != Visibility.Visible) continue;
                Assert.That(control.ActualHeight, Is.Positive, control.Name);
                Assert.That(control.ActualHeight, Is.LessThanOrEqualTo(control.DesiredSize.Height + 1), control.Name);
            }
            Assert.That(atlas.RasterImport.ActualHeight, Is.EqualTo(atlas.RasterReset.ActualHeight).Within(1));
            Assert.That(atlas.MercuryRelief.IsEnabled, Is.EqualTo(external != null));
            Assert.That(atlas.ImageSaturation.IsEnabled, Is.True);
            Assert.That(atlas.PhotoSaturation.Visibility, Is.EqualTo(Visibility.Visible));
            if (external != null) {
                Assert.That(atlas.IoObservation.Items.Count, Is.EqualTo(3));
                atlas.IoObservation.SelectedIndex = 1;
                WaitForAtlas(() => panel.AtlasInstant.UtcDateTime.Date == new DateTime(1999,11,26)
                    && atlas.CapturePrintJob(true) != null, atlas);
                panel.AtlasInstant = panel.AtlasInstant.AddDays(1);
                Assert.That(atlas.IoObservation.SelectedIndex, Is.Zero);
            }
            atlas.ImageSaturation.Value = .4;
            atlas.ImageBrightness.Value = .25;
            panel.SetAtlasZoom(2);
            atlas.SwitchBody(false, true);
            CheckBundledMap(atlas, "mercury");
            Assert.That(panel.AtlasTitle, Is.EqualTo("Mercury Atlas"));
            Assert.That(atlas.ImageBrightness.Value, Is.Zero);
            atlas.SwitchBody(false, true, "io");
            WaitForAtlas(() => atlas.Detail.Source != null, atlas);
            Assert.That(panel.AtlasZoom, Is.EqualTo(2));
            Assert.That(atlas.ImageBrightness.Value, Is.EqualTo(.25));
            Assert.That(atlas.ImageSaturation.Value, Is.EqualTo(.4));
            atlas.RasterReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(atlas.ImageSaturation.Value, Is.EqualTo(1));
            Assert.That(atlas.ImageBrightness.Value, Is.Zero);
            Assert.That(panel.AtlasZoom, Is.EqualTo(2));
            var previous = atlas.Detail.Source;
            atlas.BeginDrag(new Point(120, 110), true);
            atlas.MoveDrag(new Point(148, 105));
            atlas.EndDrag();
            WaitForAtlas(() => atlas.Detail.Source != previous && atlas.CapturePrintJob() != null, atlas);
            atlas.DisplayMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu = atlas.DisplayMode.ContextMenu;
            menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "View from Earth"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            WaitForAtlas(() => panel.AtlasConsolePhase.Contains("Jupiter") && atlas.Detail.Source != null, atlas);
            Assert.That(atlas.Orientation.IsEnabled, Is.True);
            var folder = atlas.RasterFolder("io");
            using var opened = MercuryCache.Open(folder, "io");
            foreach (var fault in new[] { "body", "mixed", "digest", "mask" })
                Assert.Throws<InvalidDataException>(() => AtlasCachePackage.Install(Fixture(fault),
                    temp.FullName, temp.FullName, rasterFolder: atlas.RasterFolder));
            Assert.That(opened.Io, Is.True);
            if (external != null) {
                var first = new MercuryCache.Sampler(opened, .001, true, "1999-11-26").Read(63, 239);
                var second = new MercuryCache.Sampler(opened, .001, true, "2000-02-22").Read(63, 239);
                Assert.That(first.Height, Is.EqualTo(3516));
                Assert.That(first.Intensity, Is.EqualTo(75));
                Assert.That(second.Intensity, Is.EqualTo(172));
                Assert.That(first.Green, Is.EqualTo(first.Intensity));
            }
            using var retained = MercuryCache.Open(folder, "io");
            Assert.That(retained.Id, Is.EqualTo(opened.Id));
            Assert.That(Directory.Exists(atlas.MercuryFolder), Is.False);
            panel.ShowPlannerCommand.Execute(null);
            host.UpdateLayout();
        } finally { DeleteDockFixture(temp); }
    }

    [Test]
    public void JupiterDockRoundTrip() => ObservationDock("jupiter");

    [Test]
    public void VenusDockRoundTrip() => ObservationDock("venus");

    [Test]
    public void SaturnDockRoundTrip() => ObservationDock("saturn");

    [Test]
    public void EuropaDockRoundTrip() => ObservationDock("europa");

    [Test]
    public void GanymedeDockRoundTrip() => ObservationDock("ganymede");

    [Test]
    public void CallistoDockRoundTrip() => ObservationDock("callisto");

    [Test]
    public void TitanDockRoundTrip() {
        const string body = "titan";
        var temp = Directory.CreateTempSubdirectory(body+"-dock-");
        try {
            PluginSettings.Shared?.Dispose();
            var profiles = ProfilesWithNoSite();
            using var settings = new PluginSettings(profiles, Path.Combine(temp.FullName, "viewer.json"));
            settings.Initialize();
            settings.SiteLatOverride = "51.4773207";
            settings.SiteLonOverride = "0";
            var panel = new PlannerDockableVM(profiles, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            atlas.MercuryFolder = Path.Combine(temp.FullName, "mercury-atlas");
            var arrow = (Button)root.FindName("AtlasBodyMenu");
            arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            SelectAtlasBody(arrow, body);
            CheckBundledMap(atlas, body);
            var zip = Zakfo.Unphased.Tests.Features.atlas.MercuryCacheTests.TitanPackage(temp.FullName);
            var import = atlas.ImportZipAsync(zip, request => AtlasCachePackage.ImportChoice.Replace);
            // Verify all Titan layers before checking activation, including on slow CI disks.
            WaitForAtlas(() => import.IsCompleted, atlas, timeoutSeconds: 30);
            Assert.That(import.GetAwaiter().GetResult().RasterId, Is.EqualTo(body));
            File.Delete(zip);
            WaitForAtlas(() => atlas.Detail.Source != null && atlas.CapturePrintJob(true) != null, atlas);
            Assert.That(panel.AtlasTitle, Is.EqualTo("Titan Atlas"));
            Assert.That(atlas.OpalBand.Items.Count, Is.EqualTo(18));
            using var installed = MercuryCache.Open(atlas.RasterFolder(body),body);
            int index = 0;
            foreach (var (id,grid) in TitanGrid.All) {
                atlas.OpalBand.SelectedIndex = index++;
                Assert.That(atlas.TitanFocus.Visibility, Is.EqualTo(Visibility.Visible));
                atlas.TitanFocus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(atlas.ImageSaturation.IsEnabled, Is.False);
                var sampler = new MercuryCache.Sampler(installed,.001,false,band:id);
                var limits = grid.Limits;
                double latitude = limits != null ? (limits["MAXIMUM_LATITUDE"]+limits["MINIMUM_LATITUDE"])/2 :
                    id == "north" ? 90 : id == "south" ? -90 : 0;
                double longitude = limits != null ? -(limits["WESTERNMOST_LONGITUDE"]+limits["EASTERNMOST_LONGITUDE"])/2 : 0;
                Assert.That(sampler.Read(latitude,longitude).Valid, Is.True, id);
            }
            var polar = new MercuryCache.Sampler(installed,.001,false,band:"north");
            Assert.That(polar.Read(90,0).Valid, Is.True);
            Assert.That(polar.Read(0,0).Valid, Is.False);
            Assert.That(installed.Read(0,0).Valid, Is.True);
            string bad = Zakfo.Unphased.Tests.Features.atlas.MercuryCacheTests.TitanPackage(temp.FullName,true);
            Assert.Throws<InvalidDataException>(() => AtlasCachePackage.Install(bad,temp.FullName,temp.FullName,rasterFolder:atlas.RasterFolder));
            using var retained = MercuryCache.Open(atlas.RasterFolder(body),body);
            Assert.That(retained.Id, Is.EqualTo(installed.Id));
            atlas.SwitchBody(false,true);
            CheckBundledMap(atlas, "mercury");
            panel.ShowPlannerCommand.Execute(null);
            host.UpdateLayout();
        } finally { DeleteDockFixture(temp); }
    }

    [TestCase("uranus")]
    [TestCase("neptune")]
    public void IceGiantDockRoundTrip(string body) => ObservationDock(body);

    private void ObservationDock(string body) {
        bool venus = body == "venus", saturn = body == "saturn", europa = body == "europa";
        bool ganymede = body == "ganymede", callisto = body == "callisto";
        bool mosaic = GalileoGrid.ForBody(body) != null;
        string name = AtlasBodies.All[body].Name;
        int mono = body == "neptune" ? 3 : callisto ? -1 : ganymede ? 0 : venus || europa ? 1 : 2;
        var temp = Directory.CreateTempSubdirectory(body+"-dock-");
        try {
            PluginSettings.Shared?.Dispose();
            var profiles = ProfilesWithNoSite();
            using var settings = new PluginSettings(profiles, Path.Combine(temp.FullName, "viewer.json"));
            settings.Initialize();
            settings.SiteLatOverride = "51.4773207";
            settings.SiteLonOverride = "0";
            var panel = new PlannerDockableVM(profiles, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            atlas.MercuryFolder = Path.Combine(temp.FullName, "mercury-atlas");
            var arrow = (Button)root.FindName("AtlasBodyMenu");
            arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            SelectAtlasBody(arrow, body);
            CheckBundledMap(atlas, body);
            string Fixture(string fault = null) => callisto
                ? Zakfo.Unphased.Tests.Features.atlas.MercuryCacheTests.CallistoPackage(temp.FullName, fault)
                : mosaic
                ? Zakfo.Unphased.Tests.Features.atlas.MercuryCacheTests.GalileoPackage(temp.FullName, fault, ganymede)
                : Zakfo.Unphased.Tests.Features.atlas.MercuryCacheTests.ObservationPackage(temp.FullName, fault, venus, saturn,
                    body is "uranus" or "neptune" ? body : null);
            string siblingId = null;
            if (callisto) {
                var sibling = Zakfo.Unphased.Tests.Features.atlas.MercuryCacheTests.GalileoPackage(temp.FullName, null, true);
                AtlasCachePackage.Install(sibling, temp.FullName, temp.FullName, rasterFolder: atlas.RasterFolder);
                using var installed = MercuryCache.Open(atlas.RasterFolder("ganymede"), "ganymede");
                siblingId = installed.Id;
            }
            var external = Environment.GetEnvironmentVariable($"UNPHASED_{body.ToUpperInvariant()}_ZIP");
            if (saturn) panel.AtlasInstant = new DateTimeOffset(2017, 6, 15, 0, 0, 0, TimeSpan.Zero);
            ViewerRenderOutcome last = default;
            atlas.FramePublication = (result, active) => { if (active) last = result; };
            void Capture(string name) {
                if (!saturn || external == null || Environment.GetEnvironmentVariable("UNPHASED_SATURN_FRAMES") is not string path) return;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create((BitmapSource)atlas.Detail.Source));
                using var output = File.Open(Path.Combine(path, name+".png"), FileMode.CreateNew);
                encoder.Save(output);
                using var info = File.Open(Path.Combine(path, name+".json"), FileMode.CreateNew);
                System.Text.Json.JsonSerializer.Serialize(info, last);
            }
            var zip = external ?? Fixture();
            var import = atlas.ImportZipAsync(zip, request => AtlasCachePackage.ImportChoice.Replace);
            WaitForAtlas(() => import.IsCompleted, atlas);
            Assert.That(import.GetAwaiter().GetResult().RasterId, Is.EqualTo(body));
            if (external == null) File.Delete(zip);
            WaitForAtlas(() => atlas.Detail.Source != null && atlas.CapturePrintJob(true) != null, atlas);
            Assert.That(panel.AtlasTitle, Is.EqualTo(name+" Atlas"));
            if (mosaic) {
                var state = new { selected = name, focus = name, zoom = new { value = 2 },
                    layers = Array.Empty<string>(), overlays = Array.Empty<string>() };
                panel.Orrery.Receive(System.Text.Json.JsonSerializer.SerializeToElement(new { revision = 0, state }));
                Assert.That(panel.Orrery.HasAtlas, Is.True);
                Assert.That(panel.Orrery.AtlasLabel, Does.Contain(name));
            }
            Assert.That(atlas.MercuryCredit.Text, Does.Contain(mosaic ? "Galileo" : venus ? "Magellan" : "OPAL"));
            Assert.That(atlas.MercuryRelief.IsEnabled, Is.EqualTo(venus && external != null));
            Assert.That(atlas.ImageSaturation.IsEnabled, Is.EqualTo(!mosaic));
            Assert.That(atlas.OpalBand.Items.Count, Is.EqualTo(callisto ? 0 : europa ? external == null ? 2 : 6 : venus || ganymede ? 2 : body == "neptune" ? 7 : body == "uranus" ? 5 : 4));
            if (body is "uranus" or "neptune") {
                var old = atlas.OpalBand.SelectedIndex;
                atlas.OpalBand.SelectedIndex = atlas.OpalBand.Items.Count - 1;
                WaitForAtlas(() => atlas.CapturePrintJob(true) != null, atlas);
                Assert.That(atlas.MercuryCredit.Text, Does.Contain("Solar System Scope"));
                Assert.That(atlas.ImageSaturation.IsEnabled, Is.True);
                atlas.OpalBand.SelectedIndex = old;
                WaitForAtlas(() => atlas.CapturePrintJob(true) != null, atlas);
            }
            Assert.That(atlas.SaturnControls.Visibility == Visibility.Visible, Is.EqualTo(saturn));
            if (saturn) {
                Assert.That(atlas.SaturnInfo.Text, Does.Contain("mutual shadows"));
                Capture("globe");
                atlas.SaturnEncke.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForAtlas(() => atlas.CapturePrintJob(true) != null, atlas);
                Assert.That(panel.AtlasZoom, Is.EqualTo(48));
                Assert.That(atlas.MercuryCoordinates(new Point(atlas.Viewport.ActualWidth/2, atlas.Viewport.ActualHeight/2)),
                    Does.Contain("Encke gap"));
                Capture("encke");
                Assert.That(atlas.SaturnViews.Items.Count, Is.EqualTo(7));
                atlas.SaturnViews.SelectedIndex = 5;
                WaitForAtlas(() => atlas.CapturePrintJob(true) != null && panel.AtlasConsolePhase.Contains("System III"), atlas);
                Assert.That(panel.AtlasInstant, Is.EqualTo(new DateTimeOffset(2025,5,6,15,35,0,TimeSpan.Zero)));
                atlas.SaturnViews.SelectedIndex = 1;
                WaitForAtlas(() => atlas.CapturePrintJob(true) != null, atlas);
                Assert.That(atlas.OpalBand.SelectedIndex, Is.Zero);
                Assert.That(panel.AtlasInstant, Is.EqualTo(new DateTimeOffset(2017,6,15,0,0,0,TimeSpan.Zero)));
                Capture("shadows");
                void Toggle(CheckBox check) {
                    check.IsChecked = !check.IsChecked;
                    check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    WaitForAtlas(() => atlas.CapturePrintJob(true) != null, atlas);
                }
                Toggle(atlas.SaturnSource);
                Assert.That(atlas.SaturnInfo.Text, Does.Contain("Source map"));
                Assert.That(atlas.SaturnRings.IsEnabled, Is.False);
                Toggle(atlas.SaturnSource);
                Toggle(atlas.SaturnRings);
                Assert.That(atlas.SaturnPlanetShadow.IsEnabled, Is.False);
                Toggle(atlas.SaturnFill);
                Assert.That(atlas.SaturnInfo.Text, Does.Contain("masked equator"));
            }
            atlas.ImageBrightness.Value = .25;
            if (ganymede) {
                var instant = panel.AtlasInstant;
                var zoom = panel.AtlasZoom;
                atlas.OpalBand.SelectedIndex = 1;
                WaitForAtlas(() => atlas.CapturePrintJob(true) != null, atlas);
                Assert.That(atlas.ImageSaturation.IsEnabled, Is.True);
                Assert.That(panel.AtlasZoom, Is.EqualTo(zoom));
                Assert.That(panel.AtlasInstant, Is.EqualTo(instant));
            }
            if (callisto) {
                Assert.That(atlas.MercuryCredit.Text, Does.Contain("variable detail"));
                Assert.That(atlas.OpalBand.Visibility, Is.EqualTo(Visibility.Collapsed));
                Assert.That(atlas.ImageSaturation.ToolTip, Does.Contain("monochrome"));
                Assert.That(atlas.ImageBrightness.IsEnabled && atlas.ImageContrast.IsEnabled, Is.True);
                atlas.ImageContrast.Value = 1.25;
                atlas.MercuryGrid.IsChecked = true;
                atlas.MercuryGrid.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            }
            if (!europa && !callisto) atlas.ImageSaturation.Value = .4;
            atlas.OpalBand.SelectedIndex = mono;
            if (europa) {
                Assert.That(atlas.MercuryRelief.IsEnabled, Is.True);
                Assert.That(panel.AtlasZoom, Is.GreaterThan(10));
            }
            if (venus) Assert.That(panel.AtlasZoom, Is.GreaterThan(64));
            Assert.That(atlas.ImageSaturation.IsEnabled, Is.False);
            panel.AtlasInstant = panel.AtlasInstant.AddDays(1);
            WaitForAtlas(() => atlas.CapturePrintJob(true) != null, atlas);
            Assert.That(atlas.OpalBand.SelectedIndex, Is.EqualTo(mono));
            panel.SetAtlasZoom(2);
            if (mosaic) {
                if (callisto) {
                    atlas.SwitchBody(false, true, "ganymede");
                    WaitForAtlas(() => atlas.MercuryCredit.Text.Contains("Enhanced colour") && atlas.Detail.Source != null, atlas);
                    Assert.That(atlas.ImageBrightness.Value, Is.Zero);
                    Assert.That(atlas.MercuryGrid.IsChecked, Is.False);
                }
                if (ganymede || callisto) atlas.SwitchBody(false, true, "europa");
                atlas.SwitchBody(false, true, "io");
                atlas.SwitchBody(false, true, "venus");
            }
            atlas.SwitchBody(false, true);
            CheckBundledMap(atlas, "mercury");
            Assert.That(panel.AtlasTitle, Is.EqualTo("Mercury Atlas"));
            Assert.That(atlas.ImageBrightness.Value, Is.Zero);
            atlas.SwitchBody(false, true, body);
            WaitForAtlas(() => atlas.Detail.Source != null, atlas);
            Assert.That(panel.AtlasZoom, Is.EqualTo(2));
            Assert.That(atlas.ImageBrightness.Value, Is.EqualTo(.25));
            Assert.That(atlas.ImageSaturation.Value, Is.EqualTo(europa || callisto ? 1 : .4));
            Assert.That(atlas.OpalBand.SelectedIndex, Is.EqualTo(mono));
            if (saturn) {
                Assert.That(atlas.SaturnRings.IsChecked, Is.False);
                Assert.That(atlas.SaturnFill.IsChecked, Is.False);
            }
            if (callisto) {
                Assert.That(atlas.ImageContrast.Value, Is.EqualTo(1.25));
                Assert.That(atlas.MercuryGrid.IsChecked, Is.True);
            }
            if (!europa && !callisto) atlas.OpalBand.SelectedIndex = venus ? 0 : 1;
            Assert.That(atlas.ImageSaturation.IsEnabled, Is.EqualTo(!europa && !callisto));
            atlas.RasterReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(atlas.ImageSaturation.Value, Is.EqualTo(1));
            Assert.That(atlas.ImageBrightness.Value, Is.Zero);
            Assert.That(panel.AtlasZoom, Is.EqualTo(2));
            if (saturn) Assert.That(atlas.SaturnRings.IsChecked, Is.True);
            var previous = atlas.Detail.Source;
            atlas.BeginDrag(new Point(120, 110), true);
            atlas.MoveDrag(new Point(148, 105));
            atlas.EndDrag();
            WaitForAtlas(() => atlas.Detail.Source != previous && atlas.CapturePrintJob() != null, atlas);
            atlas.DisplayMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu = atlas.DisplayMode.ContextMenu;
            menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "View from Earth"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            WaitForAtlas(() => panel.AtlasConsolePhase.Contains(mosaic ? "Jupiter sight line" : venus ? "Radar surface" :
                body == "uranus" ? "° E" : body == "neptune" ? "° W" : "System III") && atlas.Detail.Source != null, atlas);
            Assert.That(atlas.Orientation.IsEnabled, Is.True);
            if (saturn) {
                atlas.OpalBand.SelectedIndex = 0;
                panel.SetAtlasZoom(1);
                WaitForAtlas(() => atlas.CapturePrintJob(true) != null, atlas);
                Capture("photo");
            }
            var folder = atlas.RasterFolder(body);
            using var opened = MercuryCache.Open(folder, body);
            if (venus) {
                // The package members still match their hashes. Only the source attribution is invalid.
                var previousPhoto = new MercuryCache.Sampler(opened, .001, false, band: "photo").Read(0, 0);
                Assert.That(previousPhoto.Valid, Is.True);
                Assert.That(() => AtlasCachePackage.Install(Fixture("source"), temp.FullName, temp.FullName,
                    rasterFolder: atlas.RasterFolder), Throws.TypeOf<InvalidDataException>()
                    .With.Message.Contains("Unexpected source SHA-256 for venus photo"));
                using var restored = MercuryCache.Open(folder, body);
                Assert.That(restored.Id, Is.EqualTo(opened.Id));
                Assert.That(new MercuryCache.Sampler(restored, .001, false, band: "photo").Read(0, 0),
                    Is.EqualTo(previousPhoto));
            }
            var faults = new List<string> { "body", "mixed", "digest", "mask",
                mosaic ? "truncated" : venus ? "look" : "filter",
                mosaic ? "grid" : venus ? "edition" : "rotation" };
            if (ganymede) faults.Add("edition");
            if (callisto) faults.AddRange(["odd", "bytes"]);
            foreach (var fault in faults)
                Assert.Throws<InvalidDataException>(() => AtlasCachePackage.Install(Fixture(fault),
                    temp.FullName, temp.FullName, rasterFolder: atlas.RasterFolder));
            var samples = opened.Bands.Select(b => new MercuryCache.Sampler(opened, .001, false, band: b)).ToArray();
            if (callisto) {
                using var sibling = MercuryCache.Open(atlas.RasterFolder("ganymede"), "ganymede");
                Assert.That(sibling.Id, Is.EqualTo(siblingId));
                var photo = new MercuryCache.Sampler(opened, .001, false);
                Assert.That(photo.Rgb || opened.Io || opened.HasTerrain, Is.False);
                Assert.That(photo.Read(14.7,304).Valid, Is.True);
                if (external == null) Assert.That(photo.Read(14.7,304).Intensity, Is.EqualTo(62));
                else {
                    using var index = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(
                        Path.Combine(folder, MercuryCache.ManifestFor(body))));
                    bool jpeg = index.RootElement.GetProperty("codecs").GetProperty("photo").ValueEquals("jpeg");
                    // Independent source values and decoded JPEG 75% probes from the full server export.
                    foreach (var (lat,west,dn,lossy) in new[] {(14.7,56d,74,71), (32.2,139.9,121,120), (-48.5,35.6,91,83),
                                                              (-63.5,357d,218,218), (.6,325.9,49,49)})
                        Assert.That(photo.Read(lat,-west).Intensity, Is.EqualTo(jpeg ? lossy : dn).Within(jpeg ? 2 : 0));
                    double lat28 = 90 - 28.5/42.05;
                    Assert.That(photo.Read(lat28,.001).Valid, Is.True);
                    Assert.That(photo.Read(lat28,-.001).Valid, Is.False);
                    Assert.That(photo.Read(0,179.999).Valid, Is.False);
                    Assert.That(photo.Read(-85,180).Valid, Is.False);
                }
            } else if (ganymede) {
                Assert.That(opened.Io, Is.False);
                var edge = samples[1].Read(0,359.9);
                Assert.That(edge.Green, Is.EqualTo(edge.Intensity));
                Assert.That(edge.Blue, Is.EqualTo(edge.Intensity));
                Assert.That(edge.Intensity, Is.EqualTo(samples[0].Read(0,359.9).Intensity));
                if (external == null) {
                    var value = samples[1].Read(0,120);
                    Assert.That((value.Intensity, value.Green, value.Blue), Is.EqualTo(((byte)57,(byte)45,(byte)33)));
                } else {
                    Assert.That(samples[1].Read(89.999,120).Valid, Is.False);
                    // The real JPEG 75% + lossless chroma replay samples the same Anat
                    // pixel as validate_ganymede.py. Allow small JPEG decoder differences.
                    var anat = samples[1].Read(-4.10,232);
                    Assert.That(anat.Intensity, Is.EqualTo(96).Within(2));
                    Assert.That(anat.Green, Is.EqualTo(92).Within(2));
                    Assert.That(anat.Blue, Is.EqualTo(78).Within(2));
                    Assert.That(edge.Intensity, Is.EqualTo(50).Within(2));
                    Assert.That(Enumerable.Range(1,359).Any(x => {
                        var v = samples[1].Read(0,x);
                        return v.Valid && v.Intensity != v.Blue;
                    }), Is.True);
                }
            } else if (europa) {
                var local = new MercuryCache.Sampler(opened,.001,true,band:"pwyll");
                var point = local.Read(-25.2998171,88.9563985);
                Assert.That(point.Valid, Is.True);
                Assert.That(point.Height, Is.EqualTo(external == null ? -217.5f : -218f));
                Assert.That(local.Read(0,0), Is.EqualTo(opened.Read(0,0)));
                if (external != null) {
                    Assert.That(opened.Read(-85,180).Valid, Is.False);
                    var cilix = new MercuryCache.Sampler(opened,.001,true,band:"cilix").Read(2.4316527,178.2327258);
                    Assert.That(cilix.Height, Is.EqualTo(1833.8734f).Within(.0001));
                    Assert.That(cilix.Intensity, Is.EqualTo(57));
                }
            } else if (venus) {
                var cell = new MercuryCache.Sampler(opened,.001,true,band:opened.Bands[1]).Read(65.2,3.3);
                Assert.That(cell.Green, Is.EqualTo(cell.Intensity));
                Assert.That(cell.Blue, Is.EqualTo(cell.Intensity));
                if (external != null) {
                    Assert.That(cell.Height, Is.EqualTo(10722));
                    Assert.That(cell.Intensity, Is.EqualTo(163));
                    Assert.That(opened.Read(83,80).Height, Is.NaN);
                }
                Assert.That(samples[0].Read(0,0), Is.EqualTo(samples[1].Read(0,0)));
            } else {
                if (saturn) {
                    Assert.That(samples.All(s => s.Read(20, 120).Valid), Is.True);
                    if (external != null) Assert.That(samples.All(s => !s.Read(89.9,120).Valid), Is.True);
                } else if (body is "uranus" or "neptune") {
                    Assert.That(samples.All(s => s.Read(0, 120).Valid), Is.True);
                    if (external != null) {
                        int pole = body == "uranus" ? 85 : -85;
                        var visual = new MercuryCache.Sampler(opened, 0, false, band: "visual");
                        Assert.That(visual.Read(-pole, 120).Valid && visual.Read(pole, 120).Valid, Is.True);
                        Assert.That(visual.Read(0, 0), Is.EqualTo(visual.Read(0, 360)));
                        Assert.That(samples.All(s => s.Read(pole,120).Valid && !s.Read(-pole,120).Valid), Is.True);
                    }
                } else Assert.That(samples.All(s => !s.Read(85, 120).Valid && s.Read(0, 120).Valid), Is.True);
                Assert.That(samples.Select(s => s.Read(saturn ? 20 : 0, 120)).Distinct().Count(), Is.GreaterThanOrEqualTo(3));
            }
            using var retained = MercuryCache.Open(folder, body);
            Assert.That(retained.Id, Is.EqualTo(opened.Id));
            Assert.That(Directory.Exists(atlas.MercuryFolder), Is.False);
            // The serial renderer disposes ZIP readers asynchronously. Wait for the
            // next open on the same queue before removing the temporary installation.
            atlas.SwitchBody(false, true);
            CheckBundledMap(atlas, "mercury");
            panel.ShowPlannerCommand.Execute(null);
            host.UpdateLayout();
        } finally { DeleteDockFixture(temp); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MercuryDockOfflineGlobe(bool terrain) {
        var temp = Directory.CreateTempSubdirectory("mercury-dock-");
        try {
            PluginSettings.Shared?.Dispose();
            var profiles = ProfilesWithNoSite();
            var viewerPath = Path.Combine(temp.FullName, "viewer.json");
            using var settings = new PluginSettings(profiles, viewerPath);
            settings.Initialize();
            var panel = new PlannerDockableVM(profiles, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
            var root = Panel(panel);
            var atlas = Only<LunarAtlasView>(root);
            atlas.MercuryFolder = Path.Combine(temp.FullName, "mercury-atlas");
            var arrow = (Button)root.FindName("AtlasBodyMenu");
            arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu = arrow.ContextMenu;
            var choices = menu.Items.OfType<MenuItem>().Where(item => item.IsCheckable).ToArray();
            Assert.That(choices.Select(item => item.Tag),
                Is.EquivalentTo(AtlasBodies.All.Keys), "WPF Atlas body registration");
            choices.Single(item => Equals(item.Tag, "mercury"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            host.UpdateLayout();
            Assert.That(panel.AtlasTitle, Is.EqualTo("Mercury Atlas"));
            Assert.That(atlas.Orientation.IsEnabled, Is.True);
            WaitForAtlas(() => atlas.Status.Text.Contains("observing location"), atlas);
            SelectOption(atlas.DisplayMode, "Globe view");
            CheckBundledMap(atlas, "mercury");
            var utc = panel.AtlasInstant;
            Assert.That(atlas.Toolbar.Visibility, Is.EqualTo(Visibility.Collapsed));
            var zip = Zakfo.Unphased.Tests.Features.atlas.MercuryCacheTests.Package(temp.FullName, terrain);
            var imported = atlas.ImportZipAsync(zip, request => AtlasCachePackage.ImportChoice.Replace);
            WaitForAtlas(() => imported.IsCompleted, atlas);
            Assert.That(imported.GetAwaiter().GetResult().Mercury, Is.True);
            File.Delete(zip);
            WaitForAtlas(() => atlas.Detail.Source != null, atlas);
            Assert.That(panel.AtlasTitle, Is.EqualTo("Mercury Atlas"));
            Assert.That(atlas.MercuryCredit.Text, Does.Contain("MESSENGER"));
            Assert.That(atlas.MercuryRelief.IsEnabled, Is.EqualTo(terrain));
            var center = new Point(atlas.Viewport.ActualWidth / 2, atlas.Viewport.ActualHeight / 2);
            Assert.That(atlas.MercuryCoordinates(center), Is.EqualTo($"{0:0.000}°  {0:0.000}°E"));
            var original = (BitmapSource)atlas.Detail.Source;
            byte RedAt(double x, double y) {
                var pixel = new byte[4];
                original.CopyPixels(new Int32Rect((int)(original.PixelWidth * x),
                    (int)(original.PixelHeight * y), 1, 1), pixel, 4, 0);
                Assert.That(pixel[3], Is.EqualTo(255));
                return pixel[2];
            }
            Assert.That(atlas.MercurySolarPanel.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(atlas.MercurySolar.Value, Is.EqualTo(.7));
            Assert.That(panel.AtlasTimeControls && !panel.AtlasSkyControls, Is.True);
            atlas.Options.IsExpanded = true;
            Assert.That(atlas.SliderBox.Visibility, Is.EqualTo(Visibility.Collapsed));
            atlas.ImageSection.IsChecked = true;
            atlas.ImageSection.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var options = (ScrollViewer)atlas.Options.Content;
            foreach (var width in new[] { 304, 240, 200 }) {
                options.Width = width;
                host.UpdateLayout();
                foreach (var slider in new[] { atlas.ImageContrast, atlas.ImageBrightness, atlas.MercurySolar }) {
                    Assert.That(slider.ActualWidth, Is.GreaterThanOrEqualTo(Math.Min(180, width - 60)), slider.Name);
                    Assert.That(slider.ActualWidth, Is.LessThanOrEqualTo(width));
                }
            }
            options.ClearValue(FrameworkElement.WidthProperty);
            atlas.Options.IsExpanded = false;
            host.UpdateLayout();
            var night = new DateTimeOffset(2026, 5, 11, 0, 0, 0, TimeSpan.Zero);
            CheckRedraw(() => panel.AtlasInstant = night);
            Assert.That(RedAt(.625, .625), Is.EqualTo(5));
            CheckRedraw(() => atlas.MercurySolar.Value = 1);
            Assert.That(RedAt(.625, .625), Is.Zero);
            CheckRedraw(() => panel.AtlasInstant = night.AddDays(-80));
            Assert.That(RedAt(.625, .625), Is.GreaterThan(13));
            CheckRedraw(() => atlas.MercurySolar.Value = 0);
            CheckRedraw(() => panel.AtlasInstant = utc);
            // The 8 by 4 fixture numbers cells from north to south, starting at 0 east.
            Assert.That(RedAt(.625, .375), Is.EqualTo(8));
            Assert.That(RedAt(.375, .375), Is.EqualTo(15));
            Assert.That(RedAt(.625, .625), Is.EqualTo(16));
            Assert.That(panel.BoundAtlasZoom(100), Is.EqualTo(64));
            Assert.That(atlas.PhotoBrightness.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(atlas.PhotoContrast.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(atlas.PhotoSaturation.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(atlas.ImageSaturation.IsEnabled, Is.False);
            Assert.That(atlas.ImageSaturation.ToolTip.ToString(), Does.Contain("monochrome"));
            Assert.That(atlas.ImageBrightness.IsEnabled && atlas.ImageContrast.IsEnabled, Is.True);
            Assert.That(atlas.ImageBrightness.TickFrequency, Is.EqualTo(.01));
            var moonContrast = settings.AtlasPhotoContrast;
            void CheckRedraw(Action change) {
                var old = atlas.Detail.Source;
                change();
                WaitForAtlas(() => atlas.Detail.Source != null && atlas.Detail.Source != old &&
                    atlas.CapturePrintJob() != null, atlas);
                original = (BitmapSource)atlas.Detail.Source;
            }
            var percent = Only<TextBox>(atlas.PhotoBrightness);
            var editor = (StackPanel)percent.Parent;
            CheckRedraw(() => ((Button)editor.Children[3]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            Assert.That(percent.Text, Is.EqualTo("1"));
            Assert.That(atlas.ImageBrightness.Value, Is.EqualTo(.01));
            void EnterPercent(string text, System.Windows.Input.Key key) {
                percent.Text = text;
                percent.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(root), 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent });
            }
            CheckRedraw(() => EnterPercent("2", System.Windows.Input.Key.Enter));
            EnterPercent("101", System.Windows.Input.Key.Enter);
            Assert.That(percent.Text, Is.EqualTo("2"));
            EnterPercent("20", System.Windows.Input.Key.Escape);
            Assert.That(atlas.ImageBrightness.Value, Is.EqualTo(.02));
            Assert.That(percent.Text, Is.EqualTo("2"));
            CheckRedraw(() => atlas.ImageBrightness.Value = 1);
            Assert.That(RedAt(.625, .625), Is.EqualTo(30));
            CheckRedraw(() => atlas.ImageContrast.Value = 1.5);
            Assert.That(RedAt(.625, .625), Is.LessThan(30));
            Assert.That(settings.AtlasPhotoContrast, Is.EqualTo(moonContrast));
            Assert.That(atlas.CapturePrintJob().Page(atlas.DefaultPrintOptions()).Title, Is.EqualTo("Mercury Atlas"));
            CheckRedraw(() => {
                atlas.MercuryGrid.IsChecked = true;
                atlas.MercuryGrid.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            });
            Assert.That(RedAt(.5, .5), Is.GreaterThan(100));
            CheckRedraw(() => atlas.ResetAtlasOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            Assert.That(atlas.MercurySolar.Value, Is.EqualTo(.7));
            CheckRedraw(() => atlas.MercurySolar.Value = 0);
            Assert.That(RedAt(.625, .625), Is.EqualTo(16));
            Assert.That(atlas.MercuryGrid.IsChecked, Is.False);
            if (Environment.GetEnvironmentVariable("UNPHASED_MERCURY_EVIDENCE") is { Length: > 0 } output) {
                ((FrameworkElement)root.FindName("StartupIntro")).Visibility = Visibility.Collapsed;
                host.UpdateLayout();
                var capture = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),
                    (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                capture.Render(root);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(capture));
                using var stream = File.Open(Path.Combine(output, $"dock-{terrain}.png"), FileMode.CreateNew);
                encoder.Save(stream);
            }
            if (terrain) {
                atlas.MercuryRelief.IsChecked = true;
                atlas.MercuryRelief.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                WaitForAtlas(() => atlas.Detail.Source != original, atlas);
            }
            panel.SetAtlasZoom(2);
            atlas.SwitchBody(false);
            Assert.That(atlas.MercuryTools.Visibility, Is.EqualTo(Visibility.Collapsed));
            atlas.SwitchBody(false, true);
            WaitForAtlas(() => atlas.Detail.Source != null, atlas);
            Assert.That(panel.AtlasZoom, Is.EqualTo(2));
            Assert.That(atlas.MercurySolar.Value, Is.Zero);
            Assert.That(panel.AtlasInstant, Is.EqualTo(utc));
            SelectOption(atlas.DisplayMode, "View from Earth");
            WaitForAtlas(() => atlas.Status.Text.Contains("observing location"), atlas);
            settings.SiteLatOverride = "51.4773207";
            settings.SiteLonOverride = "0";
            panel.AtlasInstant = new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero);
            WaitForAtlas(() => atlas.Detail.Source != null && panel.AtlasConsolePhase.Contains($"{95.6:0.0}"), atlas);
            Assert.That(panel.AtlasSkyControls && atlas.Orientation.IsEnabled, Is.True);
            Assert.That(atlas.MercurySolarPanel.Visibility, Is.EqualTo(Visibility.Collapsed));
            CheckRedraw(() => atlas.ImageBrightness.Value = .25);
            using (var restored = new PluginSettings(profiles, viewerPath)) {
                restored.Initialize();
                Assert.That(restored.ViewerPreferences("mercury")["Brightness"].GetDouble(), Is.EqualTo(.25));
                Assert.That(restored.ViewerPreferences("mars"), Is.Empty);
            }
            Assert.That(atlas.ImageSaturation.IsEnabled, Is.False);
            var prior = atlas.Detail.Source;
            SelectOption(atlas.Orientation, "North Up");
            WaitForAtlas(() => atlas.Detail.Source != prior, atlas);
            panel.AtlasInstant = new DateTimeOffset(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);
            WaitForAtlas(() => panel.AtlasConsolePhase.Contains($"{3.4:0.0}"), atlas);
            SelectOption(atlas.DisplayMode, "Globe view");
            Assert.That(atlas.Orientation.IsEnabled, Is.False);
            Assert.That(atlas.MercurySolarPanel.Visibility, Is.EqualTo(Visibility.Visible));
            panel.ShowPlannerCommand.Execute(null);
            host.UpdateLayout();
        } finally {
            // Detach even when a UI assertion fails, so a held archive cannot mask the failure.
            host.Content = null;
            host.UpdateLayout();
            DeleteDockFixture(temp);
        }
    }

    [Test]
    public void MoonMarsSwitchKeepsCamerasAndCancelsStaleFrames() {
        PluginSettings.Shared?.Dispose();
        var profiles = ProfilesWithNoSite();
        var viewerPath = Path.Combine(NINA.Core.Utility.CoreUtil.APPLICATIONTEMPPATH, "mars-switch-" + Guid.NewGuid() + ".json");
        using var settings = new PluginSettings(profiles, viewerPath);
        settings.Initialize();
        var panel = new PlannerDockableVM(profiles, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
        settings.SiteLatOverride = "50.0755";
        settings.SiteLonOverride = "14.4378";
        var atlas = Only<LunarAtlasView>(Panel(panel));
        atlas.MarsFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        panel.ShowAtlasCommand.Execute(null);
        panel.AtlasInstant = new DateTimeOffset(2026, 12, 13, 6, 0, 0, TimeSpan.Zero);
        WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0, atlas);
        double moonStrength = atlas.ShadowLevel.Value;
        atlas.ImageBrightness.Value = .02;
        Assert.That(settings.ViewerPreferences("lunar")["Brightness"].GetDouble(), Is.EqualTo(.02));
        Assert.That(panel.AtlasTitle, Is.EqualTo("Lunar Atlas"));
        panel.SetAtlasZoom(3);
        string moon = panel.AtlasConsoleRa;
        atlas.SwitchBody(true);
        // Cold map decoding and first render can outlast an ordinary UI update.
        WaitForAtlas(() => atlas.Detail.Source != null && panel.AtlasConsolePhase.Contains("MSD"), atlas, timeoutSeconds: 30);
        Assert.That(panel.AtlasZoom, Is.EqualTo(1));
        Assert.That(panel.AtlasConsoleRa, Is.Not.EqualTo(moon));
        Assert.That(atlas.ImageBrightness.Value, Is.Zero);
        Assert.That(atlas.MarsTiles.IsEnabled, Is.False);
        WaitForAtlas(() => atlas.Map.Targets.Count > 0, atlas);
        var catalogue = MarsRenderer.WithCatalogue([]).SelectMany(layer => layer.Features)
            .Select(feature => feature.Name).ToHashSet();
        Assert.That(atlas.Map.Targets.All(target => catalogue.Contains(target.Feature.Name)), Is.True);
        atlas.OverlayOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var overlays = atlas.OverlayOptions.ContextMenu;
        Assert.That(overlays.Items.OfType<MenuItem>().Count(item => item.IsChecked && item.IsEnabled), Is.EqualTo(6));
        overlays.IsOpen = false;
        var utc = panel.AtlasInstant;
        atlas.MarsSolScrub.Value = atlas.MarsSolScrub.Value < 720 ? 1220 : 100;
        Assert.That(panel.AtlasInstant, Is.Not.EqualTo(utc));
        panel.AtlasInstant = utc;
        Assert.That(atlas.Orientation.IsEnabled, Is.True);
        Assert.That(atlas.ShadowLevel.Value, Is.EqualTo(1));
        SelectOption(atlas.DisplayMode, "Globe view");
        WaitForAtlas(() => atlas.CapturePrintJob() != null, atlas);
        atlas.ShadowLevel.Value = .4;
        var previous = atlas.Detail.Source;
        atlas.BeginDrag(new Point(120, 110), true);
        atlas.MoveDrag(new Point(148, 105));
        atlas.EndDrag();
        WaitForAtlas(() => atlas.Detail.Source != previous && atlas.CapturePrintJob() != null, atlas);
        atlas.DisplayMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var menu = atlas.DisplayMode.ContextMenu;
        menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "View from Earth")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
        Assert.That(atlas.ShadowLevel.Value, Is.EqualTo(1), "Photo starts fully lit independently of Globe");
        atlas.ShadowLevel.Value = .65;
        panel.SetAtlasZoom(2);
        WaitForAtlas(() => atlas.CapturePrintJob() != null, atlas);
        Assert.That(atlas.Orientation.IsEnabled, Is.True);
        panel.AtlasInstant = panel.AtlasInstant.AddHours(1);
        atlas.SwitchBody(false);
        WaitForAtlas(() => panel.AtlasConsoleRa.Length > 0 && !panel.AtlasConsolePhase.Contains("MSD"), atlas);
        Assert.That(panel.AtlasZoom, Is.EqualTo(3));
        Assert.That(atlas.Detail.Source, Is.Null);
        Assert.That(atlas.ShadowLevel.Value, Is.EqualTo(moonStrength));
        atlas.SwitchBody(true);
        WaitForAtlas(() => atlas.CapturePrintJob() != null, atlas);
        Assert.That(atlas.ShadowLevel.Value, Is.EqualTo(.65).Within(.0001));
        Assert.That(panel.AtlasZoom, Is.EqualTo(2));
        Assert.That(atlas.Orientation.IsEnabled, Is.True);
        atlas.DisplayMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        menu = atlas.DisplayMode.ContextMenu;
        menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Globe view")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
        Assert.That(atlas.ShadowLevel.Value, Is.EqualTo(.4).Within(.0001), "Globe lighting survived both switches");
    }
}

[TestFixture]
public class MarsViewTests {
    [Test]
    public void MissingMarsCacheUsesBundledIllustrationInBothViews() {
        var folder = Path.Combine(TestEnvironment.Root, "no-mars-" + Guid.NewGuid().ToString("N"));
        using var renderer = new MarsRenderer(folder);
        Assert.That(renderer.Cache, Is.Null);
        Assert.That(renderer.MapLabel, Does.Contain("4K").And.Contain("Solar System Scope"));
        Assert.That(MercuryCache.VisualPixel(0, 0, 4096), Is.EqualTo((1024 * 4096 + 2048) * 3));
        Assert.That(MercuryCache.VisualPixel(0, -180, 4096), Is.EqualTo(MercuryCache.VisualPixel(0, 180, 4096)));
        var site = new Site(50.0755, 14.4378, 200);
        var instant = new DateTimeOffset(2026, 12, 13, 2, 36, 0, TimeSpan.Zero);
        foreach (bool globe in new[] { false, true }) {
            var geometry = LunarAtlasGeometry.CalculateMars(instant, site, out var solar, globe);
            var view = new LunarProjection(geometry, !globe, globe ? new LunarGlobeView(-5, 137.5) : null, MarsRenderer.Radius);
            var options = new MarsRenderer.Options(1, .6, 0, new(1,1,1), false, false, true, []);
            var frame = renderer.Render(view, new Rect(-1,-1,2,2), 128, 128, (float)solar, options, default);
            var pixels = new int[128 * 128];
            frame.Image.CopyPixels(pixels, 128 * 4, 0);
            Assert.That(pixels.Where(p => p < 0).Distinct().Count(), Is.GreaterThan(500));
        }
        Assert.That(Directory.Exists(folder), Is.False);
    }

    // Same independent JPL Horizons DE441 records as tools/test_mars_viewer.py.
    [TestCase(0, -57.049338, 90.65422, 8.92192179, 17.28)]
    [TestCase(6, -144.699960, 90.67597, 8.90374242, 48.89)]
    [TestCase(12, 127.649839, 90.69752, 8.88599587, 1.08)]
    public void GeometryAtGreenwich(int hour, double east, double illuminated, double minutes, double altitude) {
        var instant = new DateTimeOffset(2026, 12, 13, hour, 0, 0, TimeSpan.Zero);
        var site = new Site(51.4773207, 0, 67.0693);
        var geometry = LunarAtlasGeometry.CalculateMars(instant, site, out var solar);
        var center = LunarGlobeView.FromObserver(geometry.Observer);
        Assert.That(center.Longitude, Is.EqualTo(east).Within(.15));
        Assert.That(geometry.IlluminatedFraction * 100, Is.EqualTo(illuminated).Within(.05));
        Assert.That(geometry.ObserverDistanceKm / 299792.458 / 60, Is.EqualTo(minutes).Within(.003));
        Assert.That(solar, Is.InRange(.002, .004));
        var console = LunarAtlasScene.ConsoleReadouts(instant, site, geometry, CosineKitty.Body.Mars);
        Assert.That(console.Alt, Is.EqualTo(FormattableString.Invariant($"{altitude:F1}°")));
        var view = new LunarProjection(geometry, true, null, MarsRenderer.Radius);
        Assert.That(view.TryNormalAt(0, 0, out var n, out _), Is.True);
        Assert.That(Vector3.Dot(n, geometry.Observer), Is.EqualTo(1).Within(1e-5));
        Assert.That(Vector3.Dot(view.Up, geometry.Horizon), Is.EqualTo(1).Within(1e-5));
        Assert.That(LunarAtlasScene.ConsoleReadouts(instant, site, geometry, CosineKitty.Body.Mars, _ => 75).Phase,
            Does.Contain("Below horizon"));
    }

    [Test]
    public void FreeGlobeUsesMarsTimeAtGaleAndPhotoUsesLightTime() {
        var time = new DateTimeOffset(2026, 12, 13, 2, 36, 0, TimeSpan.Zero);
        var local = LunarAtlasGeometry.CalculateMars(time, default, out _, true);
        var photo = LunarAtlasGeometry.CalculateMars(time, default, out _);
        var sun = LunarGlobeView.FromObserver(local.Sun);
        Assert.That(sun.Longitude, Is.EqualTo(-133.69475).Within(.15));
        Assert.That(sun.Latitude, Is.EqualTo(14.1272).Within(.25));
        Assert.That(LunarGlobeView.FromObserver(photo.Sun).Longitude - sun.Longitude, Is.InRange(2, 2.4));
    }

    [Test]
    public void CtxIndexWrapsTheDateLineAndKeepsAdjacentCellsDistinct() {
        Assert.That(MarsRenderer.CtxCell(-179, -2), Is.EqualTo(MarsRenderer.CtxCell(181, -2)));
        Assert.That(MarsRenderer.CtxCell(-.1, -2), Is.EqualTo(MarsRenderer.CtxCell(359.9, -2)));
        Assert.That(MarsRenderer.CtxCell(-.1, -2), Is.Not.EqualTo(MarsRenderer.CtxCell(.1, -2)));
    }

    [Test]
    public void ColourAndRimLightPreserveDetailAndNightFloor() {
        var gray = new Vector3(80);
        var baseMap = new Vector3(140, 80, 60);
        var rgb = MarsRenderer.Colour(gray, baseMap, 1);
        Assert.That(MarsRenderer.Colour(gray, baseMap, 0), Is.EqualTo(gray));
        Assert.That(rgb.X, Is.GreaterThan(rgb.Z));
        Assert.That(MarsRenderer.Colour(gray, baseMap, .5f).X, Is.EqualTo((rgb.X + 80) / 2).Within(.001));
        Assert.That(MarsRenderer.Light(-.01f, .22f, 0, .003f), Is.GreaterThan(.3));
        Assert.That(MarsRenderer.Light(.001f, .22f, 1, .003f), Is.EqualTo(MarsRenderer.Light(-.1f, 0, 0, .003f)));
    }
}
