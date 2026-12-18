// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NINA.Astrometry;
using NINA.Core.Model;
using NINA.Core.Utility;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.planner {
    public sealed partial class NightPlannerVM {
        private sealed record HorizonProjection(IReadOnlyList<(double Minutes, double Altitude)> Samples,
            IReadOnlyList<HorizonSample> Directions, int ClearDarkMinutes, int ClearMoonlessMinutes);

        private static readonly string[] CompassDirections = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        private IReadOnlyList<HorizonSample> horizonDirections = Array.Empty<HorizonSample>();

        internal IReadOnlyList<HorizonSample> CustomHorizonDirections => horizonDirections;
        internal int? HorizonClearDarkMinutes { get; private set; }
        internal int? HorizonClearMoonlessMinutes { get; private set; }

        private readonly OverlayChoice horizonMoon = new("Lunar", 0, planet: NOVAS.Body.Moon);
        private readonly OverlayChoice horizonSun = new("Sun", 0, planet: NOVAS.Body.Sun);
        private OverlayChoice horizonReference;
        private int horizonRevision;
        private string horizonStatus = string.Empty;

        public bool ShowCustomHorizon {
            get => ChartVisibility.CustomHorizon.Enabled;
            set => ChartVisibility.CustomHorizon.Enabled = value;
        }

        private void OnCustomHorizonToggled() {
            if (ShowCustomHorizon && horizonReference == null) {
                horizonReference = DefaultHorizonReference();
                RaisePropertyChanged(nameof(HorizonReference));
            }
            RaisePropertyChanged(nameof(ShowCustomHorizon));
            RefreshCustomHorizon();
        }

        public IEnumerable<OverlayChoice> HorizonReferenceOptions =>
            new[] { horizonMoon, horizonSun }.Concat(Planets.Skip(1)).Concat(Targets);

        public OverlayChoice HorizonReference {
            get => horizonReference;
            set {
                if (value == null || ReferenceEquals(value, horizonReference) || !HorizonReferenceOptions.Contains(value)) return;
                horizonReference = value;
                RaisePropertyChanged();
                RefreshCustomHorizon();
            }
        }

        public string HorizonStatus {
            get => horizonStatus;
            private set {
                if (horizonStatus == value) return;
                horizonStatus = value;
                RaisePropertyChanged();
            }
        }

        public bool HasCustomHorizon => settings.ActiveHorizon != null;

        internal IReadOnlyList<(double Minutes, double Altitude)> CustomHorizonSamples { get; private set; } =
            Array.Empty<(double, double)>();

        public string HorizonDarkChip { get; private set; } = string.Empty;
        public string HorizonMoonlessChip { get; private set; } = string.Empty;

        private OverlayChoice DefaultHorizonReference() =>
            Targets.FirstOrDefault(choice => choice.Enabled) ?? Planets.Skip(1).FirstOrDefault(choice => choice.Enabled) ?? horizonMoon;

        private void HorizonTargetsChanged() {
            bool replace = horizonReference?.Target != null && !Targets.Contains(horizonReference);
            if (replace) horizonReference = DefaultHorizonReference();
            RaisePropertyChanged(nameof(HorizonReferenceOptions));
            RaisePropertyChanged(nameof(HorizonReference));
            if (replace) RefreshCustomHorizon();
        }

        private void HorizonProfileChanged() {
            RaisePropertyChanged(nameof(HasCustomHorizon));
            RefreshCustomHorizon();
        }

        private void PublishCustomHorizon(HorizonProjection projection, OverlayChoice reference = null) {
            CustomHorizonSamples = projection?.Samples ?? Array.Empty<(double, double)>();
            horizonDirections = projection?.Directions ?? Array.Empty<HorizonSample>();
            HorizonClearDarkMinutes = projection?.ClearDarkMinutes;
            HorizonClearMoonlessMinutes = projection?.ClearMoonlessMinutes;
            HorizonDarkChip = projection == null
                ? string.Empty
                : $"{reference.Name} · Dark & clear {NightRowVM.FormatDuration(projection.ClearDarkMinutes)}";
            HorizonMoonlessChip = projection == null
                ? string.Empty
                : $"Moonless & clear {NightRowVM.FormatDuration(projection.ClearMoonlessMinutes)}";
            RaisePropertyChanged(nameof(CustomHorizonSamples));
            RaisePropertyChanged(nameof(HorizonDarkChip));
            RaisePropertyChanged(nameof(HorizonMoonlessChip));
        }

        internal string CustomHorizonReadout(double minutes) {
            if (horizonDirections.Count < 2 || horizonReference == null) return string.Empty;
            var sample = PlannerHorizon.SampleAt(horizonDirections, minutes);
            string bearing = CompassDirections[(int)Math.Floor((sample.Azimuth + 22.5) / 45) % CompassDirections.Length];
            double clearance = sample.Altitude - sample.Horizon;
            return $"{horizonReference.Name} · Az {Math.Round(sample.Azimuth) % 360:0}° {bearing} · Alt {sample.Altitude:0.#}°"
                + $" · Horizon {sample.Horizon:0.#}° · Clearance {clearance:+0.#;-0.#;0}°";
        }

        private void RefreshCustomHorizon() {
            int revision = Interlocked.Increment(ref horizonRevision);
            if (CustomHorizonSamples.Count > 0) PublishCustomHorizon(null);
            var row = selectedNight;
            var reference = horizonReference;
            var horizon = settings.ActiveHorizon;
            HorizonStatus = !ShowCustomHorizon || horizon != null ? string.Empty : "No custom horizon in the active profile.";
            if (!ShowCustomHorizon || row == null || reference == null || horizon == null) return;

            _ = Task.Run(async () => {
                await overlayWorker.WaitAsync().ConfigureAwait(false);
                HorizonProjection projection = null;
                try {
                    projection = ProjectHorizon(row, reference, horizon, () => revision != Volatile.Read(ref horizonRevision));
                } catch (Exception ex) {
                    Logger.Error("Unphased could not project the custom horizon", ex);
                } finally {
                    overlayWorker.Release();
                }
                if (revision != Volatile.Read(ref horizonRevision)) return;
                OnUi(() => {
                    if (revision != Volatile.Read(ref horizonRevision)) return;
                    if (projection != null) PublishCustomHorizon(projection, reference);
                    else HorizonStatus = "Could not draw the custom horizon for this object.";
                });
            });
        }

        private static HorizonProjection ProjectHorizon(NightRowVM row,
            OverlayChoice reference, CustomHorizon horizon, Func<bool> cancelled) {
            var site = row.Payload.Location;
            var dark = row.DarkIntervals;
            double frameEnd = row.Chart.FrameMinutes;
            double darkEnd = dark.Count == 0 ? 0 : dark[^1].End;
            var start = row.Chart.TimeAtMinutes(0);
            Func<double, (double Altitude, double Azimuth)> horizontal = reference.Planet switch {
                NOVAS.Body.Sun or NOVAS.Body.Moon => minutes =>
                    OverlayEphemeris.SolarHorizontal(reference.Planet.Value, site, start.AddMinutes(minutes)),
                { } planet => minutes => OverlayEphemeris.PlanetHorizontal(planet, site, start.AddMinutes(minutes)),
                _ => PlannerHorizon.ObserverTrack(site, start, reference.Target.RightAscensionHours,
                    reference.Target.DeclinationDegrees)
            };
            var samples = PlannerHorizon.Project(frameEnd, darkEnd, horizontal, horizon.GetAltitude, cancelled);
            if (samples == null) return null;
            var directions = samples.TakeWhile(sample => sample.Minutes <= frameEnd).ToArray();
            return new HorizonProjection(directions.Select(sample => (sample.Minutes, sample.Horizon)).ToArray(), directions,
                PlannerHorizon.ClearMinutes(samples, dark), PlannerHorizon.ClearMinutes(samples, row.MoonlessDarkIntervals));
        }
    }
}
