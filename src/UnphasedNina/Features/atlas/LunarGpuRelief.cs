// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

internal static class LunarGpuRelief {
    private static readonly object Gate = new();
    private static readonly SemaphoreSlim PrepareGate = new(1);
    private static InputSet active;
    private static Task<LoadResult> loading;
    private static CancellationTokenSource preparation;
    private static long completedShadows, completedSlopes;
    internal static event Action DriverFailed;
    internal static bool IsPreparing => Volatile.Read(ref loading) is { IsCompleted: false };
    internal static (long Shadows, long Slopes) CompletedRenders =>
        (Interlocked.Read(ref completedShadows), Interlocked.Read(ref completedSlopes));
    internal static float? ReadyTwilightIncidence => Volatile.Read(ref loading) is { IsCompletedSuccessfully: true } prepared
        ? prepared.Result.Session?.TwilightIncidence : null;
    internal static string Adapter => Volatile.Read(ref loading) is { IsCompletedSuccessfully: true } prepared
        ? prepared.Result.Session?.Adapter : null;
    internal static ulong ResidentTerrainBytes => Volatile.Read(ref loading) is { IsCompletedSuccessfully: true } prepared
        ? prepared.Result.Session?.TerrainBytes ?? 0 : 0;
    internal static double? PreparationMs => Volatile.Read(ref loading) is { IsCompletedSuccessfully: true } prepared
        && prepared.Result.Session != null ? prepared.Result.PreparationMs : null;
    internal static string FailureReason => Volatile.Read(ref loading) is { IsCompletedSuccessfully: true } prepared
        ? prepared.Result.FailureReason : null;

    internal static LunarAtlasAssets.NasaAsset ViewerRecipeElevation(LunarLayerRecipe recipe) =>
        recipe?.Terrain is [{ Start: 0, End: 0 } terrain]
        && recipe.ArchiveLayers?.Any(LunarArchiveRasterSet.IsTerrain) != true
        && LunarAtlasAssets.SelectedPolar() == null
            ? LunarAtlasAssets.ElevationOptions.FirstOrDefault(asset => !asset.Tiled && asset.Cache == terrain.File)
            : null;

    private sealed record Source(LunarAtlasAssets.NasaAsset Asset, string Path, long Bytes, DateTime Written) {
        internal static Source From(LunarAtlasAssets.NasaAsset asset) {
            string path = asset.Path;
            var file = new FileInfo(path);
            return new(asset, path, file.Length, file.LastWriteTimeUtc);
        }
    }

    private sealed record InputSet(Source Base, Source North, Source South, int PolarMetres, ulong? AvailableLimit);
    private readonly record struct LoadResult(LunarGpuReliefSession Session, long RetryAfter = 0,
        string FailureReason = null, double? PreparationMs = null) {
        internal bool CanRetry => RetryAfter != 0 && Environment.TickCount64 >= RetryAfter;
        internal static LoadResult FromFailure(Exception error) => error is OutOfMemoryException
            ? new(null, Environment.TickCount64 + 5000, "budget-insufficient")
            : new(null, FailureReason: "gpu-render-failed");
    }

    internal static BitmapSource TryRender(LunarProjection frame, Rect bounds, int width, int height, CancellationToken token,
        LunarAtlasAssets.NasaAsset recipeElevation = null, ulong? availableLimit = null) {
        var bitmap = TryCompute(frame, bounds, width, height, token, recipeElevation,
            session => session.Render(frame, bounds, width, height, token), availableLimit);
        if (bitmap != null) Interlocked.Increment(ref completedShadows);
        return bitmap;
    }

    internal static uint[] TryRenderSlopes(LunarProjection frame, Rect bounds, int width, int height, CancellationToken token,
        LunarAtlasAssets.NasaAsset recipeElevation = null) {
        var gains = TryCompute(frame, bounds, width, height, token, recipeElevation, session => session.RenderSlopes(frame, bounds, width, height));
        if (gains != null) Interlocked.Increment(ref completedSlopes);
        return gains;
    }

    internal static void Warm() => Warm(null);

    internal static void Warm(LunarAtlasAssets.NasaAsset recipeElevation, ulong? availableLimit = null) {
        lock (Gate) {
            PrepareIfNeeded(recipeElevation, availableLimit);
        }
    }

