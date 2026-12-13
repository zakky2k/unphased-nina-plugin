// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

#nullable enable annotations

using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

[NonParallelizable, Apartment(ApartmentState.STA)]
public sealed class LunarRenderBenchmark {
    public sealed record Scene(string Name, DateTimeOffset Instant, double Latitude, double Longitude, double Zoom,
        int Width = 1024, int Height = 640, double Contrast = 1.25, double ShadowStrength = .7,
        bool? ExpectPolarColour = null, DateTimeOffset? SunInstant = null);

    public sealed record Policy(string Name, bool Fine, bool Edges, float ReachKm = 5, float PixelFloor = .5f,
        float? ReferenceMetres = null) {
        internal LunarShadowRelief.MarchSettings Settings => new(Fine, Edges, ReachKm, PixelFloor, ReferenceMetres / 1000);
    }

    public sealed record Plan(Scene[] Scenes, string[] Elevation, string[] Photos, string[] Caps, Policy[] Policies,
        int Repeats = 3, Site? Observer = null, string[]? Overlays = null, string[]? WacSectors = null);

    /// <summary>A photo cache, optionally with a polar colour map laid over the caps.</summary>
    private sealed record PhotoVariant(LunarAtlasAssets.NasaAsset? Asset, string Id, string Overlay) {
        internal static PhotoVariant Plain(LunarAtlasAssets.NasaAsset? asset) =>
            new(asset, LunarRenderBenchmark.Id(asset?.Cache ?? "bundled"), "");
        internal static PhotoVariant WithOverlay(LunarAtlasAssets.NasaAsset? asset, string overlay) =>
            new(asset, LunarRenderBenchmark.Id(asset?.Cache ?? "bundled") + "+" + overlay, overlay);
    }

    private static readonly Site Prague = new(50.0755, 14.4378, 250);
    private const string WacColourOnly = "wac-sectors-152";
    private const string WacWithDetail = "wac-sectors-best";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static readonly Policy[] Policies = [
        new("coarse", false, false), new("coarse-edges", false, true),
        new("fine", true, false), new("fine-edges", true, true),
        new("fine-2p5km-edges", true, true, ReachKm: 2.5f)
    ];

    private static readonly Plan DefaultPlan = new([
        new("hermite-a", new(2027, 3, 18, 19, 0, 0, TimeSpan.Zero), 87.9403, -51.0219, 48),
        new("copernicus", new(2026, 1, 27, 12, 0, 0, TimeSpan.Zero), 9.62, -20.08, 12)
    ], ["elevation-64.tiles"], ["color-2019-full.tiles", "color-2025-full.tiles"],
        ["off", "polar-120", "polar-60"], Policies);

    private sealed record Difference(double Mean, double PctAtLeast16, double PctAtLeast32, int Darker, int Lighter);
    private sealed record ShadowResult(string Policy, double[] Milliseconds, double MedianMs, long Rays, long Probes,
        long EarlyExits, int EdgePixels, Difference? AgainstCoarse, Difference? AgainstReference, Difference? AgainstCapsOff);
    private sealed record PhotoResult(string Photo, string Overlay, double[] Milliseconds, double MedianMs,
        Difference? AgainstFirstPhoto, Difference? SlopeLightingAgainstCapsOff, bool SameBytesAsNoOverlay,
        int PolarPixels, double MeanPolarWeight, double MaxPolarWeight, Difference? AgainstNoOverlay);
    private sealed record Combination(string Scene, string Elevation, string Caps, ShadowResult[] Shadows,
        PhotoResult[] Photos);
    private sealed record SceneInfo(Scene Preset, double SunAltitudeDegrees, double SunAzimuthDegrees,
        double ObserverAltitudeDegrees, double ProjectedMetresPerPixel, int VisiblePixels);

