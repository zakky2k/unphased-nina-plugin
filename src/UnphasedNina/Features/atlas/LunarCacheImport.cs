// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Buffers;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Zakfo.Unphased.Features.atlas;

internal static class LunarCacheImport {
    private const string Prefix = "lunar-atlas/";
    private const string EncodingName = "atlas-cache-encoding.json";
    private const int MetadataLimit = 32 * 1024 * 1024;
    private const int RecipeLimit = 64 * 1024;
    private const int VectorOnlyRecipeVersion = 6;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly Regex FileName = new(@"\A[a-zA-Z0-9._-]{1,255}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Digest = new(@"\A[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant);
    private static readonly Regex DeviceName = new(@"\A(?:CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(?:\.|\z)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal sealed record Result(string Label, string PreviousCache);
    private sealed record Manifest(int Version, string Label, Dictionary<string, int> ReaderRequirements, Member[] Files);
    private sealed record Member(string Path, long Bytes, string Sha256);

    internal static Result Install(string zipPath, string target, IProgress<string> progress = null) {
        using var archive = ZipFile.OpenRead(zipPath);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries) {
            if (!entries.TryAdd(entry.FullName, entry))
                throw new InvalidDataException($"The ZIP contains a duplicate entry: {entry.FullName}.");
        }
        var index = Entry(LunarImageCache.SetManifestName);
        var metadata = new byte[index.Length];
        using (var stream = index.Open()) {
            stream.ReadExactly(metadata);
            if (stream.ReadByte() != -1) throw new InvalidDataException("The ZIP manifest exceeds its declared size.");
        }
        var manifest = JsonSerializer.Deserialize<Manifest>(metadata, Json);
        if (manifest is not { Version: 1, Files.Length: > 0 } || string.IsNullOrWhiteSpace(manifest.Label))
            throw new InvalidDataException("This ZIP is missing a supported Unphased cache manifest.");
        CheckCapabilities(manifest.ReaderRequirements);

        var payload = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in manifest.Files) {
            if (member == null || !IsCacheFile(member.Path) || member.Bytes < 0
                || member.Sha256 == null || !Digest.IsMatch(member.Sha256) || !payload.TryAdd(member.Path, member))
                throw new InvalidDataException($"Invalid or duplicate cache file in the manifest: {member?.Path}.");
        }
        bool hasOverlays = payload.TryGetValue(LunarOverlaySnapshot.FileName, out var overlays);
        if (hasOverlays != manifest.ReaderRequirements.ContainsKey("overlaySnapshot")
            || hasOverlays && overlays.Bytes is <= 0 or > LunarOverlaySnapshot.Limit)
            throw new InvalidDataException("This ZIP has an invalid overlay declaration.");
        bool hasContainerIndex = payload.ContainsKey("kaguya-native/" + LunarKaguyaContainer.IndexFile);
        var kaguyaShards = payload.Keys.Where(name => name.StartsWith("kaguya-native/", StringComparison.Ordinal)
            && LunarKaguyaContainer.IsArchiveName(Path.GetFileName(name))).Select(Path.GetFileName).ToArray();
        if (hasContainerIndex != (kaguyaShards.Length > 0) || hasContainerIndex &&
            (!manifest.ReaderRequirements.TryGetValue("kaguyaContainer", out int containerVersion) || containerVersion < 1))
            throw new InvalidDataException("The ZIP has incomplete native Kaguya container requirements.");
        bool vectorOnly = !payload.Keys.Any(IsRaster);
        if (vectorOnly && (!payload.TryGetValue(LunarLayerRecipe.FileName, out var policyFile) ||
                policyFile.Bytes is <= 0 or > RecipeLimit ||
                !manifest.ReaderRequirements.TryGetValue("layerRecipe", out int policyVersion) || policyVersion != VectorOnlyRecipeVersion))
            throw new InvalidDataException("This ZIP contains neither prepared Atlas rasters nor a vector-only recipe.");

        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "INSTALL.txt", Prefix, Prefix + "kaguya-native/", Prefix + LunarImageCache.SetManifestName,
            Prefix + LunarImageCache.FileName, Prefix + EncodingName
        };
        foreach (var member in payload.Values) {
            expected.Add(Prefix + member.Path);
            if (!entries.TryGetValue(Prefix + member.Path, out var file) || file.Length != member.Bytes)
                throw new InvalidDataException($"{member.Path} is missing or has the wrong size.");
        }
        if (entries.Keys.FirstOrDefault(name => !expected.Contains(name)) is { } unexpected)
            throw new InvalidDataException($"Unexpected ZIP entry: {unexpected}.");
        var description = Entry(LunarImageCache.FileName);
        var legacyEncoding = !payload.ContainsKey(EncodingName) && entries.ContainsKey(Prefix + EncodingName)
            ? Entry(EncodingName) : null;

