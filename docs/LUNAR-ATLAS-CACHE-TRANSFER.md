# Transfer Lunar Atlas caches between N.I.N.A. installations

Use Unphased Nights 0.11.18.0 Beta or later on both computers.

1. On the computer that already has the maps installed, open **Lunar Atlas → Options →
   Elevation map → Cache transfer → Export all built caches…**. The same controls are also
   under **Base photo** in Photo mode.
2. Select your USB drive or another destination folder. N.I.N.A. confirms the file count,
   size, and destination, then creates a dated **Lunar Atlas caches** folder. You can move
   that whole folder in File Explorer. Keep `atlas-cache-bundle.json` beside the cache files.
3. On the other computer, choose **Cache transfer → Import built caches…**. Select the
   dated folder containing `atlas-cache-bundle.json` and confirm. N.I.N.A. checks and copies
   the missing caches to `%LOCALAPPDATA%\Unphased\lunar-atlas`. The copy runs offline and
   uses the prebuilt files as-is. After import, choose the maps and overlays in the normal
   Atlas menus. For WAC detail choose **Base photo → WAC_EMP sector photos →
   Use installed WAC sectors**.

The bundle includes installed NASA photos, LOLA global elevation and polar caps, WAC_EMP
sectors and the installed north overlay, Copernicus regional photos, and the optional Robbins
crater catalogue. Originals such as PDS IMG and NASA TIFF files, benchmark fixtures, and
map choices stay on their respective machines. Everything the Atlas installs already has a
common local root, so existing installations need no file moves.

The confirmation shows how much data will be copied. Import verifies the listed sizes,
SHA-256 checksums, and cache formats before applying missing files. If a file fails
validation or the import is cancelled while copying, the current caches are preserved.
Installed files are skipped, so running import again can add new caches from a newer export.
Click the active menu button during a transfer to cancel.

## Developer verification

The explicit test copies a real installed cache collection through export and import,
compares the destination digests, and uses temporary directories throughout.
To include the complete 304 ppd WAC benchmark set, also point
`UNPHASED_LUNAR_BENCH_OVERLAYS` at the prepared sector packages.

```powershell
$env:UNPHASED_LUNAR_CACHE_TRANSFER_FIXTURE = Join-Path $env:LOCALAPPDATA 'Unphased/lunar-atlas'
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarPolarPhotoTests.TransfersRealAtlasCachesWithoutRebuilding'
```