    [Test]
    public void PolarPhotoSamplesPixelCentresAcrossTilesAndLeavesHolesAndTheSouthAlone() {
        string previous = LunarAtlasAssets.FolderPath;
        string scratch = Path.Combine(Path.GetTempPath(), "unphased-polar-photo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        LunarAtlasAssets.FolderPath = scratch;
        const string key = "test-north";
        try {
            File.WriteAllText(LunarPolarPhoto.SidecarPath(key), """
                {"format":"unphased-polar-photo-v1","key":"test-north","width":4,"height":4,"tileSize":2,
                 "geometry":{"mapScaleKm":0.1,"centreColumn":2,"centreRow":1.5,"orientation":"identity",
                             "north":true,"matrix":{"a":1,"b":0,"c":0,"d":1}},
                 "coverageLatitudeDegrees":60,"blendFromDegrees":68,"blendToDegrees":72,"colourMatch":{"gains":[1,1,1]}}
                """);
            using (var zip = ZipFile.Open(LunarPolarPhoto.CachePath(key), ZipArchiveMode.Create)) {
                for (int tileY = 0; tileY < 2; tileY++)
                    for (int tileX = 0; tileX < 2; tileX++) {
                        var bytes = new byte[16];
                        for (int pixel = 0; pixel < 4; pixel++) {
                            bytes[pixel * 4] = tileX == 1 ? (byte)200 : (byte)0;
                            bytes[pixel * 4 + 2] = tileX == 0 ? (byte)100 : (byte)0;
                            bytes[pixel * 4 + 3] = tileX == 0 && tileY == 1 ? (byte)0 : (byte)255;
                        }
                        var bitmap = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, bytes, 8);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using var png = new MemoryStream();
                        encoder.Save(png);
                        png.Position = 0;
                        using var tile = zip.CreateEntry($"{tileX}-{tileY}").Open();
                        png.CopyTo(tile);
                    }
            }
            using var photo = LunarPolarPhoto.OpenRequired(key);
            Assert.That(photo.TrySample(90, 0, out float red, out float green, out float blue, out float weight));
            Assert.That((red, green, blue, weight), Is.EqualTo((50f, 0f, 100f, 1f)));
            double latitude = 90 - 2 * Math.Atan(.1 / (2 * LunarAtlasGeometry.RadiusKm)) * 180 / Math.PI;
            Assert.That(photo.TrySample(latitude, 0, out red, out green, out blue, out weight));
            Assert.That(blue, Is.EqualTo(200f).Within(.001f));
            Assert.That(red, Is.EqualTo(0f).Within(.001f));
            Assert.That(weight, Is.EqualTo(.5f).Within(.001f));
            Assert.That(photo.TrySample(-90, 0, out _, out _, out _, out weight), Is.False);
            Assert.That(weight, Is.Zero);
        } finally {
            LunarAtlasAssets.FolderPath = previous;
            Directory.Delete(scratch, recursive: true);
        }
    }

    [Test]
    public void DefaultBenchmarkPolicyMatchesProduction() {
        var scene = DefaultPlan.Scenes[1];
        var frame = new LunarProjection(LunarAtlasGeometry.Calculate(scene.Instant.AddDays(1), Prague), horizonUp: false);
        Assert.That(frame.TryProject(LunarProjection.Direction(scene.Latitude, scene.Longitude), out var centre), Is.True);
        var crop = new Rect(centre.X - .01, centre.Y - .01, .02, .02);
        var grid = new LunarElevation.HeightGrid(Enumerable.Range(0, 256).Select(i => 10f + i % 5).ToArray(), 32, 8);
        var counters = new LunarShadowRelief.MarchCounters();
        BitmapSource Draw(LunarShadowRelief.MarchSettings? settings, LunarShadowRelief.MarchCounters? stats) =>
            LunarShadowRelief.Render(frame, crop, 64, 64, CancellationToken.None, refineEdges: true, grid: grid,
                includeSlope: false, grazingSunlight: true, march: settings, counters: stats);
        var production = Pixels(Draw(null, null));
        var benchmark = Pixels(Draw(new(), counters));
        Assert.That(counters.Probes, Is.GreaterThan(0));
        Assert.That(benchmark, Is.EqualTo(production));
    }

