// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CommunityToolkit.Mvvm.Input;
using Zakfo.Unphased.Core;
using Logger = NINA.Core.Utility.Logger;

namespace Zakfo.Unphased.Features.planner {
    public sealed partial class NightPlannerVM {
        internal const int OccultationSearchDays = 90;
        private const string WaitingForCatalog = "Reading catalogue details for displayed targets…";
        private int occultationRevision;
        private int forwardOccultationRevision;
        private bool findingOccultation;
        private IRelayCommand findOccultation;
        private (DateTime Day, DateTimeOffset Instant)? pendingOccultation;
        private string occultationSearchNotice = string.Empty;
        internal IReadOnlyList<LunarOccultation> LunarOccultations { get; private set; } = Array.Empty<LunarOccultation>();

        public IRelayCommand FindOccultationCommand => findOccultation ??= new RelayCommand(FindOrCancelOccultation);
        public string OccultationSearchButton => findingOccultation ? "Cancel" : "Find next";
        public bool LunarAlertsEnabled => ChartVisibility.LunarOccultations.Enabled || ChartVisibility.DeepSkyProximity.Enabled;
        public string OccultationSearchToolTip =>
            $"Search enabled lunar alerts for up to {OccultationSearchDays} days from the scrub line or the start of the selected night.";

        public string OccultationSearchNotice {
            get => occultationSearchNotice;
            private set {
                if (occultationSearchNotice == value) return;
                occultationSearchNotice = value;
                RaisePropertyChanged();
            }
        }

        private OverlayChoice[] OccultationChoices() {
            var elements = VisibleChartElements;
            var planets = ChartVisibility.LunarOccultations.Enabled && elements.HasFlag(ChartElements.PlanetAltitude)
                ? Planets.Where(choice => choice.Enabled && !ReferenceEquals(choice, horizonMoon))
                : Enumerable.Empty<OverlayChoice>();
            var targets = elements.HasFlag(ChartElements.TargetAltitude)
                ? Targets.Where(choice => choice.Enabled &&
                    ((ChartVisibility.LunarOccultations.Enabled && LunarOccultationSearch.IsStellarTarget(choice.Target))
                        || (ChartVisibility.DeepSkyProximity.Enabled && LunarOccultationSearch.IsExtendedTarget(choice.Target))))
                : Enumerable.Empty<OverlayChoice>();
            return planets.Concat(targets).ToArray();
        }

        private bool WaitingForTargetMetadata => VisibleChartElements.HasFlag(ChartElements.TargetAltitude)
            && pendingCatalogLookups.Any(item => item.Choice.Enabled && Targets.Contains(item.Choice)
                && ReferenceEquals(item.Choice.Target, item.Target));

        private int? DeepSkyClearance => ChartVisibility.DeepSkyProximity.Enabled ? settings.DeepSkyClearanceArcminutes : null;

        private void RefreshLunarOccultations() {
            CancelForwardOccultation();
            int revision = Interlocked.Increment(ref occultationRevision);
            if (LunarOccultations.Count != 0) PublishLunarOccultations(Array.Empty<LunarOccultation>());
            var row = selectedNight;
            if (!LunarAlertsEnabled) {
                pendingOccultation = null;
                OccultationSearchNotice = string.Empty;
                return;
            }
            if (row == null || row.Payload.SunSeries.Count == 0) return;
            var choices = OccultationChoices();
            if (choices.Length == 0) return;
            var clearance = DeepSkyClearance;

            var first = row.Payload.FrameNoon;
            var frameEnd = row.Chart.TimeAtMinutes(row.Chart.FrameMinutes);
            var lastSample = row.Payload.SunSeries[^1].Time;
            var last = frameEnd < lastSample ? frameEnd : lastSample;
            bool Cancelled() => revision != Volatile.Read(ref occultationRevision);

            _ = Task.Run(() => {
                var found = new List<LunarOccultation>();
                foreach (var choice in choices) {
                    if (Cancelled()) return;
                    try {
                        found.AddRange(LunarOccultationSearch.Find(choice, row.Payload.Location, first, last, Cancelled, clearance));
                    } catch (Exception ex) {
                        Logger.Error($"Unphased could not calculate lunar alerts for {choice.Name}", ex);
                    }
                }
                if (!Cancelled()) OnUi(() => {
                    if (!Cancelled()) PublishLunarOccultations(found.OrderBy(item => item.Closest).Select(item => item with { TimeZone = row.Payload.TimeZone }).ToArray());
                });
            });
        }

