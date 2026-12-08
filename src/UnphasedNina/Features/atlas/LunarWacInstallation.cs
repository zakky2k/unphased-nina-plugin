// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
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

    internal static class LunarWacInstallation {
        private static readonly Lazy<Dictionary<string, LunarWacRecipe>> Recipes = new(() => {
            using var data = typeof(LunarWacInstallation).Assembly.GetManifestResourceStream("LunarAtlas.WacRecipes.json");
            return JsonSerializer.Deserialize<Dictionary<string, LunarWacRecipe>>(data,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        });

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
    }
}