    [Test, Explicit("Renders fixed scenes from installed Atlas caches. Set UNPHASED_LUNAR_BENCH_OUTPUT to a fresh output directory.")]
    public void RenderLunarBenchmark() {
        string? config = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_BENCH_PLAN");
        var plan = config == null ? DefaultPlan : JsonSerializer.Deserialize<Plan>(File.ReadAllText(config), Json)
            ?? throw new InvalidDataException("The benchmark plan is empty.");
        Validate(plan);
        string output = Path.GetFullPath(Environment.GetEnvironmentVariable("UNPHASED_LUNAR_BENCH_OUTPUT")
            ?? throw new InvalidOperationException("Set UNPHASED_LUNAR_BENCH_OUTPUT to a fresh output directory."));
        string previousFolder = LunarAtlasAssets.FolderPath;
        string source = Path.GetFullPath(Environment.GetEnvironmentVariable("UNPHASED_ATLAS_CACHE_FIXTURES") ?? previousFolder);
        var elevations = plan.Elevation.Select(key => Asset(key, LunarAtlasAssets.ElevationOptions)).ToArray();
        var photos = plan.Photos.Select(key => Asset(key, LunarAtlasAssets.PhotoOptions)).ToArray();
        var caps = plan.Caps.Select(key => key == "off" ? null : LunarAtlasAssets.PolarTiers.Single(tier => tier.Key == key)).ToArray();
        var overlays = plan.Overlays ?? Array.Empty<string>();
        var wacProducts = (plan.WacSectors ?? Array.Empty<string>()).Select(key =>
            LunarWacPhoto.Products.Single(product => product.Key == key)).ToArray();
        var wacVariants = new List<string>();
        if (wacProducts.Any(product => product.Pitch == 152)) wacVariants.Add(WacColourOnly);
        if (wacProducts.Any(product => product.Pitch == 304)) wacVariants.Add(WacWithDetail);
        string overlaySource = Path.GetFullPath(Environment.GetEnvironmentVariable("UNPHASED_LUNAR_BENCH_OVERLAYS") ?? source);
        var files = elevations.Concat(photos).Concat(caps.OfType<LunarAtlasAssets.PolarTier>().SelectMany(tier => tier.Caps))
            .OfType<LunarAtlasAssets.NasaAsset>().Select(asset => asset.Cache).Distinct();
        var inputs = files.Select(file => new FileInfo(Path.Combine(source, file)))
            .Concat(overlays.SelectMany(key => new[] { key + ".tiles", key + ".json" })
                .Select(file => new FileInfo(Path.Combine(overlaySource, file)))).ToArray();
        var wacInputs = wacProducts.Select(product => {
            var prepared = new FileInfo(Path.Combine(overlaySource, product.Key + ".tiles"));
            return prepared.Exists ? prepared : new FileInfo(Path.Combine(overlaySource, Path.GetFileName(product.InstalledPath)));
        }).ToArray();
        foreach (var input in inputs.Concat(wacInputs))
            Assert.That(input.Exists, $"Missing benchmark cache: {input.FullName}");
        Assert.That(!Directory.Exists(output) || !Directory.EnumerateFileSystemEntries(output).Any(),
            "Use a fresh benchmark output directory.");
        Directory.CreateDirectory(output);
        var observer = plan.Observer ?? Prague;
        File.WriteAllText(Path.Combine(output, "plan.json"), JsonSerializer.Serialize(plan with { Observer = observer }, Json));

        string scratch = Path.Combine(Path.GetTempPath(), "unphased-lunar-benchmark-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        var scenes = new List<SceneInfo>();
        var results = new List<Combination>();
        var polar = new Dictionary<string, LunarPolarPhoto>();
        try {
            foreach (var input in inputs) input.CopyTo(Path.Combine(scratch, input.Name));
            LunarAtlasAssets.FolderPath = scratch;
            for (int i = 0; i < wacProducts.Length; i++) {
                LunarPolarPhoto.VerifyInstalledArchive(wacInputs[i].FullName, CancellationToken.None, wacProducts[i]);
                File.Copy(wacInputs[i].FullName, wacProducts[i].InstalledPath);
            }
            foreach (var key in overlays) {
                var photo = key == LunarRegionalPhoto.NativeKaguya.Key
                    ? LunarPolarPhoto.OpenRegional(LunarPolarPhoto.CachePath(key), LunarRegionalPhoto.NativeKaguya)
                    : LunarPolarPhoto.OpenRequired(key, allowRegional: true);
                polar.Add(key, photo);
                TestContext.Progress.WriteLine("Polar overlay " + photo.Description);
            }
            var variants = photos.SelectMany(photo => new[] { PhotoVariant.Plain(photo) }
                .Concat(overlays.Concat(wacVariants).Select(key => PhotoVariant.WithOverlay(photo, key)))).ToArray();
            foreach (var cap in caps.OfType<LunarAtlasAssets.PolarTier>()) {
                using var terrain = LunarPolarTerrain.TryOpen(cap);
                Assert.That(terrain, Is.Not.Null, $"Could not open {cap.Name}.");
            }
            foreach (var photo in photos.OfType<LunarAtlasAssets.NasaAsset>())
                Assert.That(LunarAtlasAssets.ReadPhoto(photo), Is.Not.Null, $"Could not open {photo.Cache}.");
            foreach (var elevation in elevations.OfType<LunarAtlasAssets.NasaAsset>()) {
                if (elevation.Tiled) {
                    using var reader = new LunarRasterCache.Reader(elevation.Path, elevation.Width, elevation.Height, true);
                } else {
                    LunarElevation.ReadZlibGrid(elevation.Path, elevation.Width);
                }
            }
            foreach (var scene in plan.Scenes) {
                var geometry = LunarAtlasGeometry.Calculate(scene.Instant, observer);
                // A fixed-view A/B can replay the Sun direction while preserving every viewport sample.
                if (scene.SunInstant is { } sunInstant)
                    geometry = geometry with { Sun = LunarAtlasGeometry.Calculate(sunInstant, observer).Sun };
                var frame = new LunarProjection(geometry, horizonUp: false);
                var target = LunarProjection.Direction(scene.Latitude, scene.Longitude);
                Assert.That(frame.TryProject(target, out var centre), $"Target is behind the limb in {scene.Name}.");
                double height = 2 / scene.Zoom, width = height * scene.Width / scene.Height;
                var crop = new Rect(centre.X - width / 2, centre.Y - height / 2, width, height);
                var shown = VisiblePixels(scene, frame, crop);
                double longitude = scene.Longitude * Math.PI / 180;
                var east = new Vector3((float)-Math.Sin(longitude), (float)Math.Cos(longitude), 0);
                float sunAzimuth = MathF.Atan2(Vector3.Dot(geometry.Sun, east),
                    Vector3.Dot(geometry.Sun, Vector3.Cross(target, east))) * 180 / MathF.PI;
                var info = new SceneInfo(scene, Altitude(target, geometry.Sun), (sunAzimuth + 360) % 360,
                    Altitude(target, geometry.Observer), height / scene.Height * LunarAtlasGeometry.RadiusKm * 1000,
                    shown.Count(visible => visible));
                scenes.Add(info);
                TestContext.Progress.WriteLine($"{scene.Name}: Sun {info.SunAltitudeDegrees:F2}°, observer {info.ObserverAltitudeDegrees:F2}°, "
                    + $"{info.ProjectedMetresPerPixel:F0} projected m/px, {info.VisiblePixels} on-disc pixels");
                foreach (var elevation in elevations) {
                    LunarAtlasAssets.Select(true, elevation);
                    var offSlopes = new Dictionary<string, byte[]>();
                    var offMasks = new Dictionary<string, byte[]>();
                    foreach (var cap in caps.OrderBy(tier => tier != null)) {
                        LunarAtlasAssets.SelectPolar(cap);
                        LunarElevation.Invalidate();
                        string elevationId = Id(elevation?.Cache ?? "bundled");
                        string capId = cap?.Key ?? "off";
                        string folder = Path.Combine(output, scene.Name, elevationId, capId);
                        Directory.CreateDirectory(folder);
                        if (Environment.GetEnvironmentVariable("UNPHASED_LIGHTING_EVIDENCE") == "1")
                            SaveFootprint(scene, frame, crop, geometry.Sun, cap, folder);
                        results.Add(RenderCombination(plan, scene, frame, crop, shown, folder,
                            elevationId, capId, variants, polar, offSlopes, offMasks));
                        File.WriteAllText(Path.Combine(output, "results.json"),
                            JsonSerializer.Serialize(new { Machine = Environment.MachineName, Observer = observer,
                                Renderer = typeof(LunarShadowRelief).Assembly.GetName().Version?.ToString(),
                                Inputs = inputs.Concat(wacInputs).Select(file => new { file.Name, file.Length, file.LastWriteTimeUtc }),
                                OverlayManifests = overlays.ToDictionary(key => key, key =>
                                    JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(LunarPolarPhoto.SidecarPath(key)))),
                                Scenes = scenes, Results = results }, Json));
                    }
                }
            }
        } finally {
            foreach (var photo in polar.Values) photo.Dispose();
            LunarElevation.Invalidate();
            LunarAtlasRenderer.InvalidateColor();
            LunarAtlasAssets.FolderPath = previousFolder;
            Directory.Delete(scratch, recursive: true);
        }
    }

