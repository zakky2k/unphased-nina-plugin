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
    private static long retryPreparation;
    private static void RetryIfDue() {
        if (preparation is { IsCompletedSuccessfully: true, Result: null } &&
                retryPreparation != 0 && Environment.TickCount64 >= retryPreparation) {
            retryPreparation = 0;
            prepareCancellation?.Dispose();
            preparation = null;
        }
    }
    private static long completedFrames;
    private static long attemptedFrames;
    internal static LunarGpuPhotoStatistics LastFrame { get; private set; }
    internal static long CompletedFrames => Interlocked.Read(ref completedFrames);
    internal static long AttemptedFrames => Interlocked.Read(ref attemptedFrames);
    internal static int SourceRevision => Volatile.Read(ref sourceRevision);
    internal static int AvailableMemoryMiB => Volatile.Read(ref preparation) is { IsCompletedSuccessfully: true } prepared
        && Environment.TickCount64 >= Volatile.Read(ref retryAfter) ? prepared.Result?.MemoryLimitMiB ?? 0 : 0;

    internal static void InvalidateSourceFiles() => Interlocked.Increment(ref sourceRevision);

    // A replacement session can have exactly the same adapter name as the one that failed.
    // Keep the last deadline in the cache key even when no request arrived during cooldown.
    internal readonly record struct Availability(string Adapter, long RetryAfter) {
        internal static Availability At(string adapter, long deadline, long now) =>
            new(now >= deadline ? adapter : null, deadline);
    }

    internal static Availability Readiness {
        get {
            long deadline = Volatile.Read(ref retryAfter);
            var device = Volatile.Read(ref preparation);
            string adapter = device is { IsCompletedSuccessfully: true } ? device.Result?.Adapter : null;
            return Availability.At(adapter, deadline, Environment.TickCount64);
        }
    }

    internal static string Adapter => Readiness.Adapter;

    internal static Task Warm() => Warm(int.MaxValue);

    internal static Task Warm(int tileLimitMiB) {
        if (Volatile.Read(ref preparation) is { } current && Volatile.Read(ref retryPreparation) == 0) return current;
        lock (Gate) {
            RetryIfDue();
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
            RetryIfDue();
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
            retryPreparation = 0;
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
        } else if (error is InvalidOperationException or COMException) {
            device.Dispose();
            preparation = null;
            prepareCancellation?.Dispose();
            prepareCancellation = null;
            retryAfter = Environment.TickCount64 + 5000;
        }
    }

    private static LunarGpuPhotoDevice Prepare(CancellationToken token, int tileLimitMiB) {
        try {
            if (token.IsCancellationRequested) return null;
            var device = new LunarGpuPhotoDevice(tileLimitMiB);
            if (token.IsCancellationRequested) {
                device.Dispose();
                return null;
            }
            LunarRasterDiagnostics.Info("Unphased lunar GPU photos ready on " + device.Adapter);
            return device;
        } catch (Exception ex) when (CanFallback(ex)) {
            if (ex is VulkanTerrain.AdapterUnavailableException or InvalidOperationException or OutOfMemoryException) {
                lock (Gate) {
                    if (!token.IsCancellationRequested) retryPreparation = Environment.TickCount64 + 30000;
                }
            }
            if (ex is NotSupportedException)
                LunarRasterDiagnostics.Info("Unphased using CPU lunar photos. " + ex.Message);
            else
                LunarRasterDiagnostics.Error("Unphased could not prepare GPU lunar photos. Using CPU.", ex);
            return null;
        }
    }

    private static bool CanFallback(Exception exception) => exception is IOException or InvalidDataException
        or UnauthorizedAccessException or COMException or InvalidOperationException or NotSupportedException
        or DllNotFoundException or EntryPointNotFoundException or OutOfMemoryException or ArgumentException;
}
