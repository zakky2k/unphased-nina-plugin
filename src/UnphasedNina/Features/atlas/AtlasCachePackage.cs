// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Zakfo.Unphased.Features.atlas;

internal static class AtlasCachePackage {
    internal sealed record Result(string Label, string PreviousCache, bool Mars);

    internal static Result Install(string zipPath, string moonFolder, string marsFolder, IProgress<string> progress = null) {
        using var archive = ZipFile.OpenRead(zipPath);
        bool mars = archive.GetEntry("mars-atlas/" + MarsCache.ManifestName) != null;
        var installed = mars ? MarsCache.Install(archive, marsFolder, progress)
                             : LunarCacheImport.Install(archive, moonFolder, progress);
        return new(installed.Label, installed.PreviousCache, mars);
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
