// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Security.Cryptography;

namespace Zakfo.Unphased.Features.atlas;

/// <summary>Converts read-only archive originals for the standalone cache tool.</summary>
internal static class LunarArchiveCacheBuilder {
    internal static void Build(string cacheName, string staging, string[] originals, Action<string> report,
        CancellationToken token, int? jpegQuality) {
        var nasa = LunarAtlasAssets.PhotoOptions.Concat(LunarAtlasAssets.ElevationOptions)
            .Concat(LunarAtlasAssets.PolarTiers.SelectMany(tier => tier.Caps)).SingleOrDefault(asset => asset.Cache == cacheName);
        if (nasa != null) {
            using var source = Verify(originals.Single(), nasa.Bytes, nasa.Checksum, report, token);
            report("Converting the raster");
            LunarAtlasAssets.ConvertNasa(source, staging, nasa, token, jpegQuality);
            report("Validating the Atlas raster cache");
            LunarRasterCache.VerifyPortable(staging, nasa, nasa.LocalFreeBytes, token);
            return;
        }
        if (cacheName == Path.GetFileName(LunarAtlasAssets.RobbinsCachePath)) {
            using var source = Verify(originals.Single(), 96_227_201, LunarAtlasAssets.RobbinsSha256, report, token);
            report("Converting the crater catalogue");
            LunarCraterCatalog.ConvertArchive(source, staging, token);
            return;
        }
        var wac = LunarWacPhoto.Products.SingleOrDefault(product => Path.GetFileName(product.InstalledPath) == cacheName)
            ?? throw new ArgumentException($"Unknown Atlas cache: {cacheName}");
        var recipe = LunarWacInstallation.RecipeFor(wac);
        var expected = LunarWacInstallation.SourcesFor(wac, recipe);
        if (originals.Length != expected.Length)
            throw new InvalidDataException("This WAC sector requires all its original bands.");
        var bands = new List<LunarWacBand>();
        try {
            for (int i = 0; i < expected.Length; i++) {
                var band = expected[i];
                bands.Add(new LunarWacBand(band, Verify(originals[i], band.Length, band.Hash, report, token)));
            }
            report("Registering and tiling the WAC sector");
            LunarWacConverter.Build(staging, wac, bands, recipe, token);
            report("Validating the Atlas WAC cache");
            LunarPolarPhoto.VerifyInstalledArchive(staging, token, wac: wac);
        } finally {
            foreach (var band in bands) band.Dispose();
        }
    }

    private static FileStream Verify(string path, long length, string checksum, Action<string> report,
        CancellationToken token) {
        report($"Verifying {Path.GetFileName(path)}");
        var stream = File.OpenRead(path);
        try {
            if (stream.Length != length)
                throw new InvalidDataException($"{Path.GetFileName(path)} does not have the published size.");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 20];
            int read;
            while ((read = stream.Read(buffer)) > 0) {
                token.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
            }
            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(checksum, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{Path.GetFileName(path)} does not match the published SHA-256.");
            stream.Position = 0;
            return stream;
        } catch {
            stream.Dispose();
            throw;
        }
    }
}
