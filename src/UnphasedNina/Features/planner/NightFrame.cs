// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.planner {
    // Compatibility for plugin callers. Core owns the frame and seam rules.
    public static class NightFrame {
        internal static DateTimeOffset NoonForMorning(DateTime day, TimeZoneInfo zone) =>
            ObservingNight.StartUtc(DateOnly.FromDateTime(day), zone);

        public static NightPayload For(IReadOnlyList<NightPayload> fromSelected, int nights) =>
            fromSelected == null || fromSelected.Count == 0 ? null
                : PlannerChart.Assemble(fromSelected, Math.Clamp(nights, 1, PlannerSession.MaxNights)).Payload;
    }
}