        private void PublishLunarOccultations(IReadOnlyList<LunarOccultation> occurrences) {
            LunarOccultations = occurrences;
            RaisePropertyChanged(nameof(LunarOccultations));
        }

        private void SetFindingOccultation(bool active) {
            findingOccultation = active;
            RaisePropertyChanged(nameof(OccultationSearchButton));
        }

        private void CancelForwardOccultation() {
            if (!findingOccultation) return;
            Interlocked.Increment(ref forwardOccultationRevision);
            SetFindingOccultation(false);
            OccultationSearchNotice = string.Empty;
        }

        private void FindOrCancelOccultation() {
            if (findingOccultation) {
                CancelForwardOccultation();
                return;
            }
            if (!LunarAlertsEnabled) return;
            if (WaitingForTargetMetadata) {
                OccultationSearchNotice = WaitingForCatalog;
                return;
            }
            var clearance = DeepSkyClearance;
            string eventName = !clearance.HasValue ? "occultation" : ChartVisibility.LunarOccultations.Enabled
                ? "lunar alert" : "deep-sky proximity event";
            var choices = OccultationChoices();
            if (choices.Length == 0) {
                OccultationSearchNotice = !clearance.HasValue ? "Display a planet or a single star to search."
                    : ChartVisibility.LunarOccultations.Enabled ? "Display a planet, a single star or a deep-sky target with a catalogue size to search."
                    : "Display a deep-sky target with a catalogue size to search.";
                return;
            }
            var row = selectedNight;
            if ((row?.Payload.Location ?? EffectiveSiteOrNull()) is not { } site) {
                OccultationSearchNotice = "Set an observing location to search.";
                return;
            }
            var zone = row?.Payload.TimeZone ?? settings.ObservatoryTimeZone;
            var after = row == null ? FrameNoonFor(FirstMorning, zone) : session.SelectedUtc ?? session.Interval.StartUtc;
            int revision = Interlocked.Increment(ref forwardOccultationRevision);
            bool Cancelled() => revision != Volatile.Read(ref forwardOccultationRevision);
            SetFindingOccultation(true);
            OccultationSearchNotice = $"Searching up to {OccultationSearchDays} days…";

            _ = Task.Run(() => {
                LunarOccultation next = null;
                DateTime? day = null;
                string error = null;
                try {
                    next = LunarOccultationSearch.FindNext(choices, site, after, after.AddDays(OccultationSearchDays),
                        Cancelled, item => (day = OccultationChartDay(site, item.Closest, zone)) != null, clearance);
                } catch (Exception ex) {
                    error = "Could not search for lunar alerts.";
                    Logger.Error(error, ex);
                }
                if (Cancelled()) return;
                OnUi(() => {
                    if (Cancelled()) return;
                    SetFindingOccultation(false);
                    if (next != null && day is { } chartDay) {
                        var local = TimeZoneInfo.ConvertTime(next.Closest, zone).DateTime;
                        OccultationSearchNotice = $"{next.Choice.Name} · {settings.Display.Date(local)} {settings.Display.Time(local)}";
                        pendingOccultation = (chartDay, next.Closest);
                        SelectedDate = chartDay;
                        ApplyPendingOccultationScrub();
                        if (pendingOccultation.HasValue && !Busy) RequestRecompute();
                    } else {
                        OccultationSearchNotice = error ?? $"No {eventName} found in the next {OccultationSearchDays} days.";
                    }
                });
            });
        }

        private static DateTime? OccultationChartDay(Site site, DateTimeOffset instant, TimeZoneInfo zone) {
            var morning = ObservingNight.EndingDate(instant, zone).ToDateTime(TimeOnly.MinValue);
            try {
                var payload = new NightCalculator(site, zone).Compute(FrameNoonFor(morning, zone));
                return payload.ClockTime(payload.NightStart).Date.AddDays(1);
            } catch (NightException) {
                return null;
            }
        }

        private void ApplyPendingOccultationScrub() {
            if (pendingOccultation is not { } pending || selectedNight?.MorningDay != pending.Day) return;
            pendingOccultation = null;
            double minutes = (pending.Instant - selectedNight.Payload.FrameNoon).TotalMinutes;
            if (minutes >= 0 && minutes <= selectedNight.Chart.FrameMinutes) SetMouseScrub(minutes);
        }
    }
}
