// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas {
    internal static class LunarAtlasRenderer {
        internal const int FrameSize = 1536;
        private const float Tau = 2 * MathF.PI;
        private const float RadiansToDegrees = 180f / MathF.PI;
        private static readonly object ColorGate = new();
        private static PhotoTexture? color;
        private static readonly Dictionary<string, PhotoTexture> RecipePhotos = new();
        private static readonly byte[] IdentityLut = BuildLut(1, 0);

        // Measured on the installed caches, the raw high byte of the 2025 16-bit samples sits far
        // above the 2019 mosaic: luminance median 190 against 158, darkest 1% 122 against 70 and
        // brightest 1% 233 against 205. This affine maps the 2025 percentiles back onto the 2019
        // reference so both installed photos match in brightness without re-downloading anything.
        internal static readonly byte[] Bright16BitTone = BuildLut(1.216f, -78.4f);

        private static byte[] ContrastLut(double amount) => amount == 1 ? IdentityLut : BuildLut((float)Math.Clamp(amount, .5, 1.5),
                127.5f * (1 - (float)Math.Clamp(amount, .5, 1.5)));

        private static byte[] BuildLut(float scale, float offset) {
            var lut = new byte[256];
            for (int value = 0; value < 256; value++)
                lut[value] = (byte)Math.Clamp(MathF.Round(value * scale + offset), 0, 255);
            return lut;
        }

        private static byte[] Combine(byte[] outer, byte[]? inner) {
            if (inner == null) return outer;
            var combined = new byte[256];
            for (int value = 0; value < 256; value++) combined[value] = outer[inner[value]];
            return combined;
        }

        internal static void InvalidateColor() {
            lock (ColorGate) {
                color = null;
                RecipePhotos.Clear();
            }
            LunarGpuPhoto.InvalidateSourceFiles();
        }

        private static PhotoTexture? Color() {
            lock (ColorGate) {
                return color ??= LunarAtlasAssets.HighColor();
            }
        }

        internal static BitmapSource Render(LunarAtlasGeometry geometry, bool horizonUp, CancellationToken token,
            bool nightVision = false, PhotoTexture source = null) =>
            Render(new LunarProjection(geometry, horizonUp), new Rect(-1, -1, 2, 2), FrameSize, FrameSize,
                token, nightVision, source);

        internal static BitmapSource Render(LunarProjection projection, Rect bounds, int width, int height,
            CancellationToken token, bool nightVision = false, PhotoTexture source = null, double contrast = 1,
            bool detail = false, LunarPolarPhoto polarPhoto = null, ILunarRegionalPhoto regionalPhoto = null,
            LunarWacPhoto wacPhoto = null, bool daySideDetail = false, bool gpuPhoto = false, LunarPhotoBlend? blend = null,
            float detailFloor = 0, double recipeZoom = 1) =>
            RenderPhoto(projection, bounds, width, height, token, nightVision, source, null, detail, contrast,
                polarPhoto: polarPhoto, regionalPhoto: regionalPhoto, wacPhoto: wacPhoto, daySideDetail: daySideDetail,
                gpuPhoto: gpuPhoto, blend: blend, detailFloor: detailFloor, recipeZoom: recipeZoom).Unlit;

        internal static PhotoFrame RenderWithSlopeLighting(LunarProjection projection, Rect bounds, int width,
            int height, CancellationToken token, bool nightVision, bool detail = false, double contrast = 1,
            ReliefKernel relief = ReliefKernel.Legacy, LunarPolarPhoto polarPhoto = null,
            byte[] polarContribution = null, ILunarRegionalPhoto regionalPhoto = null, LunarWacPhoto wacPhoto = null,
            bool daySideDetail = false, bool gpuRelief = false, bool gpuPhoto = false, LunarPhotoBlend? blend = null,
            float detailFloor = 0, bool requireGpuPhoto = false, double recipeZoom = 1,
            LunarPhotoTone.Grade? displayGrade = null, bool allowViewerRecipeGpu = false,
            LunarAtlasAssets.NasaAsset viewerRecipeElevation = null) {
            var recipe = LunarLayerRecipe.Active;
            if (recipe != null) {
                if (requireGpuPhoto && !allowViewerRecipeGpu) return default;
                gpuPhoto &= allowViewerRecipeGpu;
                gpuRelief &= viewerRecipeElevation != null;
            }
            if (daySideDetail && !projection.MayContainSunAbove(bounds, detailFloor))
                return requireGpuPhoto ? default
                    : RenderPhoto(projection, bounds, width, height, token, nightVision, null, null,
                        contrast: contrast, recipeZoom: recipeZoom, displayGrade: displayGrade);
            bool trySlopes = gpuRelief && detail && daySideDetail && !projection.IsGlobe && relief == ReliefKernel.Legacy;
            var lightingGains = trySlopes
                ? LunarGpuRelief.TryRenderSlopes(projection, bounds, width, height, token, viewerRecipeElevation) : null;
            if (lightingGains != null)
                return RenderPhoto(projection, bounds, width, height, token, nightVision, null, null,
                    detail, contrast, relief, polarPhoto, polarContribution, regionalPhoto, wacPhoto, daySideDetail,
                    lightingGains, gpuPhoto, blend, detailFloor, requireGpuPhoto, recipeZoom, displayGrade: displayGrade,
                    allowViewerRecipeGpu: allowViewerRecipeGpu);
            using var terrain = recipe?.UsesSphericalTerrain == true ? null : new LunarElevation.RenderTerrain(recipeZoom,
                Math.Min(bounds.Width / width, bounds.Height / height), detail);
            return RenderPhoto(projection, bounds, width, height, token, nightVision, null,
                terrain?.Grid,
                detail, contrast, relief, polarPhoto, polarContribution, regionalPhoto, wacPhoto, daySideDetail,
                gpuPhoto: gpuPhoto, blend: blend, detailFloor: detailFloor, requireGpuPhoto: requireGpuPhoto, recipeZoom: recipeZoom,
                displayGrade: displayGrade, allowViewerRecipeGpu: allowViewerRecipeGpu) with { TriedSlopes = trySlopes };
        }

        internal static PhotoFrame RenderPhoto(LunarProjection projection, Rect bounds, int width, int height,
            CancellationToken token, bool nightVision, PhotoTexture source, LunarElevation.HeightGrid grid,
            bool detail = false, double contrast = 1, ReliefKernel relief = ReliefKernel.Legacy,
            LunarPolarPhoto polarPhoto = null, byte[] polarContribution = null, ILunarRegionalPhoto regionalPhoto = null,
            LunarWacPhoto wacPhoto = null, bool daySideDetail = false, uint[] lightingGains = null, bool gpuPhoto = false,
            LunarPhotoBlend? blend = null, float detailFloor = 0, bool requireGpuPhoto = false, double recipeZoom = 1,
            bool applyRecipeTone = true, LunarPhotoTone.Grade? displayGrade = null, bool allowGlobeGpu = false,
            bool allowPreviewRecipeGpu = false, bool allowViewerRecipeGpu = false) {
            token.ThrowIfCancellationRequested();
            var recipe = source == null ? LunarLayerRecipe.Active : null;
            var grade = applyRecipeTone ? recipe?.Tone?.CreateGrade() : null;
            if (recipe != null && requireGpuPhoto && !allowPreviewRecipeGpu && !allowViewerRecipeGpu) return default;
            daySideDetail &= !projection.IsGlobe;
            if (daySideDetail && !projection.MayContainSunAbove(bounds, detailFloor)) {
                detail = false;
                polarPhoto = null;
                regionalPhoto = null;
                wacPhoto = null;
                daySideDetail = false;
            }
            double pixelSize = Math.Min(bounds.Width / width, bounds.Height / height);
            using var composition = recipe is { VectorBase: false } ? new RecipePhoto(recipe, recipeZoom, detail, pixelSize) : null;
            float archiveWeight = detail ? (recipe?.ArchivePhoto.Weight(recipeZoom) ?? 0) : 0;
            using var archivePhoto = archiveWeight > 0 && recipe?.ArchiveLayers?.Any(LunarArchiveRasterSet.IsPhoto) == true
                ? new LunarArchiveRasterSet(recipe.ArchiveLayers, photo: true, recipe: recipe) : null;
            var texture = source ?? composition?.Main ?? (recipe?.VectorBase == true ? null : Color());
            bool vectorBase = texture == null;
            var contrastTone = ContrastLut(contrast);
            var tone = texture == null ? contrastTone : Combine(contrastTone, texture.Tone);
            // The overview already contains enough samples until the projection can show
            // more detail than its equatorial texel spacing.
            var asset = texture != null && composition == null && detail && pixelSize < Tau / texture.Width
                ? texture.DetailAsset : null;
            var sun = projection.Geometry.Sun;
            float dx = (float)(bounds.Width / width), dy = (float)(bounds.Height / height);
            float filterDegrees = LunarPhotoBlend.FilterDegrees(Math.Max(dx, dy) * RadiansToDegrees);
            bool regionalIsKaguya = regionalPhoto?.IsKaguya == true;
            var wacGrade = recipe?.GradeFor("wac-304") ?? recipe?.GradeFor("wac-152");
            var kaguyaGrade = recipe?.GradeFor("kaguya-source");
            bool needsLowLight = blend?.NeedsLowLight(regionalIsKaguya) == true;
            float wacFilter = needsLowLight ? filterDegrees : 0;
            var broadSource = composition?.Reference ?? texture;
            var broadNasa = regionalIsKaguya && blend is { UsesBroadNasa: true } ? broadSource?.Broad : null;
            int regionalReduction = regionalPhoto?.RegionalReduction(Math.Max(dx, dy)) ?? 1;
            // Use the base mosaic for overview renders, where reading fine tiles would dominate the frame.
            if (!detail || (blend == null && Math.Max(dx, dy) * RadiansToDegrees > 2.0 / 152)) wacPhoto = null;
            bool hasOverlays = polarPhoto != null || regionalPhoto != null || wacPhoto != null || archivePhoto != null;
            var calibration = !vectorBase && hasOverlays && blend.HasValue
                ? LunarPhotoCalibration.For(composition == null ? texture.DetailAsset : composition.ReferenceAsset)
                : null;
            // The regional shader blends one global source with WAC and native Kaguya.
            // A different reference, per-layer tone or additional regional rasters need the CPU compositor.
            bool singleSourceGpu = (allowViewerRecipeGpu || (allowPreviewRecipeGpu && !applyRecipeTone && !daySideDetail)) && blend.HasValue
                && archivePhoto == null && composition is { CanProjectSingleSource: true }
                && wacGrade == null && kaguyaGrade == null;
            bool postGrade = grade != null || displayGrade != null;
            var projected = !vectorBase && (composition == null || singleSourceGpu) && detail && gpuPhoto && polarContribution == null
                ? LunarGpuPhoto.TryRender(projection, bounds, width, height, texture,
                    singleSourceGpu ? composition.GpuDetail : asset, blend.HasValue ? contrastTone : tone,
                    wacPhoto, polarPhoto, regionalPhoto, regionalReduction, daySideDetail, nightVision && !postGrade, token, blend,
                    filterDegrees, broadNasa, calibration, detailFloor, allowGlobeGpu)
                : null;
            if (requireGpuPhoto && projected == null) return default;
            if (projected != null && postGrade) {
                var raw = MemoryMarshal.AsBytes(projected.AsSpan());
                for (int y = 0; y < height; y++) {
                    token.ThrowIfCancellationRequested();
                    int row = y * width * 4;
                    for (int i = row; i < row + 4 * width; i += 4) {
                        grade?.Apply(raw, i);
                        displayGrade?.Apply(raw, i);
                        if (nightVision) ApplyNightVision(raw, i);
                    }
                }
            }
            if (projected != null && grid == null)
                return new(Freeze(projected), lightingGains == null ? null : Freeze(ApplyLighting(projected, lightingGains, width, token)), true,
                    GpuSlopes: lightingGains != null, TriedSlopes: lightingGains != null);

            using var tiles = projected != null || asset == null ? null : new LunarRasterCache.Reader(asset.Path, asset.Width, asset.Height, false);
            var pixels = new byte[width * height * 4];
            if (projected != null) Buffer.BlockCopy(projected, 0, pixels, 0, pixels.Length);
            var lit = grid == null && lightingGains == null ? null : new byte[pixels.Length];
            float left = (float)bounds.Left, top = (float)bounds.Top;
            float pixelRadius = 1 / Math.Max(dx, dy);
            for (int y = 0; y < height; y++) {
                token.ThrowIfCancellationRequested();
                float sy = top + (y + .5f) * dy;
                if (Math.Abs(sy) >= 1) continue;
                float half = MathF.Sqrt(1 - sy * sy);
                int start = Math.Max(0, (int)((-half - left) / dx));
                int end = Math.Min(width, (int)((half - left) / dx) + 1);
                for (int x = start; x < end; x++) {
                    float sx = left + (x + .5f) * dx;
                    if (!projection.TryNormalAt(sx, sy, out var normal, out float emission)) continue;
                    int index = (y * width + x) * 4;
                    float longitude = MathF.Atan2(normal.Y, normal.X);
                    float latitude = MathF.Asin(Math.Clamp(normal.Z, -1, 1));
                    float u = .5f + longitude / Tau;
                    float v = .5f - latitude / MathF.PI;
                    float incidence = daySideDetail || lit != null ? Vector3.Dot(normal, sun) : 0;
                    float dayWeight = daySideDetail ? LunarShadowRelief.PhotoDetailWeight(incidence, detailFloor) : 1;
                    if (vectorBase) {
                        double lat = latitude * RadiansToDegrees, lon = longitude * RadiansToDegrees;
                        var layer = RegionalOnly(lat, lon);
                        float opacity = Math.Clamp((1 - MathF.Sqrt(sx * sx + sy * sy)) * pixelRadius + .5f, 0, 1)
                            * layer.Weight * dayWeight;
                        pixels[index + 3] = (byte)MathF.Round(255 * opacity);
                        WriteColor(layer.Color, opacity, pixels, index, contrastTone);
                    } else if (projected == null) {
                        pixels[index + 3] = (byte)Math.Clamp((1 - MathF.Sqrt(sx * sx + sy * sy)) * pixelRadius * 255 + 128, 0, 255);
                        float alphaFactor = pixels[index + 3] / 255f;
                        if (dayWeight <= 0) {
                            WriteOverview(u, v, alphaFactor, pixels, index);
                        } else if (!hasOverlays) {
                            if (composition != null) WriteColor(composition.Sample(u, v, true), alphaFactor, pixels, index, contrastTone);
                            else if (tiles == null) SampleColor(texture, u, v, alphaFactor, pixels, index, tone);
                            else SampleColor(tiles, u, v, alphaFactor, pixels, index, tone);
                        } else {
                            double latitudeDegrees = latitude * RadiansToDegrees, longitudeDegrees = longitude * RadiansToDegrees;
                            float contribution;
                            if (blend is { } weights) {
                                LunarPhotoLayer regional = default, wac = default, kaguya = default;
                                if (regionalIsKaguya ? weights.UsesKaguya : weights.Wac > 0) {
                                    regional = regionalPhoto?.SampleLayer(latitudeDegrees, longitudeDegrees,
                                        regionalIsKaguya ? filterDegrees : wacFilter, regionalReduction) ?? default;
                                }
                                if (regionalIsKaguya) kaguya = regional;
                                else wac = regional;
                                Vector3 nasa = default, broad = default;
                                float nasaLow = 0;
                                if (!weights.KaguyaCovered(kaguya)) {
                                    if (weights.Wac > 0 && wac.Weight < 1 && wacPhoto != null)
                                        wac = wac.Over(wacPhoto.SampleLayer(latitudeDegrees, longitudeDegrees, wacFilter));
                                    if (weights.Wac > 0 && wac.Weight < 1 && polarPhoto != null)
                                        wac = wac.Over(polarPhoto.SampleLayer(latitudeDegrees, longitudeDegrees, wacFilter));
                                    nasa = composition?.Sample(u, v, true) ?? NasaTone(BaseSample(texture, tiles, u, v), texture.Tone);
                                    nasaLow = needsLowLight && (wac.Weight > 0 || kaguya.Weight > 0)
                                        ? composition?.LowLight(u, v, filterDegrees)
                                            ?? SampleNasaLowLight(texture, tiles != null, nasa, u, v, filterDegrees)
                                        : LunarPhotoBlend.Light(nasa);
                                }
                                if (kaguya.Weight > 0 && broadNasa != null)
                                    broad = NasaTone(BaseSample(broadNasa, null, u, v), broadSource.Tone);
                                if (composition?.BroadGrade is { } broadGrade) broad = broadGrade.Apply(broad);
                                var match = calibration?.Sample(u, v) ?? LunarPhotoCalibration.Uncalibrated;
                                var result = weights.Combine(nasa, nasaLow, broad, wac.WithGrade(wacGrade),
                                    kaguya.WithGrade(kaguyaGrade), out contribution, match);
                                if (archivePhoto != null) {
                                    var extra = archivePhoto.Photo(latitudeDegrees, longitudeDegrees, filterDegrees, Math.Max(dx, dy));
                                    float opacity = extra.Weight * archiveWeight;
                                    result = Vector3.Lerp(result, extra.Color, opacity);
                                    contribution = Math.Max(contribution, opacity);
                                }
                                WriteColor(result, alphaFactor, pixels, index, contrastTone);
                            } else {
                                float red = 0, green = 0, blue = 0, weight = 0;
                                bool useRegion = regionalPhoto != null && regionalPhoto.TrySample(latitudeDegrees,
                                    longitudeDegrees, out red, out green, out blue, out weight, regionalReduction);
                                if (!useRegion && wacPhoto != null)
                                    useRegion = wacPhoto.TrySample(latitudeDegrees, longitudeDegrees, out red, out green, out blue, out weight);
                                if (!useRegion && polarPhoto != null)
                                    polarPhoto.TrySample(latitudeDegrees, longitudeDegrees, out red, out green, out blue, out weight);
                                var overlay = new Vector3(blue, green, red);
                                if (weight < 1) {
                                    var nasa = composition?.Sample(u, v, true) ?? BaseSample(texture, tiles, u, v);
                                    overlay = new(MixPolarColor(nasa.X, blue, weight), MixPolarColor(nasa.Y, green, weight),
                                        MixPolarColor(nasa.Z, red, weight));
                                }
                                WriteColor(overlay, alphaFactor, pixels, index, composition == null ? tone : contrastTone);
                                contribution = weight;
                            }
                            if (polarContribution != null) {
                                byte mark = (byte)Math.Clamp((int)MathF.Ceiling(contribution * dayWeight * 255), 0, 255);
                                polarContribution[index] = polarContribution[index + 1] = polarContribution[index + 2] = mark;
                                polarContribution[index + 3] = 255;
                            }
                        }
                        if (dayWeight > 0 && dayWeight < 1 && (composition != null || tiles != null || hasOverlays)) {
                            byte b = pixels[index], g = pixels[index + 1], r = pixels[index + 2];
                            WriteOverview(u, v, alphaFactor, pixels, index);
                            pixels[index] = Blend(pixels[index], b, dayWeight);
                            pixels[index + 1] = Blend(pixels[index + 1], g, dayWeight);
                            pixels[index + 2] = Blend(pixels[index + 2], r, dayWeight);
                        }
                    }
                    if (projected == null) {
                        grade?.Apply(pixels, index);
                        displayGrade?.Apply(pixels, index);
                        if (nightVision) ApplyNightVision(pixels, index);
                    }
                    if (lit != null) {
                        if (dayWeight <= 0) {
                            pixels.AsSpan(index, 4).CopyTo(lit.AsSpan(index, 4));
                            continue;
                        }
                        float gain = 1;
                        if (lightingGains != null) {
                            gain = BitConverter.UInt32BitsToSingle(lightingGains[y * width + x]);
                        } else if (incidence > -LunarShadowRelief.TerminatorBlendLimit && emission > .06f) {
                            var east = new Vector3(-MathF.Sin(longitude), MathF.Cos(longitude), 0);
                            var north = Vector3.Cross(normal, east);
                            var slope = grid.Slopes(u, v, latitude, relief);
                            var terrain = Vector3.Normalize(normal - east * slope.X - north * slope.Y);
                            gain = SlopeLightingGain(incidence, Vector3.Dot(terrain, sun), emission);
                            if (incidence < 0)
                                gain = 1 + (gain - 1) * LunarShadowRelief.SmoothStep(1 + incidence / LunarShadowRelief.TerminatorBlendLimit);
                            if (daySideDetail) gain = 1 + (gain - 1) * dayWeight;
                        }
                        byte alpha = pixels[index + 3];
                        lit[index + 3] = alpha;
                        for (int channel = 0; channel < 3; channel++)
                            lit[index + channel] = (byte)Math.Clamp(MathF.Round(pixels[index + channel] * gain), 0, alpha);
                    }
                }
            }

            BitmapSource Freeze(Array data) {
                var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, data, width * 4);
                bitmap.Freeze();
                return bitmap;
            }
            return new(Freeze(pixels), lit == null ? null : Freeze(lit), projected != null, vectorBase,
                lightingGains != null, lightingGains != null);

            LunarPhotoLayer RegionalOnly(double latitude, double longitude) {
                var weights = blend ?? LunarPhotoBlend.AtZoom(recipeZoom);
                LunarPhotoLayer result = default;
                if (weights.Wac > 0) {
                    var wac = wacPhoto?.SampleLayer(latitude, longitude, wacFilter) ?? default;
                    if (wac.Weight < 1 && polarPhoto != null)
                        wac = wac.Over(polarPhoto.SampleLayer(latitude, longitude, wacFilter));
                    result = wac.WithGrade(wacGrade) with { Weight = wac.Weight * weights.Wac };
                }
                float regionalWeight = regionalIsKaguya
                    ? Math.Max(weights.KaguyaLuminosity, weights.KaguyaDetail + weights.EarlyDetail) : weights.Wac;
                if (regionalWeight > 0 && regionalPhoto != null) {
                    var regional = regionalPhoto.SampleLayer(latitude, longitude, filterDegrees, regionalReduction);
                    result = (regional.WithGrade(regionalIsKaguya ? kaguyaGrade : wacGrade)
                        with { Weight = regional.Weight * regionalWeight }).Over(result);
                }
                if (archivePhoto != null) {
                    var extra = archivePhoto.Photo(latitude, longitude, filterDegrees, Math.Max(dx, dy));
                    result = (extra with { Weight = extra.Weight * archiveWeight }).Over(result);
                }
                return result;
            }

            void WriteOverview(float u, float v, float light, byte[] output, int index) {
                if (composition == null) SampleColor(texture, u, v, light, output, index, tone);
                else WriteColor(composition.Sample(u, v, false), light, output, index, contrastTone);
            }

            static byte Blend(byte overview, byte detail, float weight) =>
                (byte)MathF.Round(overview + (detail - overview) * weight);
        }

        private sealed class RecipePhoto : IDisposable {
            private readonly List<(PhotoTexture Photo, LunarRasterCache.Reader Tiles, float Weight, LunarPhotoTone.Grade? Grade)> layers = new();
            internal PhotoTexture Main => layers[0].Photo;
            internal PhotoTexture Reference { get; }
            internal LunarAtlasAssets.NasaAsset ReferenceAsset { get; }
            internal LunarPhotoTone.Grade? BroadGrade { get; }
            internal bool CanProjectSingleSource => layers.Count == 1 && layers[0].Grade == null
                && (Reference == null || Reference == Main);
            internal LunarAtlasAssets.NasaAsset GpuDetail => layers[0].Tiles == null ? null : Main.DetailAsset;

            internal RecipePhoto(LunarLayerRecipe recipe, double zoom, bool detail, double pixelSize) {
                try {
                    foreach (var layer in LunarLayerRecipe.Layers(recipe.Photos, LunarAtlasAssets.PhotoOptions, zoom)) {
                        var photo = ReadRecipePhoto(layer.Asset);
                        var tiles = detail && layer.Asset.Tiled && pixelSize < Tau / photo.Width
                            ? new LunarRasterCache.Reader(layer.Asset.Path, layer.Asset.Width, layer.Asset.Height, false) : null;
                        layers.Add((photo, tiles, layer.Weight, recipe.GradeFor(layer.Asset.Cache)));
                    }
                    var reference = LunarAtlasAssets.PhotoOptions.FirstOrDefault(asset => asset.Cache == recipe.BrightnessReference);
                    ReferenceAsset = reference;
                    Reference = reference == null ? null : ReadRecipePhoto(reference);
                    BroadGrade = reference == null ? layers[0].Grade : recipe.GradeFor(reference.Cache);
                } catch {
                    Dispose();
                    throw;
                }

            }

            internal Vector3 Sample(float u, float v, bool detail) {
                Vector3 color = default;
                foreach (var layer in layers) {
                    var sample = NasaTone(BaseSample(layer.Photo, detail ? layer.Tiles : null, u, v), layer.Photo.Tone);
                    color += (layer.Grade?.Apply(sample) ?? sample) * layer.Weight;
                }
                return Vector3.Clamp(color, Vector3.Zero, new Vector3(255));
            }

            internal float LowLight(float u, float v, float filter) {
                float light = 0;
                foreach (var layer in layers) {
                    var center = NasaTone(BaseSample(layer.Photo, null, u, v), layer.Photo.Tone);
                    float low = SampleNasaLowLight(layer.Photo, true, center, u, v, filter);
                    light += (layer.Grade?.Apply(new Vector3(low)).Y ?? low) * layer.Weight;
                }
                return light;
            }

            public void Dispose() {
                foreach (var layer in layers) layer.Tiles?.Dispose();
            }
        }

        internal static PhotoTexture ReadRecipePhoto(LunarAtlasAssets.NasaAsset asset) {
            lock (ColorGate) {
                if (!RecipePhotos.TryGetValue(asset.Path, out var texture)) {
                    texture = LunarAtlasAssets.ReadPhoto(asset)
                        ?? throw new InvalidDataException($"Could not open recipe photo {asset.Cache}.");
                    RecipePhotos.Add(asset.Path, texture);
                }
                return texture;
            }
        }

        private static void ApplyNightVision(Span<byte> pixels, int index) {
            float luma = .0722f * pixels[index] + .7152f * pixels[index + 1] + .2126f * pixels[index + 2];
            pixels[index] = pixels[index + 1] = 0;
            pixels[index + 2] = (byte)(.7f * luma);
        }

        private static uint[] ApplyLighting(uint[] photo, uint[] gains, int width, CancellationToken token) {
            var lit = new uint[photo.Length];
            for (int row = 0; row < photo.Length; row += width) {
                token.ThrowIfCancellationRequested();
                for (int i = row; i < row + width; i++) {
                    uint pixel = photo[i], alpha = pixel >> 24;
                    float gain = BitConverter.UInt32BitsToSingle(gains[i]);
                    uint blue = (uint)Math.Clamp(MathF.Round((pixel & 255) * gain), 0, alpha);
                    uint green = (uint)Math.Clamp(MathF.Round((pixel >> 8 & 255) * gain), 0, alpha);
                    uint red = (uint)Math.Clamp(MathF.Round((pixel >> 16 & 255) * gain), 0, alpha);
                    lit[i] = alpha << 24 | red << 16 | green << 8 | blue;
                }
            }
            return lit;
        }

        internal static float SlopeLightingGain(float sphereIncidence, float terrainIncidence, float emission) {
            // Compare local reflectance with perfectly flat terrain at the same point.
            // Flat terrain has unit gain at every Sun angle, including near the terminator.
            float Reflectance(float incidence) {
                float sun = Math.Max(0, incidence);
                return 1.55f * sun / (sun + Math.Max(.025f, emission)) + .225f * sun;
            }
            const float floor = .12f;
            float gain = MathF.Sqrt((floor + Reflectance(terrainIncidence)) / (floor + Reflectance(sphereIncidence)));
            return 1 + (Math.Clamp(gain, .45f, 1.40f) - 1) * Math.Clamp((emission - .06f) * 5, 0, 1);
        }

        private static byte MixPolarColor(float mosaic, float polar, float weight) {
            if (weight <= 0) return (byte)mosaic;
            if (weight >= 1) return (byte)polar;
            static float Linear(float sample) {
                float s = sample / 255;
                return s <= .04045f ? s / 12.92f : MathF.Pow((s + .055f) / 1.055f, 2.4f);
            }
            float value = Linear(mosaic) * (1 - weight) + Linear(polar) * weight;
            float srgb = value <= .0031308f ? 12.92f * value : 1.055f * MathF.Pow(value, 1 / 2.4f) - .055f;
            return (byte)Math.Clamp(srgb * 255, 0, 255);
        }

        private static Vector3 BaseSample(PhotoTexture texture, LunarRasterCache.Reader tiles, float u, float v) {
            int width = tiles?.Width ?? texture.Width;
            GetSample(u, v, width, tiles?.Height ?? texture.Height, out int a, out int b, out int c, out int d,
                out float x, out float y);
            if (tiles != null)
                return Bilinear(Bgr(tiles.ColorAt(a % width, a / width)), Bgr(tiles.ColorAt(b % width, b / width)),
                    Bgr(tiles.ColorAt(c % width, c / width)), Bgr(tiles.ColorAt(d % width, d / width)), x, y);
            var data = texture.Color;
            return Bilinear(Texel(data, a), Texel(data, b), Texel(data, c), Texel(data, d), x, y);

            static Vector3 Texel(byte[] data, int sample) => new(data[3 * sample], data[3 * sample + 1], data[3 * sample + 2]);
            static Vector3 Bgr(int packed) => new(packed & 255, packed >> 8 & 255, packed >> 16 & 255);
            static Vector3 Bilinear(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float x, float y) =>
                (a * (1 - x) + b * x) * (1 - y) + (c * (1 - x) + d * x) * y;
        }

        private static Vector3 NasaTone(Vector3 nasa, byte[] tone) =>
            tone == null ? nasa : new(tone[(byte)nasa.X], tone[(byte)nasa.Y], tone[(byte)nasa.Z]);

        private static float SampleNasaLowLight(PhotoTexture texture, bool hasDetail, Vector3 nasa,
            float u, float v, float filterDegrees) {
            float step = Math.Max(filterDegrees / 360, 1.5f / texture.Width);
            float center = hasDetail ? At(u, v) : LunarPhotoBlend.Light(nasa);
            return .5f * center + .125f * (At(u - step, v) + At(u + step, v)
                + At(u, v - 2 * step) + At(u, v + 2 * step));

            float At(float longitude, float latitude) => LunarPhotoBlend.Light(
                NasaTone(BaseSample(texture, null, longitude - MathF.Floor(longitude), latitude), texture.Tone));
        }

        private static void WriteColor(Vector3 color, float light, byte[] pixels, int index, byte[] tone) {
            pixels[index] = (byte)(tone[(byte)color.X] * light);
            pixels[index + 1] = (byte)(tone[(byte)color.Y] * light);
            pixels[index + 2] = (byte)(tone[(byte)color.Z] * light);
        }

        private static void SampleColor(PhotoTexture texture, float u, float v, float light, byte[] pixels, int index,
            byte[] tone) => WriteColor(BaseSample(texture, null, u, v), light, pixels, index, tone);

        private static void SampleColor(LunarRasterCache.Reader tiles, float u, float v, float light, byte[] pixels, int index,
            byte[] tone) => WriteColor(BaseSample(null, tiles, u, v), light, pixels, index, tone);

        private static void GetSample(float u, float v, int width, int height,
            out int a, out int b, out int c, out int d, out float x, out float y) {
            float col = u * width - .5f;
            float row = Math.Clamp(v * height - .5f, 0, height - 1);
            int left = (int)MathF.Floor(col);
            int top = (int)row;
            x = col - left;
            y = row - top;
            int right = (left + 1) % width;
            left = (left + width) % width;
            int next = Math.Min(top + 1, height - 1) * width;
            a = top * width + left;
            b = top * width + right;
            c = next + left;
            d = next + right;
        }

        internal static PhotoTexture LoadColor(Stream stream, int expectedWidth = 8192) {
            var source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (source.PixelWidth != expectedWidth || source.PixelHeight != expectedWidth / 2)
                throw new InvalidDataException("Unexpected lunar texture size.");
            var color = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
            int stride = color.PixelWidth * 3;
            var pixels = new byte[stride * color.PixelHeight];
            color.CopyPixels(pixels, stride, 0);
            return new(pixels, color.PixelWidth, color.PixelHeight);
        }


        internal sealed record PhotoTexture(byte[] Color, int Width, int Height) {
            private static long nextGpuId;
            private PhotoTexture broad;
            internal long GpuId { get; } = Interlocked.Increment(ref nextGpuId);
            internal LunarAtlasAssets.NasaAsset? DetailAsset { get; init; }
            internal byte[]? Tone { get; init; }

            internal PhotoTexture Broad => LazyInitializer.EnsureInitialized(ref broad, BuildBroad);

            private PhotoTexture BuildBroad() {
                // At about 10 km/post, the area average retains albedo and chroma on regional scales.
                const int width = 1024;
                if (Width <= width) return this;
                int height = Math.Max(1, Height * width / Width);
                var reduced = new byte[width * height * 3];
                for (int y = 0; y < height; y++) {
                    int top = y * Height / height, bottom = (y + 1) * Height / height;
                    for (int x = 0; x < width; x++) {
                        int left = x * Width / width, right = (x + 1) * Width / width;
                        int blue = 0, green = 0, red = 0;
                        for (int row = top; row < bottom; row++) {
                            int last = (row * Width + right) * 3;
                            for (int i = (row * Width + left) * 3; i < last; i += 3) {
                                blue += Color[i];
                                green += Color[i + 1];
                                red += Color[i + 2];
                            }
                        }
                        int count = (right - left) * (bottom - top);
                        int at = (y * width + x) * 3;
                        reduced[at] = (byte)((blue + count / 2) / count);
                        reduced[at + 1] = (byte)((green + count / 2) / count);
                        reduced[at + 2] = (byte)((red + count / 2) / count);
                    }
                }
                return new PhotoTexture(reduced, width, height);
            }
        }
        internal readonly record struct PhotoFrame(BitmapSource Unlit, BitmapSource Lit, bool UsedGpu = false, bool VectorBase = false,
            bool GpuSlopes = false, bool TriedSlopes = false);
    }
}
