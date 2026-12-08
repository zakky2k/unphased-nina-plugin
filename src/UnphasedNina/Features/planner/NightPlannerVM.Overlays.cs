// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CommunityToolkit.Mvvm.Input;
using NINA.Astrometry;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Zakfo.Unphased.Core;
using Logger = NINA.Core.Utility.Logger;

namespace Zakfo.Unphased.Features.planner {
    public sealed partial class NightPlannerVM {
        internal const int MaximumDisplayedTargets = 10;
        private static readonly NOVAS.Body[] PlanetBodies = {
            NOVAS.Body.Mercury, NOVAS.Body.Venus, NOVAS.Body.Mars, NOVAS.Body.Jupiter,
            NOVAS.Body.Saturn, NOVAS.Body.Uranus, NOVAS.Body.Neptune
        };
        private readonly ObservableCollection<OverlayChoice> targets = new();
        private readonly Func<FramingTarget, CatalogMatch> resolveTargetCatalog;
        private readonly Func<OverlayChoice, Site, DateTimeOffset, double> overlayAltitude;
        private readonly HashSet<(OverlayChoice Choice, FramingTarget Target)> pendingCatalogLookups = new();
        private readonly SemaphoreSlim overlayWorker = new(1);
        private IReadOnlyList<OverlayTrack> overlayTracks = Array.Empty<OverlayTrack>();
        private OverlayLegendEntry[] overlayLegend = Array.Empty<OverlayLegendEntry>();
        private int overlayRevision;
        private int nextTargetStyle;
        private int enabledTargetCount;
        private string overlayNotice = string.Empty;
        private IRelayCommand<OverlayChoice> removeTarget;
        private IRelayCommand selectAllPlanets, selectAllTargets, resetPlanets, resetTargets;
        private bool updatingOverlays;
        private PlanetGlyphStyle glyphStyle = PlanetGlyphStyle.Phase;

        public IReadOnlyList<OverlayChoice> Planets { get; private set; }
        public ReadOnlyObservableCollection<OverlayChoice> Targets { get; private set; }
        public string PlanetSelection => $"{Planets.Count(p => p.Enabled)} selected";
        public string TargetSelection => $"{enabledTargetCount}/{MaximumDisplayedTargets} selected";
        public bool MoonOverlayVisible => horizonMoon.Enabled;
        public string TargetLimitNotice => CanEnableTarget ? string.Empty : $"Up to {MaximumDisplayedTargets} targets can be displayed at once.";
        public IReadOnlyList<PlanetGlyphStyle> GlyphStyles { get; } = Enum.GetValues<PlanetGlyphStyle>();
        public PlanetGlyphStyle GlyphStyle {
            get => glyphStyle;
            set {
                if (glyphStyle == value) return;
                glyphStyle = value;
                RaisePropertyChanged();
            }
        }
        public string OverlayNotice {
            get => overlayNotice;
            private set {
                if (overlayNotice == value) return;
                overlayNotice = value;
                RaisePropertyChanged();
            }
        }
        public IRelayCommand<OverlayChoice> RemoveTargetCommand => removeTarget ??= new RelayCommand<OverlayChoice>(RemoveTarget);
        public IRelayCommand SelectAllPlanetsCommand => selectAllPlanets ??= new RelayCommand(
            () => SetOverlays(Planets, enabled: true, targetsChanged: false));
        public IRelayCommand SelectAllTargetsCommand => selectAllTargets ??= new RelayCommand(
            () => SetOverlays(Targets.Where(choice => !choice.Enabled).Take(MaximumDisplayedTargets - enabledTargetCount),
                enabled: true, targetsChanged: true));
        public IRelayCommand ResetPlanetsCommand => resetPlanets ??= new RelayCommand(
            () => SetOverlays(Planets, enabled: false, targetsChanged: false));
        public IRelayCommand ResetTargetsCommand => resetTargets ??= new RelayCommand(
            () => SetOverlays(Targets, enabled: false, targetsChanged: true));

        private bool CanEnableTarget => enabledTargetCount < MaximumDisplayedTargets;

        internal IReadOnlyList<OverlayTrack> OverlayTracks => overlayTracks;

