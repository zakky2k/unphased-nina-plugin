// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CosineKitty;
using Moq;
using NINA.Astrometry;
using NINA.Profile.Interfaces;
using NUnit.Framework;
using System.Diagnostics;
using System.Windows.Threading;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner {
    public class LunarOccultationTests {
        private static readonly DateTimeOffset OctoberEvent = new(2026, 10, 6, 6, 0, 0, TimeSpan.Zero);

        [Test]
        public void ThePublishedJupiterOccultationHasOrderedContactsAtMemphis() {
            // IOTA's 2026 lunar predictions describe the October 6 event in North America.
            // https://occultations.org/publications/rasc/2026/lunar26.pdf
            var jupiter = new OverlayChoice("Jupiter", 0, planet: NOVAS.Body.Jupiter);
            var occurrence = LunarOccultationSearch.Find(jupiter, new Site(35.15, -90.05), OctoberEvent,
                OctoberEvent.AddHours(5), () => false).Single();
            TestContext.Progress.WriteLine($"Memphis Jupiter UTC: {occurrence.Start:HH:mm:ss} to {occurrence.End:HH:mm:ss}, "
                + $"closest {occurrence.Closest:HH:mm:ss}.");
            Assert.Multiple(() => {
                Assert.That(occurrence.Start, Is.InRange(OctoberEvent.AddHours(2), OctoberEvent.AddHours(2.5)));
                Assert.That(occurrence.Closest, Is.GreaterThan(occurrence.Start));
                Assert.That(occurrence.End, Is.GreaterThan(occurrence.Closest));
                Assert.That(occurrence.End - occurrence.Start, Is.InRange(TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(70)));
                Assert.That(occurrence.SeparationDegrees, Is.LessThan(.26));
            });
        }

        [Test]
        public void TheOctoberEventProducesAnAlertOnlyInsideItsPublishedNorthernLimit() {
            // At 105° W, IOTA's northern outer limit is about 49.68° N at 08:54:39 UTC.
            // https://occultations.org/publications/rasc/2026/20261006JupiterNLimit.txt
            var jupiter = new OverlayChoice("Jupiter", 0, planet: NOVAS.Body.Jupiter);
            var insideSite = new Site(49.2, -105);
            var outsideSite = new Site(50.1, -105);
            var end = OctoberEvent.AddHours(5);
            var inside = LunarOccultationSearch.Find(jupiter, insideSite, OctoberEvent, end, () => false).Single();
            Assert.That(inside.Closest, Is.InRange(OctoberEvent.AddMinutes(169), OctoberEvent.AddMinutes(180)));
            Assert.That(LunarOccultationSearch.Find(jupiter, outsideSite, OctoberEvent, end, () => false), Is.Empty);
            var next = LunarOccultationSearch.FindNext(new[] { jupiter }, insideSite, OctoberEvent, end,
                () => false, _ => true);
            Assert.That((next.Closest - inside.Closest).TotalSeconds, Is.Zero.Within(1));
            Assert.That(LunarOccultationSearch.FindNext(new[] { jupiter }, outsideSite, OctoberEvent, end,
                () => false, _ => true), Is.Null);
        }

        [Test]
        public void AStellarDisappearanceAgreesWithThePublishedBoulderPrediction() {
            // IOTA gives 04:04.4 UTC on March 27 near Boulder. Coordinates are from SIMBAD.
            // https://occultations.org/publications/rasc/2026/lunar26.pdf
            var first = new DateTimeOffset(2026, 3, 27, 3, 0, 0, TimeSpan.Zero);
            var target = new FramingTarget("HIP 37740", "Kappa Geminorum",
                7 + 44 / 60.0 + 26.844 / 3600, 24 + 23 / 60.0 + 52.787 / 3600, "1STAR");
            var star = new OverlayChoice(target.Name, 0, target: target);
            var occurrence = LunarOccultationSearch.Find(star, new Site(40, -105.3, 1624), first,
                first.AddHours(3), () => false).Single();
            Assert.That(occurrence.Start, Is.InRange(first.AddMinutes(62), first.AddMinutes(67)));
        }

        [Test]
        public void OnlyPlanetsAndSingleStellarTargetsAreEligibleAndAlertsDefaultOff() {
            Assert.That(new ChartElementPreset().LunarOccultations.Enabled, Is.False);
            Assert.That(new ChartElementPreset().DeepSkyProximity.Enabled, Is.False);
            var star = new FramingTarget("target", "Target", 7, 24, "1STAR");
            Assert.That(LunarOccultationSearch.IsStellarTarget(star), Is.True);
            Assert.That(LunarOccultationSearch.IsStellarTarget(star with { ObjectType = "GALXY" }), Is.False);
            var galaxy = new OverlayChoice("Galaxy", 0, target: star with { ObjectType = "GALXY" });
            Assert.That(LunarOccultationSearch.Find(galaxy, new Site(35.15, -90.05), OctoberEvent,
                OctoberEvent.AddHours(5), () => false), Is.Empty);
        }

        [TestCase(1.2, 1, 60)]
        [TestCase(3.0, 60, 300)]
        public void DeepSkyProximityUsesTheCatalogueCenterAndTheClearanceBetweenEdges(double offset, int tooClose, int withinRange) {
            var site = new Site(35.15, -90.05);
            var first = OctoberEvent;
            var last = first.AddHours(12);
            var extent = TestExtent(site, offset);
            // Use a different saved centre to verify that the catalogue footprint controls the alert.
            var target = new FramingTarget("target", "Target", (extent.RightAscensionHours + 12) % 24, 0, "BRTNB", extent);
            var choice = new OverlayChoice(target.Name, 0, target: target);
            var expected = LunarOccultationSearch.Find(choice, site, first, last, () => false, withinRange).Single();
            var next = LunarOccultationSearch.FindNext(new[] { choice }, site, first, last, () => false, _ => true, withinRange);
            Assert.Multiple(() => {
                Assert.That(expected.EdgeClearanceArcminutes, Is.GreaterThan(tooClose).And.LessThan(withinRange));
                Assert.That(expected.Start, Is.LessThan(expected.Closest));
                Assert.That(expected.End, Is.GreaterThan(expected.Closest));
                Assert.That(expected.Details, Does.Contain("estimated clearance"));
                Assert.That((next.Closest - expected.Closest).TotalSeconds, Is.Zero.Within(1));
                Assert.That(LunarOccultationSearch.Find(choice, site, first, last, () => false, tooClose), Is.Empty);
                Assert.That(LunarOccultationSearch.Find(choice, site, first, last, () => false), Is.Empty);
                var missingSize = new OverlayChoice(target.Name, 0, target: target with { Extent = null });
                Assert.That(LunarOccultationSearch.Find(missingSize, site, first, last, () => false, withinRange), Is.Empty);
            });
        }

        [Test, Apartment(ApartmentState.STA)]
        public void ProximityOnlyFindNextResolvesASelectedTargetAndJumpsToItsAlert() {
            using var settings = CreateSettings();
            var originalProximity = settings.ChartDefaults.DeepSkyProximity.Enabled;
            var originalOccultations = settings.ChartDefaults.LunarOccultations.Enabled;
            var originalClearance = settings.DeepSkyClearanceArcminutes;
            var extent = TestExtent(new Site(35.15, -90.05));
            var planner = new NightPlannerVM(settings, _ => new CatalogMatch("BRTNB", extent));
            try {
                planner.SelectedDate = OctoberEvent.Date.AddDays(-1);
                planner.EnsureComputed();
                PumpUntil(() => planner.SelectedNight != null && !planner.Busy);
                planner.AddFramingTarget(new FramingTarget("test-target", "Test target", extent.RightAscensionHours,
                    extent.DeclinationDegrees, "BRTNB"));
                settings.ChartDefaults.LunarOccultations.Enabled = false;
                settings.DeepSkyClearanceArcminutes = 60;
                settings.ChartDefaults.DeepSkyProximity.Enabled = true;
                planner.FindOccultationCommand.Execute(null);
                PumpUntil(() => planner.ScrubMinutes.HasValue && planner.LunarOccultations.Count == 1);

                Assert.That(planner.OccultationSearchNotice, Does.StartWith("Test target"));
                Assert.That(planner.LunarOccultations.Single().EdgeClearanceArcminutes, Is.Not.Null);
                var scrubTime = planner.SelectedNight.Chart.TimeAtMinutes(planner.ScrubMinutes.Value);
                Assert.That(scrubTime, Is.InRange(OctoberEvent.AddHours(1), OctoberEvent.AddHours(5)));
            } finally {
                settings.ChartDefaults.DeepSkyProximity.Enabled = originalProximity;
                settings.ChartDefaults.LunarOccultations.Enabled = originalOccultations;
                settings.DeepSkyClearanceArcminutes = originalClearance;
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void TheOptionsAndChartOccultationSwitchesStayInSync() {
            using var settings = CreateSettings();
            var planner = new NightPlannerVM(settings);
            var original = settings.ChartDefaults.Value;
            try {
                settings.ChartDefaults.LunarOccultations.Enabled = true;
                Assert.That(planner.ChartVisibility.LunarOccultations.Enabled, Is.True);
                planner.ChartVisibility.LunarOccultations.Enabled = false;
                Assert.That(settings.ChartDefaults.LunarOccultations.Enabled, Is.False);
                planner.ChartVisibility.LunarOccultations.Enabled = true;
                Assert.That(settings.ChartDefaults.LunarOccultations.Enabled, Is.True);
                planner.ShowAllChartElementsCommand.Execute(null);
                Assert.That(planner.ChartVisibility.LunarOccultations.Enabled, Is.True);
                using var reopened = CreateSettings();
                Assert.That(reopened.ChartDefaults.LunarOccultations.Enabled, Is.False);
            } finally {
                settings.ChartDefaults.Value = original;
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void DeepSkySwitchAndClearancePersistIndependentlyOfOccultations() {
            using var settings = CreateSettings();
            var planner = new NightPlannerVM(settings);
            var original = settings.ChartDefaults.DeepSkyProximity.Enabled;
            var originalClearance = settings.DeepSkyClearanceArcminutes;
            try {
                settings.ChartDefaults.DeepSkyProximity.Enabled = true;
                Assert.That(planner.ChartVisibility.DeepSkyProximity.Enabled, Is.True);
                Assert.That(planner.LunarAlertsEnabled, Is.True);
                planner.ChartVisibility.DeepSkyProximity.Enabled = false;
                Assert.That(settings.ChartDefaults.DeepSkyProximity.Enabled, Is.False);
                planner.ChartVisibility.DeepSkyProximity.Enabled = true;
                settings.DeepSkyClearanceArcminutes = 0;
                Assert.That(settings.DeepSkyClearanceArcminutes, Is.EqualTo(1));
                settings.DeepSkyClearanceArcminutes = 350;
                Assert.That(settings.DeepSkyClearanceArcminutes, Is.EqualTo(300));
                using var reopened = CreateSettings();
                Assert.That(reopened.DeepSkyClearanceArcminutes, Is.EqualTo(300));
                Assert.That(reopened.ChartDefaults.DeepSkyProximity.Enabled, Is.True);
                Assert.That(reopened.ChartDefaults.LunarOccultations.Enabled, Is.False);
            } finally {
                settings.ChartDefaults.DeepSkyProximity.Enabled = original;
                settings.DeepSkyClearanceArcminutes = originalClearance;
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void FindNextLoadsTheNightAndPlacesTheScrubLineBeyondTheCachedWindow() {
            using var settings = CreateSettings();
            var planner = new NightPlannerVM(settings);
            var original = settings.ChartDefaults.LunarOccultations.Enabled;
            try {
                planner.SelectedDate = new DateTime(2026, 9, 13);
                planner.EnsureComputed();
                PumpUntil(() => planner.SelectedNight != null && !planner.Busy);
                Assert.That(planner.Nights.Max(row => row.MorningDay), Is.LessThan(OctoberEvent.Date));
                planner.Planets.Single(planet => planet.Planet == NOVAS.Body.Jupiter).Enabled = true;
                planner.ChartVisibility.LunarOccultations.Enabled = true;
                planner.FindOccultationCommand.Execute(null);
                PumpUntil(() => planner.ScrubMinutes.HasValue && planner.SelectedNight != null);

                Assert.That(planner.OccultationSearchNotice, Does.StartWith("Jupiter"));
                var scrubTime = planner.SelectedNight.Chart.TimeAtMinutes(planner.ScrubMinutes.Value);
                Assert.That(scrubTime, Is.InRange(OctoberEvent.AddHours(2), OctoberEvent.AddHours(3)));
            } finally {
                settings.ChartDefaults.LunarOccultations.Enabled = original;
            }
        }

        [Test, Explicit("Measures a complete search without assuming a wall-clock budget.")]
        public void MeasureNinetyDaySearchWithSeventeenEligibleObjects() {
            var planets = new[] { NOVAS.Body.Mercury, NOVAS.Body.Venus, NOVAS.Body.Mars, NOVAS.Body.Jupiter,
                NOVAS.Body.Saturn, NOVAS.Body.Uranus, NOVAS.Body.Neptune }
                .Select(body => new OverlayChoice(body.ToString(), 0, planet: body)).ToArray();
            var choices = planets.Concat(Enumerable.Range(0, 10).Select(index =>
                new OverlayChoice($"Star {index}", 0, target: new FramingTarget($"S{index}", $"Star {index}", index, 24, "1STAR"))))
                .ToArray();
            var site = new Site(50.08, 14.42);
            var first = new DateTimeOffset(2026, 11, 27, 20, 7, 0, TimeSpan.FromHours(1));
            var week = LunarOccultationSearch.FindNext(planets, site, first, first.AddDays(7), () => false, _ => true);
            TestContext.Progress.WriteLine($"Prague 7 days, all planets: {week?.Details ?? "none"}");
            var threeMonths = LunarOccultationSearch.FindNext(planets, site, first, first.AddDays(90), () => false, _ => true);
            TestContext.Progress.WriteLine($"Prague 90 days, all planets: {threeMonths?.Details ?? "none"}");
            var extended = planets.Concat(choices.Skip(planets.Length).Select(choice =>
                new OverlayChoice(choice.Name, 0, target: choice.Target with {
                    ObjectType = "BRTNB", Extent = new CatalogExtent(choice.Target.RightAscensionHours, 24, 9600)
                }))).ToArray();
            Measure(choices, null, "seven planets and ten stars");
            Measure(extended, 60, "seven planets and ten extended targets");

            void Measure(OverlayChoice[] selection, int? clearance, string label) {
                long before = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                var result = LunarOccultationSearch.FindNext(selection, site, first,
                    first.AddDays(NightPlannerVM.OccultationSearchDays), () => false, _ => false, clearance);
                double allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / (1024.0 * 1024);
                TestContext.Progress.WriteLine($"Full 90 days, {label}: {watch.Elapsed.TotalSeconds:F2} s, {allocated:F1} MiB total allocated.");
                Assert.That(result, Is.Null);
            }
        }

        private static PluginSettings CreateSettings() {
            var profiles = new Mock<IProfileService>();
            var profile = new Mock<IProfile>();
            var astro = new Mock<IAstrometrySettings>();
            astro.SetupGet(value => value.Latitude).Returns(35.15);
            astro.SetupGet(value => value.Longitude).Returns(-90.05);
            profile.SetupGet(value => value.AstrometrySettings).Returns(astro.Object);
            profile.SetupGet(value => value.PluginSettings).Returns(new NINA.Profile.PluginSettings());
            profiles.SetupGet(value => value.ActiveProfile).Returns(profile.Object);
            var settings = new PluginSettings(profiles.Object);
            settings.Initialize();
            return settings;
        }

        internal static CatalogExtent TestExtent(Site site, double offset = 1.2) {
            var closest = OctoberEvent.AddHours(2.75);
            var observer = new Observer(site.Lat, site.Lon, site.Elev);
            Equatorial MoonAt(DateTimeOffset instant) => Astronomy.Equator(Body.Moon, new AstroTime(instant.UtcDateTime),
                observer, EquatorEpoch.J2000, Aberration.Corrected);
            var moon = MoonAt(closest);
            var before = MoonAt(closest.AddMinutes(-5));
            var after = MoonAt(closest.AddMinutes(5));
            // Offset across the Moon's path so closest approach stays near the visible test instant.
            double cosineDeclination = Math.Cos(moon.dec * Math.PI / 180);
            double east = (after.ra - before.ra) * 15 * cosineDeclination;
            double north = after.dec - before.dec;
            double length = Math.Sqrt(east * east + north * north);
            return new CatalogExtent(moon.ra - offset * north / (length * 15 * cosineDeclination),
                moon.dec + offset * east / length, 3600);
        }

        private static void PumpUntil(Func<bool> done) {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var deadline = Environment.TickCount64 + 10000;
            while (!done() && Environment.TickCount64 < deadline) {
                var frame = new DispatcherFrame();
                dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
            }
            Assert.That(done(), Is.True, "planner operation timed out");
        }
    }
}
