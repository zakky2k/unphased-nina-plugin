// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Moq;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner;

public partial class PlannerPanelWiringTests {
    [Test]
    public void SharedViewerDisplaySettingsMapOfflineDockControls() {
        var profiles = ProfilesWithNoSite();
        using var settings = new PluginSettings(profiles, Path.Combine(TestEnvironment.Root, "display-proof.json"));
        settings.Initialize();
        var dock = new PlannerDockableVM(profiles,
            new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
        settings.SiteLatOverride = "50.0755";
        settings.SiteLonOverride = "14.4378";
        var atlas = Only<LunarAtlasView>(Panel(dock));
        atlas.MarsFolder = Path.Combine(TestEnvironment.Root, "display-proof-mars");
        dock.ShowAtlasCommand.Execute(null);
        dock.AtlasInstant = new DateTimeOffset(2026, 1, 28, 8, 0, 0, TimeSpan.Zero);
        WaitForAtlas(() => dock.AtlasConsoleRa.Length > 0, atlas);
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "viewer-display-settings.json")));
        var examples = fixture.RootElement.GetProperty("cases").EnumerateArray().Where(item =>
            item.GetProperty("id").GetString() is "moon-photo-settings" or "mars-jezero-photo" or "mars-bundled-no-elevation").ToArray();
        Assert.That(examples, Has.Length.EqualTo(3));
        foreach (var example in examples) {
            string body = example.GetProperty("body").GetString();
            if (body == "mars") atlas.SwitchBody(true);
            Assert.That(dock.AtlasTitle, Is.EqualTo(body == "mars" ? "Mars Atlas" : "Lunar Atlas"));
            var input = example.GetProperty("preferences").EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
            var assets = example.GetProperty("assets").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetBoolean());
            var expected = example.GetProperty("expected");
            // Drive the existing form and bind its values by the portable IDs.
            if (input.TryGetValue("Contrast", out var contrast)) {
                atlas.ImageContrast.Value = contrast.GetDouble();
                input["Contrast"] = JsonSerializer.SerializeToElement(atlas.ImageContrast.Value);
            }
            if (input.TryGetValue("Brightness", out var brightness)) {
                atlas.ImageBrightness.Value = brightness.GetDouble();
                input["Brightness"] = JsonSerializer.SerializeToElement(atlas.ImageBrightness.Value);
            }
            if (input.TryGetValue("Saturation", out var saturation)) {
                atlas.ImageSaturation.Value = saturation.GetDouble();
                input["Saturation"] = JsonSerializer.SerializeToElement(atlas.ImageSaturation.Value);
            }
            if (input.TryGetValue("ShadowIntensity", out var lighting)) {
                atlas.ShadowLevel.Value = lighting.GetDouble();
                input["ShadowIntensity"] = JsonSerializer.SerializeToElement(atlas.ShadowLevel.Value);
            }
            if (input.TryGetValue("Grid", out var grid)) {
                settings.AtlasGrid = grid.GetBoolean();
                input["Grid"] = JsonSerializer.SerializeToElement(settings.AtlasGrid);
            }
            if (input.TryGetValue("LabelSize", out var labels)) {
                settings.AtlasLabelSize = labels.GetInt32();
                input["LabelSize"] = JsonSerializer.SerializeToElement(settings.AtlasLabelSize);
            }
            if (input.TryGetValue("FullResolutionShadows", out var full)) {
                dock.AtlasFullShadowResolution = full.GetBoolean();
                input["FullResolutionShadows"] = JsonSerializer.SerializeToElement(dock.AtlasFullShadowResolution);
            }
            settings.AtlasGpuPhoto = input.TryGetValue("UseGpu", out var gpu) ? gpu.GetBoolean() : true;
            settings.AtlasGpuRelief = settings.AtlasGpuPhoto;
            input["UseGpu"] = JsonSerializer.SerializeToElement(settings.AtlasGpuPhoto || settings.AtlasGpuRelief);

            var display = ViewerDisplaySettings.Resolve(body, example.GetProperty("selection").GetString(), assets, input);
            var initial = new ViewerRenderRequest("dock-proof", body, "offline", new DateTimeOffset(2026, 1, 28, 8, 0, 0,
                TimeSpan.Zero), new Site(50, 14), "globe", new ViewerViewport(640, 400, 1, 2, .2, .1, 0, 15),
                true, false, false, false);
            var request = display.Apply(initial);
            Assert.Multiple(() => {
                Assert.That(request.IsValid, Is.True);
                Assert.That(request.Mode, Is.EqualTo(expected.GetProperty("mode").GetString()));
                Assert.That(request.HorizonUp, Is.EqualTo(expected.GetProperty("horizonUp").GetBoolean()));
                Assert.That(request.UseGpu, Is.EqualTo(expected.GetProperty("useGpu").GetBoolean()));
                Assert.That(request.FullResolutionShadows, Is.EqualTo(expected.GetProperty("fullResolutionShadows").GetBoolean()));
                Assert.That((request.Id, request.CacheId, request.Site, request.Instant, request.Viewport),
                    Is.EqualTo((initial.Id, initial.CacheId, initial.Site, initial.Instant, initial.Viewport)));
                foreach (var value in expected.GetProperty("settings").EnumerateObject())
                    Assert.That(display.Settings[value.Name].ToString(), Is.EqualTo(value.Value.ToString()), value.Name);
                foreach (var capability in expected.GetProperty("available").EnumerateObject())
                    Assert.That(display.Available.Contains(capability.Name), Is.EqualTo(capability.Value.GetBoolean()),
                        capability.Name);
            });
        }
    }
}
