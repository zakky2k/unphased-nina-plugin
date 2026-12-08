// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace Zakfo.Unphased.Features.atlas;

/// <summary>Converts read-only archive originals for the standalone cache tool.</summary>
internal static class LunarArchiveCacheBuilder {
    internal static void PreparePhoto(string original, string staging, Action<string> report, CancellationToken token) {
        var nasa = LunarAtlasAssets.PhotoOptions.Single(asset => asset.File == LunarAtlasAssets.Full2025Photo);
        using var source = Verify(original, nasa.Bytes, nasa.Checksum, report, token);
        var rgb = new LunarRgb48Tiff(source, nasa.Width, nasa.Height);
        report("Preparing lossless 8-bit imagery");
        LunarRasterCache.Convert(nasa.Width, nasa.Height, staging, false, token,
            (y, rows, band) => rgb.ReadBand(y, rows, band, token), preparedPhoto: true);
    }

    internal static void EncodePhoto(string prepared, string staging, Action<string> report,
        CancellationToken token, int? jpegQuality) {
        var nasa = LunarAtlasAssets.PhotoOptions.Single(asset => asset.File == LunarAtlasAssets.Full2025Photo);
        report("Encoding NASA JPEG tiles from prepared imagery");
        LunarRasterCache.EncodePreparedPhoto(prepared, staging, nasa.Width, nasa.Height, jpegQuality ?? 92, token);
        LunarRasterCache.VerifyPortable(staging, nasa, nasa.LocalFreeBytes, token);
    }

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
        BuildWac(wac, staging, originals, report, token);
    }

    internal static void BuildWac(LunarWacProduct wac, string staging, string[] originals, Action<string> report,
        CancellationToken token, LunarWacBuildProfile profile = null) {
        var recipe = LunarWacInstallation.RecipeFor(wac);
        var expected = LunarWacInstallation.SourcesFor(wac, recipe);
        if (originals.Length != expected.Length)
            throw new InvalidDataException("This WAC sector requires all its original bands.");
        var bands = new List<LunarWacBand>();
        long start = Stopwatch.GetTimestamp();
        try {
            for (int i = 0; i < expected.Length; i++) {
                var band = expected[i];
                bands.Add(new LunarWacBand(band, Verify(originals[i], band.Length, band.Hash, report, token)));
            }
            long verified = Stopwatch.GetTimestamp();
            report("Registering and tiling the WAC sector");
            LunarWacConverter.Build(staging, wac, bands, recipe, token, profile);
            long converted = Stopwatch.GetTimestamp();
            report("Validating the Atlas WAC cache");
            LunarPolarPhoto.VerifyInstalledArchive(staging, token, wac: wac);
            if (profile != null) {
                profile.VerifyInputsTicks = verified - start;
                profile.ConvertTicks = converted - verified;
                profile.ValidateAndCommitTicks = Stopwatch.GetTimestamp() - converted;
            }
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
