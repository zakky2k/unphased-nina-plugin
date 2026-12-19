// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Numerics;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;
using LunarPhotoLayer = Zakfo.Unphased.Features.atlas.LunarPhotoLayer;

namespace UnphasedNina.Tests.Features.atlas;

[NonParallelizable]
public sealed class LunarPhotoBlendTests {
    [Test]
    public void RecipeAndMarsWeightsAgreeAcrossZoomAndMissingBases() {
        var band = new LunarZoomBand(400, 900);
        foreach (var (zoom, weight) in new[] { (4d, 0d), (5.25, .15625), (6.5, .5), (7.75, .84375), (9, 1), (5.25, .15625) }) {
            Assert.That(band.Weight(zoom), Is.EqualTo(weight).Within(1e-6));
            Assert.That(ViewerBlendPolicy.Mars(zoom, true, true).Photo, Is.EqualTo(weight).Within(1e-6));
        }
        Assert.That(ViewerBlendPolicy.Mars(3, false, true), Is.EqualTo((1f, .15625f)));
        Assert.That(ViewerBlendPolicy.Mars(4, true, false), Is.EqualTo((0f, 1f)));
        Assert.That(ViewerBlendPolicy.Mars(4, true, true, (400, 400), (100, 500)), Is.EqualTo((1f, .84375f)));
        Assert.That(new LunarZoomBand(400, 400).Weight(4), Is.EqualTo(1));
        Assert.Throws<System.ArgumentException>(() => ViewerBlendPolicy.Weight(2, 4, 3));
        Assert.Throws<System.ArgumentException>(() => ViewerBlendPolicy.Weight(2, double.NaN, 3));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => ViewerBlendPolicy.Weight(double.PositiveInfinity, 2, 4));
    }

    private static readonly Vector3 Nasa = new(115, 130, 142);
    private static readonly Vector3 BroadNasa = new(123, 126, 128);
    private static readonly LunarPhotoLayer Wac = new(new(178, 169, 164), 1, 150);
    private static readonly LunarPhotoLayer DarkKaguya = new(new(45), 1, 25);
    private DirectoryInfo cache;
    private string previousCache;

    [SetUp]
    public void UseDefaultBlendSettings() {
        // These assertions exercise the legacy zoom bands independently of the installed recipe.
        previousCache = LunarAtlasAssets.FolderPath;
        cache = Directory.CreateTempSubdirectory("unphased-photo-blend-");
        LunarAtlasAssets.FolderPath = cache.FullName;
    }

    [TearDown]
    public void RestoreInstalledCache() {
        LunarAtlasAssets.FolderPath = previousCache;
        cache?.Delete();
    }

    [Test]
    public void TheThreeZoomRampsOverlapWithoutActivatingKaguyaBrightnessEarly() {
        Assert.That(LunarPhotoBlend.AtZoom(5.5).UsesKaguya, Is.False);
        Assert.That(LunarPhotoBlend.AtZoom(8.65).Wac, Is.Zero);
        Assert.That(LunarPhotoBlend.AtZoom(10).Wac, Is.InRange(.01, .99));
        Assert.That(LunarPhotoBlend.AtZoom(12).Wac, Is.EqualTo(1));
        Assert.That(LunarPhotoBlend.AtZoom(20).KaguyaLuminosity, Is.Zero);
        Assert.That(LunarPhotoBlend.AtZoom(20, detail: 0).KaguyaDetail, Is.Positive);
        Assert.That(LunarPhotoBlend.AtZoom(25).KaguyaLuminosity, Is.EqualTo(.5));
        Assert.That(LunarPhotoBlend.AtZoom(25).KaguyaDetail, Is.GreaterThan(LunarPhotoBlend.AtZoom(20).KaguyaDetail));
        Assert.That(LunarPhotoBlend.AtZoom(30).KaguyaLuminosity, Is.EqualTo(1));
        Assert.That(LunarPhotoBlend.AtZoom(30).KaguyaDetail, Is.EqualTo(1));
        Assert.That(LunarPhotoBlend.AtZoom(30).EarlyDetail, Is.Zero);
    }

    [TestCase(16)]
    [TestCase(192)]
    public void FullColourKeepsNasaChromaAndUsesTheBroadReferenceAtDeepZoom(double zoom) {
        Vector3 color = LunarPhotoBlend.AtZoom(zoom, colour: 1).Combine(Nasa, 126, BroadNasa, Wac, DarkKaguya, out _);
        Vector3 noPass = LunarPhotoBlend.AtZoom(zoom, colour: 0).Combine(Nasa, 126, BroadNasa, Wac, DarkKaguya, out _);
        Vector3 reference = zoom >= 30 ? BroadNasa : Nasa;
        Assert.That(color.Z - color.X, Is.EqualTo(reference.Z - reference.X).Within(.0001));
        Assert.That(color.Y - color.X, Is.EqualTo(reference.Y - reference.X).Within(.0001));
        Assert.That(LunarPhotoBlend.Light(color), Is.EqualTo(LunarPhotoBlend.Light(noPass)).Within(.0001));
        Assert.That(noPass.Z - noPass.X, Is.LessThan(color.Z - color.X));
    }

    [Test]
    public void EarlyDetailCrossfadesTheFineBandAndRespectsOpacityAndCoverage() {
        var blend = LunarPhotoBlend.AtZoom(12, colour: 0, luminosity: 0, detail: 1);
        var old = new LunarPhotoLayer(new(190), 1, 150);
        var fine = new LunarPhotoLayer(new(20), 1, 25);
        float none = Light(blend with { EarlyDetail = 0 }, fine);
        float full = Light(blend, fine);
        Assert.That(none, Is.EqualTo(190).Within(.0001));
        Assert.That(full, Is.EqualTo(145).Within(.0001), "Kaguya replaces the previous texture at 100%.");
        Assert.That(Light(blend, new(new(95), 1, 100)), Is.EqualTo(full).Within(.0001),
            "Broad Kaguya brightness cannot affect the early band.");
        Assert.That(Light(blend with { EarlyDetail = .5f }, fine), Is.EqualTo((none + full) / 2).Within(.0001));
        Assert.That(Light(blend, fine with { Weight = .5f }), Is.EqualTo((none + full) / 2).Within(.0001));

        float Light(LunarPhotoBlend weights, LunarPhotoLayer kaguya) =>
            LunarPhotoBlend.Light(weights.Combine(Nasa, 126, BroadNasa, old, kaguya, out _, new(0, 0, 1, 0)));
    }

    [TestCase(0)]
    [TestCase(.35)]
    [TestCase(1)]
    public void DeepZoomUsesKaguyaTextureAndOnlyBroadNasaAtAllPassthroughLevels(double luminosity) {
        var blend = LunarPhotoBlend.AtZoom(50, colour: 1, luminosity: luminosity, detail: 0);
        var correction = new Vector4(-20, 91, 1, 1);
        var matched = blend.Combine(Nasa, 126, BroadNasa, Wac, DarkKaguya, out _, correction);
        float low = LunarPhotoBlend.Light(matched) - 20;
        Assert.That(low, Is.EqualTo(25 + 91).Within(.0001));

        var highDetail = LunarPhotoBlend.AtZoom(50, colour: 1, luminosity: luminosity, detail: 1);
        var changedParents = highDetail.Combine(new(210, 230, 160), 201, BroadNasa,
            new(new(25, 30, 50), 1, 35), DarkKaguya, out _, correction);
        Assert.That(Vector3.Distance(matched, changedParents), Is.LessThan(.0001));
        var darkerKaguya = blend.Combine(Nasa, 126, BroadNasa, Wac, new(new(25), 1, 15), out _, correction);
        Assert.That(LunarPhotoBlend.Light(matched) - LunarPhotoBlend.Light(darkerKaguya), Is.EqualTo(20).Within(.0001));
        Assert.That(blend.Combine(Nasa, 126, BroadNasa, default, default, out float weight), Is.EqualTo(Nasa));
        Assert.That(weight, Is.Zero);
    }

    [TestCase(8.65)]
    [TestCase(10.38)]
    [TestCase(12.46)]
    public void MatchedWacDoesNotRaiseFlatBrightnessAtTheZoomSteps(double zoom) {
        var blend = LunarPhotoBlend.AtZoom(zoom, colour: 0, luminosity: 0, detail: 0);
        var wac = new LunarPhotoLayer(new(184), 1, 184);
        var match = new Vector4(-31, 0, 1, 0);
        var normalized = blend.Combine(new(153), 153, default, wac, default, out _, match);
        Assert.That(normalized.X, Is.EqualTo(153).Within(.0001));
        var withTexture = blend.Combine(new(153), 153, default, wac with { Color = new(204) }, default, out _, match);
        Assert.That(withTexture.X - normalized.X, Is.EqualTo(20 * blend.Wac).Within(.0001));
    }

    [Test]
    public void RegionalToneCalibrationWrapsAndIgnoresMissingPosts() {
        var values = Enumerable.Repeat(LunarPhotoCalibration.MissingPair,
            LunarPhotoCalibration.Width * LunarPhotoCalibration.Height).ToArray();
        values[0] = unchecked((ushort)-160) | (800u << 16);
        var calibration = new LunarPhotoCalibration(values);
        var seam = calibration.Sample(0, 0);
        Assert.That(calibration.Sample(1, 0), Is.EqualTo(seam));
        Assert.That(seam, Is.EqualTo(new Vector4(-20, 100, .5f, .5f)));
        Assert.That(calibration.Sample(.5f, -.1f), Is.EqualTo(Vector4.Zero));
    }

    [Test]
    public void BroadReferenceAreaAveragesAdjacentNasaPosts() {
        const int width = 2048, height = 8;
        byte[] stripes = new byte[width * height * 3];
        for (int i = 0; i < width * height; i++) {
            stripes[3 * i] = i % 2 == 0 ? (byte)40 : (byte)160;
            stripes[3 * i + 1] = 90;
            stripes[3 * i + 2] = 130;
        }
        var photo = new LunarAtlasRenderer.PhotoTexture(stripes, width, height);
        var broad = photo.Broad;
        Assert.That(photo.Broad, Is.SameAs(broad));
        Assert.That(broad.Width, Is.EqualTo(1024));
        Assert.That(broad.Color, Is.EqualTo(Enumerable.Range(0, broad.Width * broad.Height)
            .SelectMany(_ => new byte[] { 100, 90, 130 })));
    }
}
