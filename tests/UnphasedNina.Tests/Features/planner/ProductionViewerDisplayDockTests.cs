// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Moq;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner;

public partial class PlannerPanelWiringTests {
    [Test]
    public void SharedViewerDisplaySettingsReachProductionFrameOptions() {
        var profiles = ProfilesWithNoSite();
        using var settings = new PluginSettings(profiles, Path.Combine(TestEnvironment.Root, "display-routing.json"));
        settings.Initialize();
        settings.SiteLatOverride = "50.0755";
        settings.SiteLonOverride = "14.4378";
        var dock = new PlannerDockableVM(profiles, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object,
            null, settings);
        var atlas = Only<LunarAtlasView>(Panel(dock));
        string previousCache = LunarAtlasAssets.FolderPath;
        var moon = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_PERF_CACHE");
        var mars = Environment.GetEnvironmentVariable("UNPHASED_MARS_DOCK_FIXTURE");
        if (moon != null) LunarAtlasAssets.FolderPath = moon;
        atlas.MarsFolder = mars ?? Path.Combine(TestEnvironment.Root, "display-routing-bundled");
        var snapshots = new Dictionary<string, (LunarAtlasView.DockDisplay Display, MarsRenderer.Options Options)>();
        ViewerRenderOutcome? accepted = null;
        atlas.FrameSettingsResolved = (request, display, options) => snapshots.Add(request.Id, (display, options));
        atlas.FramePublication = (outcome, present) => {
            if (present && !outcome.Request.Preview) accepted = outcome;
        };
        var instant = new DateTimeOffset(2026, 1, 28, 8, 0, 0, TimeSpan.Zero);
        try {
            void Settle(string body, string mode) {
                accepted = null;
                var target = instant;
                dock.AtlasInstant = target;
                instant = instant.AddSeconds(10);
                WaitForAtlas(() => accepted is { } result && result.Request.Body == body &&
                    result.Request.Instant == target && result.Request.Mode == mode, atlas);
            }

            dock.ShowAtlasCommand.Execute(null);
            WaitForAtlas(() => dock.AtlasConsoleRa.Length > 0, atlas);
            SelectDisplayMode(atlas, "Atlas");
            settings.AtlasGrid = true;
            settings.AtlasLabelSize = 4;
            settings.AtlasGpuPhoto = true;
            settings.AtlasGpuRelief = false;
            dock.AtlasFullShadowResolution = true;
            Settle("lunar", "atlas");
            var vector = snapshots[accepted!.Value.Request.Id];
            Assert.Multiple(() => {
                Assert.That(vector.Display.Flag("Grid"), Is.True);
                Assert.That(vector.Display.Number("LabelSize"), Is.EqualTo(4));
                Assert.That(vector.Display.GpuPhoto, Is.True);
                Assert.That(vector.Display.GpuRelief, Is.False);
                Assert.That(accepted.Value.Request.UseGpu, Is.True);
                Assert.That(accepted.Value.Request.FullResolutionShadows, Is.True);
                Assert.That(vector.Options, Is.Null);
            });

            settings.AtlasGpuPhoto = false;
            if (moon != null) {
                SelectDisplayMode(atlas, "Photo");
                atlas.ImageContrast.Value = 1.25;
                atlas.ImageBrightness.Value = .25;
                Settle("lunar", "photo");
                var published = snapshots[accepted!.Value.Request.Id].Display;
                Assert.That(accepted.Value.Request.CacheId, Is.EqualTo(Path.GetFileName(Path.TrimEndingDirectorySeparator(moon))));
                Assert.That(published.Number("Contrast"), Is.EqualTo(1.25));
                Assert.That(published.MoonGrade?.Exposure, Is.EqualTo(Math.Pow(2, .25)).Within(.0001));
                SelectDisplayMode(atlas, "Globe photo");
                Settle("lunar", "globe");
                Assert.That(snapshots[accepted!.Value.Request.Id].Display.State.GlobePhoto, Is.True);
            }
            atlas.SwitchBody(true);
            SelectOption(atlas.DisplayMode, "Globe view");
            Settle("mars", "globe");
            var globe = snapshots[accepted!.Value.Request.Id];
            Assert.That(accepted.Value.Request.CacheId,
                Is.EqualTo(mars == null ? "bundled" : Path.GetFileName(Path.TrimEndingDirectorySeparator(mars))));
            Assert.That(globe.Options.Full, Is.EqualTo(mars != null));
            Assert.That(dock.AtlasFullShadowResolution, Is.True);
            Assert.That(atlas.FullShadowControl.IsEnabled, Is.EqualTo(mars != null));
            Assert.That(accepted.Value.Request.UseGpu, Is.False);
            atlas.ShadowLevel.Value = 0;
            Settle("mars", "globe");
            Assert.That(snapshots[accepted!.Value.Request.Id].Options.Full, Is.False);
            Assert.That(atlas.FullShadowControl.IsEnabled, Is.False);
            Assert.That(dock.AtlasFullShadowResolution, Is.True);

            SelectMarsPhoto(atlas);
            atlas.ImageContrast.Value = 1.35;
            atlas.ImageBrightness.Value = .2;
            atlas.ShadowLevel.Value = .55;
            Settle("mars", "photo");
            var marsFrame = snapshots[accepted!.Value.Request.Id];
            Assert.Multiple(() => {
                Assert.That(marsFrame.Options.Shadow, Is.EqualTo(.55).Within(.0001));
                Assert.That(marsFrame.Options.Grade.Contrast, Is.EqualTo(1.35).Within(.0001));
                Assert.That(marsFrame.Options.Grade.Exposure, Is.EqualTo(Math.Pow(2, .2)).Within(.0001));
                Assert.That(marsFrame.Options.Full, Is.EqualTo(mars != null));
                Assert.That(accepted.Value.Request.FullResolutionShadows, Is.EqualTo(marsFrame.Options.Full));
            });
            atlas.SwitchBody(false);
            Assert.That(atlas.ImageContrast.Value, Is.EqualTo(moon == null ? 1 : 1.25));
            atlas.SwitchBody(true);
            Assert.That(atlas.ImageContrast.Value, Is.EqualTo(1.35).Within(.0001));
            Assert.That(atlas.ShadowLevel.Value, Is.EqualTo(.55).Within(.0001));
        } finally {
            atlas.FrameSettingsResolved = null;
            atlas.FramePublication = null;
            dock.ShowPlannerCommand.Execute(null);
            LunarAtlasAssets.FolderPath = previousCache;
        }
    }

