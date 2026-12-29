// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NINA.Core.Utility;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;
using Vector3 = System.Numerics.Vector3;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    internal string MercuryFolder { get; set; } = MercuryCache.InstalledFolder;
    private MercuryCache mercuryCache;
    private bool mercury;
    // The raster controls and render queue are shared. Identity, cache
    // and saved cameras always follow the registration selected in the dock.
    private string rasterId = "mercury";
    private readonly Dictionary<string, Camera> rasterCameras = new();
    private Zakfo.Unphased.Core.AtlasBody RasterBody => AtlasBodies.All[rasterId];
    internal string RasterFolder(string id) => id == "mercury" ? MercuryFolder :
        Path.Combine(Path.GetDirectoryName(MercuryFolder)!, id + "-atlas");
    private MercuryView? mercuryShown;

    // Orthographic body-fixed frame. Picking uses the last published camera.
    private readonly record struct MercuryView(Vector3 Axis, Vector3 Up, Vector3 Right, LunarProjection? Photo = null, bool Io = false, bool Jupiter = false,
        SaturnCamera Saturn = null, bool Source = false, bool Rings = false, Vector3? Sun = null, float Strength = 0, string IceGiant = null) {
        internal static MercuryView From(LunarGlobeView view) {
            var axis = LunarProjection.Direction(view.Latitude, view.Longitude);
            var up = LunarProjection.Direction(view.Latitude + 90, view.Longitude);
            return new(axis, up, Vector3.Cross(up, axis));
        }

        internal LunarGlobeView? At(double x, double y) => At(x, y, out _);

        internal LunarGlobeView? At(double x, double y, out float light) {
            light = 1;
            if (Jupiter || IceGiant != null) {
                var ray = Photo?.ViewDirection ?? Axis;
                var offset = (Photo?.Right ?? Right) * (float)x - (Photo?.Up ?? Up) * (float)y;
                Vector3 graphic;
                if (!(Jupiter ? JupiterGrid.Intersect(ray, offset, out graphic)
                             : IceGiantGrid.Intersect(IceGiant, ray, offset, out graphic))) return null;
                if (Photo is { } sky) light = MarsRenderer.DiskLight(Vector3.Dot(graphic, sky.Geometry.Sun));
                return LunarGlobeView.FromObserver(graphic);
            }
            if (Io) {
                if (!IoGrid.Intersect(Photo?.ViewDirection ?? Axis,
                    (Photo?.Right ?? Right) * (float)x - (Photo?.Up ?? Up) * (float)y,
                    out var position, out var surface)) return null;
                if (Photo is { } observer) light = MarsRenderer.DiskLight(Vector3.Dot(surface, observer.Geometry.Sun));
                return LunarGlobeView.FromObserver(Vector3.Normalize(position));
            }
            if (Photo is { } frame) {
                if (!frame.TryNormalAt((float)x, (float)y, out var normal, out _)) return null;
                light = MarsRenderer.DiskLight(Vector3.Dot(normal, frame.Geometry.Sun));
                return LunarGlobeView.FromObserver(normal);
            }
            double remaining = 1 - x * x - y * y;
            if (remaining < 0) return null;
            var point = Axis * (float)Math.Sqrt(remaining) + Right * (float)x - Up * (float)y;
            if (Sun is { } sun)
                light = 1 + Strength * (MarsRenderer.DiskLight(Vector3.Dot(point, sun)) - 1);
            return LunarGlobeView.FromObserver(point);
        }
    }

    internal string MercuryCoordinates(Point cursor) {
        double radius = FitDiameter * (dock?.AtlasZoom ?? 1) / 2;
        if (radius <= 0) return "";
        var delta = (cursor - ViewCenter - pan) / radius;
        if (mercuryShown is { Saturn: not null } saturn) return SaturnCoordinates(saturn, delta.X, delta.Y);
        return mercuryShown?.At(delta.X, delta.Y) is { } p
            ? mercuryShown.Value.IceGiant == "neptune"
                ? $"{p.Latitude:0.000}°  {JupiterGrid.West(p.Longitude):0.000}°W"
                : mercuryShown.Value.Jupiter
                ? $"{p.Latitude:0.000}°  {JupiterGrid.West(p.Longitude):0.000}°W (III)"
                : $"{p.Latitude:0.000}°  {(p.Longitude + 360) % 360:0.000}°E" : "";
    }

    private void OnMercuryRelief(object sender, RoutedEventArgs e) {
        SavePlanetDisplay();
        RequestMercury();
    }

    private string SelectedBand => (OpalBand.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string;

    private string BandTitle(string key) {
        if (key == "visual") return "Global · 2K illustration · Solar System Scope";
        if (mercuryCache?.Titan == true)
            return key == "photo" ? "ISS 938 nm · Global" :
                (key.StartsWith("radar", StringComparison.Ordinal) ? "Radar T126 · " : "ISS 938 nm · ") + TitanGrid.All[key].Name;
        if (mercuryCache?.Ganymede == true)
            return key == "colour" ? "Enhanced colour" : "Monochrome";
        if (mercuryCache?.Europa == true) {
            if (key == "photo") return "Global mosaic · 500 m grid";
            var layers = mercuryCache.Includes(key) ? mercuryCache.ReliefAvailable(key) ? "SSI + relief" : "SSI" : "relief";
            return $"{GalileoGrid.Europa[key].Name} · {layers}";
        }
        if (mercuryCache?.Venus == true) {
            if (key == "photo") return "Magellan · Synthetic colour";
            var w = MercuryCache.Window(key);
            var (lat,lon) = VenusGrid.Centre(w.X,w.Y,w.Width,w.Height);
            return $"Left-look SAR · {lat:0.000}°, {lon:0.000}° E · {w.Width} × {w.Height}";
        }
        bool methane = MercuryCache.Methane(key);
        string rotation = key is "photo" or "methaneA" ? "A" : "B";
        if (mercuryCache?.IceGiant == true)
            return mercuryCache.IceObservation(key) + (methane ? " · Methane FQ727N" : " · Colour");
        if (mercuryCache?.Saturn == true) {
            var time = key switch {
                "photo" => "05:53–13:53", "rgbB" => "15:19–23:19",
                "methaneA" => "06:06–13:58", _ => "15:32–23:24"
            };
            return $"{rotation} · 29 Aug 2025 {time} UTC · " + (methane ? "Methane FQ727N" : "Colour");
        }
        return $"{rotation} · {JupiterGrid.Interval(methane ? key : rotation)} · " +
            (methane ? "Methane FQ889N" : "Colour");
    }

    private void ShowRasterRelief(MercuryCache cache) {
        MercuryRelief.IsEnabled = cache.ReliefAvailable(SelectedBand);
        MercuryReliefLabel.Text = cache.Europa ? MercuryRelief.IsEnabled ? "Local stereo relief" : "No local relief" : "Terrain relief";
        MercuryReliefLabel.Visibility = MercuryRelief.Visibility =
            cache.HasTerrain || (!cache.Bundled && cache.Europa) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnTitanFocus(object sender, RoutedEventArgs e) {
        if (mercuryCache?.Titan != true || SelectedBand == null) return;
        var (lat,lon) = TitanGrid.All[SelectedBand].Centre();
        pan = default;
        SetDisplayMode(new LunarGlobeView(lat,lon),false);
        dock.SetAtlasZoom(SelectedBand == "photo" ? 1 : 2);
        SavePlanetDisplay();
        RequestMercury();
    }

    private void OnOpalBand(object sender, System.Windows.Controls.SelectionChangedEventArgs e) {
        if (mercuryCache == null || SelectedBand == null || switchingBody) return;
        UpdateSaturation();
        if (OpalBand.Visibility != Visibility.Visible) return;
        if (mercuryCache.Europa) {
            ShowRasterRelief(mercuryCache);
            pan = default;
            if (SelectedBand == "photo") {
                SetDisplayMode(new LunarGlobeView(0,0),false);
                dock.SetAtlasZoom(1);
            } else {
                var (lon,lat) = GalileoGrid.Europa[SelectedBand+"dem"].Centre();
                SetDisplayMode(new LunarGlobeView(lat,lon),false);
                dock.SetAtlasZoom(SelectedBand switch { "yelland" => 192, "cilix" => 64, _ => 24 });
            }
        }
        if (mercuryCache.Venus && SelectedBand != "photo") {
            var w = MercuryCache.Window(SelectedBand);
            var (lat,lon) = VenusGrid.Centre(w.X,w.Y,w.Width,w.Height);
            pan = default;
            SetDisplayMode(new LunarGlobeView(lat,lon),false);
            dock.SetAtlasZoom(Math.Clamp(105000d / Math.Max(w.Width*Math.Cos(lat*Math.PI/180),w.Height), 16, 512));
        }
        SavePlanetDisplay();
        RequestMercury();
    }

    private string SelectedIoDay() {
        var day = dock.AtlasInstant.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return (IoObservation.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string == day ? day : null;
    }

    private void OnIoObservation(object sender, System.Windows.Controls.SelectionChangedEventArgs e) {
        if (!mercury || switchingBody || mercuryCache?.Io != true || IoObservation.Visibility != Visibility.Visible) return;
        if (IoObservation.SelectedItem is System.Windows.Controls.ComboBoxItem { Tag: string day }) {
            dock.AtlasInstant = DateTimeOffset.Parse(day + (day.StartsWith("1999") ? "T04:47Z" : "T15:03Z"),
                System.Globalization.CultureInfo.InvariantCulture);
            SetDisplayMode(new LunarGlobeView(63, 239), false);
            dock.SetAtlasZoom(12);
            pan = default;
        }
        RequestMercury();
    }

    private sealed record MercuryDisplay(byte[] Tone, bool Grid, bool Relief, bool Night,
        LunarPhotoTone.Grade Grade, string Day, string Band, SaturnOptions Saturn);
    private MercuryDisplay MercuryOptions() {
        var settings = ViewerDisplaySettings.Resolve(RasterBody.DisplayProfile,
            globe.HasValue ? "globe" : "photo", new Dictionary<string, bool> {
                ["elevation"] = mercuryCache?.ReliefAvailable(SelectedBand) == true,
                ["colour"] = ImageSaturation.IsEnabled
            }, new Dictionary<string, System.Text.Json.JsonElement> {
                ["Saturation"] = System.Text.Json.JsonSerializer.SerializeToElement(ImageSaturation.Value),
                ["Contrast"] = System.Text.Json.JsonSerializer.SerializeToElement(ImageContrast.Value),
                ["Brightness"] = System.Text.Json.JsonSerializer.SerializeToElement(ImageBrightness.Value),
                ["Grid"] = System.Text.Json.JsonSerializer.SerializeToElement(MercuryGrid.IsChecked == true),
                ["Relief"] = System.Text.Json.JsonSerializer.SerializeToElement(MercuryRelief.IsChecked == true)
            }).Settings;
        var grade = new LunarPhotoTone.Grade(Math.Pow(2, settings["Brightness"].GetDouble()),
            settings["Contrast"].GetDouble(), settings["Saturation"].GetDouble());
        var tone = new byte[256];
        for (int i = 0; i < tone.Length; i++)
            tone[i] = (byte)Math.Clamp(MathF.Round(grade.Apply(new Vector3(i)).X), 0, 255);
        return new(tone, settings["Grid"].GetBoolean(), MercuryRelief.IsEnabled && settings["Relief"].GetBoolean(),
            dock.AtlasSettings.Scheme == ChartScheme.Night, grade, SelectedIoDay(), SelectedBand,
            new SaturnOptions(0, MercuryCache.Methane(SelectedBand), SaturnFill.IsChecked == true,
                SaturnRings.IsChecked == true, SaturnRingShadow.IsChecked == true, SaturnPlanetShadow.IsChecked == true,
                GlobePreview, settings["Grid"].GetBoolean(), SaturnSource.IsChecked == true));
    }

    private bool mercurySettled;

    private void ReleaseMercury() {
        RingAnnotations.Source = null;
        var old = mercuryCache;
        mercuryCache = null;
        mercuryShown = null;
        MercuryGrid.IsEnabled = true;
        SaturnControls.Visibility = Visibility.Collapsed;
        SaturnInfo.Text = "";
        TitanFocus.Visibility = OpalBand.Visibility = Visibility.Collapsed;
        OpalBand.Items.Clear();
        IoObservation.Visibility = Visibility.Collapsed;
        IoObservation.Items.Clear();
        MercuryCredit.Text = "";
        MercuryRelief.IsEnabled = false;
        MercuryReliefLabel.Visibility = MercuryRelief.Visibility = Visibility.Collapsed;
        if (old != null) _ = renders.RunAsync(old.Dispose);
    }

    private void ShowBundledMap(MercuryCache map) {
        MercuryCredit.Text = (map.CacheUnavailable ? "Installed cache unreadable · " : "") +
            $"{map.Label} · {map.Credits}";
        ShowRasterRelief(map);
        UpdateSaturation();
        RequestMercury();
    }

    private async void RequestMercury() {
        if (dock == null || switchingBody || changingCache || !mercury ||
            VisibleRaster() is not { } raster) return;
        mercurySettled = false;
        var center = globe;
        pending?.Cancel();
        using var job = new CancellationTokenSource();
        pending = job;
        var body = RasterBody;
        var folder = RasterFolder(body.Id);
        var cache = mercuryCache;
        try {
            if (cache == null) {
                ClearDetail();
                Status.Text = $"Opening {body.Name}…";
                var opened = await renders.RunAsync(() => MercuryCache.OpenViewer(folder, body.Id), job.Token);
                await PublishOnUi(() => {
                    if (pending != job || job.IsCancellationRequested) { opened?.Dispose(); return; }
                    mercuryCache = opened;
                    if (opened.Saturn) OpenSaturnControls();
                    if (opened.Bundled) {
                        ShowBundledMap(opened);
                        return;
                    }
                    if (opened.Opal || opened.Venus || opened.Europa || opened.Titan || opened.Ganymede) {
                        OpalBand.ToolTip = opened.Titan ? "Select an ISS or radar map. Blank areas have no coverage. Choose Global to return." : opened.Ganymede
                            ? "Registered enhanced colour over the 1 km monochrome mosaic. Uncertain areas remain monochrome."
                            : opened.Europa
                            ? "Select a site to centre it. Original SSI lighting, global fallback and relative stereo relief only within measured footprints."
                            : opened.Venus
                            ? "Select a 75 m left-look radar region to centre it. Grey radar replaces synthetic colour only where mapped. Photo uses radar, not visible clouds."
                            : opened.IceGiant ? "Choose an OPAL observation or the bundled Solar System Scope illustration (CC BY 4.0). The illustration has no observation date."
                            : "Fixed Hubble observations. Viewer time changes geometry. Methane may show residual fringes.";
                        System.Windows.Automation.AutomationProperties.SetName(OpalBand,
                            opened.Titan ? "Titan imagery" : opened.Ganymede ? "Ganymede imagery" : opened.Europa ? "Europa coverage" : opened.Venus ? "Magellan imagery" : $"{body.Name} rotation and filter");
                        var saved = dock.AtlasSettings.ViewerPreferences(body.Id);
                        var last = saved.TryGetValue(opened.Titan ? "TitanMap" : opened.Ganymede ? "GanymedeBand" : opened.Europa ? "EuropaSite" : opened.Venus ? "RadarBand" : "OpalBand", out var value) &&
                            value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() : null;
                        var viewerBands = opened.ViewerBands;
                        foreach (var key in viewerBands)
                            OpalBand.Items.Add(new System.Windows.Controls.ComboBoxItem { Tag = key, Content = BandTitle(key) });
                        OpalBand.SelectedIndex = Math.Max(0, Array.IndexOf(viewerBands, last));
                        OpalBand.Visibility = Visibility.Visible;
                        if (opened.Titan) TitanFocus.Visibility = Visibility.Visible;
                        UpdateSaturation();
                    }
                    if (opened.Days.Any()) {
                        IoObservation.Items.Add("Io · historical mosaic");
                        foreach (var day in opened.Days.Order())
                            IoObservation.Items.Add(new System.Windows.Controls.ComboBoxItem { Tag = day, Content = "Tvashtar · " + day });
                        IoObservation.SelectedIndex = 0;
                        IoObservation.Visibility = Visibility.Visible;
                    }
                    MercuryCredit.Text = $"{opened.Label} · {opened.DisplayCredits}";
                    if (opened.IceGiant)
                        MercuryCredit.Text += " · 2K illustration © Solar System Scope · solarsystemscope.com/textures · CC BY 4.0";
                    if (body.Id == "callisto")
                        MercuryCredit.Text += " · Monochrome · 1 km grid with variable detail. Gaps remain blank. No verified elevation grid.";
                    if (opened.Ganymede)
                        MercuryCredit.Text += opened.Includes("colour")
                            ? " · Enhanced colour only in verified areas. Elsewhere monochrome. No elevation data."
                            : " · 1 km grid. Build with Enhanced colour to compare imagery. No elevation data.";
                    if (opened.Titan)
                        MercuryCredit.Text += " · Near-infrared or radar composite. Approximate Saturn sight line. No elevation data.";
                    if (opened.Europa)
                        MercuryCredit.Text += " · 500 m grid, variable detail (200 m to 20 km). Local heights are relative and uncertain.";
                    ShowRasterRelief(opened);
                    RequestMercury();
                });
                return;
            }
            var site = dock.AtlasSettings.EffectiveAtlasSite();
            var horizon = dock.AtlasSettings.ActiveHorizon;
            if (center == null && site == null) {
                ClearDetail();
                mercuryShown = null;
                dock.SetAtlasConsole("", "", "", "", "");
                Status.Text = "Set an observing location in N.I.N.A. for View from Earth, or choose Globe view to explore without a site.";
                return;
            }
            var display = MercuryOptions();
            float strength = body.Id == "mercury" && center.HasValue ? (float)MercurySolar.Value : 0;
            var bounds = raster.Bounds;
            double scale = PlanetRasterScale(GlobePreview, raster.Width, raster.Height);
            var request = new ViewerRenderRequest(Guid.NewGuid().ToString("N"), body.Id, cache.Id,
                dock.AtlasInstant.ToUniversalTime(), site.GetValueOrDefault(), center.HasValue ? "globe" : "photo",
                new ViewerViewport(Math.Max(1, (int)(raster.Width * scale)), Math.Max(1, (int)(raster.Height * scale)),
                    scale, dock.AtlasZoom, pan.X, pan.Y, center?.Latitude, center?.Longitude,
                    new ViewerCrop(bounds.X, bounds.Y, bounds.Width, bounds.Height)), !center.HasValue && horizonUp, GlobePreview, false, false);
            if (!request.Preview) await Task.Delay(45, job.Token);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var (image, view) = await renders.RunAsync(() => {
                MercuryView camera;
                if (cache.Saturn) camera = SaturnView(request, center, display.Saturn, body.RadiusKm);
                else if (center is { } fixedView) {
                    camera = MercuryView.From(fixedView);
                    if (strength > 0) camera = camera with {
                        Sun = LunarAtlasGeometry.CalculateMercury(request.Instant, default, out _, globe: true).Sun,
                        Strength = strength
                    };
                }
                else {
                    var geometry = cache.Venus ? LunarAtlasGeometry.CalculateVenus(request.Instant,request.Site)
                        : body.Id is "neptune" or "uranus" ? LunarAtlasGeometry.CalculateIceGiant(request.Instant, request.Site, body.Id)
                        : cache.Jupiter ? LunarAtlasGeometry.CalculateJupiter(request.Instant, request.Site)
                        : body.Id == "callisto" ? LunarAtlasGeometry.CalculateCallisto(request.Instant, request.Site)
                        : cache.Ganymede ? LunarAtlasGeometry.CalculateGanymede(request.Instant, request.Site)
                        : cache.Europa ? LunarAtlasGeometry.CalculateEuropa(request.Instant, request.Site)
                        : body.Id == "io" ? LunarAtlasGeometry.CalculateIo(request.Instant, request.Site)
                        : cache.Titan ? LunarAtlasGeometry.CalculateTitan(request.Instant, request.Site)
                        : body.Adapter == "cassini"
                        ? LunarAtlasGeometry.CalculateEnceladus(request.Instant, request.Site)
                        : LunarAtlasGeometry.CalculateMercury(request.Instant, request.Site, out _);
                    var frame = new LunarProjection(geometry with { North = geometry.EquatorialNorth },
                        request.HorizonUp, null, body.RadiusKm);
                    camera = new(default, default, default, frame);
                }
                camera = camera with { Io = cache.Io, Jupiter = cache.Jupiter, IceGiant = body.Id is "neptune" or "uranus" ? body.Id : null };
                return (DrawMercury(cache, camera, request.Viewport.Width, request.Viewport.Height,
                    bounds, display, job.Token), camera);
            }, job.Token);
            var outcome = new ViewerRenderOutcome(request, "CPU", null, null,
                System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            if (BeforeFramePublication is { } before) await before(outcome);
            await PublishOnUi(() => {
                bool active = mercury && body.Id == rasterId && outcome.CanPresent(pending == job ? request.Id : null, job.IsCancellationRequested);
                if (active) {
                    mercurySettled = !request.Preview;
                    mercuryShown = view;
                    projection = view.Photo;
                    if (projection is { } frame) {
                        var info = LunarAtlasScene.ConsoleReadouts(request.Instant, request.Site,
                            frame.Geometry, body.Id == "uranus" ? CosineKitty.Body.Uranus :
                            body.Id == "neptune" ? CosineKitty.Body.Neptune : cache.Venus ? CosineKitty.Body.Venus : body.Adapter == "galileo" || cache.Jupiter ? CosineKitty.Body.Jupiter : cache.Saturn || body.Adapter == "cassini" ? CosineKitty.Body.Saturn : CosineKitty.Body.Mercury, az => horizon?.GetAltitude(az) ?? 0);
                        dock.SetAtlasConsole(info.Ra, info.Dec, info.Alt, info.Az,
                            cache.Venus ? info.Phase + (cache.Bundled ? " · Cloud illustration" : " · Radar surface, simulated lighting") :
                            body.Id == "uranus" ? info.Phase + $" · {(LunarGlobeView.FromObserver(frame.Geometry.Observer).Longitude + 360) % 360:0.00}° E" :
                            body.Id == "neptune" ? info.Phase + $" · {JupiterGrid.West(LunarGlobeView.FromObserver(frame.Geometry.Observer).Longitude):0.00}° W" :
                            cache.Opal ? info.Phase + $" · System III {JupiterGrid.West(LunarGlobeView.FromObserver(frame.Geometry.Observer).Longitude):0.00}° W" :
                            body.Adapter == "galileo" ? info.Phase + " · Approximate Jupiter sight line" :
                            body.Adapter == "cassini" ? info.Phase + " · Approximate Saturn sight line" : info.Phase);
                    }
                    if (view.Saturn != null) SaturnInfo.Text = SaturnDescription(view.Saturn, display.Saturn);
                    Detail.Source = image;
                    detailPlacement = (bounds, request.Viewport.Zoom);
                    PlaceDetailCrop(bounds);
                    RingAnnotations.Source = view.Saturn != null && view.Rings && !view.Source &&
                        SaturnLabels.IsChecked == true && !request.Preview
                        ? RingDrawing(view.Saturn, bounds, Detail.Width, Detail.Height, display.Night) : null;
                    Status.Text = "";
                }
                FramePublication?.Invoke(outcome, active);
            });
        } catch (OperationCanceledException) when (job.IsCancellationRequested) {
        } catch (Exception ex) {
            await PublishOnUi(() => {
                if (pending != job || job.IsCancellationRequested) return;
                ClearDetail();
                if (cache is { Bundled: false } && MercuryCache.IsCacheError(ex)) {
                    Logger.Error($"Could not read the {body.Name} cache.", ex);
                    ReleaseMercury();
                    mercuryCache = MercuryCache.OpenBundled(body.Id, unavailable: true);
                    if (mercuryCache.Saturn) OpenSaturnControls();
                    ShowBundledMap(mercuryCache);
                    return;
                }
                Status.Text = $"Could not read the {body.Name} map. Check the plugin installation.";
                Logger.Error(Status.Text, ex);
            });
        } finally {
            await PublishOnUi(() => {
                FinishGlobeFrame(job, center);
            });
        }
    }

    private static BitmapSource DrawMercury(MercuryCache cache, MercuryView view, int width, int height,
        Rect crop, MercuryDisplay display, CancellationToken token) {
        if (view.Saturn != null) return DrawSaturn(cache, view.Saturn, width, height, crop, display, token);
        bool night = display.Night, relief = display.Relief;
        var pixels = new uint[width * height];
        bool[] grid = display.Grid ? new bool[pixels.Length] : null;
        float[] terrain = relief ? new float[pixels.Length] : null;
        double pitch = crop.Width / width * 180 / Math.PI;
        float[] lighting = view.Photo.HasValue || view.Sun.HasValue ? new float[pixels.Length] : null;
        var sampler = new MercuryCache.Sampler(cache, pitch, relief, display.Day, display.Band);
        static uint Pack(Vector3 bgr, bool night) {
            static uint Channel(float value) => (uint)Math.Clamp(MathF.Round(value), 0, 255);
            return 0xff000000u | (Channel(bgr.Z) << 16) | (night ? 0u : (Channel(bgr.Y) << 8) | Channel(bgr.X));
        }
        uint Adjust(uint pixel, float gain, float offset) {
            var bgr = new Vector3(pixel & 255, (pixel >> 8) & 255, (pixel >> 16) & 255);
            return Pack(bgr * gain + new Vector3(offset), night);
        }
        for (int y = 0; y < height; y++) {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++) {
                if (view.At(crop.X + (x + .5) * crop.Width / width,
                    crop.Y + (y + .5) * crop.Height / height, out float light) is not { } point) continue;
                var sample = sampler.Read(point.Latitude, point.Longitude);
                if (!sample.Valid) continue;
                int i = y * width + x;
                pixels[i] = sampler.Rgb
                    ? Pack(display.Grade.Apply(new Vector3(sample.Blue, sample.Green, sample.Intensity)), night)
                    : 0xff000000u | display.Tone[sample.Intensity] * (night ? 0x10000u : 0x10101u);
                if (grid != null) {
                    var half = Math.Min(2, pitch * .6);
                    grid[i] = Math.Abs(Math.IEEERemainder(point.Latitude, 15)) <= half ||
                        Math.Abs(Math.IEEERemainder(point.Longitude, 15)) <= half;
                }
                if (relief) terrain[i] = sample.Height;
                if (lighting != null) lighting[i] = light;
            }
        }
        if (relief) {
            for (int y = 1; y < height - 1; y++) {
                token.ThrowIfCancellationRequested();
                for (int x = 1; x < width - 1; x++) {
                    int i = y * width + x;
                    if (pixels[i] == 0 || !float.IsFinite(terrain[i]) || pixels[i-1] == 0 ||
                        pixels[i+1] == 0 || pixels[i-width] == 0 || pixels[i+width] == 0) continue;
                    float slope = terrain[i-1] - terrain[i+1] + terrain[i-width] - terrain[i+width];
                    if (!float.IsFinite(slope)) continue;
                    pixels[i] = Adjust(pixels[i], 1, Math.Clamp(slope * .05f, -55, 55));
                }
            }
        }
        if (lighting != null) {
            for (int i = 0; i < pixels.Length; i++) {
                if (pixels[i] == 0) continue;
                pixels[i] = Adjust(pixels[i], lighting[i], 0);
            }
        }
        if (grid != null) {
            for (int i = 0; i < pixels.Length; i++) {
                if (!grid[i]) continue;
                pixels[i] = Adjust(pixels[i], .5f, 115);
            }
        }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        image.Freeze();
        return image;
    }
}
