// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Features.planner;

public sealed class OrreryView : ContentControl {
    private readonly DispatcherTimer siteTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private IDisposable lifetime;
    private Action<string> post;
    private int generation;
    private string previousSite;
    private PlannerDockableVM owner;
    private void PaletteChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(NightPlannerVM.Scheme)) SendSite();
    }
    public static readonly DependencyProperty AtlasProperty =
        DependencyProperty.Register(nameof(Atlas), typeof(LunarAtlasView), typeof(OrreryView));
    public LunarAtlasView Atlas {
        get => (LunarAtlasView)GetValue(AtlasProperty);
        set => SetValue(AtlasProperty, value);
    }

    public OrreryView() {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Loaded += (_, _) => UpdateView();
        IsVisibleChanged += (_, _) => UpdateView();
        Unloaded += (_, _) => Close();
        DataContextChanged += (_, _) => { Close(); UpdateView(); };
        siteTimer.Tick += (_, _) => SendSite();
    }

    private void Close() {
        siteTimer.Stop();
        if (owner != null) {
            owner.Planner.PropertyChanged -= PaletteChanged;
            owner.Orrery.Disconnect();
            owner = null;
        }
        generation++;
        previousSite = null;
        post = null;
        Content = null;
        lifetime?.Dispose();
        lifetime = null;
    }

    private void UpdateView() {
        if (!IsLoaded || !IsVisible) { Close(); return; }
        Dispatcher.InvokeAsync(Open, DispatcherPriority.Loaded);
    }

    private void Open() {
        if (!IsLoaded || !IsVisible || lifetime != null || DataContext is not PlannerDockableVM panel) return;
        // A hidden or replaced dock can still have messages queued on its dispatcher.
        int current = ++generation;
        void Fail(Exception error) {
            if (current != generation) return;
            Close();
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Orrery unavailable. " + error.GetBaseException().Message };
        }
        try {
            string folder = Path.Combine(Path.GetDirectoryName(typeof(OrreryView).Assembly.Location), "orrery");
            var viewers = Core.AtlasBodies.All.Values.ToDictionary(b => b.Name, b => b.Prefix + "/viewer");
            void Receive(string json) {
                if (current != generation || DataContext != panel) return;
                using var message = JsonDocument.Parse(json);
                var value = message.RootElement;
                if (value.ValueKind != JsonValueKind.Object) return;
                if (value.TryGetProperty("ready", out _)) {
                    owner = panel;
                    owner.Planner.PropertyChanged += PaletteChanged;
                    panel.Orrery.Connect(value.GetProperty("bodies").Deserialize<string[]>(), post);
                    SendSite();
                    if (current == generation) siteTimer.Start();
                    return;
                }
                if (value.TryGetProperty("state", out _)) {
                    panel.Orrery.Receive(value);
                    return;
                }
                if (value.TryGetProperty("observation", out var request)) {
                    try {
                        var input = request.Deserialize<StandaloneNightPlanner.OrreryObservation>();
                        if (input != null) post(StandaloneNightPlanner.ObserveOrrery(input));
                    } catch (Exception error) when (error is JsonException or InvalidDataException or ArgumentException) {
                        post("{\"unavailable\":true}");
                    }
                    return;
                }
                if (!value.TryGetProperty("body", out var body) || body.ValueKind != JsonValueKind.String ||
                    !Core.AtlasBodies.All.TryGetValue(body.GetString().ToLowerInvariant(), out var target) || target.Name != body.GetString() || !value.TryGetProperty("utc", out var time) ||
                    time.ValueKind != JsonValueKind.Number || !time.TryGetInt64(out long utc) ||
                    utc < Core.OrreryEphemeris.Start.ToUnixTimeMilliseconds() ||
                    utc > Core.OrreryEphemeris.End.ToUnixTimeMilliseconds()) return;
                bool mars = body.GetString() == "Mars";
                Dispatcher.BeginInvoke(() => {
                    if (current != generation) return;
                    panel.ShowAtlasCommand.Execute(null);
                    Atlas.SwitchBody(mars, target.UsesRasterWorkspace(), target.Id);
                    panel.AtlasInstant = DateTimeOffset.FromUnixTimeMilliseconds(utc);
                });
            }
            var dock = DockRuntime.Instance.Open(folder, JsonSerializer.Serialize(viewers), json => {
                try { Receive(json); }
                catch (Exception error) { Fail(error); }
            }, Fail);
            lifetime = dock.Lifetime;
            post = json => {
                if (current != generation) return;
                try { dock.Send(json); }
                catch (Exception error) { Fail(error); }
            };
            Content = dock.View;
        } catch (Exception error) {
            Fail(error);
        }
    }

    private void SendSite() {
        if (DataContext is not PlannerDockableVM panel || post == null) return;
        var site = panel.AtlasSettings.EffectiveAtlasSite();
        var profile = panel.AtlasSettings.ActiveHorizon;
        var horizon = profile == null ? null : Enumerable.Range(0, 360)
            .Select(azimuth => new[] { (double)azimuth, profile.GetAltitude(azimuth) })
            .Where(point => double.IsFinite(point[1])).ToArray();
        string scheme = panel.Planner.Scheme.ToString();
        string background = scheme == "Night" ? "#000000" : scheme == "Enhanced" ? "#071327" : "#0b111c";
        var message = JsonSerializer.Serialize(new { scheme, background, latitude = site?.Lat, longitude = site?.Lon, elevation = site?.Elev, horizon });
        if (previousSite == message) return;
        post(message);
        previousSite = message;
    }
}
