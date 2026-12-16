// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.planner {
    /// <summary>
    /// One row in the night strip: pre-formatted summary labels for the list
    /// above the chart, plus the chart geometry itself.
    /// </summary>
    public sealed class NightRowVM : System.ComponentModel.INotifyPropertyChanged {
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        internal void Reformat(DisplayFormat display) {
            if (Chart.Display == display) return;
            Chart.Display = display;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(null));
        }
        public NightRowVM(NightPayload payload, double frameMinutes = NightChartVM.FullFrameMinutes) {
            Payload = payload;
            Chart = new NightChartVM(payload, frameMinutes);
            DarkLabel = payload.TrueDarkness ? $"{payload.DarkMinutes} min dark" : "no true darkness";
            MoonLabel = payload.MidnightIllumFraction >= 0.995
                ? "full moon"
                : $"{Math.Round(payload.MidnightIllumFraction * 100)}% moon";
            var windows = ObservingWindows.For(payload);
            DarkIntervals = windows.Dark;
            DarkChip = payload.TrueDarkness
                ? $"Total dark · {FormatDuration(payload.DarkMinutes)}"
                : "Total dark · No astronomical darkness";
            MoonlessDarkIntervals = windows.Moonless;
            MoonlessChip = $"Moonless dark · {FormatDuration(windows.MoonlessMinutes)}";
            bestMoon = BestMoonSample(payload);
        }

        /// <summary>"11 h 31 m" for a night's dark minutes; short nights drop the hours.</summary>
        internal static string FormatDuration(int minutes) =>
            minutes >= 60 ? $"{minutes / 60} h {minutes % 60:00} m" : $"{minutes} m";

        internal static int WholeMinutes(double minutes) => ObservingWindows.WholeMinutes(minutes);

        internal IReadOnlyList<(double Start, double End)> DarkIntervals { get; }
        internal IReadOnlyList<(double Start, double End)> MoonlessDarkIntervals { get; }

        /// <summary>
        /// When the moon is worth paying attention to: the highest it gets between sunset and
        /// sunrise of this row's own night. MoonSamples covers more than that - the payload's
        /// whole noon-to-noon-plus-two frame, and for a zoomed row the samples of several
        /// stitched nights - so the night window has to be cut out here. All three chips
        /// describe the night the row was picked for, not the wider frame the chart happens to
        /// be drawing, which is what makes them comparable while zooming.
        /// </summary>
        private readonly MoonSample bestMoon;
        private static MoonSample BestMoonSample(NightPayload payload) {
            MoonSample best = null;
            foreach (var sample in payload.MoonSamples) {
                if (sample.Time < payload.NightStart || sample.Time > payload.NightEnd) continue;
                if (best == null || sample.Altitude > best.Altitude) best = sample;
            }
            return best;
        }

        public NightPayload Payload { get; }
        public NightChartVM Chart { get; }

        /// <summary>
        /// Local calendar day the night starts on (sunset side). This is what
        /// DateLabel shows, so it is also the day a row click is matched on.
        /// </summary>
        public DateTime EveningDay => Payload.ClockTime(Payload.NightStart).Date;

        /// <summary>
        /// Local calendar day the night ends on (sunrise side). The planner
        /// navigates by this date, so "25 Nov" means the night of 24/25 Nov.
        /// </summary>
        public DateTime MorningDay => EveningDay.AddDays(1);

        /// <summary>Header caption for the selected night, e.g. "Tue 24 Nov -> Wed 25 Nov 2026".</summary>
        public string NightSpanLabel =>
            $"{Chart.Display.Date(Payload.ClockTime(Payload.Sunset).Date)} → {Chart.Display.Date(Payload.ClockTime(Payload.Sunrise).Date)}";
        public string DateLabel => Chart.Display.Date(EveningDay);
        public string DarkLabel { get; }
        public string MoonLabel { get; }
        public string Summary => string.Join("  -  ", DateLabel, DarkLabel, MoonLabel);

        public string SunsetChip => $"☉ ↓ {Chart.Display.Time(Payload.ClockTime(Payload.Sunset).DateTime)}";
        public string SunriseChip => $"☉ ↑ {Chart.Display.Time(Payload.ClockTime(Payload.Sunrise).DateTime)}";

        /// <summary>Time between astronomical dusk and dawn.</summary>
        public string DarkChip { get; }
        public string MoonlessChip { get; }
        public string MoonlessDetails => $"Time during astronomical darkness when the Moon is below the 0° horizon.\n{MoonChip}";

        /// <summary>Chip: the moon's best moment in the night, e.g. "moon highest 41° at 22:30".</summary>
        public string MoonChip => bestMoon == null || bestMoon.Altitude <= 0 ? "moon down all night"
            : $"moon highest {Math.Round(bestMoon.Altitude)}° at {Chart.Display.Time(Payload.ClockTime(bestMoon.Time).DateTime)}";

        /// <summary>Minutes from frame start (local noon) to sunset, for the marker line.</summary>
        public double SunsetX => Chart.XAt(Payload.Sunset);
        public double SunriseX => Chart.XAt(Payload.Sunrise);
    }
}
