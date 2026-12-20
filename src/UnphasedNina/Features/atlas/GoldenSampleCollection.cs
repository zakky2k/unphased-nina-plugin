// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Zakfo.Unphased.Features.atlas;

internal static class GoldenSampleCollection {
    internal sealed record Pack(string Body, string Description, long Bytes, long Expanded, string Name, string Sha256);
    internal sealed record Destination(string Folder, bool Existing);
    internal sealed record Receipt(string Body, string Backup);

    // golden-samples-v1.0.0.0 SHA256SUMS.txt. Pin the inner ZIPs, not an outer ZIP
    // timestamp, compression method or user-editable checksum file.
    internal static readonly Pack[] Packs = [
        new("mercury", "MDIS · 23,040 × 11,520", 323_313_705, 323_312_023,
            "Mercury-f50a01e66f824cb581587b97530a57ca.zip",
            "39bc22ac51407210ba0898ff0f330868073c8548f06f35920cadec661929e0d8"),
        new("venus", "Magellan · 8,192 × 4,096", 136_727_765, 136_726_473,
            "Venus-d51354d3541e445c93b1fdc8b679487b.zip",
            "5bbab1cff1b1c2d9503258cd502ae92f8a0b1ffbf0ff65a258f72ec8e465eafd"),
        new("lunar", "High Detail · LROC 27K + LOLA 64 ppd", 361_558_949, 361_557_417,
            "Unphased_Lunar_Compact-HighDetail_LROC-27K_LOLA-64ppd_2026-12-19_v3.4.zip",
            "5bf74504942ebb2ecbbae0122e0af5c1b57fce0796148b7dd2922d68e7d60de7"),
        new("mars", "Viking · 11,520 × 5,760", 13_844_060, 13_842_798,
            "Mars_Viking_2026-12-14_v2.2.zip",
            "f33aa435468a9bc3f0e8d6586f37c774212a2ecf6f43f18bc7d9a13ba62713ab"),
        new("jupiter", "OPAL · 3,600 × 1,800", 31_174_038, 31_172_350,
            "Jupiter-e38553ad77c54e52a8068bb8c3f051c2.zip",
            "a7815d5e716423fd131ba582c49dba6d72bef81ac18d746a99be544cd1ff2b83"),
        new("io", "SSI + Tvashtar · 11,520 × 5,760", 8_275_061, 8_273_875,
            "Io-8248bc01073048a5b554102a6589a721.zip",
            "78051dc9a372ff66662fd7b98d76adc9e2b478132285c6a6f466a4170bce38a8"),
        new("europa", "SSI · 19,632 × 9,816", 144_027_012, 144_024_844,
            "Europa-ddd68f4d61a944a3bb994f90f305aaa1.zip",
            "a26035ca3c635414fccea45cac8f35846fe3fc8065f79e1340e2af5a1df70c55"),
        new("ganymede", "SSI · 16,540 × 8,270", 131_977_286, 131_975_588,
            "Ganymede-e496c2ae7f4b4af7a33dc6f6df86f632.zip",
            "a75d87df15bd89bc9ddf22b15b235844df4c5f80cee7c2ae69eb1714a18343ff"),
        new("callisto", "SSI · 15,138 × 7,569", 22_821_930, 22_821_126,
            "Callisto-585eb6dbbb974f7eb7740260b3b25872.zip",
            "9842f48963fdc22d370f7f3f0ede1df34fb23796c9e6457de0788697b001a819"),
        new("saturn", "OPAL · 1,800 × 900", 4_704_179, 4_703_017,
            "Saturn-2387c7087e7640e39a510caac3299471.zip",
            "f7adc00cbe41f67b72ce7fa367b335e081263f747324017d95014868c413c33d"),
        new("enceladus", "ISS · 14,400 × 7,200", 35_326_975, 35_325_497,
            "Enceladus-bb7e1f1a9c984c839932fdf6acdbcd6d.zip",
            "22b15e8dd6e568ae94111c3ac7dab2423eda92968a9f2beebbb78719a3f338fc"),
    ];