    [Test, Explicit("Compare one native Kaguya illumination pilot with the Ortho cache using the Atlas renderer.")]
    public void RenderTimaeusIlluminationPilot() {
        string fixtures = Environment.GetEnvironmentVariable("UNPHASED_TIMAEUS_FIXTURES")
            ?? throw new InvalidOperationException("Set UNPHASED_TIMAEUS_FIXTURES to the prepared cache pair.");
        string output = Environment.GetEnvironmentVariable("UNPHASED_TIMAEUS_OUTPUT")
            ?? throw new InvalidOperationException("Set UNPHASED_TIMAEUS_OUTPUT to the render folder.");
        Directory.CreateDirectory(output);
        const double latitude = 63, longitude = 3, zoom = 31.01;
        const int width = 1440, height = 760;
        var dates = new[] { ("waxing", 20), ("full", 24), ("waning", 28) };
        var instants = dates.Select(date => (date.Item1, Instant: new DateTimeOffset(2026, 11, date.Item2, 18, 45, 0, TimeSpan.Zero))).ToArray();
        var camera = LunarAtlasGeometry.Calculate(instants[^1].Instant, Prague);
        var reference = new LunarProjection(camera, horizonUp: false);
        var target = LunarProjection.Direction(latitude, longitude);
        Assert.That(reference.TryProject(target, out var centre), Is.True);
        double cropHeight = 2 / zoom, cropWidth = cropHeight * width / height;
        var crop = new Rect(centre.X - cropWidth / 2, centre.Y - cropHeight / 2, cropWidth, cropHeight);
        var east = Vector3.UnitZ;
        east = Vector3.Normalize(Vector3.Cross(east, target));
        var north = Vector3.Cross(target, east);
        var imageDates = new List<object>();
        var masks = new Dictionary<string, BitmapSource>();
        var originalFolder = LunarAtlasAssets.FolderPath;
        try {
            foreach (string variant in new[] { "ortho", "fused" }) {
                LunarAtlasAssets.FolderPath = Path.Combine(fixtures, variant);
                var colour = LunarAtlasAssets.PhotoOptions.Single(asset => asset.Cache == "color-2025-full.tiles");
                var elevation = LunarAtlasAssets.ElevationOptions.Single(asset => asset.Cache == "elevation-64.tiles");
                LunarAtlasAssets.Select(false, colour);
                LunarAtlasAssets.Select(true, elevation);
                LunarAtlasRenderer.InvalidateColor();
                LunarElevation.Invalidate();
                using var regional = new LunarKaguyaPhoto(null);
                foreach (var cell in new[] { new LunarKaguyaProduct(0, 63), new(0, 66), new(3, 63), new(3, 66) })
                    Assert.That(regional.OpenProduct(cell), Is.Not.Null, cell.Key);
                using var wac = LunarWacPhoto.OpenInstalled();
                Assert.That(wac, Is.Not.Null);
                foreach (var (phase, instant) in instants) {
                    var ephemeris = LunarAtlasGeometry.Calculate(instant, Prague);
                    var frame = new LunarProjection(camera with { Sun = ephemeris.Sun }, horizonUp: false);
                    var scene = new Scene(phase, instant, latitude, longitude, zoom, width, height,
                        Contrast: 1.10, ShadowStrength: 1);
                    if (!masks.TryGetValue(phase, out var mask)) {
                        mask = LunarShadowRelief.Render(frame, crop, width, height, CancellationToken.None,
                            refineEdges: true, includeSlope: false, grazingSunlight: true,
                            march: new Policy("fine-edges", true, true).Settings);
                        masks.Add(phase, mask);
                        Save(mask, output, phase + "-shadow");
                        double altitude = Altitude(target, ephemeris.Sun);
                        double azimuth = (Math.Atan2(Vector3.Dot(ephemeris.Sun, east), Vector3.Dot(ephemeris.Sun, north))
                            * 180 / Math.PI + 360) % 360;
                        imageDates.Add(new { Phase = phase, Instant = instant, ephemeris.IlluminatedFraction,
                            SunAltitude = altitude, SunAzimuth = azimuth });
                    }
                    var photograph = LunarAtlasRenderer.RenderWithSlopeLighting(frame, crop, width, height,
                        CancellationToken.None, nightVision: false, detail: true, contrast: scene.Contrast,
                        regionalPhoto: regional, wacPhoto: wac, daySideDetail: true,
                        blend: LunarPhotoBlend.AtZoom(zoom, colour: 1, luminosity: .5, detail: 1));
                    Save(photograph.Unlit, output, variant + "-" + phase + "-unlit");
                    Save(Compose(scene, photograph, mask), output, variant + "-" + phase);
                    TestContext.Progress.WriteLine($"Rendered {variant}, {phase} at {instant:u}.");
                }
            }
            using (var points = new BinaryWriter(File.Create(Path.Combine(fixtures, "coordinates.bin")))) {
                for (int y = 0; y < height; y++) {
                    for (int x = 0; x < width; x++) {
                        if (!reference.TryNormalAt((float)(crop.X + (x + .5) * crop.Width / width),
                            (float)(crop.Y + (y + .5) * crop.Height / height), out var normal, out _)) {
                            points.Write(float.NaN);
                            points.Write(float.NaN);
                            continue;
                        }
                        points.Write((float)(Math.Atan2(normal.Y, normal.X) * 180 / Math.PI));
                        points.Write((float)(Math.Asin(Math.Clamp(normal.Z, -1, 1)) * 180 / Math.PI));
                    }
                }
            }
            File.WriteAllText(Path.Combine(output, "scenes.json"), JsonSerializer.Serialize(new {
                Latitude = latitude, Longitude = longitude, Zoom = zoom, Width = width, Height = height,
                CameraInstant = instants[^1].Instant, Elevation = "64 ppd", ShadowStrength = 1,
                Phases = imageDates
            }, Json));
        } finally {
            LunarElevation.Invalidate();
            LunarAtlasRenderer.InvalidateColor();
            LunarAtlasAssets.FolderPath = originalFolder;
        }
    }

