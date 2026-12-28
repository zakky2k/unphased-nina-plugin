// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

internal static class LunarGpuPhoto {
    private static readonly object Gate = new();
    private static readonly Timer MemoryTimer = new(_ => CheckMemoryBudget(), null, Timeout.Infinite, Timeout.Infinite);
    private static Task<LunarGpuPhotoDevice> preparation;
    private static CancellationTokenSource prepareCancellation;
    private static int sourceRevision;
    private static long retryAfter;
#if VULKAN_TERRAIN
    private static long retryPreparation;
    private static void RetryIfDue() {
        if (preparation is { IsCompletedSuccessfully: true, Result: null } &&
                retryPreparation != 0 && Environment.TickCount64 >= retryPreparation) {
            retryPreparation = 0;
            prepareCancellation?.Dispose();
            preparation = null;
        }
    }
#endif
    private static long completedFrames;
    private static long attemptedFrames;
    internal static event Action DriverFailed;
    internal static LunarGpuPhotoStatistics LastFrame { get; private set; }
    internal static long CompletedFrames => Interlocked.Read(ref completedFrames);
    internal static long AttemptedFrames => Interlocked.Read(ref attemptedFrames);
    internal static int SourceRevision => Volatile.Read(ref sourceRevision);
    internal static int AvailableMemoryMiB => Volatile.Read(ref preparation) is { IsCompletedSuccessfully: true } prepared
        && Environment.TickCount64 >= Volatile.Read(ref retryAfter) ? prepared.Result?.MemoryLimitMiB ?? 0 : 0;

    internal static void InvalidateSourceFiles() => Interlocked.Increment(ref sourceRevision);

    internal static string Adapter => Volatile.Read(ref preparation) is { IsCompletedSuccessfully: true } prepared
        ? prepared.Result?.Adapter : null;

    internal static Task Warm() => Warm(int.MaxValue);

    internal static Task Warm(int tileLimitMiB) {
        if (Volatile.Read(ref preparation) is { } current) {
#if VULKAN_TERRAIN
            if (Volatile.Read(ref retryPreparation) == 0) return current;
#else
            return current;
#endif
        }
        lock (Gate) {
#if VULKAN_TERRAIN
            RetryIfDue();
#endif
            return preparation ??= StartPreparation(tileLimitMiB);
        }
    }

    internal static uint[] TryRender(LunarProjection frame, Rect bounds, int width, int height,
        LunarAtlasRenderer.PhotoTexture overview, LunarAtlasAssets.NasaAsset detail, byte[] tone,
        LunarWacPhoto wac, LunarPolarPhoto polar, ILunarRegionalPhoto regional, int reduction,
        bool daySideDetail, bool nightVision, CancellationToken token, LunarPhotoBlend? blend, float filterDegrees,
        LunarAtlasRenderer.PhotoTexture broad, LunarPhotoCalibration calibration, float detailFloor = 0, bool allowGlobe = false) {
        token.ThrowIfCancellationRequested();
        if ((frame.IsGlobe && !allowGlobe) || width is <= 0 or > 4096 || height is <= 0 or > 4096) return null;
        lock (Gate) {
            LastFrame = default;
            token.ThrowIfCancellationRequested();
#if VULKAN_TERRAIN
            RetryIfDue();
#endif
            preparation ??= StartPreparation();
            if (!preparation.IsCompletedSuccessfully || preparation.Result == null || Environment.TickCount64 < retryAfter) return null;
            Interlocked.Increment(ref attemptedFrames);
            var device = preparation.Result;
            try {
                using var sources = new LunarGpuPhotoSources(overview, detail, tone, wac, polar, regional, reduction, broad, calibration);
                float distance = (float)(frame.Geometry.ObserverDistanceKm / LunarAtlasGeometry.RadiusKm);
                var sun = frame.Geometry.Sun;
                var weights = blend.GetValueOrDefault();
                Span<float> constants = stackalloc float[] {
                    frame.ViewDirection.X, frame.ViewDirection.Y, frame.ViewDirection.Z, 0,
                    frame.Right.X, frame.Right.Y, frame.Right.Z, 0,
                    frame.Up.X, frame.Up.Y, frame.Up.Z, 0,
                    sun.X, sun.Y, sun.Z, 0,
                    (float)bounds.X, (float)bounds.Y, (float)(bounds.Width / width), (float)(bounds.Height / height),
                    distance, 1 / MathF.Sqrt(distance * distance - 1), daySideDetail ? 1 : 0, nightVision ? 1 : 0,
                    width, height, detailFloor, sources.KaguyaCoverage ? 1 : 0,
                    sources.DetailId, sources.RegionalId, sources.PolarId, (float)LunarAtlasGeometry.RadiusKm,
                    blend.HasValue ? 1 : 0, weights.Colour, weights.Luminosity, filterDegrees,
                    weights.Wac, weights.KaguyaLuminosity, weights.EarlyDetail, regional?.IsKaguya == true ? 1 : 0,
                    weights.KaguyaDetail, sources.BroadId, 1.5f / overview.Width, calibration != null ? 1 : 0
                };
                var pixels = device.Render(sources, constants, width, height, token);
                token.ThrowIfCancellationRequested();
                LastFrame = device.LastFrame;
                if (pixels != null) Interlocked.Increment(ref completedFrames);
                return pixels;
            } catch (Exception ex) when (CanFallback(ex)) {
                HandleFailure(device, ex);
                LunarRasterDiagnostics.Error("Unphased reverted to CPU lunar photo rendering.", ex);
                return null;
            }
        }
    }