        string parent = Path.GetDirectoryName(target);
        Directory.CreateDirectory(parent);
        LunarCacheStorage.RejectLink(parent);
        var drive = new DriveInfo(Path.GetPathRoot(parent));
        long remaining = drive.AvailableFreeSpace - index.Length - description.Length - (legacyEncoding?.Length ?? 0);
        foreach (var member in payload.Values) {
            if (member.Bytes > remaining)
                throw new IOException("There is insufficient free space to stage this cache alongside the current cache.");
            remaining -= member.Bytes;
        }
        using var cacheLock = LunarCacheStorage.LockForChange(target);
        if (File.Exists(target)) throw new IOException($"A file occupies the cache folder: {target}");
        string staging = Path.Combine(parent, ".lunar-atlas-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try {
            var buffer = ArrayPool<byte>.Shared.Rent(1024 * 1024);
            try {
                foreach (var member in payload.Values) {
                    progress?.Report(member.Path);
                    Copy(entries[Prefix + member.Path], member.Path, member.Sha256);
                }
                Copy(index, LunarImageCache.SetManifestName);
                Copy(description, LunarImageCache.FileName);
                if (legacyEncoding != null) Copy(legacyEncoding, EncodingName);
            } finally { ArrayPool<byte>.Shared.Return(buffer); }

            if (hasOverlays) LunarOverlaySnapshot.Read(staging);
            var imageCache = LunarImageCache.ReadDescription(staging);
            if (imageCache?.Label != manifest.Label || vectorOnly && imageCache.Layers.Length != 0)
                throw new InvalidDataException("The ZIP has an invalid Image Cache description.");
            string recipePath = Path.Combine(staging, LunarLayerRecipe.FileName);
            var recipe = File.Exists(recipePath) ? LunarLayerRecipe.Read(recipePath, staging) : null;
            if (vectorOnly && recipe is not { Version: VectorOnlyRecipeVersion, VectorBase: true,
                Terrain.Length: 0, ArchiveLayers: null or { Length: 0 } })
                throw new InvalidDataException("This ZIP has an invalid vector-only recipe.");
            if (hasContainerIndex) LunarKaguyaContainer.VerifySet(Path.Combine(staging, "kaguya-native"), kaguyaShards);

            string previous = Directory.Exists(target)
                ? Path.Combine(parent, "lunar-atlas-backup-" + Guid.NewGuid().ToString("N")) : null;
            if (previous != null) Directory.Move(target, previous);
            try {
                Directory.Move(staging, target);
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
                Restore(previous, target, error);
                throw;
            }
            return new(manifest.Label, previous);

            void Copy(ZipArchiveEntry entry, string name, string checksum = null) {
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
        } finally {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
                LunarRasterDiagnostics.Error($"Unphased could not remove the incomplete cache at {staging}.", error);
            }
        }

        ZipArchiveEntry Entry(string name) =>
            entries.TryGetValue(Prefix + name, out var entry) && entry.Length <= MetadataLimit
                ? entry : throw new InvalidDataException($"The ZIP is missing a valid {name}. Export the cache with Zip Export.");
    }

    private static bool IsRaster(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".jpg" or ".zlib" or ".gz" or ".tiles";

    private static bool IsCacheFile(string name) {
        if (name == null) return false;
        string[] parts = name.Split('/');
        if (parts.Any(part => !FileName.IsMatch(part) || part.EndsWith('.') || DeviceName.IsMatch(part))) return false;
        if (parts.Length == 2) return parts[0] == "kaguya-native"
            && (parts[1] == LunarKaguyaContainer.IndexFile || parts[1].EndsWith(".tiles", StringComparison.OrdinalIgnoreCase));
        return parts.Length == 1 && (IsRaster(name) || name is
            LunarOverlaySnapshot.FileName or LunarLayerRecipe.FileName or EncodingName or LunarPhotoCalibration.FileName or "wac-emp-north-152.json" or
            "photo-selected.txt" or "elevation-selected.txt" or "polar-selected.txt" or "regional-photo-selected.txt" or
            "wac-photo.enabled" or "wac-emp-north-152-installed.tiles.enabled");
    }

    private static void CheckCapabilities(Dictionary<string, int> required) {
        if (required == null) throw new InvalidDataException("The ZIP does not declare its cache reader requirements.");
        foreach (var (reader, version) in required) {
            int supported = reader switch {
                "overlaySnapshot" => LunarOverlaySnapshot.SupportedVersion,
                "layerRecipe" => LunarLayerRecipe.SupportedVersion,
                "archiveRaster" => LunarArchiveRaster.SupportedVersion,
                "kaguyaSource" => LunarKaguyaProduct.SupportedVersion,
                "kaguyaEdition" => LunarKaguyaProduct.SupportedEditionVersion,
                "kaguyaContainer" => LunarKaguyaContainer.SupportedVersion,
                "compactElevation" => LunarElevation.CompactGridVersion,
                "wacSector" => LunarWacProduct.SupportedEncodingVersion,
                _ => 0
            };
            if (version <= 0 || version > supported)
                throw new InvalidDataException($"This ZIP requires {reader} v{version}. Update the Unphased Nights plugin.");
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