        internal BodyIllumination? PlanetPreviewPhase(OverlayChoice choice) {
            var row = selectedNight;
            if (row == null) return null;
            var instant = scrubMinutes is { } minutes ? row.Chart.TimeAtMinutes(minutes) : row.Payload.MidnightTime;
            if (ReferenceEquals(choice, horizonMoon))
                return OverlayEphemeris.Phase(NOVAS.Body.Moon, row.Payload.Location, instant);
            var track = overlayTracks.FirstOrDefault(track => ReferenceEquals(track.Choice, choice));
            return track?.PhaseAt(instant);
        }

        internal double MoonPreviewAltitude => selectedNight is not { } row ? double.PositiveInfinity :
            row.Chart.MoonAltitudeAt(scrubMinutes is { } minutes ? row.Chart.TimeAtMinutes(minutes) : row.Payload.MidnightTime);

        public IEnumerable<OverlayLegendEntry> OverlayLegend => overlayLegend;

        private void RebuildOverlayLegend() {
            var elements = VisibleChartElements;
            overlayLegend = overlayTracks.Select(track => {
                int style = track.Choice.StyleIndex;
                return new OverlayLegendEntry(track.Choice.Name, OverlayStyle.BrushFor(style, Scheme),
                    OverlayStyle.DashFor(style).Dashes, string.Empty,
                    elements.HasFlag(track.Choice.Planet.HasValue ? ChartElements.PlanetAltitude : ChartElements.TargetAltitude));
            }).ToArray();
            UpdateOverlayLegendAltitudes();
            RaisePropertyChanged(nameof(OverlayLegend));
        }

        private void UpdateOverlayLegendAltitudes() {
            var instant = scrubMinutes.HasValue ? selectedNight?.Chart.TimeAtMinutes(scrubMinutes.Value) : null;
            var culture = CultureInfo.CurrentCulture;
            for (int i = 0; i < overlayLegend.Length; i++) {
                double altitude = instant.HasValue ? NightChartVM.AltitudeAt(overlayTracks[i].Samples, instant.Value) : double.NaN;
                overlayLegend[i].Altitude = OverlayLegendEntry.FormatAltitude(altitude, culture);
            }
        }

        private void InitializeOverlays() {
            horizonMoon.Enabled = true;
            Planets = PlanetBodies.Select((body, index) => new OverlayChoice(body.ToString(), index, planet: body))
                .Prepend(horizonMoon).ToArray();
            foreach (var planet in Planets) planet.PropertyChanged += OverlaySelectionChanged;
            Targets = new ReadOnlyObservableCollection<OverlayChoice>(targets);
            ReloadTargets();
        }

        private void ReloadTargets() {
            foreach (var target in targets) target.PropertyChanged -= OverlaySelectionChanged;
            targets.Clear();
            nextTargetStyle = PlanetBodies.Length;
            var json = settings.OverlayTargetsJson;
            if (!string.IsNullOrWhiteSpace(json)) {
                try {
                    foreach (var target in JsonSerializer.Deserialize<FramingTarget[]>(json) ?? Array.Empty<FramingTarget>())
                        if (target?.IsValid == true) AddTargetChoice(target);
                } catch (JsonException ex) {
                    Logger.Error("Unphased could not read the saved overlay targets", ex);
                }
            }
            OverlayNotice = string.Empty;
            UpdateOverlaySelection(targetsChanged: true);
            ResolveTargetMetadata(targets);
            HorizonTargetsChanged();
        }

        internal void AddFramingTarget(FramingTarget target) {
            if (target == null || !target.IsValid) {
                OverlayNotice = "Select a target in Framing Assistant first.";
                return;
            }
            OverlayNotice = string.Empty;
            var existing = targets.FirstOrDefault(choice => choice.Target.Matches(target));
            if (existing != null) {
                if (!string.IsNullOrWhiteSpace(target.ObjectType) && target.ObjectType != existing.Target.ObjectType) {
                    existing.SetTargetMetadata(target.ObjectType, null);
                    SaveTargets();
                    RaisePropertyChanged(nameof(OverlayTracks));
                    RefreshLunarOccultations();
                    ResolveTargetMetadata(new[] { existing });
                }
                existing.Enabled = true;
                return;
            }
            var added = AddTargetChoice(target);
            HorizonTargetsChanged();
            SaveTargets();
            added.Enabled = true;
            ResolveTargetMetadata(new[] { added });
        }

