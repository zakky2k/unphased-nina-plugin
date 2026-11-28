// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Data.SQLite;
using System.Diagnostics;
using System.IO;

namespace Zakfo.Unphased.Features.planner {
    internal sealed record CatalogMatch(string ObjectType, CatalogExtent Extent);

    internal static class TargetCatalog {
        private const double Arcminute = 1.0 / 60;
        private const double MaximumArtworkRadius = 0.75;
        private const int MaximumCandidates = 32;
        private static readonly TimeSpan QueryBudget = TimeSpan.FromMilliseconds(250);

        internal static string FindType(FramingTarget target) => FindMatch(target)?.ObjectType;

        internal static string FindType(FramingTarget target, string path, TimeSpan budget) =>
            FindMatch(target, path, budget)?.ObjectType;

        internal static CatalogMatch FindMatch(FramingTarget target) {
            // Framing Assistant can recreate the object from just its name and coordinates.
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NINA", "NINA.sqlite");
            return FindMatch(target, path, QueryBudget);
        }

        internal static CatalogMatch FindMatch(FramingTarget target, string path, TimeSpan budget) {
            if (!File.Exists(path) || budget <= TimeSpan.Zero) return null;
            var watch = Stopwatch.StartNew();
            var options = new SQLiteConnectionStringBuilder {
                DataSource = path, ReadOnly = true, FailIfMissing = true, DefaultTimeout = 1,
                BusyTimeout = 50, DefaultMaximumSleepTime = 50, ProgressOps = 2000
            };
            using var connection = new SQLiteConnection(options.ConnectionString);
            try {
                connection.Open();
                connection.Progress += (_, args) => {
                    if (watch.Elapsed >= budget) args.ReturnCode = SQLiteProgressReturnCode.Interrupt;
                };
                var match = ReadMatch(connection, target);
                return watch.Elapsed < budget ? match : null;
            } catch (SQLiteException ex) when (((SQLiteErrorCode)((int)ex.ResultCode & 0xff))
                is SQLiteErrorCode.Busy or SQLiteErrorCode.Locked or SQLiteErrorCode.Interrupt) {
                return null;
            }
        }

        private static CatalogMatch ReadMatch(SQLiteConnection connection, FramingTarget target) {
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT d.ra, d.dec, d.dsotype, d.sizemax
                FROM dsodetail AS d
                WHERE d.dec BETWEEN @minDec AND @maxDec
                  AND d.ra IS NOT NULL AND d.dsotype IS NOT NULL
                  AND (REPLACE(UPPER(d.id), ' ', '') IN (@name, @id)
                       OR REPLACE(UPPER(TRIM(SUBSTR(d.notes || ';', 1, INSTR(d.notes || ';', ';') - 1))), ' ', '')
                           IN (@name, @id)
                       OR EXISTS (SELECT 1 FROM cataloguenr AS c
                                  WHERE c.dsodetailid = d.id
                                  AND REPLACE(UPPER(c.catalogue || c.designation), ' ', '') IN (@name, @id)))
                LIMIT @candidateLimit
                """;
            command.Parameters.AddWithValue("@minDec", target.DeclinationDegrees - MaximumArtworkRadius);
            command.Parameters.AddWithValue("@maxDec", target.DeclinationDegrees + MaximumArtworkRadius);
            command.Parameters.AddWithValue("@name", CatalogKey(target.Name));
            command.Parameters.AddWithValue("@id", CatalogKey(target.Id));
            // An extra row detects the cap so a partial set can never look unambiguous.
            command.Parameters.AddWithValue("@candidateLimit", MaximumCandidates + 1);
            using var rows = command.ExecuteReader();
            string type = null;
            CatalogExtent extent = null;
            int candidates = 0;
            while (rows.Read()) {
                if (++candidates > MaximumCandidates) return null;
                var candidate = rows.GetString(2);
                double ra = rows.GetDouble(0), dec = rows.GetDouble(1);
                double apparentDiameter = rows.IsDBNull(3) ? 0 : rows.GetDouble(3);
                if (string.IsNullOrWhiteSpace(candidate) ||
                    !AtCatalogPosition(target, ra, dec, ArtworkRadius(candidate, apparentDiameter)))
                    continue;
                if (type != null && !type.Equals(candidate, StringComparison.OrdinalIgnoreCase)) return null;
                var dimensions = new CatalogExtent(ra / 15, dec, apparentDiameter);
                // Different rows can agree on artwork without agreeing on the object's footprint.
                if (type == null) extent = dimensions.IsValid ? dimensions : null;
                else if (extent != dimensions) extent = null;
                type = candidate;
            }
            return type == null ? null : new CatalogMatch(type, extent);
        }

        private static double ArtworkRadius(string objectType, double diameterArcseconds) => objectType switch {
            // Diffuse targets can be framed off-centre. Keep stellar matches tight for occultations.
            "BRTNB" or "DRKNB" or "CL+NB" or "SNREM" when double.IsFinite(diameterArcseconds) =>
                Math.Clamp(diameterArcseconds / 7200, Arcminute, MaximumArtworkRadius),
            _ => Arcminute
        };

        private static bool AtCatalogPosition(FramingTarget target, double raDegrees, double decDegrees, double radius) {
            const double radians = Math.PI / 180;
            var declination = target.DeclinationDegrees * radians;
            var catalogDeclination = decDegrees * radians;
            var raDifference = (target.RightAscensionHours * 15 - raDegrees) * radians;
            var cosine = Math.Sin(declination) * Math.Sin(catalogDeclination)
                + Math.Cos(declination) * Math.Cos(catalogDeclination) * Math.Cos(raDifference);
            return cosine >= Math.Cos(radius * radians);
        }

        private static string CatalogKey(string name) => name?.Trim().Replace(" ", "").ToUpperInvariant();
    }
}
