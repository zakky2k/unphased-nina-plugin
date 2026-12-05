// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Numerics;

namespace Zakfo.Unphased.Features.atlas;

internal readonly record struct LunarGpuPhotoTile(uint[] Pixels, int Width, int Height);

internal readonly record struct LunarPhotoSourceVersion(string Path, long Bytes, long Revision, int Level, int CacheRevision = 0) {
    internal static LunarPhotoSourceVersion Read(string path, int level) {
        var file = new FileInfo(path);
        return new(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, level);
    }
}

internal sealed record LunarGpuPhotoGrid(int Width, int Height, int TileSize, Vector4 Geometry, Vector4 Options,
    Vector4 Gains, Vector4 Matrix, Func<LunarPhotoSourceVersion> Version, Func<int, int, LunarGpuPhotoTile> ReadTile) {
    internal const int TextureTileSize = 512;
    internal int Columns => (Width + TileSize - 1) / TileSize;
    internal int Rows => (Height + TileSize - 1) / TileSize;

    internal static LunarGpuPhotoGrid Overview(LunarAtlasRenderer.PhotoTexture photo) =>
        new(photo.Width, photo.Height, TextureTileSize, default, default, default, default,
            () => new(null, 0, photo.GpuId, 1),
            (x, y) => ReadBgr(photo.Color, photo.Width, photo.Width, photo.Height, x, y));

    internal static LunarGpuPhotoGrid NasaDetail(LunarAtlasAssets.NasaAsset asset, Func<LunarRasterCache.Reader> reader) =>
        new(asset.Width, asset.Height, LunarRasterCache.Side, default, default, default, default,
            () => LunarPhotoSourceVersion.Read(asset.Path, 1), (x, y) => reader().ReadPhotoTile(x, y));

    internal static LunarGpuPhotoGrid Wac(LunarWacProduct product, Func<LunarPolarPhoto> open) {
        var geometry = product.Polar
            ? new Vector4((float)product.Centre, (float)product.Centre, (float)product.ScaleKm, product.North ? 1 : -1)
            : new Vector4((float)(product.West.Value + .5 / product.Pitch),
                (float)(product.NorthEdge - .5 / product.Pitch), product.Pitch, 1);
        return new(product.Width, product.Height, LunarWacProduct.TileSize, geometry,
            new(product.Polar ? 2 : 1, 1, 60, 61), new(1, 1, 1, 0), new(1, 0, 0, 1),
            () => LunarPhotoSourceVersion.Read(product.InstalledPath, 1),
            (x, y) => (open() ?? throw new InvalidDataException("A WAC sector could not be opened.")).ReadPhotoTile(x, y, 1));
    }

    internal static LunarGpuPhotoGrid Kaguya(LunarKaguyaProduct product, int reduction, Func<LunarPolarPhoto> open) {
        int size = LunarKaguyaProduct.Size / reduction;
        return new(size, size, TextureTileSize, new(product.West, product.North, 4096, reduction),
            new(1, 1, 0, 0), new(1, 1, 1, 0), default, () => LunarPhotoSourceVersion.Read(product.InstalledPath, reduction),
            (x, y) => (open() ?? throw new InvalidDataException("A Kaguya product could not be opened.")).ReadPhotoTile(x, y, reduction));
    }

    internal static LunarGpuPhotoTile ReadBgr(byte[] bytes, int sourceWidth, int width, int height, int col, int row) {
        int left = col * TextureTileSize, top = row * TextureTileSize;
        int tileWidth = Math.Min(TextureTileSize, width - left), tileHeight = Math.Min(TextureTileSize, height - top);
        uint[] pixels = new uint[checked(tileWidth * tileHeight)];
        for (int y = 0; y < tileHeight; y++) {
            int offset = ((top + y) * sourceWidth + left) * 3;
            int output = y * tileWidth;
            for (int x = 0; x < tileWidth; x++, offset += 3)
                pixels[output + x] = 0xff000000u | bytes[offset] | (uint)bytes[offset + 1] << 8 | (uint)bytes[offset + 2] << 16;
        }
        return new(pixels, tileWidth, tileHeight);
    }
}

