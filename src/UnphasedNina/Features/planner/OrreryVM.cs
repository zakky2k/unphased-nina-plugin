// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using CommunityToolkit.Mvvm.Input;
using NINA.Core.Utility;
using System.Text.Json;

namespace Zakfo.Unphased.Features.planner;

public sealed class OrreryVM : BaseINPC {
    public sealed record Scale(int Max, int Value, string Text, bool Offer);
    public sealed record Scene(long Utc, bool Playing, int Rate, string Unit, int Tick, int Ticks, long FirstUtc, long LastUtc,
        string View, string Focus, string Selected, string Status, string Readout, string Message,
        string Site, Scale Zoom, JsonElement Camera, string[] Layers, string[] Overlays, string StyleName, int Size);

    public sealed class Flag(string key, string label, Action changed) : BaseINPC {
        internal string Key => key;
        public string Label => label;
        private bool enabled;
        public bool Enabled {
            get => enabled;
            set {
                if (enabled == value) return;
                enabled = value;
                RaisePropertyChanged(nameof(Enabled));
                changed();
            }
        }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private bool updating;
    private int revision;
    private Action<string> post;
    internal event Action HeaderChanged;
    public Scene State { get; private set; }
    public string[] Bodies { get; private set; }
    public Flag[] Elements { get; }
    public Flag[] Layers { get; }
    public Flag[] Guides { get; }
    private IEnumerable<Flag> Flags => Elements.Concat(Layers).Concat(Guides);
    public IRelayCommand<string> ActionCommand { get; }
    public IRelayCommand<string> GroupCommand { get; }
    public bool Ready => post != null;
    public DateTimeOffset Instant => State == null ? DateTimeOffset.UtcNow : DateTimeOffset.FromUnixTimeMilliseconds(State.Utc);
    public string PlayLabel => State?.Playing == true ? "Pause" : "Play";
    public string EarthLabel => State?.View == "observer" ? "Leave Earth view" : "From Earth";
    public string SizeLabel => $"{Math.Pow(2, Size / 4):0.00}×";
    public string AtlasLabel => "Switch to Atlas · " + State?.Selected;
    public bool HasAtlas => Core.AtlasBodies.All.Values.Any(b => b.Name == State?.Selected);
    public string Readout => string.Join("  ·  ", new[] {
        Size > 0 ? $"Disks enlarged {SizeLabel}" : "Disks to scale · Tiny bodies marked", State?.Status, State?.Readout, State?.Site, State?.Message }
        .Where(x => !string.IsNullOrEmpty(x)));
    public string Focus {
        get => State?.Focus;
        set { if (value != null && value != Focus) Send("focus", value); }
    }
    public double Zoom {
        get => State?.Zoom.Value ?? 0;
        set { if (value != Zoom) Send("camera-zoom", (int)value); }
    }
    public double Tick {
        get => State?.Tick ?? 0;
        set { if (value != Tick) Send("scrub", (int)value); }
    }
    public double Size {
        get => State?.Size ?? 0;
        set { if (value != Size) Send("body-size", (int)value); }
    }
    public string Unit {
        get => State?.Unit ?? "day";
        set { if (value != null && value != Unit) Send("step", value); }
    }
    public string Rate {
        get => State?.Rate.ToString() ?? "10";
        set { if (value != null && value != Rate) Send("speed", value); }
    }
    public string Style {
        get => State?.StyleName ?? "sphere";
        set { if (value != null && value != Style) Send("body-style", value); }
    }

    public OrreryVM() {
        Flag Choice(string key, string label) => new(key, label, SendFlags);
        Elements = [Choice("names", "Name labels"), Choice("orbits", "Orbit tracks"), Choice("trails", "Spacecraft trails")];
        Layers = [Choice("planets", "Sun and planets"), Choice("belt", "Main-belt asteroids"),
            Choice("pluto", "Trans-Neptunian objects"), Choice("comet", "Comets"),
            Choice("moon", "Natural satellites"), Choice("voyager", "Spacecraft")];
        Guides = [Choice("asteroids", "Asteroid belt"), Choice("kuiper", "Kuiper belt"),
            Choice("grid", "Ecliptic grid"), Choice("shadows", "Cast shadows")];
        ActionCommand = new RelayCommand<string>(key => {
            if (key is "Lunar" or "Jupiter" or "Saturn") Send("shadow-example", key);
            else Send(key);
        });
        GroupCommand = new RelayCommand<string>(key => {
            var group = key.StartsWith("Layers") ? Layers : key.StartsWith("Guides") ? Guides : Elements;
            updating = true;
            foreach (var flag in group) flag.Enabled = !key.EndsWith("None");
            updating = false;
            SendFlags();
            if (key == "ElementsDefault") Send("body-size", 0);
        });
    }

    private void SendFlags() {
        if (!updating) Send("flags", Flags.Where(f => f.Enabled).Select(f => f.Key).ToArray());
    }

    internal void Seek(DateTimeOffset time) => Send("utc", time.ToUnixTimeMilliseconds());
    internal void Send(string command, object value = null) {
        if (!updating && Ready) post(JsonSerializer.Serialize(new { command, value, revision = ++revision }, Json));
    }

    internal void Connect(string[] bodies, Action<string> send) {
        post = send;
        Bodies = bodies;
        RaisePropertyChanged(nameof(Bodies));
        Send("connect", State);
        RaisePropertyChanged(nameof(Ready));
    }

    internal void Disconnect() {
        post = null;
        RaisePropertyChanged(nameof(Ready));
    }

    internal void Receive(JsonElement message) {
        // Ignore frames sent before the latest slider or picker change.
        if (message.GetProperty("revision").GetInt32() != revision) return;
        var next = message.GetProperty("state").Deserialize<Scene>(Json);
        var old = State;
        updating = true;
        try {
            State = next;
            foreach (var flag in Flags) flag.Enabled = next.Layers.Contains(flag.Key) || next.Overlays.Contains(flag.Key);
            RaisePropertyChanged(nameof(State));
            if (old?.Focus != next.Focus) RaisePropertyChanged(nameof(Focus));
            if (old?.Tick != next.Tick) RaisePropertyChanged(nameof(Tick));
            if (old?.Zoom.Value != next.Zoom.Value) RaisePropertyChanged(nameof(Zoom));
            if (old?.Size != next.Size) {
                RaisePropertyChanged(nameof(Size));
                RaisePropertyChanged(nameof(SizeLabel));
            }
            if (old?.Selected != next.Selected) {
                RaisePropertyChanged(nameof(AtlasLabel));
                RaisePropertyChanged(nameof(HasAtlas));
            }
            if (old?.Rate != next.Rate) RaisePropertyChanged(nameof(Rate));
            if (old?.Unit != next.Unit) RaisePropertyChanged(nameof(Unit));
            if (old?.StyleName != next.StyleName) RaisePropertyChanged(nameof(Style));
            if (old?.Playing != next.Playing) RaisePropertyChanged(nameof(PlayLabel));
            if (old?.View != next.View) RaisePropertyChanged(nameof(EarthLabel));
            RaisePropertyChanged(nameof(Readout));
            if (old?.Utc != next.Utc) RaisePropertyChanged(nameof(Instant));
            if (old?.Utc != next.Utc || old?.Unit != next.Unit ||
                old.FirstUtc != next.FirstUtc || old.LastUtc != next.LastUtc) HeaderChanged?.Invoke();
        } finally {
            updating = false;
        }
    }
}
