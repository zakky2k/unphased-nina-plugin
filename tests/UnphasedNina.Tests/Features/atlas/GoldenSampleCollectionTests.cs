// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.IO.Compression;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;
using static Zakfo.Unphased.Features.atlas.GoldenSampleCollection;

namespace Zakfo.Unphased.Tests.Features.atlas;

[TestFixture]
public sealed class GoldenSampleCollectionTests {
    private DirectoryInfo root;

    [SetUp]
    public void Prepare() => root = Directory.CreateTempSubdirectory("golden-sample-test-");

    [TearDown]
    public void Cleanup() => root.Delete(true);

    [Test]
    public void ReserveRoomForStagingAndLargestInnerZip() {
        Assert.That(Packs.Select(p => p.Body).Distinct().Count(), Is.EqualTo(11));
        Assert.That(Packs.Single(p => p.Body == "lunar").Name, Does.Contain("HighDetail"));
        long bytes = RequiredSpace(Packs);
        Assert.That(bytes, Is.GreaterThan(Packs.Sum(p => p.Expanded) + Packs.Max(p => p.Bytes)));
        Assert.Throws<IOException>(() => CheckSpace(Packs, bytes - 1));
        CheckSpace(Packs, bytes);
    }

    [TestCase("../bad.zip")]
    [TestCase("folder/other.zip")]
    [TestCase("README.TXT")]
    [TestCase("unknown.zip")]
    public void RejectUnsafeOrUnexpectedEntries(string extra) {
        string path = Path.Combine(root.FullName, "collection.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) {
            zip.CreateEntry(Packs[0].Name);
            zip.CreateEntry("README.txt");
            zip.CreateEntry(extra);
        }
        Assert.Throws<InvalidDataException>(() => Recognize(path));
    }

    [Test]
    public void SingleBodyArchivesKeepTheirExistingRoute() {
        string path = Path.Combine(root.FullName, "cache.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            zip.CreateEntry("mercury-atlas/photo0.zip");
        Assert.That(Recognize(path), Is.False);
    }

    [Test]
    public void FailedActivationRestoresBothExistingAndAbsentTargets() {
        var work = root.CreateSubdirectory("stage").FullName;
        var packs = Packs.Take(3).ToArray();
        var targets = packs.ToDictionary(p => p.Body,
            p => new Destination(Path.Combine(root.FullName, p.Body), p == packs[0]));
        var original = Directory.CreateDirectory(targets[packs[0].Body].Folder);
        File.WriteAllText(Path.Combine(original.FullName, "sentinel"), "previous");
        foreach (var pack in packs.Take(2)) Directory.CreateDirectory(Path.Combine(work, pack.Body));
        // No third staging folder. The first two moves must both be undone.
        Assert.Catch<IOException>(() => Activate(work, packs, targets));
        Assert.That(File.ReadAllText(Path.Combine(original.FullName, "sentinel")), Is.EqualTo("previous"));
        Assert.That(Directory.Exists(targets[packs[1].Body].Folder), Is.False);
        Assert.That(Directory.Exists(targets[packs[2].Body].Folder), Is.False);
    }
}
