// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

// A session belongs to one cache revision. The dock scheduler serializes its frames.
internal sealed class MarsRenderer : IDisposable {
    internal enum ShadowPrecision { Standard, Cell, Fine }
    internal sealed record Options(double Zoom, double Colour, double Shadow, LunarPhotoTone.Grade Grade,
        bool Night, bool Gpu, bool Full, string[] Hidden, bool Moving = false,
        bool Relief = true, bool CastShadows = true, float NightPassthrough = .2f,
        ShadowPrecision Precision = ShadowPrecision.Standard, LunarGlobeView? Camera = null);
    internal sealed record Frame(BitmapSource Image, bool UsedGpu, int TerrainUsed = 0,
        bool GlobalGpu = false, bool RegionalGpu = false, ViewerStagePath ShadowPath = default) {
        internal ShadowPrecision Precision { get; init; }
        internal string Adapter { get; init; }
        internal byte[] GlobalOcclusion { get; init; }
        internal byte[] RegionalOcclusion { get; init; }
    }
    internal const float Radius = 3396.19f;
    private const float Degrees = 180 / MathF.PI;
    private const float Grazing = .035f;
    internal MarsCache Cache { get; }
    internal AtlasOverlaySnapshot.Layer[] Overlays { get; }
    private static readonly Lazy<AtlasOverlaySnapshot.Layer[]> Catalogue = new(() => {
        using var asset = typeof(MarsRenderer).Assembly.GetManifestResourceStream("Mars.Overlays.gz")
            ?? throw new InvalidDataException("Missing Mars catalogue.");
        using var compressed = new System.IO.Compression.GZipStream(asset, System.IO.Compression.CompressionMode.Decompress);
        using var json = new MemoryStream();
        compressed.CopyTo(json);
        json.Position = 0;
        return AtlasOverlaySnapshot.Read(json, "mars");
    });

    internal static AtlasOverlaySnapshot.Layer[] WithCatalogue(AtlasOverlaySnapshot.Layer[] imported) =>
        imported.UnionBy(Catalogue.Value, layer => layer.Id).ToArray();
    private const int VisualWidth = 4096;
    private byte[] visual;
    internal string MapLabel => Cache?.Label ?? (visual == null ? "Mars · shaded sphere" :
        "Mars · 4K illustration · © Solar System Scope · solarsystemscope.com/textures · CC BY 4.0");
    private readonly Dictionary<string, Terrain> grids = new();
    private VulkanTerrain gpu;
    private string gpuFailure;
    private bool unavailable;
    private readonly Terrain[] uploads = new Terrain[2];

    internal MarsRenderer(string folder) {
        if (File.Exists(Path.Combine(folder, MarsCache.ManifestName))) {
            Cache = MarsCache.Open(folder);
            Overlays = WithCatalogue(Cache.Overlays);
            return;
        }
        Overlays = Catalogue.Value;
        // Keep real caches and their layer switches authoritative. The bundled
        // sampler reads immutable RGB pixels from the same JPEG as the Orrery.
        try {
            visual = MercuryCache.DecodeVisualMap("mars", VisualWidth);
        } catch (Exception ex) when (MercuryCache.IsCacheError(ex) || ex is NotSupportedException or FormatException) {
            NINA.Core.Utility.Logger.Error("Could not read the bundled Mars illustration.", ex);
        }
    }

    private sealed class Terrain {
        internal readonly float[] Heights;
        internal readonly int Width, Height;
        internal readonly float West, South, East, North, Step, Peak;
        private readonly bool global;
        internal readonly (double West, double South, double East, double North) Bounds;
        private PlanetShadowGrid shadowGrid;

        internal PlanetShadowGrid Grid(CancellationToken token) => shadowGrid ??= new(Heights,
            Width, Height, Bounds.West, Bounds.South, Bounds.East, Bounds.North, token);