    internal static void Clear() {
        lock (Gate) {
            if (preparation != null)
                _ = preparation.ContinueWith(task => {
                    if (task.IsCompletedSuccessfully) task.Result?.Dispose();
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            prepareCancellation?.Cancel();
            prepareCancellation?.Dispose();
            prepareCancellation = null;
            preparation = null;
            retryAfter = 0;
#if VULKAN_TERRAIN
            retryPreparation = 0;
#endif
            MemoryTimer.Change(Timeout.Infinite, Timeout.Infinite);
            LastFrame = default;
        }
    }

    private static Task<LunarGpuPhotoDevice> StartPreparation(int tileLimitMiB = int.MaxValue) {
        MemoryTimer.Change(2000, 2000);
        prepareCancellation = new CancellationTokenSource();
        var token = prepareCancellation.Token;
        return Task.Run(() => Prepare(token, tileLimitMiB));
    }

    private static void CheckMemoryBudget() {
        if (!Monitor.TryEnter(Gate)) return;
        try {
            if (preparation == null || preparation.IsFaulted) {
                MemoryTimer.Change(Timeout.Infinite, Timeout.Infinite);
                return;
            }
            if (!preparation.IsCompletedSuccessfully) return;
            if (preparation.Result is not { } device) {
                MemoryTimer.Change(Timeout.Infinite, Timeout.Infinite);
                return;
            }
            try {
                device.TrimCache();
            } catch (Exception ex) when (CanFallback(ex)) {
                HandleFailure(device, ex);
                LunarRasterDiagnostics.Error("Unphased could not refresh the lunar photo GPU budget.", ex);
            }
        } finally {
            Monitor.Exit(Gate);
        }
    }

    private static void HandleFailure(LunarGpuPhotoDevice device, Exception error) {
        if (error is OutOfMemoryException) {
            device.ReleaseTiles();
            retryAfter = Environment.TickCount64 + 5000;
#if VULKAN_TERRAIN
        } else if (error is InvalidOperationException or COMException) {
            device.Dispose();
            preparation = null;
            prepareCancellation?.Dispose();
            prepareCancellation = null;
            retryAfter = Environment.TickCount64 + 5000;
            ReportDriverFailure(error);
#else
        } else if (error is COMException || LunarGpuErrors.IsDriverFailure(error.HResult)) {
            device.Dispose();
            preparation = Task.FromResult<LunarGpuPhotoDevice>(null);
            MemoryTimer.Change(Timeout.Infinite, Timeout.Infinite);
            ReportDriverFailure(error);
#endif
        }
    }

    internal static void ReportDriverFailure(Exception error) {
        if (LunarGpuErrors.IsDriverFailure(error.HResult)) DriverFailed?.Invoke();
    }

    private static LunarGpuPhotoDevice Prepare(CancellationToken token, int tileLimitMiB) {
        try {
            if (token.IsCancellationRequested) return null;
#if VULKAN_TERRAIN
            var device = new LunarGpuPhotoDevice(tileLimitMiB);
#else
            using var stream = typeof(LunarGpuPhoto).Assembly.GetManifestResourceStream("LunarAtlas.GpuPhoto.hlsl");
            using var shader = new StreamReader(stream);
            var device = new LunarGpuPhotoDevice(shader.ReadToEnd(), tileLimitMiB: tileLimitMiB);
#endif
            if (token.IsCancellationRequested) {
                device.Dispose();
                return null;
            }
            LunarRasterDiagnostics.Info("Unphased lunar GPU photos ready on " + device.Adapter);
            return device;
        } catch (NotSupportedException ex) {
#if VULKAN_TERRAIN
            if (ex is VulkanTerrain.AdapterUnavailableException) {
                lock (Gate) {
                    if (!token.IsCancellationRequested) retryPreparation = Environment.TickCount64 + 30000;
                }
            }
#endif
            LunarRasterDiagnostics.Info("Unphased using CPU lunar photos. " + ex.Message);
            return null;
        } catch (Exception ex) when (CanFallback(ex)) {
            LunarRasterDiagnostics.Error("Unphased could not prepare GPU lunar photos. Using CPU.", ex);
            if (!token.IsCancellationRequested) ReportDriverFailure(ex);
            return null;
        }
    }

    private static bool CanFallback(Exception exception) => exception is IOException or InvalidDataException
        or UnauthorizedAccessException or COMException or InvalidOperationException or NotSupportedException
        or DllNotFoundException or EntryPointNotFoundException or OutOfMemoryException or ArgumentException;
}
