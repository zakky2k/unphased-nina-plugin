// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

#nullable enable annotations

using System.Diagnostics;
using System.IO;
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
        int Width = 1024, int Height = 640, double Contrast = 1.25, double ShadowStrength = .7);

    public sealed record Policy(string Name, bool Fine, bool Edges, float ReachKm = 5, float PixelFloor = .5f,
        float? ReferenceMetres = null) {
        internal LunarShadowRelief.MarchSettings Settings => new(Fine, Edges, ReachKm, PixelFloor, ReferenceMetres / 1000);
    }

    public sealed record Plan(Scene[] Scenes, string[] Elevation, string[] Photos, string[] Caps, Policy[] Policies,
        int Repeats = 3, Site? Observer = null);

    private static readonly Site Prague = new(50.0755, 14.4378, 250);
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
    private sealed record PhotoResult(string Photo, double[] Milliseconds, double MedianMs,
        Difference? AgainstFirstPhoto, Difference? SlopeLightingAgainstCapsOff);
    private sealed record Combination(string Scene, string Elevation, string Caps, ShadowResult[] Shadows,
        PhotoResult[] Photos);
    private sealed record SceneInfo(Scene Preset, double SunAltitudeDegrees, double SunAzimuthDegrees,
        double ObserverAltitudeDegrees, double ProjectedMetresPerPixel, int VisiblePixels);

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
        var files = elevations.Concat(photos).Concat(caps.OfType<LunarAtlasAssets.PolarTier>().SelectMany(tier => tier.Caps))
            .OfType<LunarAtlasAssets.NasaAsset>().Select(asset => asset.Cache).Distinct().ToArray();
        var inputs = files.Select(file => new FileInfo(Path.Combine(source, file))).ToArray();
        foreach (var input in inputs)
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
        try {
            foreach (var input in inputs) input.CopyTo(Path.Combine(scratch, input.Name));
            LunarAtlasAssets.FolderPath = scratch;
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
                        results.Add(RenderCombination(plan, scene, frame, crop, shown, folder,
                            elevationId, capId, photos, offSlopes, offMasks));
                        File.WriteAllText(Path.Combine(output, "results.json"),
                            JsonSerializer.Serialize(new { Machine = Environment.MachineName, Observer = observer,
                                Renderer = typeof(LunarShadowRelief).Assembly.GetName().Version?.ToString(),
                                Inputs = inputs.Select(file => new { file.Name, file.Length, file.LastWriteTimeUtc }),
                                Scenes = scenes, Results = results }, Json));
                    }
                }
            }
        } finally {
            LunarElevation.Invalidate();
            LunarAtlasRenderer.InvalidateColor();
            LunarAtlasAssets.FolderPath = previousFolder;
            Directory.Delete(scratch, recursive: true);
        }
    }

    private static Combination RenderCombination(Plan plan, Scene scene, LunarProjection frame, Rect crop,
        bool[] shown, string folder, string elevationId, string capId, LunarAtlasAssets.NasaAsset?[] photos,
        Dictionary<string, byte[]> offSlopes, Dictionary<string, byte[]> offMasks) {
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
        byte[]? first = null;
        foreach (var photo in photos) {
            string id = Id(photo?.Cache ?? "bundled");
            LunarAtlasAssets.Select(false, photo);
            LunarAtlasRenderer.InvalidateColor();
            var time = Time(plan.Repeats, DrawPhoto);
            var scenePhoto = DrawPhoto();
            Save(scenePhoto.Unlit, folder, id + "-photo");
            Save(scenePhoto.Lit, folder, id + "-slopes");
            var unlit = Pixels(scenePhoto.Unlit);
            var slopes = Pixels(scenePhoto.Lit);
            first ??= unlit;
            if (capId == "off") offSlopes[id] = slopes;
            photoResults.Add(new PhotoResult(id, time, Median(time), Compare(unlit, first, shown, mask: false),
                offSlopes.TryGetValue(id, out var original) ? Compare(slopes, original, shown, mask: false) : null));
            foreach (var (policy, mask) in masks)
                Save(Compose(scene, scenePhoto, mask), folder, id + "-" + policy);

            LunarAtlasRenderer.PhotoFrame DrawPhoto() => LunarAtlasRenderer.RenderWithSlopeLighting(
                frame, crop, scene.Width, scene.Height, CancellationToken.None, nightVision: false,
                detail: true, contrast: scene.Contrast);
        }
        return new Combination(scene.Name, elevationId, capId, shadowResults, photoResults.ToArray());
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

    private static void Save(BitmapSource bitmap, string folder, string file) {
        using var stream = File.Create(Path.Combine(folder, file + ".png"));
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
