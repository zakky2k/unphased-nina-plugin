# Lunar Atlas Archive

The archive tool shows the maps and overlays on disk on the NASA 2025 photographic globe. Its **Downloads** section manages original source files for Kaguya, LROC WAC_EMP, NASA SVS, LOLA, and the Robbins crater catalogue.

## Open on Windows

1. Extract the complete `Lunar-Atlas-Archive.zip` to a folder.
2. Double-click `open-lunar-atlas-archive.cmd` to open the archive in your browser. The Windows x64 package includes Python and runs independently of NINA.
3. Check **Archive folder** at the top. The initial location is `Documents\Lunar Atlas Source Archive`. Enter the full path to another existing folder and select **Apply** to use it. If the default folder is absent, the first download creates it.

The default location also reads the archive at `D:\Lunar Atlas Source Archive` when present. Downloads use that overflow drive when the primary drive cannot fit the next product. **Free space reserve** sets the amount to keep available on each archive drive.

## Manage downloads

- Select **Downloads** at the top of the globe page. Each original map layer has its own queue. **Start** scans for saved products and begins fetching the missing ones.
- **Stop** pauses that layer and saves the incomplete file. **Resume** uses the saved files even after the tool is reopened. If a publisher supports resuming at a byte offset, the current file continues from that point. A publisher that sends the complete file again restarts just that file.
- Completed products appear in **Map coverage**, where each layer can be toggled. **Refresh** also picks up products added outside the tool. Kaguya originals appear after the image, label, and recorded SHA-256 are on disk. A Kaguya product that returns HTTP 404 is shown as unavailable.
- A PowerShell batch already running appears as **PowerShell**. Once it stops, the viewer can pick up the products it saved. Keep the launcher window running for downloads to continue when the browser is closed. Use **Stop** before closing the launcher if you want to pause and reopen it later.

The globe also shows available prepared Atlas tiles and pilot overlays. **Include installed Atlas caches** adds the prepared tiles from this machine's plugin cache. The download controls populate the source archive. Atlas cache building uses the existing preparation tools in the repository.

## Set region priority

| Default order | Region | Coverage |
| --- | --- | --- |
| 1 | Earth-facing mid-latitudes | Between 60°S and 60°N, and within 90° longitude of the centre of the Earth-facing side |
| 2 | North and south poles | At or beyond 60° north or south |
| 3 | Far side | Between 60°S and 60°N on the opposite hemisphere |

Use the arrows to change the order and the checkboxes to enable or disable each region. The settings are saved per Windows user. Active queues use changes when choosing the next product. The region order applies to Kaguya, WAC sectors, and LOLA polar products. Global layers always download as whole originals.

## Run from the repository

Use Python 3.11 or later and run `python tools/view-lunar-archive.py` from the repository root. Add `--no-browser` to print the local URL and `--port 0` to choose an available port. Use `--archive` to specify the source folder and repeat it for extra folders to scan. The viewer listens on this machine's loopback interface.

To build the self-contained Windows ZIP from an x64 Python installation, run `python tools/package-lunar-archive.py --bundle-python`. Omit `--bundle-python` to build a smaller package for a machine with Python already installed.