    [Test]
    public void SharedViewerSettingsPreserveLegacyPreferencesAndResetDefaults() {
        var profiles = ProfilesWithNoSite();
        string path = Path.Combine(TestEnvironment.Root, "display-legacy.json");
        File.WriteAllText(path, """
            {"atlasSettingsVersion":2,"atlasGrid":false,"atlasLabelSize":2,"atlasPhotoContrast":1.2,"atlasShadowIntensity":0.6,
             "atlasDefaultGrid":true,"atlasDefaultPhotoContrast":1.3,"atlasDefaultShadowIntensity":0.4,
             "atlasDefaultFullShadowResolution":true}
            """);
        using (var settings = new PluginSettings(profiles, path)) {
            settings.Initialize();
            settings.SiteLatOverride = "50.0755";
            settings.SiteLonOverride = "14.4378";
            var dock = new PlannerDockableVM(profiles, new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object,
                null, settings);
            var atlas = Only<LunarAtlasView>(Panel(dock));
            dock.ShowAtlasCommand.Execute(null);
            WaitForAtlas(() => dock.AtlasConsoleRa.Length > 0, atlas);
            Assert.That(atlas.ImageContrast.Value, Is.EqualTo(1.2));
            Assert.That(settings.AtlasLabelSize, Is.EqualTo(4));
            atlas.ImageContrast.Value = 1.4;
            Assert.That(settings.AtlasPhotoContrast, Is.EqualTo(1.4).Within(.0001));
            atlas.ResetAtlasOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(atlas.ImageContrast.Value, Is.EqualTo(1.3).Within(.0001));
            Assert.That(settings.AtlasGrid, Is.True);
            Assert.That(dock.AtlasFullShadowResolution, Is.True);
            dock.ShowPlannerCommand.Execute(null);
        }
        using var reopened = new PluginSettings(profiles, path);
        reopened.Initialize();
        Assert.Multiple(() => {
            Assert.That(reopened.AtlasGrid, Is.True);
            Assert.That(reopened.AtlasLabelSize, Is.Zero);
            Assert.That(reopened.AtlasFullShadowResolution, Is.True);
            Assert.That(reopened.AtlasPhotoContrast, Is.EqualTo(1.3).Within(.0001));
            Assert.That(reopened.AtlasShadowIntensity, Is.EqualTo(.4).Within(.0001));
        });
    }
}
