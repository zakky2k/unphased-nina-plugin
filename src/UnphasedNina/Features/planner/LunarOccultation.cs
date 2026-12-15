// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CosineKitty;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.planner {
    internal sealed record LunarOccultation(OverlayChoice Choice, DateTimeOffset Start, DateTimeOffset Closest,
        DateTimeOffset End, double SeparationDegrees, double? EdgeClearanceArcminutes = null) {
        internal TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Local;
        private DateTimeOffset ClockTime(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, TimeZone);

        internal string Details => EdgeClearanceArcminutes is { } clearance ? DeepSkyDetails(clearance)
            : $"Lunar occultation · {Choice.Name}\n"
            + $"Predicted start: {ClockTime(Start):ddd HH:mm:ss}\n"
            + $"Closest: {ClockTime(Closest):ddd HH:mm:ss} · {SeparationDegrees * 60:0.##}′ separation\n"
            + $"Predicted end: {ClockTime(End):ddd HH:mm:ss}";

        private string DeepSkyDetails(double clearance) {
            var distance = clearance < 0 ? "estimated overlap" : $"{clearance:0.##}′ estimated clearance";
            return $"Moon near deep-sky target · {Choice.Name}\n"
                + $"Enters range: {ClockTime(Start):ddd HH:mm:ss}\n"
                + $"Closest: {ClockTime(Closest):ddd HH:mm:ss} · {distance} ({SeparationDegrees * 60:0.##}′ centre separation)\n"
                + $"Leaves range: {ClockTime(End):ddd HH:mm:ss}";
        }
    }

    internal static class LunarOccultationSearch {
        internal const int MaximumClearanceArcminutes = LunarAlertSearch.MaximumClearanceArcminutes;

        internal static bool IsStellarTarget(FramingTarget target) => LunarAlertSearch.IsStellarType(target?.ObjectType);
        internal static bool IsExtendedType(string objectType) => LunarAlertSearch.IsExtendedType(objectType);
        internal static bool IsExtendedTarget(FramingTarget target) =>
            target?.Extent?.IsValid == true && IsExtendedType(target.ObjectType);

        private static LunarAlertTarget SharedTarget(OverlayChoice choice) {
            var target = choice.Target;
            var extent = target?.Extent;
            return new(target?.Id ?? choice.Name, choice.Name,
                choice.Planet is { } planet ? NightChartControl.SolarBody(planet) : Body.Invalid,
                target?.RightAscensionHours ?? 0, target?.DeclinationDegrees ?? 0, target?.ObjectType,
                extent == null ? null : new(extent.RightAscensionHours, extent.DeclinationDegrees, extent.LongestDiameterArcseconds));
        }

        private static LunarOccultation NativeAlert(OverlayChoice choice, LunarAlert item) =>
            new(choice, item.Start, item.Closest, item.End, item.SeparationDegrees, item.EdgeClearanceArcminutes);

        internal static IReadOnlyList<LunarOccultation> Find(OverlayChoice choice, Site site, DateTimeOffset first,
            DateTimeOffset last, Func<bool> cancelled, int? clearanceArcminutes = null) =>
            LunarAlertSearch.Find(SharedTarget(choice), site, first, last, cancelled, clearanceArcminutes)
                .Select(item => NativeAlert(choice, item)).ToArray();

        internal static LunarOccultation FindNext(IReadOnlyList<OverlayChoice> choices, Site site, DateTimeOffset after,
            DateTimeOffset until, Func<bool> cancelled, Func<LunarOccultation, bool> canShow, int? clearanceArcminutes = null) {
            var nativeChoices = new Dictionary<LunarAlertTarget, OverlayChoice>(ReferenceEqualityComparer.Instance);
            foreach (var choice in choices) nativeChoices.Add(SharedTarget(choice), choice);
            LunarOccultation Convert(LunarAlert item) => NativeAlert(nativeChoices[item.Target], item);
            var next = LunarAlertSearch.FindNext(nativeChoices.Keys.ToArray(), site, after, until, cancelled,
                item => canShow(Convert(item)), clearanceArcminutes);
            return next == null ? null : Convert(next);
        }
    }
}