    private static Combination RenderCombination(Plan plan, Scene scene, LunarProjection frame, Rect crop,
        bool[] shown, string folder, string elevationId, string capId, PhotoVariant[] variants,
        Dictionary<string, LunarPolarPhoto> polar, Dictionary<string, byte[]> offSlopes,
        Dictionary<string, byte[]> offMasks) {
        var masks = new Dictionary<string, BitmapSource>();
        var timings = new Dictionary<string, double[]>();
        var counts = new Dictionary<string, LunarShadowRelief.MarchCounters>();
        foreach (var policy in plan.Policies) {
            var measured = Time(plan.Repeats, () => RenderMask(null));
            var counters = new LunarShadowRelief.MarchCounters();
            var mask = RenderMask(counters);
            masks.Add(policy.Name, mask);
            timings.Add(policy.Name, measured);
            counts.Add(policy.Name, counters);
            Save(mask, folder, "mask-" + policy.Name);
            TestContext.Progress.WriteLine($"{scene.Name}/{elevationId}/{capId}/{policy.Name} "
                + $"{Median(measured):F0} ms, {counters.Probes} probes, {counters.EdgePixels} edge pixels");

            BitmapSource RenderMask(LunarShadowRelief.MarchCounters? stats) => LunarShadowRelief.Render(
                frame, crop, scene.Width, scene.Height, CancellationToken.None, refineEdges: true, includeSlope: false,
                grazingSunlight: true, march: policy.Settings, counters: stats);
        }

        var maskPixels = masks.ToDictionary(pair => pair.Key, pair => Pixels(pair.Value));
        var shadowResults = plan.Policies.Select(policy => {
            var pixels = maskPixels[policy.Name];
            var counters = counts[policy.Name];
            var time = timings[policy.Name];
            string? coarse = plan.Policies.FirstOrDefault(candidate => !candidate.Fine &&
                candidate.ReferenceMetres == null && candidate.Edges == policy.Edges)?.Name;
            string? reference = plan.Policies.Where(candidate => candidate.ReferenceMetres.HasValue &&
                candidate.Edges == policy.Edges).OrderBy(candidate => candidate.ReferenceMetres).FirstOrDefault()?.Name;
            Difference? coarseDiff = coarse != null ? Compare(pixels, maskPixels[coarse], shown, mask: true) : null;
            Difference? referenceDiff = reference != null ? Compare(pixels, maskPixels[reference], shown, mask: true) : null;
            if (capId == "off") offMasks[policy.Name] = pixels;
            return new ShadowResult(policy.Name, time, Median(time), counters.Rays, counters.Probes,
                counters.EarlyExits, counters.EdgePixels, coarseDiff, referenceDiff,
                offMasks.TryGetValue(policy.Name, out var off) ? Compare(pixels, off, shown, mask: true) : null);
        }).ToArray();

        var photoResults = new List<PhotoResult>();
        var plainUnlit = new Dictionary<string, byte[]>();
        byte[]? first = null;
        foreach (var variant in variants) {
            string id = variant.Id;
            string baseId = id.Contains('+') ? id[..id.IndexOf('+')] : id;
            LunarAtlasAssets.Select(false, variant.Asset);
            LunarAtlasRenderer.InvalidateColor();
            var overlay = polar.GetValueOrDefault(variant.Overlay);
            bool regional = overlay?.IsRegional == true;
            using var wac = variant.Overlay is WacColourOnly or WacWithDetail
                ? LunarWacPhoto.OpenInstalled(colourOnly: variant.Overlay == WacColourOnly) : null;
            var contribution = overlay == null && wac == null ? null : new byte[scene.Width * scene.Height * 4];
            var time = Time(plan.Repeats, () => DrawPhoto(null));
            var scenePhoto = DrawPhoto(contribution);
            Save(scenePhoto.Unlit, folder, id + "-photo");
            Save(scenePhoto.Lit, folder, id + "-slopes");
            var unlit = Pixels(scenePhoto.Unlit);
            var slopes = Pixels(scenePhoto.Lit);
            first ??= unlit;
            plainUnlit.TryAdd(baseId, unlit);
            if (capId == "off") offSlopes[id] = slopes;
            bool sameBytes = true;
            int polarPixels = 0, visiblePixels = shown.Count(visible => visible), changedOutsideOverlay = 0;
            double weightSum = 0, weightMax = 0;
            if (contribution != null) {
                Save(Contribution(contribution, scene), folder, id + "-polar-weight");
                sameBytes = unlit.AsSpan().SequenceEqual(plainUnlit[baseId]);
                for (int i = 0; i < shown.Length; i++) {
                    if (!shown[i]) continue;
                    byte weight = contribution[i * 4];
                    if (weight > 0) polarPixels++;
                    else if (!unlit.AsSpan(i * 4, 4).SequenceEqual(plainUnlit[baseId].AsSpan(i * 4, 4)))
                        changedOutsideOverlay++;
                    weightSum += weight;
                    weightMax = Math.Max(weightMax, weight);
                }
                // An overlay that reaches nowhere has to be inert: where its weight is zero the render
                // must come out of the same bytes as the plain photo, or the control view proves nothing.
                Assert.That(changedOutsideOverlay, Is.Zero, $"{id} changed on-disc pixels at zero weight.");
                if (weightMax == 0) Assert.That(sameBytes, Is.True, $"{id} changed a zero-coverage render.");
                if (scene.ExpectPolarColour is { } expected)
                    Assert.That(polarPixels > 0, Is.EqualTo(expected), $"{id} coverage in {scene.Name}");
            }
            photoResults.Add(new PhotoResult(id, variant.Overlay, time, Median(time),
                Compare(unlit, first, shown, mask: false),
                offSlopes.TryGetValue(id, out var original) ? Compare(slopes, original, shown, mask: false) : null,
                sameBytes, polarPixels, weightSum / visiblePixels / 255, weightMax / 255,
                Compare(unlit, plainUnlit[baseId], shown, mask: false)));
            foreach (var (policy, mask) in masks)
                Save(Compose(scene, scenePhoto, mask), folder, id + "-" + policy);
            TestContext.Progress.WriteLine($"{scene.Name}/{elevationId}/{capId}/{id} photo {Median(time):F0} ms, "
                + $"{polarPixels} polar pixels, mean weight {weightSum / visiblePixels / 255:F3}, "
                + $"max weight {weightMax / 255:F2}");

            LunarAtlasRenderer.PhotoFrame DrawPhoto(byte[]? diagnostic) => LunarAtlasRenderer.RenderWithSlopeLighting(
                frame, crop, scene.Width, scene.Height, CancellationToken.None, nightVision: false,
                detail: true, contrast: scene.Contrast, polarPhoto: regional ? null : overlay,
                polarContribution: diagnostic, regionalPhoto: regional ? overlay : null, wacPhoto: wac);
        }
        return new Combination(scene.Name, elevationId, capId, shadowResults, photoResults.ToArray());
    }