        private void ResolveTargetMetadata(IEnumerable<OverlayChoice> choices) {
            if (resolveTargetCatalog == null) return;
            bool findExtents = ChartVisibility.DeepSkyProximity.Enabled && VisibleChartElements.HasFlag(ChartElements.TargetAltitude);
            var pending = choices.Select(choice => (Choice: choice, Target: choice.Target))
                .Where(item => string.IsNullOrWhiteSpace(item.Target.ObjectType)
                    || (findExtents && item.Choice.Enabled && item.Target.Extent?.IsValid != true
                        && LunarOccultationSearch.IsExtendedType(item.Target.ObjectType)))
                .Where(pendingCatalogLookups.Add).ToArray();
            if (pending.Length == 0) return;
            _ = Task.Run(() => {
                foreach (var (choice, target) in pending) {
                    CatalogMatch match = null;
                    try {
                        match = resolveTargetCatalog(target);
                    } catch (Exception ex) {
                        Logger.Error($"Unphased could not look up the catalogue details of {target.Name}", ex);
                    }
                    OnUi(() => {
                        pendingCatalogLookups.Remove((choice, target));
                        if (match != null && targets.Contains(choice) && ReferenceEquals(choice.Target, target)) {
                            var objectType = string.IsNullOrWhiteSpace(target.ObjectType) ? match.ObjectType : target.ObjectType;
                            if (string.Equals(objectType?.Trim(), match.ObjectType, StringComparison.OrdinalIgnoreCase)
                                && (target.ObjectType != objectType || target.Extent != match.Extent)) {
                                choice.SetTargetMetadata(objectType, match.Extent);
                                SaveTargets();
                                RaisePropertyChanged(nameof(OverlayTracks));
                                if (choice.Enabled) RefreshLunarOccultations();
                            }
                        }
                        if (OccultationSearchNotice == WaitingForCatalog && !WaitingForTargetMetadata)
                            FindOrCancelOccultation();
                    });
                }
            });
        }

        private OverlayChoice AddTargetChoice(FramingTarget target) {
            var choice = new OverlayChoice(target.Name, nextTargetStyle++, target: target, canEnable: () => CanEnableTarget);
            choice.PropertyChanged += OverlaySelectionChanged;
            targets.Add(choice);
            return choice;
        }

        private void RemoveTarget(OverlayChoice choice) {
            if (choice == null || !targets.Remove(choice)) return;
            choice.PropertyChanged -= OverlaySelectionChanged;
            SaveTargets();
            UpdateOverlaySelection(targetsChanged: true);
            HorizonTargetsChanged();
        }

        private void SaveTargets() => settings.OverlayTargetsJson = JsonSerializer.Serialize(targets.Select(choice => choice.Target));

        private void OverlaySelectionChanged(object sender, PropertyChangedEventArgs e) {
            if (e.PropertyName != nameof(OverlayChoice.Enabled) || updatingOverlays) return;
            if (ReferenceEquals(sender, horizonMoon)) {
                RaisePropertyChanged(nameof(PlanetSelection));
                RaisePropertyChanged(nameof(MoonOverlayVisible));
                return;
            }
            var choice = (OverlayChoice)sender;
            if (choice.Enabled && choice.Target != null) ResolveTargetMetadata(new[] { choice });
            UpdateOverlaySelection(targetsChanged: choice.Target != null);
        }

        private void SetOverlays(IEnumerable<OverlayChoice> choices, bool enabled, bool targetsChanged) {
            var changed = choices.Where(choice => choice.Enabled != enabled).ToArray();
            if (changed.Length == 0) return;
            updatingOverlays = true;
            try {
                foreach (var choice in changed) choice.Enabled = enabled;
            } finally {
                updatingOverlays = false;
            }
            if (targetsChanged && enabled) ResolveTargetMetadata(changed);
            UpdateOverlaySelection(targetsChanged);
        }

