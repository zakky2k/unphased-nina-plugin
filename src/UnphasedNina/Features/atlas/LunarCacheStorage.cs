// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;

namespace Zakfo.Unphased.Features.atlas;

internal static class LunarCacheStorage {
    internal static FileStream LockForChange(string target) {
        string parent = Path.GetDirectoryName(target);
        RejectLink(parent);
        string locks = Path.Combine(parent, ".lunar-downloads");
        RejectLink(locks);
        Directory.CreateDirectory(locks);
        string path = Path.Combine(locks, $"atlas-cache-{Path.GetFileName(target)}.lock");
        RejectLink(path);
        var stream = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        try {
            stream.Lock(0, 1);
        } catch (IOException error) {
            stream.Dispose();
            throw new IOException("Another operation is using the Atlas cache. Wait for it to finish and try again.", error);
        }
        try {
            if (File.Exists(Path.Combine(parent, $".{Path.GetFileName(target)}-deploy-pending.json")))
                throw new IOException("An earlier Cache Builder deployment needs recovery. Close NINA and refresh Cache Builder.");
            RejectLink(target);
            return stream;
        } catch {
            stream.Dispose();
            throw;
        }
    }

    internal static void RejectLink(string path) {
        if (Path.Exists(path)) RejectLink(new FileInfo(path));
    }

    private static void RejectLink(FileSystemInfo path) {
        if (path.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"This cache location is a link or junction: {path.FullName}");
    }

    internal static long Measure(string target) {
        var folder = new DirectoryInfo(target);
        if (!folder.Exists) throw new IOException("There is no installed Atlas cache to delete.");
        long bytes = 0;
        var directories = new Stack<DirectoryInfo>();
        directories.Push(folder);
        while (directories.TryPop(out var directory)) {
            RejectLink(directory);
            foreach (var entry in directory.EnumerateFileSystemInfos()) {
                RejectLink(entry);
                if (entry is DirectoryInfo child) directories.Push(child);
                else bytes += ((FileInfo)entry).Length;
            }
        }
        return bytes;
    }

    internal static Deletion PrepareDeletion(string target) {
        target = Path.GetFullPath(target);
        var cacheLock = LockForChange(target);
        try {
            long bytes = Measure(target);
            return new(target, bytes, cacheLock);
        } catch {
            cacheLock.Dispose();
            throw;
        }
    }

    internal sealed class Deletion(string target, long bytes, FileStream cacheLock) : IDisposable {
        internal long Bytes { get; } = bytes;

        internal void Delete() {
            RejectLink(target);
            string removed = Path.Combine(Path.GetDirectoryName(target), ".lunar-atlas-delete-" + Guid.NewGuid().ToString("N"));
            // Detach the complete set before removing files so a partly deleted set cannot be loaded.
            Directory.Move(target, removed);
            try {
                Directory.Delete(removed, recursive: true);
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
                throw new IOException("The cache was deactivated, but some files could not be deleted. " +
                    $"Close any app using them and remove this folder to recover the remaining space:\n{removed}\n\n{error.Message}", error);
            }
        }

        public void Dispose() => cacheLock.Dispose();
    }
}
