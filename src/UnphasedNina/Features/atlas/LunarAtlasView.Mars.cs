// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NINA.Core.Utility;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;
using Vector3 = System.Numerics.Vector3;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    private bool mars, switchingBody;
    private string marsFolder = MarsCache.InstalledFolder;
    internal string MarsFolder {
        get => MarsCache.ResolveActiveFolder(marsFolder);
        set {
            marsFolder = value;
            observer?.Evidence?.SelectMars(observer.Cache, MarsFolder);
        }
    }
    private MarsRenderer marsRenderer;
    // Per-view developer selection. Never persisted in the observer's profile.
    internal MarsRenderer.ShadowPrecision MarsShadowPrecision { get; set; }
    private readonly HashSet<string> hiddenMars = new();
    private readonly HashSet<string> hiddenVectors = new();
    private AtlasLayer[] regions = [];
    private string selectedRegion, marsCacheId;
    private float solarRadius;
    private sealed record Camera(LunarGlobeView? Globe, bool Photo, bool Horizon, Vector Pan, double PanFitDiameter, double Zoom,
        double Contrast, double Brightness, double Saturation, double Shadow, double Detail);
    private Camera moonCamera, marsCamera;
    private double marsGlobeLight, marsPhotoLight = 1;
    private bool restoringLight;

    private void SavePlanetDisplay() {
        if (switchingBody || dock == null || (!mars && !mercury)) return;
        var values = new Dictionary<string, object> {
            ["Brightness"] = ImageBrightness.Value, ["Contrast"] = ImageContrast.Value,
            ["Saturation"] = ImageSaturation.Value
        };
        if (mercury) {
            // Saving brightness on a default map must preserve the imported layer for later use.
            if (SelectedBand == null) {
                foreach (var (key, value) in dock.AtlasSettings.ViewerPreferences(rasterId))
                    if (key is "GanymedeBand" or "TitanMap" or "EuropaSite" or "RadarBand" or "OpalBand")
                        values[key] = value;
            }
            if (rasterId == "mercury") values["SolarLighting"] = MercurySolar.Value;
            if (rasterId == "ganymede" && SelectedBand != null) values["GanymedeBand"] = SelectedBand;
            if (rasterId == "titan" && SelectedBand != null) values["TitanMap"] = SelectedBand;
            if (rasterId == "europa" && SelectedBand != null) values["EuropaSite"] = SelectedBand;
            if (rasterId == "venus" && SelectedBand != null) values["RadarBand"] = SelectedBand;
            if (rasterId == "saturn") {
                values["RingLabels"] = SaturnLabels.IsChecked == true;
                values["Rings"] = SaturnRings.IsChecked == true;
                values["RingShadow"] = SaturnRingShadow.IsChecked == true;
                values["PlanetShadow"] = SaturnPlanetShadow.IsChecked == true;
                values["Fill"] = SaturnFill.IsChecked == true;
                values["SourceMap"] = SaturnSource.IsChecked == true;
            }
            if (rasterId is "jupiter" or "saturn" or "uranus" or "neptune" && SelectedBand != null) values["OpalBand"] = SelectedBand;
            values["Grid"] = MercuryGrid.IsChecked == true;
            values["Relief"] = MercuryRelief.IsChecked == true;
        } else {
            values["NightPassthrough"] = MarsNight.Value;
            values["Relief"] = MarsRelief.IsChecked == true;
            values["CastShadows"] = MarsCast.IsChecked == true;
            values["ShadowIntensity"] = marsGlobeLight;
            values["PhotoLighting"] = marsPhotoLight;
        }
        dock.AtlasSettings.SaveViewerPreferences(mercury ? rasterId : "mars", values);
    }

    private void LoadPlanetDisplay() {
        var key = mercury ? rasterId : "mars";
        var saved = dock.AtlasSettings.ViewerPreferences(key);
        var display = ViewerDisplaySettings.Resolve(AtlasBodies.All[key].DisplayProfile, "globe",
            new Dictionary<string, bool>(), saved);
        ImageContrast.Value = display.Settings["Contrast"].GetDouble();
        ImageBrightness.Value = display.Settings["Brightness"].GetDouble();
        ImageSaturation.Value = display.Settings["Saturation"].GetDouble();
        if (mercury) {
            if (rasterId == "saturn") {
                bool Flag(string key, bool fallback = true) => saved.TryGetValue(key, out var item)
                    ? item.ValueKind == System.Text.Json.JsonValueKind.True : fallback;
                SetSaturnOptions(Flag("Rings"), Flag("RingShadow"), Flag("PlanetShadow"), Flag("Fill"), Flag("SourceMap", false), Flag("RingLabels", false));
            }
            if (key == "mercury") MercurySolar.Value = display.Settings["SolarLighting"].GetDouble();
            MercuryGrid.IsChecked = display.Settings["Grid"].GetBoolean();
            MercuryRelief.IsChecked = display.Settings["Relief"].GetBoolean();
        } else {
            marsGlobeLight = display.Settings["ShadowIntensity"].GetDouble();
            marsPhotoLight = saved.TryGetValue("PhotoLighting", out var light) &&
                light.ValueKind == System.Text.Json.JsonValueKind.Number && light.TryGetDouble(out var strength)
                && strength is >= 0 and <= 1 ? strength : 1;
            MarsNight.Value = display.Settings["NightPassthrough"].GetDouble();
            // Retain terrain choices even while lighting is off.
            MarsRelief.IsChecked = !saved.TryGetValue("Relief", out var relief) || relief.ValueKind != System.Text.Json.JsonValueKind.False;
            MarsCast.IsChecked = !saved.TryGetValue("CastShadows", out var cast) || cast.ValueKind != System.Text.Json.JsonValueKind.False;
            SetMarsLight();
        }
    }

    private void SetMarsLight() {
        restoringLight = true;
        try { ShadowLevel.Value = globe.HasValue ? marsGlobeLight : marsPhotoLight; }
        finally { restoringLight = false; }
        SyncMarsLighting();
    }

    private void OnMarsLighting(object sender, RoutedEventArgs args) {
        if (!mars || switchingBody || restoringLight || dock == null) return;
        if (globe.HasValue) marsGlobeLight = ShadowLevel.Value;
        else marsPhotoLight = ShadowLevel.Value;
        SyncMarsLighting();
        SavePlanetDisplay();
        RequestFrame();
    }

    private void SyncMarsLighting() {
        var enabled = CaptureDisplay().State.Available;
        MarsNight.IsEnabled = enabled.Contains("NightPassthrough");
        MarsRelief.IsEnabled = enabled.Contains("Relief");
        MarsCast.IsEnabled = enabled.Contains("CastShadows");
        FullShadowControl.IsEnabled = enabled.Contains("FullResolutionShadows");
    }

    private Camera CaptureCamera() => new(globe, IsPhoto, horizonUp, pan, panFitDiameter, dock.AtlasZoom, ImageContrast.Value,
        ImageBrightness.Value, ImageSaturation.Value, ShadowLevel.Value, FeatureDetail.Value);

    internal void SwitchBody(bool next, bool nextMercury = false, string nextRaster = "mercury") {
        if (dock == null || switchingBody || changingCache) return;
        if (next == mars && nextMercury == mercury && (!mercury || nextRaster == rasterId)) return;
        dock.Observation?.Begin("body", nextMercury ? AtlasBodies.All[nextRaster].Name : next ? "Mars" : "Lunar");
        switchingBody = true;
        try {
            if (mercury) rasterCameras[rasterId] = CaptureCamera();
            else if (mars) marsCamera = CaptureCamera();
            else moonCamera = CaptureCamera();
            if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
            pending?.Cancel();
            pending = null;
            contrastTimer.Stop();
            passthroughTimer.Stop();
            reliefTimer.Stop();
            shadowPending?.Cancel();
            imagePending?.Cancel();
            ClearDetail();
            photoHistory.Clear();
            shadowHistory.Clear();
            projection = shadowProjection = null;
            globeShadow = null;
            displayed = null;
            Map.SetFrame(null, false, false);
            Map.SetShadowMask(null);
            Map.SetShadowDetail(null);
            Map.SetPlanetMap(next || nextMercury ? [] : null, [], []);
            VectorFallback.SetFrame(null, false, false);
            Surface.Source = SlopeSurface.Source = null;
            DiskLayer.Visibility = Visibility.Collapsed;
            dock.SetAtlasConsole("", "", "", "", "");
            dock.SetAtlasConsoleCursor("");
            mars = next;
            if (nextMercury && rasterId != nextRaster) ReleaseMercury();
            rasterId = nextRaster;
            mercury = nextMercury;
            FeatureSearch.Visibility = mercury ? Visibility.Collapsed : Visibility.Visible;
            ResetFeatures();
            dock.SelectAtlasBody(mars, mercury, rasterId);
            dock.SetAtlasConsoleTarget("Click atlas to select");
            Toolbar.Visibility = Map.Visibility = VectorFallback.Visibility =
                mercury ? Visibility.Collapsed : Visibility.Visible;
            foreach (var control in new FrameworkElement[] { OverlayOptions, ImageCache, FeatureDetail, ShadowLevel, AtlasLabelSize })
                ((FrameworkElement)control.Parent).Visibility = mercury ? Visibility.Collapsed : Visibility.Visible;
            MercuryTools.Visibility = mercury ? Visibility.Visible : Visibility.Collapsed;
            if (!mercury) ReleaseMercury();
            if (!mars) ReleaseMars();
            else _ = renders.RunAsync(() => { LunarGpuRelief.Clear(); LunarGpuPhoto.Clear(); });
            Map.SetCraterCatalog(mercury || mars ? null : craterCatalog);
            MarsTools.Visibility = MarsTiles.Visibility = MarsBoundaryOptions.Visibility =
                mars ? Visibility.Visible : Visibility.Collapsed;
            if (!mars) MarsColourRow.Visibility = Visibility.Collapsed;
            var saved = mercury ? rasterCameras.GetValueOrDefault(rasterId) : mars ? marsCamera : moonCamera;
            // A fresh body follows the observing site and time. Returning to a body restores its own camera.
            saved ??= new(null, true, true, default, 0, 1, 1, 0, 1, .8, FeatureDetail.Value);
            horizonUp = saved.Horizon;
            SetDisplayMode(saved.Globe, saved.Photo);
            UpdateSections();
            dock.SetAtlasZoom(saved.Zoom);
            pan = saved.Pan;
            panFitDiameter = saved.PanFitDiameter;
            ImageContrast.Value = saved.Contrast;
            ImageBrightness.Value = saved.Brightness;
            ImageSaturation.Value = saved.Saturation;
            ShadowLevel.Value = saved.Shadow;
            FeatureDetail.Value = saved.Detail;
            MarsLighting.Visibility = mars ? Visibility.Visible : Visibility.Collapsed;
            LightingLabel.Text = mars ? "Solar lighting" : "Shadow intensity";
            ShadowLevel.SmallChange = ShadowLevel.TickFrequency = mars ? .05 : .1;
            FullShadowControl.IsEnabled = true;
            if (mars || mercury) LoadPlanetDisplay();
            if (!mercury) UpdateOverlays();
        } finally { switchingBody = false; }
        UpdateViewport();
        if (!mars && !mercury) RequestFrame();
    }

    private void ReleaseMars() {
        var old = marsRenderer;
        marsRenderer = null;
        if (old != null) _ = renders.RunAsync(old.Dispose);
    }

    private void ResetMarsOptions() {
        ImageContrast.Value = ImageSaturation.Value = 1;
        ImageBrightness.Value = 0;
        marsGlobeLight = 0;
        marsPhotoLight = 1;
        MarsNight.Value = .2;
        MarsRelief.IsChecked = MarsCast.IsChecked = true;
        SetMarsLight();
        SavePlanetDisplay();
        FeatureDetail.Value = DefaultOverlayDetail;
        MarsColour.Value = (marsRenderer?.Cache?.Draft.BaseColour ?? 0) / 100;
        hiddenMars.Clear();
        hiddenVectors.Clear();
        MarsBoundaries.IsChecked = false;
        SetMarsVectors();
        RequestMars();
    }

    private void LoadMarsControls() {
        ResetFeatures();
        var cache = marsRenderer.Cache;
        SyncMarsLighting();
        if (marsCacheId != cache?.Id) {
            hiddenMars.Clear();
            hiddenVectors.Clear();
            selectedRegion = null;
            marsCacheId = cache?.Id;
            MarsColour.Value = (cache?.Draft.BaseColour ?? 0) / 100;
        }
        var layers = cache?.Layers.Values.ToArray() ?? [];
        regions = layers.Where(l => l.Bounds[2] - l.Bounds[0] < 359.925).OrderBy(l => l.Key).ToArray();
        // Restoring a saved target must not recenter a panned camera.
        MarsTiles.SelectionChanged -= OnMarsTile;
        try {
            MarsTiles.ItemsSource = new[] { "Go to tile…" }.Concat(regions.Select(l => l.Key.Replace("mars-", ""))).ToArray();
            MarsTiles.SelectedIndex = Array.FindIndex(regions, l => l.Key == selectedRegion) + 1;
        } finally { MarsTiles.SelectionChanged += OnMarsTile; }
        MarsBoundaries.IsEnabled = MarsTiles.IsEnabled = regions.Length > 0;
        MarsColourRow.Visibility = layers.Any(l => l.Catalogue == "mars-viking") && layers.Any(l => l.Catalogue == "mars-ctx-jezero")
            ? Visibility.Visible : Visibility.Collapsed;
        MarsColourLabel.Text = $"{MarsColour.Value:P0}";
        SetMarsVectors();
    }

    internal static Vector3[] TileOutline(AtlasLayer layer) {
        var b = layer.Bounds;
        var line = new List<Vector3>();
        for (int side = 0; side < 4; side++) {
            for (int i = 0; i < 32; i++) {
                double t = i / 32d;
                double x = side switch { 0 => t, 1 => 1, 2 => 1 - t, _ => 0 };
                double y = side switch { 0 => 0, 1 => t, 2 => 1, _ => 1 - t };
                line.Add(LunarProjection.Direction(b[1] + y * (b[3] - b[1]), b[0] + x * (b[2] - b[0])));
            }
        }
        line.Add(line[0]);
        return line.ToArray();
    }

    private void SetMarsVectors() {
        if (!mars) return;
        var layers = marsRenderer?.Overlays.Where(l => !hiddenVectors.Contains(l.Id)).ToArray() ?? [];
        Map.SetPlanetMap(layers.SelectMany(l => l.Features).Select(p => new LunarFeature(p.Name, p.Kind,
            p.Latitude, p.Longitude, p.Diameter, p.Major)).ToArray(),
            layers.SelectMany(l => l.Paths).Select(path => path.Select(p => LunarProjection.Direction(p.Latitude, p.Longitude)).ToArray()).ToArray(),
            MarsBoundaries.IsChecked == true ? regions.Where(l => !hiddenMars.Contains(l.Catalogue)).Select(TileOutline).ToArray() : []);
        ShowFeature(Map.Selected);
    }

    private void OnMarsBoundaries(object sender, RoutedEventArgs args) => SetMarsVectors();

    private void OnMarsTile(object sender, SelectionChangedEventArgs args) {
        if (!mars || dock == null || MarsTiles.SelectedIndex < 0) return;
        if (MarsTiles.SelectedIndex == 0) { selectedRegion = null; return; }
        var layer = regions[MarsTiles.SelectedIndex - 1];
        selectedRegion = layer.Key;
        var b = layer.Bounds;
        pan = default;
        SetDisplayMode(new((b[1] + b[3]) / 2, (b[0] + b[2]) / 2), true);
        dock.SetAtlasZoom(Math.Clamp(90 / Math.Max(b[2] - b[0], b[3] - b[1]), 1, 192));
        RequestFrame();
    }

    private bool syncingMars;
    private void SyncSol() {
        double date = LunarAtlasScene.MarsDay(new CosineKitty.AstroTime(dock.AtlasInstant.UtcDateTime));
        syncingMars = true;
        try {
            int minutes = (int)Math.Floor((date - Math.Floor(date)) * 1440);
            MarsSolScrub.Value = minutes;
            MarsTime.Text = $"{minutes / 60:00}:{minutes % 60:00}";
        }
        finally { syncingMars = false; }
    }

    private void OnMarsScrub(object sender, RoutedPropertyChangedEventArgs<double> args) {
        if (syncingMars || !mars || dock == null) return;
        double date = LunarAtlasScene.MarsDay(new CosineKitty.AstroTime(dock.AtlasInstant.UtcDateTime));
        // Aim at the middle of the selected minute so round-off cannot change the sol.
        dock.AtlasInstant = dock.AtlasInstant.AddDays((Math.Floor(date) + (args.NewValue + .5) / 1440 - date) * LunarAtlasScene.SolDays);
    }

    private void OnMarsSol(object sender, RoutedEventArgs args) {
        if (mars && dock != null && sender is Button button)
            dock.AtlasInstant = dock.AtlasInstant.AddDays(button.Tag as string == "-1" ? -LunarAtlasScene.SolDays : LunarAtlasScene.SolDays);
    }

    private void MarsMenu(bool overlays) {
        var menu = new ContextMenu();
        var cache = marsRenderer?.Cache;
        if (overlays) {
            foreach (var (id, label) in new[] {
                ("mars-iau-features", "Named features"), ("mars-landing-sites", "Landing and impact sites"),
                ("mars-curiosity-track", "Curiosity"), ("mars-perseverance-track", "Perseverance"),
                ("mars-opportunity-track", "Opportunity"), ("mars-spirit-track", "Spirit") }) {
                bool present = marsRenderer?.Overlays.Any(l => l.Id == id) == true;
                var entry = MenuEntry(label, present ? "Toggle the local overlay. Site markers also use the Landings switch."
                    : "Build a Mars cache with this overlay in Atlas and import the new ZIP.");
                entry.IsEnabled = present;
                entry.IsCheckable = true;
                entry.IsChecked = present && !hiddenVectors.Contains(id);
                entry.Click += (_, _) => {
                    if (entry.IsChecked) hiddenVectors.Remove(id);
                    else hiddenVectors.Add(id);
                    SetMarsVectors();
                };
                menu.Items.Add(entry);
            }
        } else {
            menu.Items.Add(CacheMapRow(marsRenderer?.MapLabel ?? "Mars · loading…", "Import a Mars ZIP to change the offline cache."));
            foreach (var group in (cache?.Layers.Values ?? []).GroupBy(l => l.Catalogue)) {
                string name = group.Key switch {
                    "mars-viking" => "Viking colour", "mars-mola" => "MOLA elevation", "mars-ctx-jezero" => "CTX detail",
                    "mars-hrsc-colour" => "HRSC colour", _ => "HRSC elevation"
                };
                var entry = MenuEntry($"{name} · {group.Count()} {(group.Count() == 1 ? "tile" : "tiles")}",
                    cache.LayerCredit(group.Key) + "\n" + (group.First().HeightDatum ?? "Toggle this imagery layer."));
                entry.IsCheckable = true;
                entry.IsChecked = !hiddenMars.Contains(group.Key);
                entry.Click += (_, _) => {
                    if (entry.IsChecked) hiddenMars.Remove(group.Key);
                    else hiddenMars.Add(group.Key);
                    SetMarsVectors();
                    RequestFrame();
                };
                menu.Items.Add(entry);
            }
            menu.Items.Add(new Separator());
            AddImport(menu);
        }
        OpenMenu(overlays ? OverlayOptions : ImageCache, menu);
    }

    private MarsRenderer.Options MarsOptions(double zoom, DockDisplay display = null) {
        display ??= CaptureDisplay();
        return new(zoom, display.Number("ColorPassthrough"), display.Number("ShadowIntensity"),
            display.Grade with { Contrast = display.Number("Contrast") },
            dock.AtlasSettings.Scheme == ChartScheme.Night, display.GpuRelief,
            display.FullShadows, hiddenMars.ToArray(), GlobePreview, display.Flag("Relief"),
            display.Flag("CastShadows"), (float)display.Number("NightPassthrough"),
            MarsShadowPrecision, globe);
    }

    private async void RequestMars() {
        if (changingCache || switchingBody || dock == null || !mars || VisibleRaster() is not { } raster) return;
        SyncSol();
        pending?.Cancel();
        using var job = new CancellationTokenSource();
        pending = job;
        var camera = globe;
        var instant = dock.AtlasInstant;
        var site = dock.AtlasSettings.EffectiveAtlasSite();
        var horizon = dock.AtlasSettings.ActiveHorizon;
        displayed = null;
        var observed = Observe(marsRenderer == null ? "mars-open" : "mars", true);
        try {
            // Open the installed catalogue even without a site. Choosing a search
            // result can take the user directly into the site-independent globe.
            var renderer = marsRenderer;
            if (renderer == null) {
                Status.Text = "Opening Mars…";
                string folder = MarsFolder;
                var session = await renders.RunAsync(() => new MarsRenderer(folder), job.Token, observed);
                await PublishOnUi(() => {
                    if (pending != job || job.IsCancellationRequested) { observed?.Discard(job.IsCancellationRequested); session.Dispose(); return; }
                    marsRenderer = session;
                    LoadMarsControls();
                    if (pending == job) RequestMars();
                });
                return;
            }
            if (site == null && !camera.HasValue) {
                observed?.Action.End("failed", "missing-site");
                ClearDetail();
                projection = null;
                Map.SetFrame(null, false, false);
                dock.SetAtlasConsole("", "", "", "", "");
                Status.Text = "Set an observing location in N.I.N.A. for View from Earth, or choose Globe view to explore without a site.";
                return;
            }
            var display = CaptureDisplay();
            var settings = MarsOptions(dock.AtlasZoom, display);
            MarsRelief.IsEnabled = display.State.Available.Contains("Relief");
            MarsCast.IsEnabled = display.State.Available.Contains("CastShadows");
            FullShadowControl.IsEnabled = display.State.Available.Contains("FullResolutionShadows");
            double scale = PlanetRasterScale(settings.Moving, raster.Width, raster.Height);
            var bounds = raster.Bounds;
            var contract = display.Apply(new ViewerRenderRequest(Guid.NewGuid().ToString("N"), "mars", renderer.Cache?.Id ?? "bundled",
                instant.ToUniversalTime(), site.GetValueOrDefault(), camera.HasValue ? "globe" : "photo",
                new ViewerViewport(Math.Max(1, (int)(raster.Width * scale)), Math.Max(1, (int)(raster.Height * scale)),
                    scale, settings.Zoom, 0, 0, camera?.Latitude, camera?.Longitude,
                    new ViewerCrop(bounds.X, bounds.Y, bounds.Width, bounds.Height)),
                horizonUp, settings.Moving, settings.Gpu, settings.Full));
            FrameSettingsResolved?.Invoke(contract, display, settings);
            if (!contract.Preview) await Task.Delay(55, job.Token);
            var (frame, radius, image, console, outcome) = await renders.RunAsync(() => {
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                var geometry = LunarAtlasGeometry.CalculateMars(contract.Instant, contract.Site, out double solar, camera.HasValue);
                var view = new LunarProjection(geometry, contract.HorizonUp, camera, MarsRenderer.Radius);
                var readout = LunarAtlasScene.ConsoleReadouts(contract.Instant, contract.Site, geometry, CosineKitty.Body.Mars,
                    az => horizon?.GetAltitude(az) ?? 0, camera?.Longitude);
                var image = renderer.Render(view, bounds, contract.Viewport.Width, contract.Viewport.Height,
                    (float)solar, settings, job.Token, observed != null);
                var result = new ViewerRenderOutcome(contract, "CPU", image.UsedGpu ? "GPU" : image.TerrainUsed > 0 ? "CPU" : null,
                    null, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                return (view, (float)solar, image, readout, result);
            }, job.Token, observed);
            if (BeforeFramePublication is { } beforePublication)
                await beforePublication(outcome);
            await PublishOnUi(() => {
                if (!mars || !outcome.CanPresent(pending == job ? contract.Id : null, job.IsCancellationRequested)) {
                    observed?.Discard(job.IsCancellationRequested);
                    FramePublication?.Invoke(outcome, false);
                    return;
                }
                projection = frame;
                solarRadius = radius;
                displayed = (instant, site.GetValueOrDefault(), contract.HorizonUp, settings.Night, true, false, null, false, camera, settings.Moving);
                Detail.Source = image.Image;
                detailPlacement = (raster.Bounds, settings.Zoom);
                PlaceDetailCrop(raster.Bounds);
                Map.SetFrame(frame, false, settings.Night, settings.Moving);
                dock.SetAtlasConsole(site.HasValue ? console.Ra : "", site.HasValue ? console.Dec : "",
                    site.HasValue ? console.Alt : "", site.HasValue ? console.Az : "", site.HasValue ? console.Phase : "Set a site for altitude");
                Status.Text = "";
                if (observed != null) Applied(observed, MarsStages(image, settings.Gpu && !settings.Moving), "mars-applied");
                FramePublication?.Invoke(outcome, true);
            });
        } catch (OperationCanceledException) when (job.IsCancellationRequested) {
            observed?.Discard(true);
        } catch (Exception ex) {
            await PublishOnUi(() => {
                observed?.Failed();
                if (pending == job) {
                    Status.Text = "Could not render Mars. Check the installed Mars cache.";
                    Logger.Error(Status.Text, ex);
                }
            });
        } finally {
            await PublishOnUi(() => {
                FinishGlobeFrame(job, camera);
            });
        }
    }
}
