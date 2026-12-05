// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Zakfo.Unphased.Features.atlas {
    internal static class LunarAtlasCacheBundle {
        private const int Version = 1;
        internal const string ManifestName = "atlas-cache-bundle.json";
        private const int ManifestLimit = 32 << 10;

        private sealed record Cache(string Name, long Limit, Action<string, CancellationToken> Verify);
        internal sealed record Entry(string Name, long Bytes, string Sha256);
        private sealed record Manifest(int Version, Entry[] Files);

        private static readonly Dictionary<string, Cache> Caches = BuildInventory().ToDictionary(cache => cache.Name,
            StringComparer.Ordinal);

        private static IEnumerable<Cache> BuildInventory() {
            foreach (var asset in LunarAtlasAssets.ElevationOptions.Concat(LunarAtlasAssets.PhotoOptions)
                         .Concat(LunarAtlasAssets.PolarTiers.SelectMany(tier => tier.Caps))) {
                long limit = asset.ConvertedBytes * 2 + (16L << 20);
                yield return new(asset.Cache, limit, (path, token) => LunarRasterCache.VerifyPortable(path, asset, limit, token));
            }
            yield return new(Path.GetFileName(LunarAtlasAssets.RobbinsCachePath), 32L << 20, (path, token) => {
                LunarCraterCatalog.Load(path, token);
            });
            yield return new(Path.GetFileName(LunarPolarPhoto.InstalledPath), LunarPhotoArchive.NorthFileLimit,
                (path, token) => LunarPolarPhoto.VerifyInstalledArchive(path, token));
            foreach (var product in LunarWacPhoto.Products)
                yield return new(Path.GetFileName(product.InstalledPath), product.FileLimit,
                    (path, token) => LunarPolarPhoto.VerifyInstalledArchive(path, token, wac: product));
            foreach (var photo in LunarRegionalPhoto.Options)
                yield return new(Path.GetFileName(photo.InstalledPath), photo.FileLimit,
                    (path, token) => LunarPolarPhoto.VerifyInstalledArchive(path, token, regional: photo));
        }

        internal static Entry[] Installed(string root) => Caches.Values
            .Select(cache => new Entry(cache.Name, LunarAtlasAssets.CacheBytes(Path.Combine(root, cache.Name)), null))
            .Where(file => file.Bytes > 0).ToArray();

        internal static Entry[] Read(string bundle) {
            using var index = OpenSource(Path.Combine(bundle, ManifestName));
            if (index.Length <= 0 || index.Length > ManifestLimit)
                throw new InvalidDataException("The Lunar Atlas bundle index has an unexpected size.");
            var manifest = JsonSerializer.Deserialize<Manifest>(index);
            if (manifest == null || manifest.Version != Version || manifest.Files == null
                || manifest.Files.Length == 0 || manifest.Files.Length > Caches.Count + 2)
                throw new InvalidDataException("The selected folder does not contain a compatible Lunar Atlas bundle.");

            var names = new HashSet<string>(StringComparer.Ordinal);
            var supported = new List<Entry>();
            foreach (var file in manifest.Files) {
                if (file?.Name == null || !names.Add(file.Name) || file.Bytes <= 0 || file.Sha256?.Length != 64
                    || !file.Sha256.All(Uri.IsHexDigit))
                    throw new InvalidDataException("The Lunar Atlas bundle index contains an invalid cache entry.");
                if (LunarRegionalPhoto.IsRetiredCache(file.Name) && file.Bytes <= LunarPhotoArchive.RegionalFileLimit)
                    continue;
                if (!Caches.TryGetValue(file.Name, out var cache) || file.Bytes > cache.Limit)
                    throw new InvalidDataException("The Lunar Atlas bundle index contains an invalid cache entry.");
                supported.Add(file);
            }
            if (supported.Count == 0)
                throw new InvalidDataException("The selected folder contains no supported Lunar Atlas caches.");
            return supported.ToArray();
        }

        internal static Entry[] Missing(string root, Entry[] files) =>
            files.Where(file => !File.Exists(Path.Combine(root, file.Name))).ToArray();

        internal static async Task ExportAsync(string root, string destination, Entry[] files,
            IProgress<double> progress, CancellationToken token) {
            if (Directory.Exists(destination)) throw new IOException("An export already exists at the selected path.");
            string parent = Path.GetDirectoryName(destination);
            CheckFreeSpace(parent, files);
            string staging = NewStaging(parent);
            try {
                var copied = await CopyAsync(root, staging, files, progress, token, verify: false).ConfigureAwait(false);
                using (var index = File.Create(Path.Combine(staging, ManifestName)))
                    await JsonSerializer.SerializeAsync(index, new Manifest(Version, copied), cancellationToken: token)
                        .ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                Directory.Move(staging, destination);
            } finally {
                DeleteStaging(staging);
            }
        }

        internal static async Task ImportAsync(string bundle, string root, Entry[] files,
            IProgress<double> progress, CancellationToken token) {
            var pending = Missing(root, files);
            if (pending.Length == 0) return;
            Directory.CreateDirectory(root);
            CheckFreeSpace(root, pending);
            string staging = NewStaging(root);
            try {
                await CopyAsync(bundle, staging, pending, progress, token, verify: true).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                // Every cache has passed verification before installing any of the new files.
                foreach (var file in pending) {
                    string destination = Path.Combine(root, file.Name);
                    try {
                        File.Move(Path.Combine(staging, file.Name), destination, overwrite: false);
                    } catch (IOException) when (File.Exists(destination)) {
                        // Keep a cache installed by another Atlas session while the copy was running.
                    }
                }
            } finally {
                DeleteStaging(staging);
            }
        }

        private static async Task<Entry[]> CopyAsync(string source, string destination, Entry[] files,
            IProgress<double> progress, CancellationToken token, bool verify) {
            long total = files.Sum(file => file.Bytes), copied = 0;
            double reported = 0;
            var result = new List<Entry>(files.Length);
            var buffer = new byte[1 << 20];
            foreach (var file in files) {
                token.ThrowIfCancellationRequested();
                var cache = Caches[file.Name];
                string outputPath = Path.Combine(destination, file.Name);
                try {
                    string digest;
                    using (var input = OpenSource(Path.Combine(source, file.Name))) {
                        if (input.Length != file.Bytes || file.Bytes <= 0 || file.Bytes > cache.Limit)
                            throw new InvalidDataException("The cache has an unexpected size.");
                        using var output = File.Open(outputPath, FileMode.CreateNew);
                        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        long remaining = file.Bytes;
                        while (remaining > 0) {
                            int size = (int)Math.Min(remaining, buffer.Length);
                            await input.ReadExactlyAsync(buffer.AsMemory(0, size), token).ConfigureAwait(false);
                            await output.WriteAsync(buffer.AsMemory(0, size), token).ConfigureAwait(false);
                            hash.AppendData(buffer, 0, size);
                            remaining -= size;
                            copied += size;
                            double fraction = (double)copied / total;
                            if (fraction - reported >= .01 || copied == total) {
                                progress?.Report(fraction);
                                reported = fraction;
                            }
                        }
                        if (input.ReadByte() != -1) throw new InvalidDataException("The cache changed during transfer.");
                        digest = Convert.ToHexString(hash.GetHashAndReset());
                    }

                    if (verify) {
                        if (!StringComparer.OrdinalIgnoreCase.Equals(file.Sha256, digest))
                            throw new InvalidDataException("The cache checksum differs from the bundle index.");
                        cache.Verify(outputPath, token);
                    }
                    result.Add(file with { Sha256 = digest });
                } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                    or JsonException or FormatException or InvalidOperationException or NotSupportedException
                    or KeyNotFoundException or ArgumentException or OverflowException) {
                    throw new InvalidDataException($"Could not transfer {file.Name}. {ex.Message}", ex);
                }
            }
            return result.ToArray();
        }

        private static FileStream OpenSource(string path) {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Lunar Atlas bundles use regular files.");
            return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }

        private static void CheckFreeSpace(string folder, Entry[] files) {
            string drive = Path.GetPathRoot(folder);
            if (drive != null && !drive.StartsWith(@"\\", StringComparison.Ordinal)
                && new DriveInfo(drive).AvailableFreeSpace < files.Sum(file => file.Bytes) + ManifestLimit)
                throw new IOException("There is insufficient free space for this Lunar Atlas cache transfer.");
        }

        private static string NewStaging(string folder) =>
            Directory.CreateDirectory(Path.Combine(folder, ".unphased-cache-" + Guid.NewGuid().ToString("N"))).FullName;

        private static void DeleteStaging(string staging) {
            if (!Directory.Exists(staging)) return;
            foreach (var name in Caches.Keys) File.Delete(Path.Combine(staging, name));
            File.Delete(Path.Combine(staging, ManifestName));
            Directory.Delete(staging);
        }
    }
}