    internal static bool SupportsViewport(LunarProjection frame, Rect bounds, int width, int height) =>
        width <= 4096 && height <= 4096 && frame.MayContainSunAbove(bounds, -.26f)
        && Math.Min(bounds.Width / width, bounds.Height / height) < Math.Tau / LunarAtlasAssets.ElevationWidth;

    private static T TryCompute<T>(LunarProjection frame, Rect bounds, int width, int height, CancellationToken token,
        LunarAtlasAssets.NasaAsset recipeElevation,
        Func<LunarGpuReliefSession, T> compute, ulong? availableLimit = null) where T : class {
        token.ThrowIfCancellationRequested();
        if (!SupportsViewport(frame, bounds, width, height)) return null;

        lock (Gate) {
            token.ThrowIfCancellationRequested();
            if (!PrepareIfNeeded(recipeElevation, availableLimit) || loading is not { IsCompletedSuccessfully: true } prepared
                || prepared.Result.Session is not { } session) return null;
            try {
                var mask = compute(session);
                token.ThrowIfCancellationRequested();
                return mask;
            } catch (Exception ex) when (CanFallback(ex)) {
                LunarRasterDiagnostics.Error("Unphased reverted to CPU lunar shadows.", ex);
                Retire();
#if VULKAN_TERRAIN
                // A failed device is retired. Let a subsequent frame create a fresh session.
                loading = Task.FromResult(LoadResult.FromFailure(ex) with { RetryAfter = Environment.TickCount64 + 5000 });
#else
                loading = Task.FromResult(LoadResult.FromFailure(ex));
#endif
                ReportDriverFailure(ex);
                return null;
            }
        }
    }

    private static bool PrepareIfNeeded(LunarAtlasAssets.NasaAsset recipeElevation, ulong? availableLimit) {
        try {
            var elevation = recipeElevation ?? LunarAtlasAssets.Selected(true);
            if (elevation == null || (!elevation.Tiled && recipeElevation == null)) {
                Retire();
                active = null;
                loading = null;
                return false;
            }
            var caps = recipeElevation == null ? LunarAtlasAssets.SelectedPolar() : null;
            var input = new InputSet(Source.From(elevation), caps == null ? null : Source.From(caps.North),
                caps == null ? null : Source.From(caps.South), caps?.PixelMetres ?? 0, availableLimit);
            if (input != active || (loading is { IsCompletedSuccessfully: true } && loading.Result.CanRetry)) {
                Retire();
                active = input;
                preparation = new CancellationTokenSource();
                var prepareToken = preparation.Token;
                loading = Task.Run(() => Prepare(input, prepareToken));
            }
            return true;
        } catch (Exception ex) when (CanFallback(ex)) {
            LunarRasterDiagnostics.Error("Unphased could not select GPU lunar elevation. Using CPU.", ex);
            return false;
        }
    }

    internal static void Clear() {
        lock (Gate) {
            Retire();
            active = null;
            loading = null;
        }
    }