    // Export independent geometric coverage outside the measured render passes.
    private static void SaveFootprint(Scene scene, LunarProjection frame, Rect crop, Vector3 sun,
                                      LunarAtlasAssets.PolarTier? cap, string folder) {
        using var terrain = cap == null ? null : LunarPolarTerrain.TryOpen(cap);
        if (cap != null) Assert.That(terrain, Is.Not.Null, "Polar DEM did not open.");
        var valid = new byte[scene.Width * scene.Height];
        var daylight = new byte[valid.Length];
        int covered = 0;
        for (int i = 0; i < valid.Length; i++) {
            if (!frame.TryNormalAt((float)(crop.X + (i % scene.Width + .5) * crop.Width / scene.Width),
                    (float)(crop.Y + (i / scene.Width + .5) * crop.Height / scene.Height), out var n, out _)) continue;
            valid[i] = 255;
            if (Vector3.Dot(n, sun) > 0) daylight[i] = 255;
            if (terrain == null) continue;
            double lat = Math.Asin(Math.Clamp(n.Z, -1, 1)) * 180 / Math.PI;
            double lon = Math.Atan2(n.Y, n.X) * 180 / Math.PI;
            if (LunarPolarTerrain.BlendWeight((float)lat) > 0 && float.IsFinite(terrain.Sample(lat, lon))) covered++;
        }
        BitmapSource Mask(byte[] bytes) => BitmapSource.Create(scene.Width, scene.Height, 96, 96,
            PixelFormats.Gray8, null, bytes, scene.Width);
        Save(Mask(valid), folder, "valid");
        Save(Mask(daylight), folder, "daylight");
        File.WriteAllText(Path.Combine(folder, "geometry.json"), JsonSerializer.Serialize(new {
            crop = new[] { crop.X, crop.Y, crop.Width, crop.Height }, polarPixels = covered,
            sun = new[] { sun.X, sun.Y, sun.Z }, horizonUp = false }, Json));
    }