        internal Terrain(MarsCache cache, AtlasLayer layer, CancellationToken token) {
            var bounds = layer.Bounds;
            Bounds = (bounds[0], bounds[1], bounds[2], bounds[3]);
            West = (float)bounds[0]; South = (float)bounds[1];
            East = (float)bounds[2]; North = (float)bounds[3];
            global = East - West >= 359.925f;
            // Keep a bounded, reusable relief grid on small imaging PCs.
            double scale = Math.Max(1, layer.Samples.Max() / 4096d);
            Width = Math.Max(1, (int)Math.Round(layer.Samples[0] / scale));
            Height = Math.Max(1, (int)Math.Round(layer.Samples[1] / scale));
            double dx = (bounds[2] - bounds[0]) / Width, dy = (bounds[3] - bounds[1]) / Height;
            Step = Math.Max(.00001f, (float)Math.Min(dx, dy) / Degrees);
            Heights = new float[Width * Height];
            var source = cache.Sampler(layer, Math.Max(dx, dy));
            for (int left = 0; left < Width; left += 128) {
                for (int y = 0; y < Height; y++) {
                    token.ThrowIfCancellationRequested();
                    for (int x = left; x < Math.Min(left + 128, Width); x++) {
                        float km = source.At(bounds[3] - (y + .5) * dy, bounds[0] + (x + .5) * dx).Metres * .001f;
                        Heights[y * Width + x] = km;
                        if (float.IsFinite(km)) Peak = Math.Max(Peak, km);
                    }
                }
            }
        }

        internal float HeightAt(float lat, float lon) {
            float across = lon - West;
            if (across < 0) across += 360;
            if (lat > North || lat < South || !global && across >= East - West) return float.NaN;
            float x = across * Width / (East - West) - .5f;
            float y = Math.Clamp((North - lat) * Height / (North - South) - .5f, 0, Height - 1);
            int i = (int)MathF.Floor(x), j = (int)y;
            float u = x - i, v = y - j;
            int a = global ? (i + Width) % Width : Math.Clamp(i, 0, Width - 1);
            int b = global ? (a + 1) % Width : Math.Min(Width - 1, a + 1);
            int top = j * Width, bottom = Math.Min(j + 1, Height - 1) * Width;
            return (Heights[top + a] * (1 - u) + Heights[top + b] * u) * (1 - v)
                + (Heights[bottom + a] * (1 - u) + Heights[bottom + b] * u) * v;
        }

        internal float Incidence(Vector3 normal, Vector3 sun, float lat, float lon, float mu) {
            float step = Step * Degrees;
            float eastSlope = (HeightAt(lat, lon + step) - HeightAt(lat, lon - step)) /
                (2 * Step * Radius * Math.Max(.01f, MathF.Cos(lat / Degrees)));
            float northSlope = (HeightAt(lat + step, lon) - HeightAt(lat - step, lon)) / (2 * Step * Radius);
            if (!float.IsFinite(eastSlope + northSlope)) return mu;
            var east = new Vector3(-MathF.Sin(lon / Degrees), MathF.Cos(lon / Degrees), 0);
            var slope = normal - east * eastSlope - Vector3.Cross(normal, east) * northSlope;
            return Vector3.Dot(Vector3.Normalize(slope), sun);
        }

        internal float Occlusion(Vector3 n, Vector3 sun, float mu, float km, float solar, bool coarse) {
            if (mu <= -Grazing || mu >= .7f) return 0;
            float start = Radius + km, shade = 0;
            float step = Radius * Step * (coarse ? 3 : 1);
            for (float d = step; d < .15f * Radius; d += step) {
                Vector3 ray = start * n + d * sun;
                float r = ray.Length(), half = d * solar * MathF.Sqrt(1 - mu * mu);
                if (r - Radius > Peak + half && d + start * mu > 0) break;
                float terrain = HeightAt(MathF.Asin(Math.Clamp(ray.Z / r, -1, 1)) * Degrees,
                    MathF.Atan2(ray.Y, ray.X) * Degrees);
                if (!float.IsFinite(terrain)) continue;
                shade = Math.Max(shade, .5f + (terrain - (r - Radius)) / (2 * half));
                if (shade >= 1) return 1;
            }
            return shade;
        }
    }