    private static void Retire() {
        preparation?.Cancel();
        preparation?.Dispose();
        preparation = null;
        if (loading != null)
            _ = loading.ContinueWith(task => {
                if (task.IsCompletedSuccessfully) task.Result.Session?.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    internal static void ReportDriverFailure(Exception error) {
        if (LunarGpuErrors.IsDriverFailure(error.HResult)) DriverFailed?.Invoke();
    }

    private static LoadResult Prepare(InputSet set, CancellationToken token) {
        bool entered = false;
        try {
            PrepareGate.Wait(token);
            entered = true;
            var elapsed = Stopwatch.StartNew();
            var session = new LunarGpuReliefSession(set.Base.Asset, set.Base.Path,
                set.North?.Asset, set.North?.Path, set.South?.Asset, set.South?.Path, set.PolarMetres, token,
                set.AvailableLimit);
            LunarRasterDiagnostics.Info("Unphased lunar GPU shadows ready on " + session.Adapter);
            return new(session, PreparationMs: elapsed.Elapsed.TotalMilliseconds);
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            return default;
        } catch (NotSupportedException ex) {
            LunarRasterDiagnostics.Info("Unphased using CPU lunar relief. " + ex.Message);
#if VULKAN_TERRAIN
            if (ex is VulkanTerrain.AdapterUnavailableException)
                return new(null, Environment.TickCount64 + 30000, "adapter-unavailable");
#endif
            return new(null, FailureReason: "adapter-unavailable");
        } catch (Exception ex) when (CanFallback(ex)) {
            LunarRasterDiagnostics.Error("Unphased could not prepare GPU lunar shadows. Using CPU.", ex);
            if (!token.IsCancellationRequested) ReportDriverFailure(ex);
            return LoadResult.FromFailure(ex);
        } finally {
            if (entered) PrepareGate.Release();
        }
    }

    private static bool CanFallback(Exception exception) => exception is IOException or InvalidDataException or UnauthorizedAccessException
        or COMException or InvalidOperationException or NotSupportedException or DllNotFoundException
        or EntryPointNotFoundException or OutOfMemoryException or ArgumentException;
}

internal sealed class LunarGpuReliefSession : IDisposable {
#if VULKAN_TERRAIN
    private readonly VulkanTerrain device;
    private readonly LunarElevation.HeightGrid referenceGrid;
#else
    private readonly LunarGpuShadowDevice device;
#endif
    private readonly int demWidth, demHeight, capSize;
    private readonly float cellKm, peak, capPitch, twilight;
    internal float TwilightIncidence => twilight;
    internal string Adapter => device.Adapter;
    internal ulong TerrainBytes { get; }

    internal LunarGpuReliefSession(LunarAtlasAssets.NasaAsset elevation, string path,
        LunarAtlasAssets.NasaAsset north, string northPath, LunarAtlasAssets.NasaAsset south, string southPath, int polarMetres,
        CancellationToken token = default, ulong? availableLimit = null) {
        demWidth = elevation.Width;
        demHeight = elevation.Height;
        cellKm = (float)LunarAtlasGeometry.RadiusKm * MathF.Tau / demWidth;
        capSize = north?.Width ?? 0;
        capPitch = polarMetres / 1000f;
        bool floatOverview = !elevation.Tiled;
        TerrainBytes = (floatOverview ? sizeof(float) : 2UL) * (ulong)demWidth * (ulong)demHeight
            + 4UL * (ulong)capSize * (ulong)capSize;
#if VULKAN_TERRAIN
        device = VulkanTerrain.OpenMoon(TerrainBytes, floatOverview, availableLimit);
#else
        using var shader = new StreamReader(typeof(LunarGpuReliefSession).Assembly.GetManifestResourceStream("LunarAtlas.GpuShadow.hlsl"));
        device = new LunarGpuShadowDevice(shader.ReadToEnd(), TerrainBytes, floatOverview, availableLimit: availableLimit);
#endif
        try {
            if (floatOverview) {
                var overview = LunarElevation.ReadRecipeOverview(elevation);
                token.ThrowIfCancellationRequested();
                device.UploadOverview(overview.OverviewSamples, demWidth, demHeight);
                peak = overview.HighestKm;
#if VULKAN_TERRAIN
                if (capSize == 0) referenceGrid = overview;
#endif
            } else peak = Upload(0, path, elevation, token);
            if (capSize > 0) {
                peak = Math.Max(peak, Upload(1, northPath, north, token));
                peak = Math.Max(peak, Upload(2, southPath, south, token));
            }
#if VULKAN_TERRAIN
            TerrainBytes = device.ResidentLunarBytes;
#endif
            twilight = LunarShadowRelief.TwilightIncidence(peak);
        } catch {
            device.Dispose();
            throw;
        }
    }

    internal BitmapSource Render(LunarProjection frame, Rect bounds, int width, int height, CancellationToken token = default) {
#if VULKAN_TERRAIN
        if (referenceGrid != null) {
            var alpha = device.RenderMasks(Request(frame, bounds, width, height));
            // Resolve either side of the binary boundary with the same DEM and CPU sampler.
            // A broad penumbra can exceed the repair budget. Decline this frame, keep the device.
            var repair = new List<int>();
            for (int i = 0; i < alpha.Length; i++) {
                if (alpha[i] is not (127 or 128)) continue;
                if (!LunarTerrainPolicy.AcceptCorrections(repair.Count + 1, alpha.Length)) return null;
                repair.Add(i);
            }
            return LunarShadowRelief.Render(frame, bounds, width, height, token, refineEdges: true,
                grid: referenceGrid, includeSlope: false, grazingSunlight: true, daySideDetail: true,
                suppliedAlpha: alpha, repair: repair.ToArray(), parallelOverview: true);
        }
#endif
        var pixels = RenderRaster(frame, bounds, width, height, slopes: false);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    internal uint[] RenderSlopes(LunarProjection frame, Rect bounds, int width, int height) =>
        RenderRaster(frame, bounds, width, height, slopes: true);

    private uint[] RenderRaster(LunarProjection frame, Rect bounds, int width, int height, bool slopes) =>
        device.Render(Request(frame, bounds, width, height), slopes);

    private TerrainShadowRequest Request(LunarProjection frame, Rect bounds, int width, int height) {
        float distance = (float)(frame.Geometry.ObserverDistanceKm / LunarAtlasGeometry.RadiusKm);
        float dx = (float)(bounds.Width / width), dy = (float)(bounds.Height / height);
        float step = LunarShadowRelief.RayStep(cellKm, false);
        var geometry = new TerrainShadowGeometry(frame.ViewDirection, frame.Right, frame.Up, frame.Geometry.Sun,
            (float)bounds.X, (float)bounds.Y, dx, dy, distance, 1 / MathF.Sqrt(distance * distance - 1),
            step, peak, width, height, demWidth, demHeight);
        var settings = new LunarShadowSettings((float)LunarAtlasGeometry.RadiusKm - 10, (float)LunarAtlasGeometry.RadiusKm,
            5, Math.Max(dx, dy) <= step * .5f, capSize, capPitch, twilight);
        return new(geometry, null, settings);
    }

    private float Upload(int index, string path, LunarAtlasAssets.NasaAsset asset, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        const int side = 512;
        var tile = new byte[side * side * 2];
        using var zip = LunarPhotoArchive.Open(path, asset.ConvertedBytes * 2,
            ((asset.Width + side - 1) / side) * ((asset.Height + side - 1) / side) + 2);
        byte[] maximum = LunarPhotoArchive.ReadEntry(zip, "maximum", sizeof(int));
        if (maximum.Length != sizeof(int) || BitConverter.ToUInt32(maximum) > ushort.MaxValue)
            throw new InvalidDataException("Unexpected elevation maximum.");
        void ReadRows(int y, Memory<byte> band) {
            token.ThrowIfCancellationRequested();
            int rows = band.Length / (asset.Width * 2);
            for (int x = 0; x < asset.Width; x += side) {
                int bytes = Math.Min(side, asset.Width - x) * 2;
                var match = zip.GetEntry(FormattableString.Invariant($"{x / side}-{y / side}"))
                    ?? throw new InvalidDataException("A native elevation tile is missing.");
                if (match.Length != rows * bytes) throw new InvalidDataException("Unexpected elevation tile size.");
                using var input = match.Open();
                input.ReadExactly(tile.AsSpan(0, rows * bytes));
                if (input.ReadByte() != -1) throw new InvalidDataException("Unexpected elevation payload.");
                for (int row = 0; row < rows; row++)
                    tile.AsSpan(row * bytes, bytes).CopyTo(band.Span.Slice((row * asset.Width + x) * 2, bytes));
            }
        }
#if VULKAN_TERRAIN
        if (device.UsesCompressedHeights) {
            device.UploadCompressedRows(index, asset.Width, asset.Height, ReadRows, token);
            return BitConverter.ToUInt32(maximum) * .0005f;
        }
#endif
        var result = new byte[checked(asset.Width * asset.Height * 2)];
        for (int y = 0; y < asset.Height; y += side) {
            int rows = Math.Min(side, asset.Height - y);
            ReadRows(y, result.AsMemory(y * asset.Width * 2, rows * asset.Width * 2));
        }
#if VULKAN_TERRAIN
        device.Upload(index, result, asset.Width, asset.Height, token);
#else
        device.Upload(index, result, asset.Width, asset.Height);
#endif
        return BitConverter.ToUInt32(maximum) * .0005f;
    }

    public void Dispose() => device.Dispose();
}
