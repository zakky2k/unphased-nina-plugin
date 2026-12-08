// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;

namespace Zakfo.Unphased.Features.atlas;

// Colours use BGR and the same 0–255 display range as the photo caches.
internal readonly record struct LunarPhotoLayer(Vector3 Color, float Weight, float LowLight) {
    internal LunarPhotoLayer WithGrade(LunarPhotoTone.Grade? grade) =>
        Weight > 0 && grade is { } tone
            ? this with { Color = tone.Apply(Color), LowLight = tone.Apply(new Vector3(LowLight)).Y }
            : this;

    internal LunarPhotoLayer Over(LunarPhotoLayer background) {
        float underneath = (1 - Weight) * background.Weight;
        if (underneath <= 0) return this;
        if (Weight <= 0) return background;
        float combined = Weight + underneath;
        float mix = underneath / combined;
        return new(Vector3.Lerp(Color, background.Color, mix), combined, LowLight + mix * (background.LowLight - LowLight));
    }

    internal void Unpack(out float red, out float green, out float blue, out float weight) {
        red = Color.Z;
        green = Color.Y;
        blue = Color.X;
        weight = Weight;
    }
}

internal readonly record struct LunarPhotoBlend(float Colour, float Luminosity, float Wac,
    float KaguyaLuminosity, float KaguyaDetail, float EarlyDetail) {
    internal const double DefaultColour = 1, DefaultLuminosity = .35, DefaultDetail = .45;
    internal const double DetailStartZoom = 5.5, WacStartZoom = 8.65, KaguyaStartZoom = 20;
    private const double WacFullZoom = 12, KaguyaFullZoom = 30;
    internal bool UsesKaguya => KaguyaDetail > 0 || EarlyDetail > 0 || KaguyaLuminosity > 0;
    internal bool NeedsLowLight(bool hasKaguya) => Wac > 0 || hasKaguya && UsesKaguya;
    internal bool UsesBroadNasa => KaguyaLuminosity > 0 && Colour > 0;
    internal bool KaguyaCovered(LunarPhotoLayer sample) => KaguyaLuminosity >= 1 && sample.Weight >= 1;
    internal static readonly Vector3 LightWeights = new(.0722f, .7152f, .2126f);

    internal static LunarPhotoBlend AtZoom(double zoom, double colour = DefaultColour,
        double luminosity = DefaultLuminosity, double detail = DefaultDetail) {
        if (LunarLayerRecipe.Active is { } recipe) {
            if (recipe.Tone is { } tone) luminosity = tone.Luminance / 100d;
            float fine = recipe.KaguyaDetail.Weight(zoom);
            float early = (float)detail * fine * (1 - fine);
            return new((float)colour, (float)luminosity, recipe.Wac.Weight(zoom),
                recipe.KaguyaLight.Weight(zoom), fine, early);
        }
        float wac = Ramp(zoom, WacStartZoom, WacFullZoom);
        float kaguyaLight = Ramp(zoom, KaguyaStartZoom, KaguyaFullZoom);
        float kaguyaDetail = Ramp(zoom, WacFullZoom, KaguyaFullZoom);
        float earlyDetail = (float)detail * Ramp(zoom, DetailStartZoom, WacFullZoom) * (1 - kaguyaDetail);
        return new((float)colour, (float)luminosity, wac, kaguyaLight, kaguyaDetail, earlyDetail);
    }

    private static float Ramp(double zoom, double start, double end) =>
        LunarShadowRelief.SmoothStep((float)Math.Clamp((zoom - start) / (end - start), 0, 1));

    internal static float FilterDegrees(float pixelDegrees) => Math.Clamp(3 * pixelDegrees, .003f, .035f);

    internal static float Light(Vector3 color) => Vector3.Dot(color, LightWeights);

    // Keep this in step with BlendLayers in LunarGpuPhoto.hlsl.
    internal Vector3 Combine(Vector3 nasa, float nasaLow, Vector3 broadNasa, LunarPhotoLayer wac,
        LunarPhotoLayer kaguya, out float contribution, Vector4 match = default) {
        float w = Wac * wac.Weight;
        float k = KaguyaLuminosity * kaguya.Weight;
        float detailWeight = (KaguyaDetail + EarlyDetail) * kaguya.Weight;
        contribution = Math.Max(Math.Max(w, k), detailWeight);
        if (contribution <= 0) return nasa;

        float nasaLight = Light(nasa), wacLight = Light(wac.Color);
        // The calibration provides regional offsets from matching NASA 27k samples.
        // The slider trims the remaining WAC low band toward NASA, leaving both texture bands intact.
        float upperLow = nasaLow + w * match.Z * (1 - Luminosity) * (wac.LowLight + match.X - nasaLow);
        float baseDetail = nasaLight - nasaLow;
        float upperDetail = baseDetail + w * (wacLight - wac.LowLight - baseDetail);
        // Crossfade the texture bands. Kaguya replaces the outgoing detail instead of adding a second edge to it.
        float residual = Light(kaguya.Color) - kaguya.LowLight;
        float preview = Math.Clamp(residual, -19, 19);
        float fine = preview + KaguyaDetail * (residual - preview);
        float detail = upperDetail + detailWeight * (fine - upperDetail);

        // Apply the Kaguya exposure offset without replacing its own brightness variation.
        // For uncalibrated caches, retain the shadow lift based on the source's own low band.
        float darkness = 1 - kaguya.LowLight / 255;
        float fallback = 70 * darkness * darkness;
        float incomingLow = kaguya.LowLight + fallback + match.W * (match.Y - fallback);
        float broadLight = Light(broadNasa);
        float brightness = Math.Clamp(upperLow + k * (incomingLow - upperLow) + detail, 0, 255);

        Vector3 nasaChroma = nasa - new Vector3(nasaLight);
        Vector3 wacChroma = wac.Color - new Vector3(wacLight);
        Vector3 inheritedChroma = Vector3.Lerp(nasaChroma, broadNasa - new Vector3(broadLight), k);
        var chroma = Vector3.Lerp(Vector3.Lerp(nasaChroma, wacChroma, w) * (1 - k), inheritedChroma, Colour);
        float brightest = Math.Max(1e-6f, Math.Max(chroma.X, Math.Max(chroma.Y, chroma.Z)));
        float darkest = Math.Max(1e-6f, -Math.Min(chroma.X, Math.Min(chroma.Y, chroma.Z)));
        float gamut = Math.Min(1, Math.Min((255 - brightness) / brightest, brightness / darkest));
        return new Vector3(brightness) + gamut * chroma;
    }
}
