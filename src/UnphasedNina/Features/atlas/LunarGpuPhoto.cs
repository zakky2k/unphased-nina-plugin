// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using NINA.Core.Utility;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

internal static class LunarGpuPhoto {
    private static readonly object Gate = new();
    private static Task<LunarGpuPhotoDevice> preparation;
    private static int sourceRevision;
    internal static LunarGpuPhotoStatistics LastFrame { get; private set; }
    internal static int SourceRevision => Volatile.Read(ref sourceRevision);

    internal static void InvalidateSourceFiles() => Interlocked.Increment(ref sourceRevision);

    internal static Task Warm() {
        if (Volatile.Read(ref preparation) is { } current) return current;
        lock (Gate) {
            return preparation ??= Task.Run(Prepare);
        }
    }

    internal static uint[] TryRender(LunarProjection frame, Rect bounds, int width, int height,
        LunarAtlasRenderer.PhotoTexture overview, LunarAtlasAssets.NasaAsset detail, byte[] tone,
        LunarWacPhoto wac, LunarPolarPhoto polar, ILunarRegionalPhoto regional, int reduction,
        bool daySideDetail, bool nightVision, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (frame.IsGlobe || width is <= 0 or > 4096 || height is <= 0 or > 4096) return null;
        lock (Gate) {
            LastFrame = default;
            token.ThrowIfCancellationRequested();
            preparation ??= Task.Run(Prepare);
            if (!preparation.IsCompletedSuccessfully || preparation.Result == null) return null;
            var device = preparation.Result;
            try {
                using var sources = new LunarGpuPhotoSources(overview, detail, tone, wac, polar, regional, reduction);
                float distance = (float)(frame.Geometry.ObserverDistanceKm / LunarAtlasGeometry.RadiusKm);
                var sun = frame.Geometry.Sun;
                Span<float> constants = stackalloc float[] {
                    frame.ViewDirection.X, frame.ViewDirection.Y, frame.ViewDirection.Z, 0,
                    frame.Right.X, frame.Right.Y, frame.Right.Z, 0,
                    frame.Up.X, frame.Up.Y, frame.Up.Z, 0,
                    sun.X, sun.Y, sun.Z, 0,
                    (float)bounds.X, (float)bounds.Y, (float)(bounds.Width / width), (float)(bounds.Height / height),
                    distance, 1 / MathF.Sqrt(distance * distance - 1), daySideDetail ? 1 : 0, nightVision ? 1 : 0,
                    width, height, LunarShadowRelief.TerminatorBlendLimit, sources.KaguyaCoverage ? 1 : 0,
                    sources.DetailId, sources.RegionalId, sources.PolarId, (float)LunarAtlasGeometry.RadiusKm,
                };
                var pixels = device.Render(sources, constants, width, height, token);
                token.ThrowIfCancellationRequested();
                LastFrame = device.LastFrame;
                return pixels;
            } catch (Exception ex) when (CanFallback(ex)) {
                if (ex is COMException or OutOfMemoryException) {
                    device.Dispose();
                    preparation = Task.FromResult<LunarGpuPhotoDevice>(null);
                }
                Logger.Error("Unphased reverted to CPU lunar photo rendering.", ex);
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
            preparation = null;
            LastFrame = default;
        }
    }

    private static LunarGpuPhotoDevice Prepare() {
        try {
            using var stream = typeof(LunarGpuPhoto).Assembly.GetManifestResourceStream("LunarAtlas.GpuPhoto.hlsl");
            using var shader = new StreamReader(stream);
            var device = new LunarGpuPhotoDevice(shader.ReadToEnd());
            Logger.Info("Unphased lunar GPU photos ready on " + device.Adapter);
            return device;
        } catch (Exception ex) when (CanFallback(ex)) {
            Logger.Error("Unphased could not prepare GPU lunar photos. Using CPU.", ex);
            return null;
        }
    }

    private static bool CanFallback(Exception exception) => exception is IOException or InvalidDataException
        or UnauthorizedAccessException or COMException or InvalidOperationException or NotSupportedException
        or DllNotFoundException or EntryPointNotFoundException or OutOfMemoryException or ArgumentException;
}
