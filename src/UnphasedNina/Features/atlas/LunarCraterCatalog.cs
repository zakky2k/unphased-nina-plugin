// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

#nullable enable

using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Windows;

namespace Zakfo.Unphased.Features.atlas {
    internal sealed class LunarCraterCatalog {
        private const int TileDegrees = 5;
        private const int LongitudeTiles = 360 / TileDegrees;
        private const int LatitudeTiles = 180 / TileDegrees;
        private const int CatalogCount = 1_296_796;
        private const string CsvName = "lunar_crater_database_robbins_2018.csv";
        private const int CacheSignature = 0x3143524c; // LRC1

        internal readonly record struct Crater(float Latitude, float Longitude, float Diameter, int Id) {
            internal Vector3 Direction { get; } = LunarProjection.Direction(Latitude, Longitude);
            internal string Name => FormattableString.Invariant($"Robbins {Id / 10_000_000:00}-{Id / 1_000_000 % 10}-{Id % 1_000_000:000000}");
        }

        private sealed record Tile(Vector3 Center, Crater[] Craters);
        private readonly Tile[] tiles;

        private LunarCraterCatalog(Tile[] tiles) => this.tiles = tiles;

        internal static void ConvertArchive(Stream source, string cache, CancellationToken token) {
            using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
            var csv = archive.Entries.Single(entry => entry.Name == CsvName);
            using var reader = new StreamReader(csv.Open());
            using var file = File.Create(cache);
            using var compressed = new GZipStream(file, CompressionLevel.Fastest);
            using var writer = new BinaryWriter(compressed);
            var header = reader.ReadLine()?.Split(',');
            if (header is not ["CRATER_ID", "LAT_CIRC_IMG", "LON_CIRC_IMG", _, _, "DIAM_CIRC_IMG", ..])
                throw new InvalidDataException("Unexpected Robbins catalog columns.");
            writer.Write(CacheSignature);
            writer.Write(CatalogCount);
            for (int i = 0; i < CatalogCount; i++) {
                if (i % 4096 == 0) token.ThrowIfCancellationRequested();
                ReadOnlySpan<char> row = (reader.ReadLine() ?? throw new InvalidDataException("Incomplete Robbins catalog.")).AsSpan();
                int id = ParseId(NextField(ref row));
                float latitude = float.Parse(NextField(ref row), CultureInfo.InvariantCulture);
                float longitude = float.Parse(NextField(ref row), CultureInfo.InvariantCulture);
                NextField(ref row);
                NextField(ref row);
                float diameter = float.Parse(NextField(ref row), CultureInfo.InvariantCulture);
                writer.Write(latitude);
                writer.Write(longitude > 180 ? longitude - 360 : longitude);
                writer.Write(diameter);
                writer.Write(id);
            }
            if (reader.ReadLine() != null) throw new InvalidDataException("Unexpected Robbins catalog row count.");
        }

        private static ReadOnlySpan<char> NextField(ref ReadOnlySpan<char> row) {
            int end = row.IndexOf(',');
            if (end < 0) throw new InvalidDataException("Incomplete Robbins catalog row.");
            var field = row[..end];
            row = row[(end + 1)..];
            return field;
        }

        private static int ParseId(ReadOnlySpan<char> field) =>
            int.Parse(field[..2], CultureInfo.InvariantCulture) * 10_000_000 +
            int.Parse(field.Slice(3, 1), CultureInfo.InvariantCulture) * 1_000_000 +
            int.Parse(field[5..], CultureInfo.InvariantCulture);

        internal static LunarCraterCatalog? Load(string cache, CancellationToken token = default) {
            if (!File.Exists(cache)) return null;
            using var file = File.Open(cache, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var compressed = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new BinaryReader(new BufferedStream(compressed));
            if (reader.ReadInt32() != CacheSignature || reader.ReadInt32() != CatalogCount)
                throw new InvalidDataException("Unexpected Robbins cache format.");

            var groups = new List<Crater>?[LatitudeTiles * LongitudeTiles];
            for (int i = 0; i < CatalogCount; i++) {
                if (i % 4096 == 0) token.ThrowIfCancellationRequested();
                float latitude = reader.ReadSingle();
                float longitude = reader.ReadSingle();
                float diameter = reader.ReadSingle();
                int id = reader.ReadInt32();
                if (!(Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180 && diameter is >= 1 and <= 3500))
                    throw new InvalidDataException("Invalid Robbins crater geometry.");
                int y = Math.Min((int)((latitude + 90) / TileDegrees), LatitudeTiles - 1);
                int x = Math.Min((int)((longitude + 180) / TileDegrees), LongitudeTiles - 1);
                (groups[y * LongitudeTiles + x] ??= new()).Add(new(latitude, longitude, diameter, id));
            }
            if (reader.BaseStream.ReadByte() != -1) throw new InvalidDataException("Unexpected Robbins cache data.");

            var tiles = new List<Tile>();
            for (int i = 0; i < groups.Length; i++) {
                if (groups[i] is not { } group) continue;
                group.Sort((a, b) => b.Diameter.CompareTo(a.Diameter));
                var center = LunarProjection.Direction((i / LongitudeTiles + .5) * TileDegrees - 90,
                    (i % LongitudeTiles + .5) * TileDegrees - 180);
                tiles.Add(new(center, group.ToArray()));
            }
            return new(tiles.ToArray());
        }

        internal IEnumerable<Crater> Candidates(LunarProjection frame, Rect normalizedViewport, double minimumDiameter) {
            // A 5° tile fits within 5° of its center, taking latitude then longitude.
            // Allow additional margin for the lunar perspective projection.
            const double tileMargin = .095;
            normalizedViewport.Inflate(tileMargin, tileMargin);
            foreach (var tile in tiles) {
                if (tile.Craters[0].Diameter < minimumDiameter ||
                    Vector3.Dot(frame.ViewDirection, tile.Center) < -tileMargin) continue;
                frame.TryProject(tile.Center, out var center);
                if (!normalizedViewport.Contains(center)) continue;
                foreach (var crater in tile.Craters) {
                    if (crater.Diameter < minimumDiameter) break;
                    yield return crater;
                }
            }
        }
    }
}
