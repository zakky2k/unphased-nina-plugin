// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    internal sealed record DockDisplay(ViewerDisplayState State, bool GpuPhoto, bool GpuRelief) {
        internal bool Flag(string key) => State.Settings[key].GetBoolean();
        internal double Number(string key) => State.Settings[key].GetDouble();
        internal bool Photo => State.Mode == "photo" || State.GlobePhoto;
        internal bool FullShadows => Flag("FullResolutionShadows");
        internal ViewerRenderRequest Apply(ViewerRenderRequest request) => State.Apply(request);
        internal LunarPhotoTone.Grade Grade => new(Math.Pow(2, Number("Brightness")), 1, Number("Saturation"));
        internal LunarPhotoTone.Grade? MoonGrade => Number("Brightness") == 0 && Number("Saturation") == 1 ? null : Grade;
        internal LunarPhotoBlend Blend(double zoom) => LunarPhotoBlend.AtZoom(zoom,
            Number("ColorPassthrough"), Number("LuminosityPassthrough"), Number("DetailPassthrough"));
    }

    internal Action<ViewerRenderRequest, DockDisplay, MarsRenderer.Options> FrameSettingsResolved { get; set; }

    // Keep persisted preferences and camera state in the existing dock. The
    // snapshot only describes effective inputs to this render or UI update.
    private DockDisplay CaptureDisplay(bool photoAvailable = true, bool? blendAvailable = null, bool? kaguyaAvailable = null) {
        var settings = dock.AtlasSettings;
        string selection = globe.HasValue ? !mars && IsPhoto ? "globe-photo" : "globe" : IsPhoto ? "photo" : "atlas";
        bool gpuPhoto = !mars && settings.AtlasGpuPhoto;
        bool gpuRelief = settings.AtlasGpuRelief;
        var values = new Dictionary<string, object> {
            ["HorizonUp"] = horizonUp,
            ["UseGpu"] = gpuPhoto || gpuRelief,
            ["FullResolutionShadows"] = dock.AtlasFullShadowResolution,
            ["Grid"] = settings.AtlasGrid,
            ["Contrast"] = ImageContrast.Value,
            ["Brightness"] = ImageBrightness.Value,
            ["Saturation"] = ImageSaturation.IsEnabled ? ImageSaturation.Value : 1,
            ["ShadowIntensity"] = ShadowLevel.Value,
            ["ColorPassthrough"] = mars ? MarsColour.Value : settings.AtlasColourPassthrough
        };
        var assets = new Dictionary<string, bool> { ["photo"] = photoAvailable };
        if (mars) {
            values["NightPassthrough"] = MarsNight.Value;
            values["Relief"] = MarsRelief.IsChecked == true;
            values["CastShadows"] = MarsCast.IsChecked == true;
            assets["elevation"] = marsRenderer?.Cache?.Layers.Values.Any(layer =>
                (layer.Catalogue is "mars-mola" or "mars-hrsc-areoid") && !hiddenMars.Contains(layer.Catalogue)) == true;
        } else {
            if (blendAvailable is { } blend) assets["blend"] = blend;
            if (kaguyaAvailable is { } kaguya) assets["kaguya"] = kaguya;
            values["LuminosityPassthrough"] = settings.AtlasLuminosityPassthrough;
            values["DetailPassthrough"] = settings.AtlasDetailPassthrough;
            values["NightLabels"] = settings.AtlasNightLabels;
            values["InvertNight"] = settings.AtlasNightInvert;
            values["Landings"] = settings.AtlasLandings;
            values["OverlayDetail"] = FeatureDetail.Value;
            values["LabelSize"] = settings.AtlasLabelSize;
            values["HighContrastLabels"] = settings.AtlasHighContrastLabels;
            values["Robbins"] = craterCatalog != null;
            assets["robbins"] = craterCatalog != null;
        }
        var display = ViewerDisplaySettings.Resolve(mars ? "mars" : "lunar", selection, assets,
            values.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value)));
        return new(display, gpuPhoto && display.Settings["UseGpu"].GetBoolean(),
            gpuRelief && display.Settings["UseGpu"].GetBoolean());
    }
}
