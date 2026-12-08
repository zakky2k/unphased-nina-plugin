// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Zakfo.Unphased.Features.atlas;

/// <summary>Regional display-lightness offsets sampled by prepare-lunar-photometry.py.</summary>
internal sealed class LunarPhotoCalibration {
    internal const int Width = 120, Height = 60;
    internal const short Missing = short.MinValue;
    internal const uint MissingPair = 0x80008000;
    internal static readonly Vector4 Uncalibrated = new(0, 0, 1, 0);
    private const int FileSize = 24 + Width * Height * sizeof(uint);
    internal const string FileName = "photo-tone-27k.bin";
    private static readonly object Gate = new();
    private static (string Path, string Master, DateTime ProfileTime, long ReferenceSize, DateTime ReferenceTime)? previous;
    private static LunarPhotoCalibration cached;
    private readonly uint[] offsets;

    internal LunarPhotoCalibration(uint[] offsets) => this.offsets = offsets;

    internal static void Invalidate() {
        lock (Gate) {
            previous = null;
            cached = null;
        }
    }

    internal static LunarPhotoCalibration For(LunarAtlasAssets.NasaAsset reference) {
        if (reference == null || (reference.File != LunarAtlasAssets.Full2025Photo
            && LunarLayerRecipe.Active?.BrightnessReference != reference.Cache)) return null;
        var path = Path.Combine(LunarAtlasAssets.FolderPath, FileName);
        lock (Gate) {
            try {
                var profile = new FileInfo(path);
                if (!profile.Exists || profile.Length != FileSize) return null;
                var master = new FileInfo(reference.Path);
                var identity = (path, master.FullName, profile.LastWriteTimeUtc, master.Length, master.LastWriteTimeUtc);
                if (previous == identity) return cached;
                using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var reader = new BinaryReader(stream);
                if (stream.Length != FileSize || !reader.ReadBytes(8).AsSpan().SequenceEqual("ULPHOT01"u8))
                    return null;
                long size = reader.ReadInt64(), stamp = reader.ReadInt64();
                // ZIP extraction can round timestamps. Exported sets have hashes for the photo and calibration.
                if (size != master.Length || (stamp != master.LastWriteTimeUtc.Ticks - DateTime.UnixEpoch.Ticks
                    && !VerifyExportedFiles(master, profile)))
                    return null;
                var data = new uint[Width * Height];
                for (int i = 0; i < data.Length; i++) data[i] = reader.ReadUInt32();
                cached = new(data);
                previous = identity;
                return cached;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
                LunarRasterDiagnostics.Error("Unphased could not read the lunar photo brightness calibration.", ex);
                return null;
            }
        }
    }

    private static bool VerifyExportedFiles(FileInfo master, FileInfo profile) {
        string manifestPath = Path.Combine(LunarAtlasAssets.FolderPath, LunarImageCache.SetManifestName);
        if (!File.Exists(manifestPath)) return false;
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
        if (manifest.RootElement.ValueKind != JsonValueKind.Object
            || !manifest.RootElement.TryGetProperty("files", out var files)
            || files.ValueKind != JsonValueKind.Array) return false;
        return Matches(master) && Matches(profile);

        bool Matches(FileInfo file) {
            using var stream = file.OpenRead();
            string hash = Convert.ToHexString(SHA256.HashData(stream));
            return files.EnumerateArray().Any(member => member.ValueKind == JsonValueKind.Object
                && member.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String
                && path.GetString() == file.Name && member.TryGetProperty("sha256", out var sha)
                && sha.ValueKind == JsonValueKind.String && StringComparer.OrdinalIgnoreCase.Equals(sha.GetString(), hash));
        }
    }

    internal void CopyTo(uint[] table, int row, int stride) {
        for (int y = 0; y < Height; y++)
            Array.Copy(offsets, y * Width, table, (row + y) * stride, Width);
    }

    internal Vector4 Sample(float u, float v) {
        float x = u * Width - .5f, y = Math.Clamp(v * Height - .5f, 0, Height - 1);
        int left = (int)MathF.Floor(x), top = (int)y;
        float fx = x - left, fy = y - top;
        int right = (left + 1) % Width;
        left = (left + Width) % Width;
        int bottom = Math.Min(top + 1, Height - 1);
        Vector4 sum = (Tap(left, top) * (1 - fx) + Tap(right, top) * fx) * (1 - fy)
            + (Tap(left, bottom) * (1 - fx) + Tap(right, bottom) * fx) * fy;
        return new(sum.X / Math.Max(sum.Z, 1e-6f), sum.Y / Math.Max(sum.W, 1e-6f), sum.Z, sum.W);
    }

    private Vector4 Tap(int x, int y) {
        uint packed = offsets[y * Width + x];
        short wac = unchecked((short)packed), kaguya = unchecked((short)(packed >> 16));
        float wacWeight = wac == Missing ? 0 : 1, kaguyaWeight = kaguya == Missing ? 0 : 1;
        return new(wac * wacWeight / 8, kaguya * kaguyaWeight / 8, wacWeight, kaguyaWeight);
    }
}