    private static bool[] VisiblePixels(Scene scene, LunarProjection frame, Rect crop) {
        var shown = new bool[scene.Width * scene.Height];
        for (int y = 0; y < scene.Height; y++)
            for (int x = 0; x < scene.Width; x++)
                shown[y * scene.Width + x] = frame.TryNormalAt(
                    (float)(crop.X + (x + .5) * crop.Width / scene.Width),
                    (float)(crop.Y + (y + .5) * crop.Height / scene.Height), out _, out _);
        return shown;
    }

    private static Difference Compare(byte[] actual, byte[] reference, bool[] shown, bool mask) {
        long sum = 0;
        int count = 0, p16 = 0, p32 = 0, darker = 0, lighter = 0;
        for (int i = 0; i < shown.Length; i++) {
            if (!shown[i]) continue;
            int p = i * 4;
            int difference = mask ? Math.Abs(actual[p + 3] - reference[p + 3])
                : Math.Max(Math.Abs(actual[p] - reference[p]),
                    Math.Max(Math.Abs(actual[p + 1] - reference[p + 1]), Math.Abs(actual[p + 2] - reference[p + 2])));
            sum += difference;
            count++;
            if (difference >= 16) p16++;
            if (difference >= 32) p32++;
            if (mask && actual[p + 3] >= 128 && reference[p + 3] < 128) darker++;
            if (mask && actual[p + 3] < 128 && reference[p + 3] >= 128) lighter++;
        }
        return new Difference((double)sum / count, 100.0 * p16 / count, 100.0 * p32 / count, darker, lighter);
    }