    internal static bool Recognize(string path) {
        using var archive = ZipFile.OpenRead(path);
        if (!archive.Entries.Any(e => Packs.Any(p => e.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))))
            return false;
        CheckLayout(archive);
        return true;
    }

    private static Dictionary<string, ZipArchiveEntry> CheckLayout(ZipArchive archive) {
        const string message = "The Image Cache bundle must contain the 11 original ZIP files, including the High Detail lunar map. README.txt is optional.";
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in archive.Entries) {
            // No archive paths are ever used to construct a destination.
            if (e.FullName.IndexOfAny(['/', '\\', ':']) >= 0 || !entries.TryAdd(e.FullName, e) ||
                (e.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                ((e.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                throw new InvalidDataException(message);
        }
        if (entries.Remove("README.txt", out var readme) && readme.Length > 1024 * 1024)
            throw new InvalidDataException("The collection README is too large.");
        if (entries.Count != Packs.Length || Packs.Any(p => !entries.TryGetValue(p.Name, out var item) || item.Length != p.Bytes))
            throw new InvalidDataException(message);
        return entries;
    }

    internal static long RequiredSpace(IEnumerable<Pack> selection) {
        var items = selection.ToArray();
        return items.Length == 0 ? 0 : items.Sum(p => p.Expanded) + items.Max(p => p.Bytes) + (16L << 20);
    }

    internal static void CheckSpace(IEnumerable<Pack> selection, long available) {
        var required = RequiredSpace(selection);
        if (available < required)
            throw new IOException($"The cache drive needs {Math.Ceiling(required / 1048576d):N0} MiB free before importing.");
    }

    internal static List<Receipt> Install(string path, IReadOnlyDictionary<string, Destination> selection,
        IProgress<string> progress, CancellationToken token) {
        var packs = Packs.Where(p => selection.ContainsKey(p.Body)).ToArray();
        if (packs.Length == 0 || selection.Count != packs.Length) throw new InvalidDataException("Select at least one supported cache.");
        token.ThrowIfCancellationRequested();
        using var archive = ZipFile.OpenRead(path);
        var entries = CheckLayout(archive);
        var targets = packs.Select(p => Path.GetFullPath(selection[p.Body].Folder)).ToArray();
        var parent = Path.GetDirectoryName(targets[0]);
        if (parent == null || targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() != targets.Length ||
            targets.Any(t => !parent.Equals(Path.GetDirectoryName(t), StringComparison.OrdinalIgnoreCase)))
            throw new IOException("The cache folders must be separate folders under the same directory.");
        Directory.CreateDirectory(parent);
        LunarCacheStorage.RejectLink(parent);
        CheckSpace(packs, new DriveInfo(Path.GetPathRoot(parent)).AvailableFreeSpace);

        var locks = new Stack<FileStream>();
        string work = Path.Combine(parent, ".golden-import-" + Guid.NewGuid().ToString("N"));
        try {
            foreach (var target in targets) locks.Push(LunarCacheStorage.LockForChange(target));
            foreach (var target in selection.Values) {
                if (File.Exists(target.Folder) || Directory.Exists(target.Folder) != target.Existing)
                    throw new IOException("The installed caches changed. Reopen Import to review your selection.");
                if (Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(target.Folder))
                    + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Move the collection outside the cache folders before importing.");
            }
            Directory.CreateDirectory(work);
            var buffer = new byte[1024 * 1024];
            var nested = Path.Combine(work, "pack.zip");
            foreach (var pack in Packs) {
                token.ThrowIfCancellationRequested();
                bool selected = selection.ContainsKey(pack.Body);
                progress?.Report($"Checking {pack.Body}…");
                Verify(entries[pack.Name], pack, selected ? nested : null, buffer, token);
                if (!selected) continue;
                string stage = Path.Combine(work, pack.Body);
                progress?.Report($"Preparing {pack.Body}…");
                // The normal importer validates the body manifest, layers and individual files.
                var result = AtlasCachePackage.Install(nested, stage, stage, mercuryFolder: stage, rasterFolder: _ => stage);
                if (result?.BodyId != pack.Body) throw new InvalidDataException($"Unexpected cache for {pack.Body}.");
                File.Delete(nested);
            }
            token.ThrowIfCancellationRequested();
            progress?.Report("Activating verified caches…");
            return Activate(work, packs, selection);
        } finally {
            while (locks.TryPop(out var held)) held.Dispose();
            AtlasCachePackage.Cleanup(work);
        }
    }

    private static void Verify(ZipArchiveEntry entry, Pack pack, string file, byte[] buffer, CancellationToken token) {
        using var input = entry.Open();
        using var output = file == null ? null : File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long remaining = pack.Bytes;
        int n;
        while ((n = input.Read(buffer)) > 0) {
            token.ThrowIfCancellationRequested();
            if ((remaining -= n) < 0) throw new InvalidDataException($"Unexpected size for {pack.Name}.");
            hash.AppendData(buffer, 0, n);
            output?.Write(buffer, 0, n);
        }
        if (remaining != 0 || !Convert.ToHexString(hash.GetHashAndReset()).Equals(pack.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Checksum failed for {pack.Name}. Download the original collection again.");
    }

    // Only staged data lives under work. Previous caches always stay outside it.
    internal static List<Receipt> Activate(string work, Pack[] packs, IReadOnlyDictionary<string, Destination> selection) {
        var installed = new List<Receipt>();
        try {
            foreach (var pack in packs) {
                var target = selection[pack.Body];
                if (Directory.Exists(target.Folder) != target.Existing)
                    throw new IOException("Cache contents changed while preparing the import.");
                var backup = AtlasCachePackage.Activate(Path.Combine(work, pack.Body), target.Folder, pack.Body + "-atlas");
                installed.Add(new(pack.Body, backup));
            }
            return installed;
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            var failures = new List<string>();
            foreach (var item in installed.AsEnumerable().Reverse()) {
                string target = selection[item.Body].Folder;
                try {
                    Directory.Move(target, Path.Combine(work, item.Body));
                    if (item.Backup != null) Directory.Move(item.Backup, target);
                } catch (Exception restore) when (restore is IOException or UnauthorizedAccessException) {
                    failures.Add($"{item.Body} — {item.Backup ?? target} ({restore.Message})");
                }
            }
            if (failures.Count > 0)
                throw new IOException(error.Message + "\nManual recovery required:\n" + string.Join("\n", failures), error);
            throw;
        }
    }
}
