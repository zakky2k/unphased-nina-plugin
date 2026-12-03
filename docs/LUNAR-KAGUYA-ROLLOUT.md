# Kaguya native-resolution photo rollout

The Copernicus pilot used NASA Moon Trek imagery at about 21 m per sample. This first
native batch uses the JAXA DARTS Terrain Camera Ortho Map v2.0 photo product at
4096 pixels per degree, about 7.4 m per sample at the equator. These are monochrome
images with source lighting. [Pilot results](LUNAR-MIDLATITUDE-PHOTO-PILOT.md) · [JAXA product archive](https://data.darts.isas.jaxa.jp/pub/pds3/sln-l-tc-5-ortho-map-v2.0/)

## Download or continue a batch

From the repository in PowerShell, run:

```powershell
pwsh -NoProfile -File tools/Get-KaguyaSources.ps1
```

The default batch covers **3–15°N, 27–15°W** around Copernicus. It requests 16 source
images, 288 MiB each, totaling **4.50 GiB**. It keeps the published `.img` and `.lbl`
files in `Documents\Lunar Atlas Source Archive\JAXA\Kaguya\TC-Ortho-v2.0` with the
original `lonNNN/data` hierarchy. SHA-256 files record the bytes received. Use
`-Archive 'D:\Lunar Sources\Kaguya'` to direct the download to another drive.

The process skips complete, validated images and checks their recorded SHA-256
on a rerun. JAXA’s endpoint returned `Accept-Ranges: none` for the tested IMG.
An interrupted image restarts from byte zero. Keep the computer awake and run
one download process per archive. Missing JAXA tiles are reported separately
from transfer errors.

- Use `-ListOnly` to print the URLs and estimate the remaining size without a
  network transfer.
- Use `-CheckOnly` to fetch the small detached labels and verify the image lengths
  from HTTP headers.
- Use `-ShowProgress` in an open PowerShell window to see each image's transfer
  speed, percentage and ETA. The Earth-facing queue also prints its total
  completed images and downloaded GB before each transfer.
- To queue another area, specify `-West -15 -East -3 -South -48 -North -36`, for
  example. That covers the Tycho region. Use east-positive longitude values and
  increased west-to-east bounds. The script rounds outward to the 3° source grid.

The whole 3° grid has up to 7,200 tile positions, or about **1.98 TiB** of raw
imagery before allowing for holes or generated caches. Use regional batches.

### Earth-facing bulk queue

```powershell
pwsh -NoProfile -File tools/Get-KaguyaSources.ps1 -NearSide -BudgetTB 1 -WaitForSpace -ReserveGB 300 -OverflowArchive 'D:/Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0'
```

This queues the nominal Earth-facing hemisphere from 90°W through 90°E. It orders
the 3° tiles by angular distance from the centre of that hemisphere and stays
within it if a source tile is missing. The 1 TB budget is decimal and targets
3,311 complete images (999,888,519,168 bytes), including images already in the
archive. The full nominal Earth-facing grid would contain up to 3,600 images.
Use `-ListOnly` to preview the queue without transfers.

`-WaitForSpace` rechecks available room every 30 seconds. The bulk job uses the
primary archive first and switches to the overflow archive when the primary
can no longer fit the next tile above the specified reserve. `-ReserveGB 300`
reserves 300 decimal GB on each drive. Validated images already on either drive
count toward the same budget.

The local PowerShell queue waits for the Copernicus batch to exit before
starting the bulk job. Track it in
`artifacts/kaguya-download/near-side-reserve-20261203-012903.log`. After the
Copernicus batch verified all 16 images, the bulk queue was moved to a visible
PowerShell window with `-ShowProgress`. Its status transcript is
`artifacts/kaguya-download/near-side-visible-20261203-080523.log`. The process
uses the local internet connection and can run while Codex is closed.

## From originals to offline Atlas tiles

1. **Validate the native Copernicus crop.** Decode the pinned PDS label and
   big-endian unsigned 16-bit samples in bounded row strips. Cross-check pixel
   posts, projection offsets, longitude wrapping, image validity and tone with a
   second decoder. Compare overlapping craters with the Moon Trek pilot and the
   WAC 304 ppd imagery. Measure independent registration before applying any shift.
2. **Build a separate Kaguya cache per region.** Prepare an overview and native
   detail tiles, carry the valid-data mask through all levels, and feather region
   boundaries. Store sources, local SHA-256 digests, registration, and projection in
   the cache manifest. Use separate package keys from the existing Copernicus Moon
   Trek fixture. Validate file and decompression limits before installing.
3. **Test in the current plugin.** Offer an opt-in Kaguya photo with a clear label
   for source lighting. Keep WAC and the NASA photo as fallbacks for uncovered
   locations. Use the same release path and cache transfer controls. Benchmark the
   final high-resolution viewport with the selected DEM and shadows on and off.
   Record cold and warm timings separately before widening coverage.
4. **Expand by requested region.** Add downloads or local source import only after
   validating the first region. Start with regional offline packages. Establish
   service usage expectations before considering public live tile streaming.

The downloader prepares the source archive. The wider native Kaguya region still
needs a converter and a plugin reader before its files can become usable Atlas
`.tiles` caches. Credit SELENE/Kaguya Terrain Camera and JAXA/ISAS DARTS. [JAXA data use FAQ](https://darts.isas.jaxa.jp/missions/kaguya/faq.html) · [ISAS data policy](https://www.isas.jaxa.jp/en/researchers/data-policy/)