    private static VulkanTerrain.PlanetOrigin Origin(Terrain t, LunarProjection p, LunarGlobeView? camera) {
        // The globe centre is available before projection rounds it to Vector3.
        // Earth views use the original observer vector supplied by the ephemeris.
        if (p.IsGlobe != camera.HasValue)
            throw new ArgumentException("Expected the camera used for this Mars projection.", nameof(camera));
        double x = p.ViewDirection.X, y = p.ViewDirection.Y, z = p.ViewDirection.Z;
        if (camera is { } view) {
            double lat = view.Latitude * Math.PI / 180, lon = view.Longitude * Math.PI / 180;
            (x, y, z) = (Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
            if (new Vector3((float)x, (float)y, (float)z) != p.ViewDirection)
                throw new ArgumentException("Mars camera and projection disagree.", nameof(camera));
        }
        return new(x, y, z, t.Bounds.West, t.Bounds.South, t.Bounds.East, t.Bounds.North);
    }

    private void PrepareTerrain(Terrain global, Terrain regional, CancellationToken token) {
        // Core reserves exactly the requested bytes and each slot can only be uploaded once.
        // Expand to the union on a zoom or visibility change, keeping both grids for later frames.
        if (gpu != null && (global == null || uploads[0] == global) &&
                (regional == null || uploads[1] == regional)) return;
        Terrain[] required = [global ?? uploads[0], regional ?? uploads[1]];
        ulong bytes = (ulong)required.Sum(t => t?.Heights.LongLength ?? 0) * sizeof(float);
        token.ThrowIfCancellationRequested();
        gpu?.Dispose();
        gpu = null;
        var next = VulkanTerrain.OpenPlanet(bytes);
        try {
            for (int slot = 0; slot < required.Length; ++slot) {
                if (required[slot] is not { } t) continue;
                token.ThrowIfCancellationRequested();
                next.UploadOverview(t.Heights, t.Width, t.Height, slot);
            }
            token.ThrowIfCancellationRequested();
            required.CopyTo(uploads, 0);
            gpu = next;
        } finally {
            if (gpu == null) next.Dispose();
        }
    }

    private (byte[] Global, byte[] Regional, string Adapter) Shadows(Terrain global, Terrain regional,
            LunarProjection p, Rect crop, int w, int h, float solar, bool full, bool gpuOn, int samples,
            LunarGlobeView? camera, CancellationToken token) {
        if (!gpuOn && samples == 0) return default;
        var globalOrigin = samples == 0 || global == null ? default : Origin(global, p, camera);
        var regionalOrigin = samples == 0 || regional == null ? default : Origin(regional, p, camera);

        byte[] Trace(Terrain t, int slot, VulkanTerrain.PlanetOrigin origin, VulkanTerrain device) {
            if (t == null) return null;
            token.ThrowIfCancellationRequested();
            float d = p.DistanceRadii;
            var geometry = new TerrainShadowGeometry(p.ViewDirection, p.Right, p.Up, p.Geometry.Sun,
                (float)crop.X, (float)crop.Y, (float)crop.Width / w, (float)crop.Height / h,
                d, 1 / MathF.Sqrt(d * d - 1), t.Step, t.Peak, w, h, t.Width, t.Height);
            bool wraps = samples == 0 ? t.East - t.West >= 359.925 : origin.East - origin.West >= 359.925;
            var settings = new PlanetShadowSettings(solar, slot, wraps,
                -Grazing, Radius, full || samples != 0, t.West, t.South, t.East, t.North);
            var request = new TerrainShadowRequest(geometry, settings, null);
            if (device == null) return t.Grid(token).RenderMask(request, origin, samples, token);
            return samples == 0 ? device.RenderMasks(request) : device.RenderPlanetMasks([request], [origin], samples);
        }

        if (gpuOn) {
            try {
                PrepareTerrain(global, regional, token);
                return (Trace(global, 0, globalOrigin, gpu), Trace(regional, 1, regionalOrigin, gpu), gpu.Adapter);
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                unavailable = true;
                gpuFailure = ex switch {
                    NotSupportedException => "adapter-unavailable",
                    OutOfMemoryException => "allocation-failed",
                    _ => "gpu-render-failed"
                };
                gpu?.Dispose();
                gpu = null;
                LunarRasterDiagnostics.Error("Mars terrain will use CPU shadows.", ex);
            }
        }
        // Discard any partial GPU result. Standard CPU shadows remain inline in the lighting pass.
        return samples == 0 ? default : (Trace(global, 0, globalOrigin, null), Trace(regional, 1, regionalOrigin, null), null);
    }

    private static float Smooth(float x) {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }

    internal static float DiskLight(float incidence) =>
        Smooth((incidence + .005f) / .01f) * Daylight(incidence);

    private static float DiskLightWithNight(float incidence, float night) =>
        night + Smooth((incidence + .005f) / .01f) * (Daylight(incidence) - night);

    private static float Daylight(float incidence) => .30f + .70f * MathF.Sqrt(Math.Max(incidence, 0));

    internal static float Light(float mu, float local, float shade, float solar, float night = .19f) {
        float grazing = Math.Clamp(local * 5, 0, 1) * Smooth((mu + Grazing) / .008f);
        float sunlight = grazing + Smooth(mu / (2 * solar)) * (1 - grazing);
        float lit = Daylight(local);
        float ambient = night + (Math.Min(night, .30f) - night) * Smooth(mu / Grazing);
        return ambient + Math.Max(lit - ambient, 0) * sunlight * (1 - shade);
    }

    internal static Vector3 Colour(Vector3 detail, Vector3 backdrop, float amount) {
        float gray = Vector3.Dot(backdrop, new Vector3(.2126f, .7152f, .0722f));
        return gray < 1 ? detail : Vector3.Lerp(detail, detail * (backdrop / gray), amount);
    }

    // Treat east-positive and signed longitudes as the same 4° CTX cell at the seam.
    internal static (int, int) CtxCell(double longitude, double latitude) =>
        (((int)Math.Floor(longitude / 4) + 90) % 90, (int)Math.Floor(latitude / 4));

    internal Frame Render(LunarProjection p, Rect crop, int w, int h, float solar, Options options, CancellationToken token, bool observe = false) {
        token.ThrowIfCancellationRequested();
        var layers = Cache?.Layers.Values.Where(l => !options.Hidden.Contains(l.Catalogue)).ToArray() ?? [];
        AtlasLayer Find(string id) => layers.FirstOrDefault(l => l.Catalogue == id);
        static (double, double)? Band(AtlasTransition band) => band == null ? null : (band.Start, band.End);
        var (detailWeight, reliefWeight) = ViewerBlendPolicy.Mars(options.Zoom,
            Find("mars-viking") != null, Find("mars-mola") != null,
            Band(Cache?.Draft.ArchivePhoto), Band(Cache?.Draft.ArchiveTerrain));
        Terrain Grid(AtlasLayer l) {
            string id = l.Catalogue;
            if (!grids.TryGetValue(id, out var grid)) grids[id] = grid = new(Cache, l, token);
            return grid;
        }
        var globalLayer = Find("mars-mola");
        var regionalLayer = Find("mars-hrsc-areoid");
        var plan = ViewerShadowStages.PlanMars(new(options.Shadow > 0 && options.Relief, globalLayer != null,
            regionalLayer != null, reliefWeight > 0, options.Moving, options.Full, ReducedMotionRays: true));
        var mola = plan.Global ? Grid(globalLayer) : null;
        var dtm = plan.Regional ? Grid(regionalLayer) : null;
        var path = ViewerRenderPolicy.Select(options.Gpu && options.CastShadows, active: mola != null || dtm != null,
            eligible: plan.AllowGpu, adapter: unavailable ? "unavailable" : "ready");
        bool gpuOn = path.TryGpu();
        var precision = plan.Trace && !options.Moving && options.CastShadows
            ? options.Precision : ShadowPrecision.Standard;
        int samples = precision switch {
            ShadowPrecision.Standard => 0,
            ShadowPrecision.Cell => 2,
            ShadowPrecision.Fine => 8,
            _ => throw new ArgumentOutOfRangeException(nameof(options.Precision))
        };
        var (globalMask, localMask, adapter) = Shadows(mola, dtm, p, crop, w, h, solar, plan.Full,
            gpuOn, samples, options.Camera, token);
        token.ThrowIfCancellationRequested();
        var sun = p.Geometry.Sun;
        double pitch = Math.Max(crop.Width / w, crop.Height / h) * Degrees;
        byte[] output = new byte[checked(w * h * 4)];
        var worker = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) };
        var ctx = layers.Where(l => l.Catalogue == "mars-ctx-jezero").ToDictionary(l =>
            CtxCell((l.Bounds[0] + l.Bounds[2]) / 2, (l.Bounds[1] + l.Bounds[3]) / 2));
        int terrainUsed = 0;
        Parallel.For(0, (h + 31) / 32, worker, block => {
            int used = 0;
            var samplers = new Dictionary<AtlasLayer, MarsRasterReader.Sampler>();
            MarsRasterReader.Sample At(AtlasLayer l, float lat, float lon) {
                if (l == null) return MarsRasterReader.Sample.Missing;
                if (!samplers.TryGetValue(l, out var sampler)) samplers[l] = sampler = Cache.Sampler(l, pitch);
                return sampler.At(lat, lon);
            }
            var viking = Find("mars-viking"); var hrsc = Find("mars-hrsc-colour");
            for (int left = 0; left < w; left += 64)
            for (int y = block * 32; y < Math.Min(h, block * 32 + 32); y++) {
                token.ThrowIfCancellationRequested();
                for (int x = left; x < Math.Min(w, left + 64); x++) {
                    if (!p.TryNormalAt((float)(crop.X + (x + .5) * crop.Width / w),
                            (float)(crop.Y + (y + .5) * crop.Height / h), out var n, out _)) continue;
                    float lat = MathF.Asin(Math.Clamp(n.Z, -1, 1)) * Degrees, lon = MathF.Atan2(n.Y, n.X) * Degrees;
                    var basis = At(viking, lat, lon);
                    Vector3 colour;
                    if (visual != null) {
                        int pixel = MercuryCache.VisualPixel(lat, lon, VisualWidth);
                        colour = new(visual[pixel], visual[pixel + 1], visual[pixel + 2]);
                    } else colour = basis.Alpha == 0 ? new(174, 98, 68) : new(basis.Red, basis.Green, basis.Blue);
                    if (detailWeight > 0) {
                        var regional = At(hrsc, lat, lon);
                        if (regional.Alpha > 0) colour = Vector3.Lerp(colour, new(regional.Red, regional.Green, regional.Blue),
                            detailWeight * regional.Alpha / 255);
                        if (ctx.TryGetValue(CtxCell(lon, lat), out var layer)) {
                            var tile = At(layer, lat, lon);
                            if (tile.Alpha > 0) {
                                var rgb = new Vector3(tile.Red, tile.Green, tile.Blue);
                                if (basis.Alpha > 0) rgb = Colour(rgb, colour, (float)options.Colour);
                                colour = Vector3.Lerp(colour, rgb, detailWeight * tile.Alpha / 255);
                            }
                        }
                    }
                    int i = y * w + x;
                    float mu = Vector3.Dot(n, sun);
                    float Lit(Terrain terrain, byte[] mask) {
                        if (terrain == null) return DiskLightWithNight(mu, options.NightPassthrough);
                        float km = terrain.HeightAt(lat, lon);
                        if (!float.IsFinite(km)) return float.NaN;
                        if (observe) used |= ReferenceEquals(terrain, mola) ? 1 : 2;
                        float slope = terrain.Incidence(n, sun, lat, lon, mu);
                        float shade = !options.CastShadows ? 0 : mask == null ? terrain.Occlusion(n, sun, mu, km, solar, !plan.Full)
                            : mask[i] / 255f;
                        return Light(mu, slope, shade, solar, options.NightPassthrough);
                    }
                    float light = Lit(mola, globalMask);
                    if (!float.IsFinite(light)) light = DiskLightWithNight(mu, options.NightPassthrough);
                    if (dtm != null) {
                        float regionalLight = Lit(dtm, localMask);
                        if (float.IsFinite(regionalLight)) light += (regionalLight - light) * reliefWeight;
                    }
                    colour = options.Grade.Apply(colour) * (float)(1 - options.Shadow * (1 - light));
                    if (options.Night) colour = new(Vector3.Dot(colour, new Vector3(.299f, .587f, .114f)), 0, 0);
                    colour = Vector3.Clamp(colour, Vector3.Zero, new Vector3(255));
                    output[i * 4] = (byte)colour.Z;
                    output[i * 4 + 1] = (byte)colour.Y;
                    output[i * 4 + 2] = (byte)colour.X;
                    output[i * 4 + 3] = 255;
                }
            }
            if (used != 0) Interlocked.Or(ref terrainUsed, used);
        });
        token.ThrowIfCancellationRequested();
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, output, w * 4);
        bitmap.Freeze();
        token.ThrowIfCancellationRequested();
        bool usedGpu = adapter != null;
        return new(bitmap, usedGpu, terrainUsed, usedGpu && mola != null, usedGpu && dtm != null,
            path.Complete(usedGpu, failure: gpuFailure)) {
            Precision = precision, Adapter = adapter,
            GlobalOcclusion = observe && samples != 0 ? globalMask : null,
            RegionalOcclusion = observe && samples != 0 ? localMask : null
        };
    }

    public void Dispose() {
        gpu?.Dispose();
        Cache?.Dispose();
        visual = null;
    }
}