// The shader reads one row per source, plus lookup rows for the colour tables, WAC sectors
// and the 3-degree Kaguya cells. A zero source ID means the corresponding layer is unavailable.
internal sealed class LunarGpuPhotoSources : IDisposable {
    internal const int LookupWidth = 256, LookupRows = CalibrationRow + LunarPhotoCalibration.Height, MapColumns = 5;
    private const int NasaToneRow = 62, CalibrationRow = 63;
    private readonly List<LunarGpuPhotoGrid> grids = [null];
    private readonly List<int> starts = [0];
    private LunarRasterCache.Reader nasa;
    internal uint[] Lookup { get; } = new uint[LookupWidth * LookupRows];
    internal int DetailId { get; }
    internal int BroadId { get; }
    internal int PolarId { get; }
    internal int RegionalId { get; }
    internal bool KaguyaCoverage { get; }
    internal int CacheRevision { get; } = LunarGpuPhoto.SourceRevision;
    internal int PageCount { get; private set; }

    internal LunarGpuPhotoSources(LunarAtlasRenderer.PhotoTexture photo, LunarAtlasAssets.NasaAsset detail,
        byte[] tone, LunarWacPhoto wac, LunarPolarPhoto polar, ILunarRegionalPhoto regional, int reduction,
        LunarAtlasRenderer.PhotoTexture broad = null, LunarPhotoCalibration calibration = null) {
        for (int i = 0; i < tone.Length; i++) Lookup[i] = tone[i];
        for (int i = 0; i < LookupWidth; i++)
            Lookup[NasaToneRow * LookupWidth + i] = photo.Tone == null ? (uint)i : photo.Tone[i];
        calibration?.CopyTo(Lookup, CalibrationRow, LookupWidth);
        Add(LunarGpuPhotoGrid.Overview(photo));
        if (broad != null) BroadId = ReferenceEquals(broad, photo) ? 1 : Add(LunarGpuPhotoGrid.Overview(broad));
        if (detail != null)
            DetailId = Add(LunarGpuPhotoGrid.NasaDetail(detail,
                () => nasa ??= new LunarRasterCache.Reader(detail.Path, detail.Width, detail.Height, false)));
        if (wac != null) {
            for (int i = 0; i < LunarWacPhoto.Products.Length; i++) {
                if (wac.ProductAt(i) is not { } product) continue;
                int index = i;
                Lookup[LookupWidth + index] = (uint)Add(LunarGpuPhotoGrid.Wac(product, () => wac.OpenProduct(index)));
            }
        }
        if (polar != null) PolarId = Add(polar.GpuGrid(1, feather: true));
        if (regional is LunarPolarPhoto single) {
            RegionalId = Add(single.GpuGrid(reduction, feather: true));
        } else if (regional is LunarKaguyaPhoto kaguya) {
            KaguyaCoverage = true;
            if (kaguya.Pilot != null) RegionalId = Add(kaguya.Pilot.GpuGrid(reduction, feather: false));
            foreach (var product in kaguya.Available) {
                if (RegionalId != 0 && product.InCopernicus) continue;
                int col = (product.West + 180) / 3;
                int row = (90 - product.North) / 3;
                Lookup[(row + 2) * LookupWidth + col] = (uint)Add(LunarGpuPhotoGrid.Kaguya(product, reduction,
                    () => kaguya.OpenProduct(product)));
            }
        } else if (regional != null) {
            throw new NotSupportedException("The selected regional photo does not expose a source grid.");
        }
    }

    private int Add(LunarGpuPhotoGrid source) {
        if (source.Width <= 0 || source.Height <= 0 || source.TileSize is <= 0 or > LunarGpuPhotoGrid.TextureTileSize)
            throw new InvalidDataException("Unexpected GPU photo tile geometry.");
        int id = grids.Count;
        grids.Add(source);
        starts.Add(PageCount);
        PageCount = checked(PageCount + source.Columns * source.Rows);
        return id;
    }

    internal Vector4[] Description() {
        var data = new Vector4[grids.Count * MapColumns];
        for (int i = 1; i < grids.Count; i++) {
            var source = grids[i];
            int offset = i * MapColumns;
            data[offset] = new(source.Width, source.Height, source.TileSize, starts[i]);
            data[offset + 1] = source.Geometry;
            data[offset + 2] = source.Options;
            data[offset + 3] = source.Gains;
            data[offset + 4] = source.Matrix;
        }
        return data;
    }

    internal (LunarGpuPhotoGrid Grid, int Source, int X, int Y) Page(int page) {
        if ((uint)page >= (uint)PageCount) throw new InvalidDataException("GPU photo requested a tile outside the source grids.");
        int i = starts.BinarySearch(1, starts.Count - 1, page, null);
        if (i < 0) i = ~i - 1;
        var grid = grids[i];
        int index = page - starts[i];
        return (grid, i, index % grid.Columns, index / grid.Columns);
    }

    public void Dispose() => nasa?.Dispose();
}
