// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;

namespace Zakfo.Unphased.Features.atlas {
    internal readonly record struct LunarWacBatchProgress(int Current, int Total, string Sector, double Fraction);

    internal sealed class LunarWacBatch {
        private readonly LunarWacInstallation[] pending;
        private readonly string archive;
        private readonly int total;
        internal int Pending => pending.Length;
        internal int AlreadyInstalled => total - Pending;
        internal long DownloadBytes => pending.Sum(step => step.DownloadBytes);
        internal long MaximumFreeBytes { get; }

        internal LunarWacBatch(int pitch, string archive = null) {
            this.archive = archive;
            var products = LunarWacPhoto.Products.Where(product => product.Pitch == pitch).ToArray();
            total = products.Length;
            pending = products.Where(product => product.InstalledBytes == 0 && !LunarWacPhoto.IncludedWithDetail(product))
                .Select(product => new LunarWacInstallation(product, archive, archiveOnly: archive != null)).ToArray();
            long previous = 0;
            foreach (var step in pending) {
                MaximumFreeBytes = Math.Max(MaximumFreeBytes, previous + step.FreeBytes);
                previous += step.Product.FileLimit;
            }
        }

        internal string[] ArchiveProblems() => archive == null ? [] : pending.SelectMany(step => step.ArchiveProblems()).ToArray();

        internal async Task InstallAsync(IProgress<LunarWacBatchProgress> progress, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            // Validate the folder before starting. An archive-only job must never fall back to a download.
            var problems = ArchiveProblems();
            if (problems.Length > 0) throw new InvalidDataException(problems[0]);
            for (int i = 0; i < pending.Length; i++) {
                token.ThrowIfCancellationRequested();
                var step = pending[i];
                var current = new LunarWacBatchProgress(i + 1, pending.Length, step.Product.Code, 0);
                progress?.Report(current);
                await step.InstallAsync(new StepProgress(progress, current), token).ConfigureAwait(false);
            }
        }

        private sealed record StepProgress(IProgress<LunarWacBatchProgress> Target, LunarWacBatchProgress Step) : IProgress<double> {
            public void Report(double fraction) => Target?.Report(Step with { Fraction = fraction });
        }
    }
}