        private void UpdateOverlaySelection(bool targetsChanged) {
            if (targetsChanged) {
                bool hadRoom = CanEnableTarget;
                enabledTargetCount = targets.Count(target => target.Enabled);
                RaisePropertyChanged(nameof(TargetSelection));
                if (CanEnableTarget != hadRoom) {
                    RaisePropertyChanged(nameof(TargetLimitNotice));
                    foreach (var target in targets) target.RefreshCanToggle();
                }
            } else {
                RaisePropertyChanged(nameof(PlanetSelection));
                RaisePropertyChanged(nameof(MoonOverlayVisible));
            }
            RefreshOverlays();
        }

        private void PublishTracks(IReadOnlyList<OverlayTrack> tracks) {
            overlayTracks = tracks;
            RebuildOverlayLegend();
            RaisePropertyChanged(nameof(OverlayTracks));
        }

        private static double CalculateOverlayAltitude(OverlayChoice choice, Site site, DateTimeOffset time) =>
            choice.Planet is { } planet ? OverlayEphemeris.PlanetAltitude(planet, site, time)
                : OverlayEphemeris.TargetAltitude(choice.Target, site, time);

        private void RefreshOverlays() {
            RefreshLunarOccultations();
            int revision = Interlocked.Increment(ref overlayRevision);
            if (overlayTracks.Count > 0) PublishTracks(Array.Empty<OverlayTrack>());
            OverlayNotice = string.Empty;
            var row = selectedNight;
            if (row == null || row.Payload.SunSeries.Count == 0) return;
            var selected = Planets.Concat(Targets).Where(choice => choice.Enabled && !ReferenceEquals(choice, horizonMoon)).ToArray();
            if (selected.Length == 0) return;

            var first = row.Payload.FrameNoon;
            var last = row.Chart.TimeAtMinutes(row.Chart.FrameMinutes);
            var lastSunSample = row.Payload.SunSeries[^1].Time;
            if (lastSunSample < last) last = lastSunSample;
            _ = Task.Run(async () => {
                // Keep N.I.N.A.'s native astrometry calls sequential across overlapping requests.
                await overlayWorker.WaitAsync().ConfigureAwait(false);
                var tracks = new List<OverlayTrack>(selected.Length);
                var failed = new List<string>();
                try {
                    foreach (var choice in selected) {
                        if (revision != Volatile.Read(ref overlayRevision)) return;
                        try {
                            var samples = new List<(DateTimeOffset, double)>();
                            var phases = new Dictionary<DateTimeOffset, BodyIllumination>();
                            for (var time = first; ; time = time.AddMinutes(NightCalculator.SunGridMin)) {
                                if (revision != Volatile.Read(ref overlayRevision)) return;
                                var sampleTime = time < last ? time : last;
                                var altitude = overlayAltitude(choice, row.Payload.Location, sampleTime);
                                if (!double.IsFinite(altitude)) throw new InvalidOperationException("Altitude is unavailable.");
                                samples.Add((sampleTime, altitude));
                                // Cache each hour and interpolate the glyph appearance between samples.
                                if (sampleTime == time && (sampleTime - first).Ticks % TimeSpan.TicksPerHour == 0
                                    && choice.Planet is { } phaseBody
                                    && OverlayEphemeris.Phase(phaseBody, row.Payload.Location, sampleTime) is { } phase)
                                    phases.Add(sampleTime, phase);
                                if (sampleTime == last) break;
                            }
                            var polyline = NightChartVM.TrimmedPolyline(row.Payload, samples, NightChartVM.YSun, row.Chart.FrameMinutes);
                            tracks.Add(new OverlayTrack(choice, samples, polyline, phases));
                        } catch (Exception ex) {
                            Logger.Error($"Unphased could not plot {choice.Name}", ex);
                            failed.Add(choice.Name);
                        }
                    }
                } finally {
                    overlayWorker.Release();
                }
                if (revision != Volatile.Read(ref overlayRevision)) return;
                OnUi(() => {
                    if (revision != Volatile.Read(ref overlayRevision)) return;
                    PublishTracks(tracks);
                    if (failed.Count > 0) OverlayNotice = $"Could not plot {string.Join(", ", failed)}.";
                });
            });
        }
    }
}
