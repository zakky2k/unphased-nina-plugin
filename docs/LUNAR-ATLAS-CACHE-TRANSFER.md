# Transfer Lunar Atlas caches between N.I.N.A. installations

Use Unphased Nights 0.11.19.0 Beta or later on both computers.

1. On the computer that already has the maps installed, open the Unphased Nights **Options**
   page in N.I.N.A. and expand **Lunar Atlas Caches**. Choose **Export caches…**.
2. Select your USB drive or another destination folder. N.I.N.A. confirms the file count,
   size, and destination, then creates a dated **Lunar Atlas caches** folder. You can move
   that whole folder in File Explorer. Keep `atlas-cache-bundle.json` beside the cache files.
3. On the other computer, choose **Import caches…** in the same Options section. Select the
   dated folder containing `atlas-cache-bundle.json` and confirm. N.I.N.A. checks and copies
   the missing caches to `%LOCALAPPDATA%\Unphased\lunar-atlas`. The copy runs offline and
   uses the prebuilt files as-is. Import selects the best installed maps. You can apply the
   same policy to an existing collection with **Use best installed caches**.

**Open cache folder** opens the live folder in File Explorer. The bundled copy uses the same
flat cache filenames. Use the guided import for USB transfers so the Atlas can check the
manifest and cache formats before applying them.

Activation prefers WAC 304 ppd where installed, then 152 ppd and the best installed NASA photo
for gaps. The installed north colour overlay can still fill gaps. The finest complete polar
elevation pair and the finest global elevation are selected independently. A selected
Copernicus test photo yields where a WAC Copernicus sector is installed. Regional files remain
available to select manually.

The bundle includes installed NASA photos, LOLA global elevation and polar caps, WAC_EMP
sectors and the installed north overlay, Copernicus regional photos, and the optional Robbins
crater catalogue. Originals such as PDS IMG and NASA TIFF files, benchmark fixtures, and
map choices stay outside the bundle. Everything the Atlas installs already has a
common local root, so existing installations need no file moves.

The confirmation shows how much data will be copied. Import verifies the listed sizes,
SHA-256 checksums, and cache formats before applying missing files. If a file fails
validation or the import is cancelled while copying, the current caches are preserved.
Installed files are skipped, so running import again can add new caches from a newer export.
Use **Cancel transfer** while the copy is running.

## Developer verification

The explicit test copies a real installed cache collection through export and import,
compares the destination digests, and uses temporary directories throughout.
For a benchmark with the complete 304 ppd WAC set, pass the prepared sector
package folder to the benchmark runner with `--overlays`.

```powershell
$env:UNPHASED_LUNAR_CACHE_TRANSFER_FIXTURE = Join-Path $env:LOCALAPPDATA 'Unphased/lunar-atlas'
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarPolarPhotoTests.TransfersRealAtlasCachesWithoutRebuilding'
```
