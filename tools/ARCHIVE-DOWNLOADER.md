# Lunar Atlas Archive

The archive tool shows the maps and overlays on disk on the NASA 2025 photographic globe. Use **Layer Status** to manage Kaguya, LROC WAC_EMP, NASA SVS, LOLA, and Robbins catalogue downloads. Manage custom selections in **Download queues** beside the globe.

## Open on Windows

1. Extract the complete `Lunar-Atlas-Archive.zip` to a folder.
2. Double-click `open-lunar-atlas-archive.cmd` to open the archive in your browser. The Windows x64 bundle includes Python and the cache conversion runtimes and runs independently of NINA.
3. Check **Archive folder** at the top. The initial location is `Documents\Lunar Atlas Source Archive`. Enter the full path to another existing folder and select **Apply** to use it. If the default folder is absent, the first download creates it.

The default location also reads the archive at `D:\Lunar Atlas Source Archive` when present. Downloads use that overflow drive when the primary drive cannot fit the next product. **Free space reserve** sets the amount to keep available on each archive drive.

## Manage downloads

- Select **Layer Status** at the top of the archive page. Each original map layer has its own queue. **Start** scans for saved products and begins fetching the missing ones. **View queue** opens that layer's list beside the globe.
- Each source row shows downloaded tiles out of the full catalogue, including tiles completed through **Custom downloads**. **Chosen** tiles are selected and awaiting a start, **Queued** tiles are waiting in a started or paused queue, and **Downloading** counts current transfers. A tile shared by a regional queue and the custom list counts once on its source row. Fully saved catalogues show a disabled **Downloaded** button.
- **Stop** pauses that layer and saves the incomplete file. **Resume** uses the saved files even after the tool is reopened. If a publisher supports resuming at a byte offset, the current file continues from that point. A publisher that sends the complete file again restarts just that file.
- **Clear queue** is available for each catalogue, Copernicus Preview, and Custom downloads. It stops that queue, removes its pending work, and keeps completed and partial files. Clearing a catalogue keeps its region preferences for the next **Start**. Clearing Custom downloads removes its tile selections for the current archive, so choose tiles again before restarting it.
- Completed products appear in **Map Coverage**, where each layer can be toggled. **Refresh** also picks up products added outside the tool. Kaguya tiles appear after the image, label, and recorded SHA-256 are on disk. A Kaguya product that returns HTTP 404 is shown as unavailable.
- A PowerShell batch already running appears as **PowerShell**. Once it stops, the viewer can pick up the products it saved. Keep the launcher window running for downloads to continue when the browser is closed. Use **Stop** before closing the launcher if you want to pause and reopen it later.

**Include installed Atlas caches** adds supported prepared global and polar maps. Kaguya coverage in the archive represents the source products. Atlas cache building uses the existing preparation tools in the repository.

## Build the Atlas cache

Open **Atlas Cache** from the source archive header. The map and product list show cached products, archived products that are ready to build, and products that need additional source files. Select a catalogue on the right, or click a footprint to inspect a product. Use **Build all ready caches**, **Build selected catalogue**, or **Build this cache**. On a fresh install, the builder creates the Atlas cache folder as needed.

The tool builds native Kaguya, WAC_EMP, NASA colour and elevation, LOLA polar elevation, and Robbins crater caches from the chosen local archive and its overflow or additional folders. It verifies source fingerprints and publishes each completed cache after conversion. The 304 ppd WAC sectors use the corresponding 152 ppd RGB bands and the 304 ppd red band, so an installed 304 ppd package also covers its 152 ppd source products. Existing native Copernicus packages count toward Kaguya coverage. Copernicus Preview windows stay in the source archive.

**Pause after current cache** finishes the current product and leaves the rest ready for a later build. Originals and existing caches stay in place. The free-space reserve also applies to the destination cache drive. Photo builds refresh the brightness correction profile when the NASA 2025 27K reference and WAC or Kaguya caches are available. Refresh the view after adding files outside the tool.

## Inspect tiles and build a custom queue

