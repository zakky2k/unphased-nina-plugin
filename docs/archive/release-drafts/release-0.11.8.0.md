# Unphased Nights v0.11.8.0 Beta

Nothing you see has moved. What changed is what the plugin carries: the download is 7 MB smaller and
the photo view holds 75 MB less memory.

## What changed

- **The bundled photo texture is now the 4K NASA map** - 4,096 x 2,048, 1.4 MB instead of 7.4 MB. The
  panel never samples more than 1,536 pixels across the disc and a whole-disc print about 2,200, so
  the smaller map already holds more than those paths read. Deep zoom on paper is where the extra
  detail helps, and **the 8K mosaic is now a download** in the Base photo menu next to 16K: fetched
  once, converted, cached, like the other upgrades. The bundled map is regenerated from the same
  pinned NASA source with `tools/prepare-lunar-photo.py`. A Copernicus crop rendered from the two maps
  differs by 2.3 levels on average, most pixels within one level.
- **The photorealistic sprites ship as a JPEG plus a separate alpha plane** - 0.73 MB instead of
  1.8 MB, because a PNG of photographs stores the alpha inside every pixel. The PNG stays the master
  artwork in the repository, and the plugin reassembles the same sheet as it loads. Rendered glyph
  sheets differ by 0.04 levels on average.
- Decoded, the photo view keeps a 25 MB buffer for the life of the process rather than 101 MB.

## Install

Close N.I.N.A. and extract `UnphasedNina.0.11.8.0.zip` directly into
`%LOCALAPPDATA%\NINA\Plugins\3.0.0\Unphased Nights\`, so that `UnphasedNina.dll` sits directly inside
that folder, then reopen N.I.N.A. Requires N.I.N.A. 3.2.0.9001 or newer. Installing over an earlier
Unphased Nights keeps your settings.
