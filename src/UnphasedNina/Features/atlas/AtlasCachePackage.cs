// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Zakfo.Unphased.Features.atlas;

internal static class AtlasCachePackage {
    internal sealed record Result(string Label, string PreviousCache, bool Mars, string CleanupWarning = null, string RasterId = null) {
        internal bool Mercury => RasterId == "mercury";
        internal string BodyId => RasterId ?? (Mars ? "mars" : "lunar");
    }
    internal sealed record ImportRequest(bool Mars, string Label, string PreviousLabel, long? PreviousBytes, string RasterId = null) {
        internal bool Mercury => RasterId == "mercury";
        internal string BodyId => RasterId ?? (Mars ? "mars" : "lunar");
    }
    internal enum ImportChoice { Cancel, Replace, KeepBackup }

    internal static Result Install(string zipPath, string moonFolder, string marsFolder, IProgress<string> progress = null,
        Func<ImportRequest, ImportChoice> confirm = null, string mercuryFolder = null, Func<string, string> rasterFolder = null) {
        using var archive = ZipFile.OpenRead(zipPath);
        bool mars = archive.GetEntry("mars-atlas/" + MarsCache.ManifestName) != null;
        var rasters = Zakfo.Unphased.Core.AtlasBodies.All.Values
            .Where(b => b.UsesRasterWorkspace())
            .Where(b => archive.GetEntry(MercuryCache.PrefixFor(b.Id) + MercuryCache.ManifestFor(b.Id)) != null)
            .Select(b => b.Id).ToArray();
        string raster = rasters.FirstOrDefault();
        bool isRaster = raster != null;
        // Legacy Moon imports accept case-insensitive entry names.
        bool moon = archive.Entries.Any(e => e.FullName.Equals("lunar-atlas/" + LunarImageCache.SetManifestName,
            StringComparison.OrdinalIgnoreCase));
        if ((mars ? 1 : 0) + (moon ? 1 : 0) + rasters.Length != 1)
            throw new InvalidDataException("Expected one supported Atlas cache manifest.");
        string target = raster switch {
            null => mars ? marsFolder : moonFolder,
            "mercury" when mercuryFolder != null => mercuryFolder,
            _ => rasterFolder?.Invoke(raster)
        };
        if (string.IsNullOrWhiteSpace(target))
            throw new InvalidDataException("No installation folder is configured for this body.");
        var choice = ImportChoice.KeepBackup;

        // Readers call this under the target lock, after checking the manifest and before staging.
        bool Confirm(string label) {
            if (confirm == null) return true;
            bool replacing = Directory.Exists(target);
            var request = new ImportRequest(mars, label, replacing ? CacheLabel(target, mars, isRaster, raster) : null,
                replacing ? LunarCacheStorage.Measure(target) : null, raster);
            choice = confirm(request);
            if (choice == ImportChoice.Replace && replacing &&
                Path.GetFullPath(zipPath).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(target)) +
                    Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Move the source ZIP outside the installed cache folder before replacing it.");
            return choice != ImportChoice.Cancel;
        }

        var installed = isRaster ? MercuryCache.Install(archive, target, progress, Confirm, raster)
                             : mars ? MarsCache.Install(archive, target, progress, Confirm)
                             : LunarCacheImport.Install(archive, target, progress, Confirm);
        if (installed == null) return null;
        string previous = installed.PreviousCache;
        if (choice == ImportChoice.Replace && previous != null) {
            // Activation succeeded. Only the newly detached directory may be removed.
            try {
                LunarCacheStorage.RejectLink(previous);
                Directory.Delete(previous, recursive: true);
                previous = null;
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
                return new(installed.Label, null, mars,
                    $"The new cache is active, but cleanup was incomplete at {previous}.\n{error.Message}", raster);
            }
        }
        return new(installed.Label, previous, mars, RasterId: raster);
    }

    internal static string CacheLabel(string folder, bool mars, bool mercury = false, string raster = "mercury") {
        if (mercury && !File.Exists(Path.Combine(folder, MercuryCache.ManifestFor(raster))))
            return MercuryCache.BundledLabel(raster);
        if (!Directory.Exists(folder)) return "No cache installed";
        try {
            LunarCacheStorage.RejectLink(folder);
            string file = Path.Combine(folder, mercury ? MercuryCache.ManifestFor(raster) : mars ? MarsCache.ManifestName : LunarImageCache.SetManifestName);
            if (!mars && !mercury && !File.Exists(file)) file = Path.Combine(folder, LunarImageCache.FileName);
            if (!File.Exists(file)) return Directory.EnumerateFileSystemEntries(folder).Any()
                ? "Cache installed" : "No cache installed";
            LunarCacheStorage.RejectLink(file);
            using var stream = File.OpenRead(file);
            if (stream.Length > 32 << 20) return "Cache installed";
            using var json = System.Text.Json.JsonDocument.Parse(stream);
            if (json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                json.RootElement.TryGetProperty("label", out var label) &&
                label.ValueKind == System.Text.Json.JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(label.GetString())) return label.GetString();
            return "Cache installed";
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) {
            return "Cache unavailable";
        }
    }

    internal static void Copy(string staging, ZipArchiveEntry entry, string name, byte[] buffer, string checksum = null) {
        string path = Path.Combine(staging, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using var input = entry.Open();
        using var output = File.Open(path, FileMode.CreateNew);
        using var hash = checksum == null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long remainingBytes = entry.Length;
        int count;
        while ((count = input.Read(buffer)) > 0) {
            if (count > remainingBytes) throw new InvalidDataException($"{name} exceeds its declared size.");
            remainingBytes -= count;
            hash?.AppendData(buffer, 0, count);
            output.Write(buffer, 0, count);
        }
        if (remainingBytes != 0 || hash != null &&
            !Convert.ToHexString(hash.GetHashAndReset()).Equals(checksum, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{name} failed its SHA-256 or size check.");
    }

    internal static string Activate(string staging, string target, string prefix) {
        string parent = Path.GetDirectoryName(target);
        LunarCacheStorage.RejectLink(target);
        string previous = Directory.Exists(target)
            ? Path.Combine(parent, prefix + "-backup-" + Guid.NewGuid().ToString("N")) : null;
        if (previous != null) Directory.Move(target, previous);
        try {
            Directory.Move(staging, target);
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            Restore(previous, target, error);
            throw;
        }
        return previous;
    }

    internal static void Cleanup(string staging) {
        try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            LunarRasterDiagnostics.Error($"Unphased could not remove the incomplete cache at {staging}.", error);
        }
    }

    private static void Restore(string previous, string target, Exception activationError) {
        if (previous == null) return;
        try { Directory.Move(previous, target); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            throw new IOException($"Could not activate the new cache or restore the previous one. The previous cache is at {previous}.",
                new AggregateException(activationError, error));
        }
    }
}