- **Globe View**, **Map Coverage**, and **Layer Status** can be collapsed from their headings. Your browser restores the open panels and download queue, queue filter, globe position, and zoom when you refresh, reopen the archive, or return from **Atlas Cache**.
- Drag the vertical divider beside **Globe View** to adjust the width of the globe and the queue column. Use Left and Right when the divider has keyboard focus. The viewer remembers the width in your browser.
- For each enabled download layer, empty blue outlines show available tiles. Light amber fill at 33% transparency shows tiles selected for download. Darker fill in the layer colour at 66% transparency shows complete source products. A grey outline marks a source that returned unavailable. Layer counts show downloaded products out of the catalogue total.
- The globe shades queued and custom tiles by default. Turn on **Preview region priorities** under **Map Coverage** to see which visible tiles match the enabled regions before starting a queue.
- Click a tile on the globe to display its coordinates and status in **Tile selection** above the globe and queues. **Clear selection** dismisses the row. Click a queue entry to centre the globe on that tile. A lavender outline marks the selected tile and a mint outline marks each active transfer. Active tiles show their details in the pinned download entry. Use **Overlapping products** in the selection row to switch between overlapping tiles.
- Use **Show** to see all waiting tiles, queued tiles, or custom tiles chosen before starting. Active transfers appear above the list. Completed tiles leave the queue and update the counts in **Layer Status** automatically. Drag the divider above **Map Coverage** to show 5–20 rows per page. The Up and Down arrow keys also resize a focused divider.
- The numbers beside **Queued** or **Chosen** match the numbers centred on the globe tiles. Position 1 is the next tile in that queue. Zoom in to read labels on smaller tiles. If a tile is in more than one queue, the open queue's position takes precedence on the globe.
- Drag a waiting tile above or below another waiting tile from the same queue. Ctrl-click adds or removes individual tiles from the move. Shift-click selects a range on the current page. Drag the group or use **Move up** and **Move down** to place it together. The active transfer finishes normally and a manual order carries over through Pause and Resume.
- Use **North pole** or **South pole** to centre the globe just off the pole at 2,400% so the narrow Kaguya tiles can be picked separately. **Globe zoom** goes up to 4,800%, and **Fit globe** returns to 100%. These controls update the saved view.
- In **Download queues**, click **Select tiles to download** beside the custom download buttons and choose a **Download layer**. Click to toggle one tile or drag across the globe to add a series of tiles in one stroke. Alt+drag removes tiles from the custom selection. Shift+drag rotates the globe in selection mode. Choose another layer to add products to the same queue.
- With **Kaguya · SELENE TC Ortho Map** selected, enable **Select polar latitude bands (51°–90°)** and choose **North pole** or **South pole**. Under **Band coverage**, choose **Full ring** for all 120 tiles or **Earth-facing side** for the 60 tiles between 90° W and 90° E. Click an outlined 3° band to add its missing tiles or drag to select several bands. The **Latitude band** details show the chosen and downloaded counts for that coverage. Click a filled band again to remove its custom selections within the chosen coverage.
- The custom download progress and Start, Stop, Resume, and Clear queue controls appear above the **Custom downloads** heading. Expand that heading to see or reorder the tiles. The queue skips completed products and saves its selections for the chosen archive. To add or remove custom tiles during a transfer, stop the queue, edit the selection, and resume it.

Each footprint follows the corresponding source product. Kaguya uses individual 3° tiles, WAC uses its longitude sectors and polar caps, and LOLA has one cap per pole at each resolution. WAC colour bands for the same sector share a footprint. Global originals have one footprint per source layer.

## Set region priority

| Default order | Region | Coverage |
| --- | --- | --- |
| 1 | Earth-facing mid-latitudes | Between 60°S and 60°N, and within 90° longitude of the centre of the Earth-facing side |
| 2 | North and south poles | At or beyond 60° north or south |
| 3 | Far side | Between 60°S and 60°N on the opposite hemisphere |

Use the arrows to change the default order and the checkboxes to enable or disable each region. The settings are saved per Windows user. Manual moves are applied within the enabled regions. **Clear queue** resets that queue's manual order. The region order applies to Kaguya, WAC sectors, and LOLA polar products. Global layers always download as whole originals.

Set **Polar preset coverage** to **Earth-facing side of both poles** to select the 1,200 Kaguya footprints at 60°–90° north and south between 90° W and 90° E. Use **Full polar caps** for whole-cap WAC and LOLA downloads. The independent ring picker covers 51°–90°.

## Copernicus Preview

Select **Copernicus Preview** beneath the globe to centre and inspect its coverage. Its download row prepares two WAC windows at 152 and 304 pixels per degree and queues the six JAXA Kaguya originals that intersect the preview. It uses existing originals wherever possible. On an empty archive, the WAC download reads only the published image row ranges needed for the crop. Each WAC window is checked against its pinned SHA-256, with its source and geometry saved in a JSON sidecar under `Previews/Copernicus`. Kaguya files remain in their normal source folders and count toward both their catalogue and the preview's coverage.

## Run from the repository

Use Python 3.11 or later and run `python tools/view-lunar-archive.py` from the repository root. Add `--no-browser` to print the local URL and `--port 0` to choose an available port. Use `--archive` to specify the source folder and repeat it for extra folders to scan. Use `--cache` to inspect or build a separate cache folder. NINA reads its normal installed cache path. The viewer listens on this machine's loopback interface.

To build the self-contained Windows ZIP, run `python tools/package-lunar-archive.py --bundle-python` from an x64 Windows Python installation with NumPy and Pillow. Packaging also uses the .NET SDK to compile the Windows cache converter. Omit `--bundle-python` for a smaller package for a machine with Python, NumPy, Pillow and the .NET 8 Desktop Runtime already installed.