    /// <summary>
    /// The polar map's own weight per pixel as an opaque grayscale frame, so a run can show where the
    /// overlay actually drove the colour and how it fades out around holes and at the blend edge.
    /// </summary>
    private static BitmapSource Contribution(byte[] data, Scene scene) {
        var bitmap = BitmapSource.Create(scene.Width, scene.Height, 96, 96, PixelFormats.Bgra32, null, data,
            scene.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static BitmapSource Compose(Scene scene, LunarAtlasRenderer.PhotoFrame photo, BitmapSource mask) {
        var bounds = new Rect(0, 0, scene.Width, scene.Height);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) {
            dc.DrawRectangle(Brushes.Black, null, bounds);
            dc.DrawImage(photo.Unlit, bounds);
            dc.PushOpacity(scene.ShadowStrength);
            dc.DrawImage(photo.Lit, bounds);
            dc.Pop();
            dc.PushOpacity(scene.ShadowStrength);
            dc.DrawImage(mask, bounds);
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(scene.Width, scene.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static byte[] Pixels(BitmapSource bitmap) {
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    private static void Save(BitmapSource bitmap, string folder, string file) {        using var stream = File.Create(Path.Combine(folder, file + ".png"));
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        png.Save(stream);
    }

    private static double[] Time<T>(int repeats, Func<T> render) {
        render();
        var samples = new double[repeats];
        for (int i = 0; i < repeats; i++) {
            var start = Stopwatch.GetTimestamp();
            render();
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        return samples;
    }

    private static double Median(double[] samples) {
        var sorted = samples.Order().ToArray();
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    private static LunarAtlasAssets.NasaAsset? Asset(string key, LunarAtlasAssets.NasaAsset[] options) =>
        key == "bundled" ? null : options.Single(asset => asset.Cache == key);

    private static string Id(string key) => Path.GetFileNameWithoutExtension(key);
    private static double Altitude(Vector3 normal, Vector3 direction) =>
        Math.Asin(Math.Clamp(Vector3.Dot(normal, direction), -1, 1)) * 180 / Math.PI;

    private static void Validate(Plan plan) {
        Assert.That(plan.Repeats, Is.InRange(1, 20));
        Assert.That(plan.Scenes, Is.Not.Empty);
        Assert.That(plan.Elevation, Is.Not.Empty.And.Unique);
        Assert.That(plan.Photos, Is.Not.Empty.And.Unique);
        Assert.That(plan.Caps, Is.Not.Empty.And.Unique);
        var overlays = plan.Overlays ?? Array.Empty<string>();
        Assert.That(overlays, Is.Unique);
        foreach (string overlay in overlays) Assert.That(overlay, Does.Match("^[a-z0-9][a-z0-9-]*$"));
        Assert.That(overlays.Intersect(new[] { WacColourOnly, WacWithDetail }), Is.Empty);
        Assert.That(plan.WacSectors ?? Array.Empty<string>(), Is.Unique);
        Assert.That(plan.Policies, Is.Not.Empty);
        if (plan.Observer is { } site) {
            Assert.That(site.Lat, Is.InRange(-90, 90));
            Assert.That(site.Lon, Is.InRange(-180, 180));
        }
        foreach (var names in new[] { plan.Scenes.Select(scene => scene.Name), plan.Policies.Select(policy => policy.Name) }) {
            Assert.That(names, Is.Unique);
            foreach (string name in names) Assert.That(name, Does.Match("^[a-z0-9][a-z0-9-]*$"));
        }
        foreach (var scene in plan.Scenes) {
            Assert.That(scene.Width, Is.InRange(16, 4096));
            Assert.That(scene.Height, Is.InRange(16, 4096));
            Assert.That(scene.Zoom, Is.InRange(1, 200));
            Assert.That(scene.Latitude, Is.InRange(-90, 90));
            Assert.That(scene.Longitude, Is.InRange(-180, 360));
            Assert.That(scene.ShadowStrength, Is.InRange(0, 1));
            Assert.That(scene.Contrast, Is.InRange(.1, 4));
        }
        foreach (var policy in plan.Policies) {
            Assert.That(policy.ReachKm, Is.InRange(.01, 50));
            Assert.That(policy.PixelFloor, Is.InRange(0, 4));
            if (policy.ReferenceMetres is { } metres) Assert.That(metres, Is.InRange(5, 500));
        }
    }
}
