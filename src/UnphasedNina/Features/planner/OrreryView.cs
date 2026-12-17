// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.IO;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Features.planner;

public sealed class OrreryView : ContentControl {
    private const string Page = "https://orrery.unphased.invalid/viewport.html";
    private readonly DispatcherTimer siteTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private WebView2CompositionControl browser;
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
        siteTimer.Tick += (_, _) => SendSite();
    }

    private void Close() {
        siteTimer.Stop();
        if (owner != null) {
            owner.Planner.PropertyChanged -= PaletteChanged;
            owner.Orrery.Disconnect();
            owner = null;
        }
        previousSite = null;
        var old = browser;
        browser = null;
        Content = null;
        old?.Dispose();
    }

    private void UpdateView() {
        if (!IsLoaded || !IsVisible) {
            Close();
            return;
        }
        // Enter through the WPF dispatcher even when a menu command was raised
        // synchronously. All composition continuations must run on this UI thread.
        Dispatcher.InvokeAsync(OpenAsync, DispatcherPriority.Loaded);
    }

    private async Task OpenAsync() {
        if (!IsLoaded || !IsVisible || browser != null) return;
        WebView2CompositionControl current = null;
        try {
            var assembly = typeof(OrreryView).Assembly;
            var folder = Path.GetDirectoryName(assembly.Location);
            // Load projections only on demand, in the plugin's own load context.
            var context = AssemblyLoadContext.GetLoadContext(assembly);
            foreach (var name in new[] { "WinRT.Runtime", "Microsoft.Windows.SDK.NET" }) {
                if (!context.Assemblies.Any(item => item.GetName().Name == name))
                    context.LoadFromAssemblyPath(Path.Combine(folder, name + ".dll"));
            }
            current = new WebView2CompositionControl();
            browser = current;
            Content = current;
            var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Unphased", "Orrery", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
            if (browser != current) return;
            await current.EnsureCoreWebView2Async(environment);
            if (browser != current) return;
            var core = current.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping("orrery.unphased.invalid", Path.Combine(folder, "orrery"),
                CoreWebView2HostResourceAccessKind.DenyCors);
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += (sender, e) => {
                if (browser != current || e.Source != Page || DataContext is not PlannerDockableVM panel) return;
                using var message = JsonDocument.Parse(e.WebMessageAsJson);
                var value = message.RootElement;
                if (value.ValueKind != JsonValueKind.Object) return;
                if (value.TryGetProperty("ready", out _)) {
                    owner = panel;
                    owner.Planner.PropertyChanged += PaletteChanged;
                    panel.Orrery.Connect(value.GetProperty("bodies").Deserialize<string[]>(), core.PostWebMessageAsJson);
                    SendSite();
                    siteTimer.Start();
                    return;
                }
                if (value.TryGetProperty("state", out _)) {
                    panel.Orrery.Receive(value);
                    return;
                }
                if (value.TryGetProperty("observation", out var request)) {
                    try {
                        var input = request.Deserialize<StandaloneNightPlanner.OrreryObservation>();
                        if (input != null) core.PostWebMessageAsJson(StandaloneNightPlanner.ObserveOrrery(input));
                    } catch (Exception error) when (error is JsonException or InvalidDataException or ArgumentException) {
                        core.PostWebMessageAsJson("{\"unavailable\":true}");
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
                    if (current != browser) return;
                    panel.ShowAtlasCommand.Execute(null);
                    Atlas.SwitchBody(mars, target.Adapter is "mdis" or "cassini", target.Id);
                    panel.AtlasInstant = DateTimeOffset.FromUnixTimeMilliseconds(utc);
                });
            };
            core.NavigationCompleted += (_, e) => {
                if (!e.IsSuccess && current == browser) Content = "Orrery files unavailable. Check the plugin package.";
            };
            var viewers = Core.AtlasBodies.All.Values.ToDictionary(b => b.Name, b => b.Prefix + "/viewer");
            await core.AddScriptToExecuteOnDocumentCreatedAsync("window.atlasViewers = " + JsonSerializer.Serialize(viewers) + ";");
            if (current == browser) core.Navigate(Page);
        } catch (Exception error) {
            if (browser != current) return;
            Close();
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Orrery needs the WebView2 Runtime and its packaged files. " + error.GetBaseException().Message };
        }
    }

    private void SendSite() {
        if (DataContext is not PlannerDockableVM panel || browser?.CoreWebView2 is not { } core) return;
        var site = panel.AtlasSettings.EffectiveAtlasSite();
        var profile = panel.AtlasSettings.ActiveHorizon;
        var horizon = profile == null ? null : Enumerable.Range(0, 360)
            .Select(azimuth => new[] { (double)azimuth, profile.GetAltitude(azimuth) })
            .Where(point => double.IsFinite(point[1])).ToArray();
        string scheme = panel.Planner.Scheme.ToString();
        string background = scheme == "Night" ? "#000000" : scheme == "Enhanced" ? "#071327" : "#0b111c";
        var message = JsonSerializer.Serialize(new { scheme, background, latitude = site?.Lat, longitude = site?.Lon, elevation = site?.Elev, horizon });
        if (previousSite == message) return;
        core.PostWebMessageAsJson(message);
        previousSite = message;
    }
}
