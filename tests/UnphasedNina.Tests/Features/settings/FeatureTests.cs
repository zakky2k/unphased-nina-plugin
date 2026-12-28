// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NUnit.Framework;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;
using Moq;
using NINA.Profile.Interfaces;
using System.IO;
using System.Windows;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.settings {
    [NonParallelizable, Apartment(ApartmentState.STA)]
    public class FeatureTests {
        private static Mock<IProfileService> ProfilesWithAstrometry(double lat, double lon) {
            var profiles = new Mock<IProfileService>();
            var profile = new Mock<IProfile>();
            profile.SetupGet(p => p.PluginSettings).Returns(new NINA.Profile.PluginSettings());
            var astro = new Mock<IAstrometrySettings>();
            astro.SetupGet(a => a.Latitude).Returns(lat);
            astro.SetupGet(a => a.Longitude).Returns(lon);
            profile.SetupGet(p => p.AstrometrySettings).Returns(astro.Object);
            profiles.SetupGet(p => p.ActiveProfile).Returns(profile.Object);
            return profiles;
        }

        [Test]
        public void EffectiveSiteFallsBackToProfileAstrometry() {
            var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
            using var settings = new PluginSettings(profiles.Object);
            settings.Initialize();
            Assert.That(settings.EffectiveSite(), Is.EqualTo((50.0875, 14.4213)));
        }

        [Test]
        public void OverrideWinsOverProfileAndPartialOverrideIsIgnored() {
            var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
            using var settings = new PluginSettings(profiles.Object);
            settings.Initialize();
            settings.SiteLatOverride = "-33.8688";
            // Only latitude set: incomplete override must not half-apply.
            Assert.That(settings.EffectiveSite(), Is.EqualTo((50.0875, 14.4213)));
            settings.SiteLonOverride = "151.2093";
            Assert.That(settings.EffectiveSite(), Is.EqualTo((-33.8688, 151.2093)));
            // Garbage input falls back to the profile instead of breaking.
            settings.SiteLonOverride = "not a number";
            Assert.That(settings.EffectiveSite(), Is.EqualTo((50.0875, 14.4213)));
        }

        /// <summary>
        /// Round 7, item 1e: the site fields wrote straight into the stored override, so a
        /// half-typed pair sat in the settings while the chart quietly used the profile, and
        /// the boxes looked empty even when a site was in effect. They now edit drafts
        /// behind an Apply/Reset pair.
        /// </summary>
        [Test]
        public void ApplyPinsThePairAndResetFollowsTheProfileAgain() {
            var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
            using var settings = new PluginSettings(profiles.Object);
            settings.Initialize();

            // The boxes start by showing what is in effect rather than two blanks.
            Assert.Multiple(() => {
                Assert.That(settings.SiteLatDraft, Is.EqualTo("50.0875"));
                Assert.That(settings.SiteLonDraft, Is.EqualTo("14.4213"));
                Assert.That(settings.SiteReadout, Does.Contain("astrometry settings"));
            });

            settings.SiteLatDraft = "-33.8688";
            settings.SiteLonDraft = "151.2093";
            Assert.That(settings.ApplySiteCommand.CanExecute(null), Is.True, "a complete pair can be applied");
            settings.ApplySiteCommand.Execute(null);

            Assert.Multiple(() => {
                Assert.That(settings.EffectiveSite(), Is.EqualTo((-33.8688, 151.2093)), "the pinned pair is what the chart uses");
                Assert.That(settings.SiteOverrideActive, Is.True);
                Assert.That(settings.SiteNotice, Does.Contain("pinned"));
                Assert.That(settings.SiteReadout, Does.Contain("pinned here"));
            });

            settings.ResetSiteCommand.Execute(null);
            Assert.Multiple(() => {
                Assert.That(settings.SiteOverrideActive, Is.False, "the override is gone");
                Assert.That(settings.EffectiveSite(), Is.EqualTo((50.0875, 14.4213)), "the profile site is back in effect");
                Assert.That(settings.SiteLatDraft, Is.EqualTo("50.0875"), "and the boxes show it");
                Assert.That(settings.SiteNotice, Does.Contain("Following this profile's site"));
            });
        }

        [Test]
        public void AHalfFilledPairIsRefusedOutLoudInsteadOfHalfApplying() {
            var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
            using var settings = new PluginSettings(profiles.Object);
            settings.Initialize();

            // The boxes start full, so an unusable pair means an emptied box rather than a
            // box nobody noticed was blank.
            settings.SiteLatDraft = "-33.8688";
            settings.SiteLonDraft = string.Empty;

            Assert.Multiple(() => {
                Assert.That(settings.CanApplySite(), Is.False, "one coordinate is not a site");
                Assert.That(settings.ApplySiteCommand.CanExecute(null), Is.False, "so the button is disabled, not silently reverting");
                Assert.That(settings.SiteNotice, Does.Contain("both"), "and the page says why");
                Assert.That(settings.EffectiveSite(), Is.EqualTo((50.0875, 14.4213)), "nothing was stored");
                Assert.That(settings.SiteLatOverride, Is.Empty);
            });
        }

        [Test]
        public void ApplyClampsToWhatASphereHoldsAndSaysSo() {
            var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
            using var settings = new PluginSettings(profiles.Object);
            settings.Initialize();

            settings.SiteLatDraft = "95";
            settings.SiteLonDraft = "-200";
            settings.ApplySite();

            Assert.Multiple(() => {
                Assert.That(settings.EffectiveSite(), Is.EqualTo((90.0, -180.0)));
                Assert.That(settings.SiteNotice, Does.Contain("+/-90"), "the clamp is not silent");
                Assert.That(settings.SiteLatDraft, Is.EqualTo("90"), "the boxes show what was stored");
            });

            settings.ResetSite();
        }

        [Test]
        public void TheSwatchToolTipSaysWhatTheChartActuallyPaints() {
            var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
            using var settings = new PluginSettings(profiles.Object);
            settings.Initialize();
            settings.ResetColors();

            Assert.That(settings.SunColorNote, Does.Contain("follows the palette"));

            settings.SunColor = "#FFD700";
            Assert.Multiple(() => {
                Assert.That(settings.SunColorNote, Does.Contain("pinned to #FFD700"));
                Assert.That(settings.SunColorNote, Does.Contain("#FFD700"));
                Assert.That(settings.MoonColorNote, Does.Contain("follows the palette"), "only the role that changed speaks up");
            });

            settings.ResetColors();
        }

        [Test]
        public void NoProfileSiteAndNoOverrideYieldsNull() {
            var profiles = new Mock<IProfileService>();
            var profile = new Mock<IProfile>();
            profile.SetupGet(p => p.PluginSettings).Returns(new NINA.Profile.PluginSettings());
            profile.SetupGet(p => p.AstrometrySettings).Returns((IAstrometrySettings)null);
            profiles.SetupGet(p => p.ActiveProfile).Returns(profile.Object);
            using var settings = new PluginSettings(profiles.Object);
            settings.Initialize();
            Assert.That(settings.EffectiveSite(), Is.Null);
        }

        [Test]
        public void SettingsCanStartBeforeAProfileIsActive() {
            var profiles = new Mock<IProfileService>();
            using var settings = new PluginSettings(profiles.Object);
            settings.Initialize();
            settings.SiteLatDraft = "52";
            settings.SiteLonDraft = "16";
            Assert.Multiple(() => {
                Assert.That(settings.EffectiveSite(), Is.Null);
                Assert.That(settings.ApplySiteCommand.CanExecute(null), Is.False);
                Assert.That(settings.ResetSiteCommand.CanExecute(null), Is.False);
            });
            settings.ApplySite();
            settings.ResetSite();
            Assert.That(settings.SiteNotice, Is.Empty);

            var active = ProfilesWithAstrometry(50, 14).Object.ActiveProfile;
            var identifier = Guid.Parse(new Plugin().Identifier);
            active.PluginSettings.SetValue(identifier, nameof(PluginSettings.SiteLatOverride), "51");
            active.PluginSettings.SetValue(identifier, nameof(PluginSettings.SiteLonOverride), "15");
            profiles.SetupGet(p => p.ActiveProfile).Returns(active);
            profiles.Raise(p => p.ProfileChanged += null, EventArgs.Empty);
            Assert.Multiple(() => {
                Assert.That(settings.EffectiveSite(), Is.EqualTo((51d, 15d)));
                Assert.That(settings.SiteLatDraft, Is.EqualTo("51"));
                Assert.That(settings.SiteLonDraft, Is.EqualTo("15"));
                Assert.That(settings.ApplySiteCommand.CanExecute(null), Is.True);
                Assert.That(settings.ResetSiteCommand.CanExecute(null), Is.True);
            });
        }

        [Test]
        public void FailedSharedInitializationDetachesAndCanBeRetried() {
            PluginSettings.Shared?.Dispose();
            var profiles = new Mock<IProfileService>();
            profiles.SetupGet(p => p.ActiveProfile).Throws(new InvalidOperationException("Profile unavailable"));
            Assert.Throws<InvalidOperationException>(() => PluginSettings.For(profiles.Object));
            Assert.That(PluginSettings.Shared, Is.Null);
            profiles.VerifyRemove(p => p.ProfileChanged -= It.IsAny<EventHandler>(), Times.Once);
            profiles.VerifyRemove(p => p.HorizonChanged -= It.IsAny<EventHandler>(), Times.Once);

            profiles.SetupGet(p => p.ActiveProfile).Returns((IProfile)null);
            using var settings = PluginSettings.For(profiles.Object);
            Assert.That(PluginSettings.For(profiles.Object), Is.SameAs(settings));
        }

        [TestCase("{")]
        [TestCase("null")]
        [TestCase("[]")]
        [TestCase("5")]
        public void InvalidGlobalSettingsLeaveTheFileInPlace(string contents) {
            WithSettingsFile(contents, path => {
                using var settings = new PluginSettings(ProfilesWithAstrometry(50, 14).Object);
                settings.Initialize();
                Assert.Multiple(() => {
                    Assert.That(settings.SunColor, Is.Empty);
                    Assert.That(settings.ChartDefaults.Value, Is.EqualTo(ChartElements.Default));
                    Assert.That(File.ReadAllText(path), Is.EqualTo(contents));
                });
            });
        }

        [Test]
        public void LockedGlobalSettingsCanBeReadAndSavedAfterTheLockClears() {
            const string contents = "{\"sunColor\":\"#112233\"}";
            WithSettingsFile(contents, path => {
                using var settings = new PluginSettings(ProfilesWithAstrometry(50, 14).Object);
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
                    settings.Initialize();
                    Assert.That(settings.SunColor, Is.Empty);
                    settings.SunColor = "#445566";
                    Assert.That(settings.SunColor, Is.EqualTo("#445566"));
                    Assert.That(Directory.GetFiles(Path.GetDirectoryName(path), "settings.json.*.tmp"), Is.Empty);
                }
                Assert.That(File.ReadAllText(path), Is.EqualTo(contents));
                settings.SunColor = "#778899";
                using var reopened = new PluginSettings(ProfilesWithAstrometry(50, 14).Object);
                reopened.Initialize();
                Assert.That(reopened.SunColor, Is.EqualTo("#778899"));
            });
        }

        private static void WithSettingsFile(string contents, Action<string> test) {
            var path = Path.Combine(TestEnvironment.Root, "PluginSettings", new Plugin().Identifier, "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var previous = File.Exists(path) ? File.ReadAllBytes(path) : null;
            try {
                File.WriteAllText(path, contents);
                test(path);
            } finally {
                if (previous == null) File.Delete(path);
                else File.WriteAllBytes(path, previous);
            }
        }

        [Test]
        public void ProfileSwitchRaisesOverridePropertyNotifications() {
            var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
            using var settings = new PluginSettings(profiles.Object);
            settings.Initialize();
            var notifications = new List<string>();
            settings.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
            profiles.Raise(p => p.ProfileChanged += null, EventArgs.Empty);
            Assert.That(notifications, Does.Contain(nameof(PluginSettings.SiteLatOverride)));
            Assert.That(notifications, Does.Contain(nameof(PluginSettings.SiteLonOverride)));
            // After dispose the handler is detached: no more notifications.
            settings.Dispose();
            notifications.Clear();
            profiles.Raise(p => p.ProfileChanged += null, EventArgs.Empty);
            Assert.That(notifications, Is.Empty);
        }

        /// <summary>
        /// Round 8, T5: the night switch became a three-way palette, and the palette stopped
        /// being saved at all - a scheme you picked at 2am should not be waiting for you the
        /// next afternoon with the room light on. A file left behind by an older build still
        /// has to reach the night palette once, and then lose the key, because a flag left in
        /// the file would put night mode back on at every launch.
        /// </summary>
        [Test]
        public void TheSchemeIsNotRememberedButAnOldNightFlagArrivesOnceAndThenGoes() {
            var path = System.IO.Path.Combine(
                NINA.Core.Utility.CoreUtil.APPLICATIONTEMPPATH, "PluginSettings",
                new Plugin().Identifier, "settings.json");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            try {
                // Written by hand, because the current build no longer writes that key.
                System.IO.File.WriteAllText(path,
                    "{\"darkMode\": true, \"sunColor\": \"FFD700\", \"moonColor\": \"\", \"horizonColor\": \"\"}");
                var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
                using (var migrated = new PluginSettings(profiles.Object)) {
                    migrated.Initialize();
                    Assert.Multiple(() => {
                        Assert.That(migrated.Scheme, Is.EqualTo(ChartScheme.Night),
                            "a file that only knew one night flag arrives as the night palette");
                        Assert.That(migrated.SunColor, Is.EqualTo("#FFD700"),
                            "and reading the old key does not lose what the file also held");
                    });
                    migrated.Scheme = ChartScheme.Enhanced;
                }
                using (var fresh = new PluginSettings(profiles.Object)) {
                    fresh.Initialize();
                    Assert.Multiple(() => {
                        Assert.That(fresh.Scheme, Is.EqualTo(ChartScheme.Default),
                            "the palette is not carried between runs: each one starts on the theme");
                        Assert.That(System.IO.File.ReadAllText(path), Does.Not.Contain("darkMode"),
                            "the old key leaves the file, or it would set night mode again next launch");
                        Assert.That(fresh.SunColor, Is.EqualTo("#FFD700"),
                            "while the colours still persist as they always did");
                    });
                }
            } finally {
                // This file is shared with the colour tests below, so leave nothing behind.
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            }
        }

        [Test]
        public void LegacySavedExperimentalOccultationsStartDisabled() {
            int oldFlags = (int)(ChartElements.Default | ChartElements.LunarOccultations);
            WithSettingsFile($$"""{"chartDefaults":{{oldFlags}}}""", _ => {
                using var settings = new PluginSettings(ProfilesWithAstrometry(50, 14).Object);
                settings.Initialize();
                var planner = new NightPlannerVM(settings);
                Assert.That(settings.ChartDefaults.LunarOccultations.Enabled, Is.False);
                Assert.That(planner.ChartVisibility.LunarOccultations.Enabled, Is.False);
            });
        }

        /// <summary>
        /// Load saved expansion states and persist only the user's choices.
        /// </summary>
        [Test]
        public void CollapsedGroupsArriveFromTheFileAndOnlyChoicesAreStored() {
            WithSettingsFile("""{"groupsExpanded":{"DATE":false,"ZOOM":true}}""", path => {
                using var settings = new PluginSettings(ProfilesWithAstrometry(50, 14).Object);
                settings.Initialize();
                Assert.Multiple(() => {
                    Assert.That(settings.Groups["DATE"], Is.False, "a group closed last run opens closed");
                    Assert.That(settings.Groups["ZOOM"], Is.True, "a group open last run opens again");
                    Assert.That(settings.Groups["CONSOLE"], Is.False, "an untouched group starts collapsed");
                });
                settings.Groups["DATE"] = true;
                var saved = File.ReadAllText(path);
                Assert.That(saved, Does.Contain("\"DATE\":true"), "a toggle writes through at once");
                Assert.That(saved, Does.Not.Contain("\"CONSOLE\""), "untouched groups never reach the file");
            });
        }

        [Test]
        public void StartupIntroductionCanBeDismissedAndReenabledAcrossRuns() {
            WithSettingsFile("""{"groupsExpanded":{"DATE":true}}""", path => {
                var profiles = ProfilesWithAstrometry(50, 14).Object;
                using (var first = new PluginSettings(profiles)) {
                    first.Initialize();
                    Assert.That(first.ShowStartupMessages, Is.True);
                    first.DismissStartupMessageCommand.Execute(null);
                    Assert.That(first.ShowStartupMessages, Is.False);
                }
                using (var reopened = new PluginSettings(profiles)) {
                    reopened.Initialize();
                    Assert.That(reopened.ShowStartupMessages, Is.False);
                    Assert.That(reopened.Groups.DATE, Is.True);
                    reopened.ShowStartupMessages = true;
                }
                using var enabledAgain = new PluginSettings(profiles);
                enabledAgain.Initialize();
                Assert.That(enabledAgain.ShowStartupMessages, Is.True);
            });
        }

        [Test]
        public void AllGroupsStartCollapsedWithoutCreatingSavedChoices() {
            int saves = 0;
            var state = new GroupExpansionState(() => saves++);
            Assert.That(new[] { state.DATE, state.ZOOM, state.TIME, state.PALETTE, state.COLOURS,
                state.CONSOLE, state.OVERLAYS, state.CHART, state.ATLAS_OPTIONS }, Is.All.False);
            Assert.That(state.Snapshot(), Is.Empty);
            state["DATE"] = true;
            Assert.That(state["DATE"], Is.True);
            Assert.That(saves, Is.EqualTo(1), "a change reaches the settings file");
            state["DATE"] = true;
            Assert.That(saves, Is.EqualTo(1), "writing the same value again does not rewrite the file");
            Assert.That(state.Snapshot().Keys, Is.EquivalentTo(new[] { "DATE" }));
        }

        [Test]
        public void SavedChartDefaultsAreIndependentOfTheLiveChartAndPersistAcrossRestarts() {
            var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
            using var settings = new PluginSettings(profiles.Object);
            settings.Initialize();
            var original = settings.ChartDefaults.Value;
            try {
                settings.ChartDefaults.Value = ChartElements.Default;
                var planner = new NightPlannerVM(settings);
                settings.ChartDefaults.Groups.Single(group => group.Name == "Sun").Glyph.Enabled = false;
                settings.ChartDefaults.CustomHorizon.Enabled = true;
                var preset = (ChartElements.Default & ~ChartElements.SunGlyph) | ChartElements.CustomHorizon;

                Assert.That(planner.VisibleChartElements, Is.EqualTo(ChartElements.Default));
                planner.ShowAllChartElementsCommand.Execute(null);
                Assert.That(planner.VisibleChartElements, Is.EqualTo(ChartElements.All & ~ChartElements.LunarOccultations));
                Assert.That(planner.ShowCustomHorizon, Is.True);
                planner.HideAllChartElementsCommand.Execute(null);
                Assert.That(planner.ChartElementOptions.All(option => !option.Enabled), Is.True);
                Assert.That(planner.ShowCustomHorizon, Is.False);
                Assert.That(settings.ChartDefaults.Value, Is.EqualTo(preset));
                planner.ShowDefaultChartElementsCommand.Execute(null);
                Assert.That(planner.VisibleChartElements, Is.EqualTo(preset));
                Assert.That(planner.ShowCustomHorizon, Is.True);

                using var reopened = new PluginSettings(profiles.Object);
                reopened.Initialize();
                Assert.That(reopened.ChartDefaults.Value, Is.EqualTo(preset));
                var newPlanner = new NightPlannerVM(reopened);
                Assert.That(newPlanner.VisibleChartElements, Is.EqualTo(preset));
                Assert.That(newPlanner.ShowCustomHorizon, Is.True);
            } finally {
                settings.ChartDefaults.Value = original;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AtlasResetRestoresTheRecordedDefaultsAndNothingElseMovesThem(bool upgradeFromOptIn) {
            var profiles = ProfilesWithAstrometry(50, 14).Object;
            WithSettingsFile(upgradeFromOptIn ? """{"atlasGpuPhoto":false,"atlasGpuRelief":false}""" : "{}", _ => {
                using (var settings = new PluginSettings(profiles)) {
                    settings.Initialize();
                    Assert.Multiple(() => {
                        Assert.That(settings.AtlasDefaultOverlayDetail, Is.EqualTo(.2),
                            "the defaults start at the numbers a fresh install opens on");
                        Assert.That(settings.AtlasDefaultShadowIntensity, Is.EqualTo(.7));
                        Assert.That(settings.AtlasDefaultPhotoContrast, Is.EqualTo(1));
                        Assert.That(settings.AtlasDefaultGrid, Is.False);
                        Assert.That(settings.AtlasDefaultNightInvert, Is.True);
                        Assert.That(settings.AtlasDefaultLandings, Is.True);
                        Assert.That(settings.AtlasLabelSize, Is.Zero);
                        Assert.That(settings.AtlasHighContrastLabels, Is.False);
                        Assert.That(settings.AtlasGpuPhoto, Is.True);
                        Assert.That(settings.AtlasGpuRelief, Is.True);
                    });
                    // Working in the Atlas moves the working values and leaves the defaults alone.
                    settings.AtlasOverlayDetail = .8;
                    settings.AtlasGrid = true;
                    settings.AtlasLabelSize = PluginSettings.MaxAtlasLabelSize + 2;
                    Assert.That(settings.AtlasLabelSize, Is.EqualTo(PluginSettings.MaxAtlasLabelSize),
                        "a size past the last stop lands on the last stop instead of being kept as it stands");
                    settings.AtlasLabelSize = 4;
                    settings.AtlasHighContrastLabels = true;
                    settings.AtlasColourPassthrough = .8;
                    settings.AtlasLuminosityPassthrough = .65;
                    settings.AtlasDetailPassthrough = .9;
                    // Choosing your own landing point is a separate act on the Options page.
                    settings.AtlasDefaultOverlayDetail = .4;
                    settings.AtlasDefaultFullShadowResolution = true;
                    settings.AtlasGpuPhoto = false;
                }
                using (var reopened = new PluginSettings(profiles)) {
                    reopened.Initialize();
                    Assert.Multiple(() => {
                        Assert.That(reopened.AtlasOverlayDetail, Is.EqualTo(.8),
                            "the panel reopens the way it was left, not at the shipped numbers");
                        Assert.That(reopened.AtlasGrid, Is.True);
                        Assert.That(reopened.AtlasDefaultOverlayDetail, Is.EqualTo(.4));
                        Assert.That(reopened.AtlasDefaultFullShadowResolution, Is.True);
                        Assert.That(reopened.AtlasLabelSize, Is.EqualTo(4));
                        Assert.That(reopened.AtlasHighContrastLabels, Is.True);
                        Assert.That(reopened.AtlasColourPassthrough, Is.EqualTo(.8));
                        Assert.That(reopened.AtlasLuminosityPassthrough, Is.EqualTo(.65));
                        Assert.That(reopened.AtlasDetailPassthrough, Is.EqualTo(.9));
                        Assert.That(reopened.AtlasGpuPhoto, Is.False);
                        Assert.That(reopened.AtlasGpuRelief, Is.True);
                    });
                    reopened.ResetAtlasDefaults(resetBehaviour: true);
                    Assert.Multiple(() => {
                        Assert.That(reopened.AtlasOverlayDetail, Is.EqualTo(.4));
                        Assert.That(reopened.AtlasGrid, Is.False);
                        Assert.That(reopened.AtlasFullShadowResolution, Is.True);
                        Assert.That(reopened.AtlasNightInvert, Is.True);
                        Assert.That(reopened.AtlasLandings, Is.True);
                        Assert.That(reopened.AtlasLabelSize, Is.Zero);
                        Assert.That(reopened.AtlasHighContrastLabels, Is.False);
                        Assert.That(reopened.AtlasColourPassthrough, Is.EqualTo(1));
                        Assert.That(reopened.AtlasLuminosityPassthrough, Is.EqualTo(.35));
                        Assert.That(reopened.AtlasDetailPassthrough, Is.EqualTo(.45));
                        Assert.That(reopened.AtlasGpuPhoto, Is.False);
                    });
                }
                using var nextRun = new PluginSettings(profiles);
                nextRun.Initialize();
                Assert.That(nextRun.AtlasOverlayDetail, Is.EqualTo(.4),
                    "what the reset put back is what the next run opens on");
            });
        }

        [Test]
        public void GpuSessionRetirementPreservesIndependentAtlasOptions() {
            var profiles = ProfilesWithAstrometry(50, 14).Object;
            WithSettingsFile("{}", _ => {
                using (var settings = new PluginSettings(profiles)) {
                    settings.Initialize();
                    Assert.That(settings.AtlasGpuPhoto, Is.True);
                    Assert.That(settings.AtlasGpuRelief, Is.True);
                    // An unsupported viewport takes the fallback without changing either preference.
                    Assert.That(LunarGpuRelief.TryRender(default, default, 4097, 1, CancellationToken.None), Is.Null);
                    Assert.That(LunarGpuPhoto.TryRender(default, default, 4097, 1,
                        null, null, null, null, null, null, 1, false, false, CancellationToken.None,
                        null, 0, null, null), Is.Null);
                    LunarGpuPhoto.Clear();
                    LunarGpuRelief.Clear();
                    Assert.That(settings.AtlasGpuPhoto, Is.True);
                    Assert.That(settings.AtlasGpuRelief, Is.True);
                    settings.AtlasGpuPhoto = false;
                }
                using (var reopened = new PluginSettings(profiles)) {
                    reopened.Initialize();
                    Assert.That(reopened.AtlasGpuPhoto, Is.False);
                    Assert.That(reopened.AtlasGpuRelief, Is.True);
                    reopened.AtlasGpuPhoto = true;
                    reopened.AtlasGpuRelief = false;
                }
                using var restored = new PluginSettings(profiles);
                restored.Initialize();
                Assert.That(restored.AtlasGpuPhoto, Is.True);
                Assert.That(restored.AtlasGpuRelief, Is.False);
            });
        }

        [Test]
        public void AtlasFillColoursAndSingleLastPickPersist() {
            var profiles = ProfilesWithAstrometry(50, 14).Object;
            WithSettingsFile("""{"atlasOverlayColor":"#3A3621","atlasGridColor":"#30005C"}""", _ => {
                using (var settings = new PluginSettings(profiles)) {
                    settings.Initialize();
                    Assert.That(settings.AtlasOverlayColor, Is.Empty, "Ignore pre-reset Atlas preferences");
                    Assert.That(settings.AtlasGridColor, Is.Empty);
                    Assert.That(settings.AtlasColoursReadout, Is.Empty);
                    Assert.That(settings.AtlasSurfaceColorBrush, Is.EqualTo(PlannerPalette.AtlasSurfaceDefault(false)));
                    settings.Scheme = ChartScheme.Night;
                    Assert.That(settings.AtlasMareColorBrush, Is.EqualTo(PlannerPalette.AtlasMareDefault(true)));
                    settings.AtlasGridColor = "#345600";
                    settings.AtlasSurfaceColor = "#123456";
                    settings.AtlasMareColor = "#345678";
                    Assert.That(settings.AtlasColoursReadout, Is.EqualTo("#345678"));
                    settings.AtlasOverlayColor = "#3A3621";
                    Assert.That(settings.AtlasColoursReadout, Is.EqualTo("#3A3621"), "confirming an existing colour still changes the readout");
                }
                using var reloaded = new PluginSettings(profiles);
                reloaded.Initialize();
                Assert.Multiple(() => {
                    Assert.That(reloaded.AtlasSurfaceColor, Is.EqualTo("#123456"));
                    Assert.That(reloaded.AtlasMareColor, Is.EqualTo("#345678"));
                    Assert.That(reloaded.AtlasGridColor, Is.EqualTo("#345600"));
                    Assert.That(reloaded.AtlasColoursReadout, Is.EqualTo("#3A3621"));
                });
                reloaded.AtlasGrid = true;
                reloaded.AtlasNightInvert = false;
                reloaded.ResetAtlasColoursCommand.Execute(null);
                Assert.Multiple(() => {
                    Assert.That(reloaded.AtlasGrid, Is.True);
                    Assert.That(reloaded.AtlasNightInvert, Is.False);
                    Assert.That(reloaded.AtlasColoursReadout, Is.Empty);
                    Assert.That(reloaded.AtlasOverlayColorBrush, Is.EqualTo(PlannerPalette.AtlasOverlayDefault));
                    Assert.That(reloaded.AtlasGridColorBrush, Is.EqualTo(PlannerPalette.AtlasGridDefault));
                    Assert.That(reloaded.AtlasSurfaceColor, Is.Empty);
                    Assert.That(reloaded.AtlasMareColor, Is.Empty);
                });
            });
        }

        [Test]
        public void PickedChartColoursPersistAndResetToTheScheme() {
            // Same caveat as the palette test above: these settings live in the real
            // plugin options file, so the test leaves every role unpicked again.
            var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
            using (var settings = new PluginSettings(profiles.Object)) {
                settings.Initialize();
                settings.SunColor = "FFD700";
                Assert.Multiple(() => {
                    Assert.That(settings.SunColor, Is.EqualTo("#FFD700"), "a typed value gains its # and keeps it");
                    Assert.That(((System.Windows.Media.SolidColorBrush)settings.SunColorBrush).Color,
                        Is.EqualTo(System.Windows.Media.Color.FromRgb(0xFF, 0xD7, 0x00)));
                });
            }
            using (var restored = new PluginSettings(profiles.Object)) {
                restored.Initialize();
                Assert.Multiple(() => {
                    Assert.That(restored.SunColor, Is.EqualTo("#FFD700"), "the pick survives a restart");
                    Assert.That(restored.MoonColor, Is.Empty, "and only the role that was picked changes");
                });
                restored.ResetColors();
                Assert.That(restored.SunColor, Is.Empty);
            }
            using var clean = new PluginSettings(profiles.Object);
            clean.Initialize();
            Assert.Multiple(() => {
                Assert.That(clean.SunColor, Is.Empty, "the reset is persisted too");
                // An unpicked swatch is not blank: it shows what the chart paints.
                Assert.That(clean.SunColorBrush, Is.Not.Null);
                Assert.That(clean.HorizonColorBrush, Is.Not.Null);
            });
        }

        /// <summary>
        /// N.I.N.A. composes a plugin's manifest and its parts in two separate MEF
        /// containers, so a [Shared] exported settings part exists twice - one behind the
        /// options page, one behind the panel - and a colour picked there never reaches the
        /// chart here. The plugin therefore asks for one object by hand.
        /// </summary>
        [Test]
        public void TheOptionsPageAndThePanelShareOneSettingsObject() {
            var profiles = ProfilesWithAstrometry(50.0875, 14.4213);
            var pickedOnTheOptionsPage = PluginSettings.For(profiles.Object);
            var readByThePanel = PluginSettings.For(profiles.Object);

            Assert.That(readByThePanel, Is.SameAs(pickedOnTheOptionsPage));

            pickedOnTheOptionsPage.SunColor = "#FFD700";
            Assert.That(readByThePanel.SunColor, Is.EqualTo("#FFD700"),
                "the object the chart reads is the object the options page wrote");

            pickedOnTheOptionsPage.Dispose();
            Assert.That(PluginSettings.Shared, Is.Null, "a stopped object is not handed out again");
            try {
                var rebuilt = PluginSettings.For(profiles.Object);
                Assert.That(rebuilt, Is.Not.SameAs(pickedOnTheOptionsPage));
                Assert.That(rebuilt.SunColor, Is.EqualTo("#FFD700"), "the rebuild reads the file back");
                rebuilt.ResetColors();
            } finally {
                PluginSettings.Shared?.Dispose();
            }
        }

        [Test]
        public void OptionsLookupUsesTheManifestName() {
            var manifest = new Plugin();
            var resources = new Zakfo.Unphased.Features.settings.Resources();
            Assert.That(resources.Contains("OptionsTemplate"), Is.False);
            Assert.That(resources.Contains(manifest.Name + "_Options"), Is.True);
        }
    }
}
