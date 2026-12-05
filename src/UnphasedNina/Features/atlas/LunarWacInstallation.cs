// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Zakfo.Unphased.Features.atlas {
    internal sealed record LunarWacRing(double Latitude, double[][] Coefficients);
    internal sealed record LunarWacRecipe(string[] Hashes, double[] Shift, LunarWacRing[] Rings);

    internal sealed record LunarWacSource(string Id, string Hash, string ArchiveFolder, int Width, int Height) {
        private const string PdsDirectory = "https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/";
        internal string FileName => Id + ".IMG";
        internal string Url => PdsDirectory + FileName;
        internal int RowBytes => Width * sizeof(float);
        internal long Length => (long)RowBytes * (Height + 1);
    }

    internal sealed class LunarWacInstallation {
        private static readonly Lazy<Dictionary<string, LunarWacRecipe>> Recipes = new(() => {
            using var data = typeof(LunarWacInstallation).Assembly.GetManifestResourceStream("LunarAtlas.WacRecipes.json");
            return JsonSerializer.Deserialize<Dictionary<string, LunarWacRecipe>>(data,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        });

        private sealed record SourceInput(LunarWacSource Source, string LocalPath);
        private sealed record TransferProgress(IProgress<double> Progress, long Complete, long Length, long Total) : IProgress<double> {
            public void Report(double fraction) => Progress?.Report((Complete + fraction * Length) / Total);
        }

        private readonly LunarWacProduct product;
        private readonly LunarWacRecipe recipe;
        private readonly SourceInput[] inputs;
        private readonly LunarWacBuildProfile profile;
        internal long DownloadBytes { get; }
        internal LunarWacProduct Product => product;
        internal static string DefaultArchive => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Lunar Atlas Source Archive", "LROC", "WAC_EMP");
        internal long FreeBytes => DownloadBytes + product.FileLimit;
        internal IEnumerable<string> LocalPaths => inputs.Where(input => input.LocalPath != null).Select(input => input.LocalPath);
        internal IEnumerable<LunarWacSource> Missing => inputs.Where(input => input.LocalPath == null).Select(input => input.Source);

        internal LunarWacInstallation(LunarWacProduct product, string archiveRoot = null, bool archiveOnly = false,
            LunarWacBuildProfile profile = null) {
            this.product = product;
            this.profile = profile;
            archiveRoot ??= DefaultArchive;
            recipe = RecipeFor(product);
            inputs = SourcesFor(product, recipe).Select(source => {
                string archived = Path.Combine(archiveRoot, source.ArchiveFolder, source.FileName);
                string inbox = Path.Combine(LunarAtlasAssets.FolderPath, source.FileName);
                return new SourceInput(source, File.Exists(archived) ? archived : !archiveOnly && File.Exists(inbox) ? inbox : null);
            }).ToArray();
            DownloadBytes = Missing.Sum(source => source.Length);
        }

        internal static LunarWacRecipe RecipeFor(LunarWacProduct product) => Recipes.Value[product.Code];

        internal static LunarWacSource[] SourcesFor(LunarWacProduct product, LunarWacRecipe recipe) {
            int[] wavelengths = product.Pitch == 304 ? [643, 566, 415, 643] : [643, 566, 415];
            return wavelengths.Select((wavelength, index) => {
                int pitch = index == 3 ? 304 : 152;
                var grid = product with { Pitch = pitch };
                string folder = grid.Polar ? $"{(grid.North ? "north" : "south")}-{pitch}"
                    : Path.Combine("equatorial", grid.Code);
                return new LunarWacSource($"WAC_EMP_{wavelength}NM_{grid.Code}_{pitch}P", recipe.Hashes[index],
                    folder, grid.Width, grid.Height);
            }).ToArray();
        }

        internal IEnumerable<string> ArchiveProblems() {
            foreach (var input in inputs) {
                string path = Path.Combine(input.Source.ArchiveFolder, input.Source.FileName);
                var file = input.LocalPath == null ? null : new FileInfo(input.LocalPath);
                if (file == null || !file.Exists) yield return "Missing " + path;
                else if (file.Length != input.Source.Length) yield return "Unexpected size for " + path;
            }
        }

        internal async Task InstallAsync(IProgress<double> progress, CancellationToken token) {
            Directory.CreateDirectory(LunarAtlasAssets.FolderPath);
            if (new DriveInfo(Path.GetPathRoot(LunarAtlasAssets.FolderPath)).AvailableFreeSpace < FreeBytes)
                throw new IOException("There is insufficient free space to build this WAC_EMP cache.");

            string scratch = product.InstalledPath + "." + Guid.NewGuid().ToString("N");
            var downloads = new List<string>();
            var sources = new List<LunarWacBand>();
            try {
                long stage = profile == null ? 0 : Stopwatch.GetTimestamp();
                long complete = 0;
                foreach (var input in inputs) {
                    token.ThrowIfCancellationRequested();
                    var source = input.Source;
                    string path = input.LocalPath;
                    if (path == null) {
                        path = scratch + $".{sources.Count}.part";
                        downloads.Add(path);
                        await LunarAtlasAssets.FetchAsync(source.Url, path, source.Length, source.Hash,
                            new TransferProgress(progress, complete, source.Length, DownloadBytes), token).ConfigureAwait(false);
                        complete += source.Length;
                    }
                    var file = File.OpenRead(path);
                    try {
                        if (file.Length != source.Length || (input.LocalPath != null &&
                                Convert.ToHexString(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)) != source.Hash))
                            throw new InvalidDataException($"{source.FileName} did not match the pinned LROC original.");
                        sources.Add(new LunarWacBand(source, file));
                    } catch {
                        file.Dispose();
                        throw;
                    }
                }
                progress?.Report(1);
                if (profile != null) {
                    profile.VerifyInputsTicks = Stopwatch.GetTimestamp() - stage;
                    stage = Stopwatch.GetTimestamp();
                }
                await LunarPolarPhoto.BuildAndInstallWacAsync(product, staging => {
                    LunarWacConverter.Build(staging, product, sources, recipe, token, profile);
                    if (profile != null) {
                        profile.ConvertTicks = Stopwatch.GetTimestamp() - stage;
                        stage = Stopwatch.GetTimestamp();
                    }
                    return Task.CompletedTask;
                }, token).ConfigureAwait(false);
                if (profile != null) profile.ValidateAndCommitTicks = Stopwatch.GetTimestamp() - stage;
            } finally {
                foreach (var source in sources) source.Dispose();
                foreach (string download in downloads) File.Delete(download);
            }
        }
    }
}
