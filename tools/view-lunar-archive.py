# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""View the local Lunar Atlas archive and inspect downloaded map coverage."""

import argparse
from datetime import datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import math
import os
from pathlib import Path
import re
import struct
from tempfile import NamedTemporaryFile
from threading import Lock
from urllib.parse import parse_qs, unquote
from urllib.request import urlopen
import webbrowser
from zipfile import BadZipFile, ZipFile
import zlib

from kaguya_archive import SOURCE_SIZE
from lunar_archive import CACHE_LOCATION, scan
from lunar_cache import CacheBuilds
from lunar_downloads import Downloads, QUEUE_PAGE_SIZE
from lunar_transfer import Busy

TOOLS = Path(__file__).resolve().parent
LOCAL = Path(os.environ.get("LOCALAPPDATA", Path.home() / "AppData/Local")) / "Unphased"
ARCHIVE_NAME = "Lunar Atlas Source Archive"
DEFAULT_ARCHIVE = Path.home() / "Documents" / ARCHIVE_NAME
OVERFLOW_ARCHIVE = Path("D:/") / ARCHIVE_NAME
ATLAS_CACHE = LOCAL / "lunar-atlas"
SETTINGS = LOCAL / "lunar-archive-viewer.json"
PORT = 43721
VIEWER = "lunar-atlas-archive"
DOWNLOAD_PROTOCOL = 10

STATIC = {
    "/": ("kaguya-archive.html", "text/html; charset=utf-8"),
    "/kaguya-archive.html": ("kaguya-archive.html", "text/html; charset=utf-8"),
    "/lunar-archive.js": ("lunar-archive.js", "text/javascript; charset=utf-8"),
    "/lunar-archive-basemap.js": ("lunar-archive-basemap.js", "text/javascript; charset=utf-8"),
    "/lunar-download-controls.js": ("lunar-download-controls.js", "text/javascript; charset=utf-8"),
    "/cache": ("lunar-cache.html", "text/html; charset=utf-8"),
    "/lunar-cache-controls.js": ("lunar-cache-controls.js", "text/javascript; charset=utf-8"),
}
PREVIEW_WIDTH = 192
PREVIEW_STRIDE = SOURCE_SIZE // PREVIEW_WIDTH
BLACK, WHITE, SHOULDER = 204, 1482, 171
DISPLAY_RANGE = math.log1p((WHITE - BLACK) / SHOULDER)
TONE = bytes(round(255 * min(1, math.log1p(max(0, dn - BLACK) / SHOULDER) / DISPLAY_RANGE))
             for dn in range(32768))


def png_chunk(kind, data):
    body = kind + data
    return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body))


def gray_png(rows, height=PREVIEW_WIDTH):
    header = struct.pack(">IIBBBBB", PREVIEW_WIDTH, height, 8, 4, 0, 0, 0)
    return (b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", header)
            + png_chunk(b"IDAT", zlib.compress(rows)) + png_chunk(b"IEND", b""))


def native_preview(image):
    rows = bytearray()
    centres = range(PREVIEW_STRIDE // 2, SOURCE_SIZE, PREVIEW_STRIDE)
    with image.open("rb") as source:
        for row in centres:
            rows.append(0)
            source.seek(2 * row * SOURCE_SIZE)
            strip = source.read(2 * SOURCE_SIZE)
            for col in centres:
                value = struct.unpack_from(">H", strip, 2 * col)[0]
                rows.extend((TONE[value], 255) if 0 < value < len(TONE) else (0, 0))
    return gray_png(rows)


def raster_preview(path, kind, width, height):
    wac = kind in ("wac", "wac-crop")
    preview_height = max(1, round(PREVIEW_WIDTH * height / width)) if kind == "wac-crop" else PREVIEW_WIDTH
    sample = struct.Struct("<f" if wac else "<h")
    stride = width * sample.size
    columns = [int((index + .5) * width / PREVIEW_WIDTH) * sample.size for index in range(PREVIEW_WIDTH)]
    values = []
    with path.open("rb") as source:
        for index in range(preview_height):
            row = int((index + .5) * height / preview_height)
            source.seek((row + int(kind == "wac")) * stride)  # Sector IMG files contain a label record.
            strip = source.read(stride)
            for col in columns:
                value = sample.unpack_from(strip, col)[0]
                valid = math.isfinite(value) and (value > -1e20 if wac else value != -32768)
                values.append(value if valid else None)
    sorted_values = sorted(value for value in values if value is not None)
    if not sorted_values:
        return None
    low, high = (sorted_values[int((len(sorted_values) - 1) * percentile)] for percentile in (.02, .98))
    span = high - low
    rows = bytearray()
    for offset in range(0, len(values), PREVIEW_WIDTH):
        rows.append(0)
        for value in values[offset:offset + PREVIEW_WIDTH]:
            if value is None:
                rows.extend((0, 0))
            else:
                shade = round(255 * min(1, max(0, (value - low) / span))) if span else 128
                rows.extend((shade, 255))
    return gray_png(rows, preview_height)


def preview_image(path, kind):
    if kind == "kaguya":
        return "image/png", native_preview(path)
    if ":" in kind:
        raster, width, height = kind.split(":")
        data = raster_preview(path, raster, int(width), int(height))
        return ("image/png", data) if data else None
    limit = 12 * 1024 * 1024
    if kind == "jpeg":
        if path.stat().st_size > limit:
            return None
        data = path.read_bytes()
    else:
        with ZipFile(path) as archive:
            name = "overview.png" if kind == "overview" else "preview"
            if kind == "tile":
                tiles = [(int(x), int(y)) for name in archive.namelist()
                         if (tile := re.fullmatch(r"(\d+)-(\d+)", name)) for x, y in (tile.groups(),)]
                if not tiles:
                    return None
                centre_x = max(x for x, _ in tiles) / 2
                centre_y = max(y for _, y in tiles) / 2
                x, y = min(tiles, key=lambda tile: (tile[0] - centre_x) ** 2 + (tile[1] - centre_y) ** 2)
                name = f"{x}-{y}"
            if archive.getinfo(name).file_size > limit:
                return None
            data = archive.read(name)
    if data.startswith(b"\x89PNG\r\n\x1a\n"):
        return "image/png", data
    if data.startswith(b"\xff\xd8"):
        return "image/jpeg", data
    return None


def absolute_folder(value):
    if not isinstance(value, str) or not value.strip():
        raise ValueError("Enter the full path to your Lunar Atlas source archive.")
    path = Path(value.strip().strip('"')).expanduser()
    if not path.is_absolute():
        raise ValueError("Enter a full folder path, including the drive on Windows.")
    if not path.is_dir():
        raise ValueError("That archive folder is unavailable. Check the path and drive.")
    return path.resolve()


def load_settings(path):
    try:
        saved = json.loads(path.read_text(encoding="utf-8"))
        folder = Path(saved["archivePath"])
        if folder.is_absolute() and isinstance(saved["includeCache"], bool):
            return folder, saved["includeCache"]
    except (OSError, KeyError, TypeError, ValueError):
        pass
    return DEFAULT_ARCHIVE, True


class ArchiveServer(ThreadingHTTPServer):
    def __init__(self, port, archive, extras=(), cache=ATLAS_CACHE, settings=SETTINGS, include_cache=True, downloads=None):
        self.archive = archive
        self.extras = extras
        self.cache = cache
        self.settings = settings
        self.include_cache = include_cache
        self.inventory_lock = Lock()
        self.inventory = None
        self.previews = {}
        super().__init__(("127.0.0.1", port), ArchiveHandler)
        self.downloads = downloads if downloads is not None else Downloads(settings.with_name("lunar-archive-downloads.json"))
        self.cache_builds = CacheBuilds(cache, self.downloads.catalog)

    def server_close(self):
        if hasattr(self, "cache_builds"):
            self.cache_builds.close()
        if hasattr(self, "downloads"):
            self.downloads.close()
        super().server_close()

    def overflow(self, archive):
        return (OVERFLOW_ARCHIVE,) if archive == DEFAULT_ARCHIVE and OVERFLOW_ARCHIVE.is_dir() else ()

    def rescan(self, change=None, reuse=False):
        with self.inventory_lock:
            if reuse and self.inventory is not None:
                return self.inventory
            archive, include_cache = change or (self.archive, self.include_cache)
            extras = self.extras if archive == self.archive else ()
            roots = [("Archive", archive)]
            roots.extend(("Archive overflow", root) for root in self.overflow(archive))
            roots.extend(("Additional archive", root) for root in extras)
            cache_available = self.cache.is_dir()
            if include_cache and cache_available:
                roots.append((CACHE_LOCATION, self.cache))
            before = self.downloads.archived_keys(archive)
            originals = {}
            layers, previews = scan(roots, originals)
            if change:
                self.save_settings(archive, include_cache)
                self.archive, self.include_cache, self.extras = archive, include_cache, extras
            self.downloads.record_inventory(archive, layers, before)
            self.cache_builds.observe(archive, originals)
            self.previews = previews
            self.inventory = {"archivePath": str(archive), "archiveExists": archive.is_dir(),
                              "cachePath": str(self.cache) if cache_available else None, "includeCache": include_cache,
                              "cacheView": True,
                              "supplementalPaths": [str(root) for _, root in roots[1:] if root != self.cache],
                              "layers": layers, "scannedAt": datetime.now().astimezone().isoformat()}
            return self.inventory

    def save_settings(self, archive, include_cache):
        self.settings.parent.mkdir(parents=True, exist_ok=True)
        with NamedTemporaryFile(mode="w", encoding="utf-8", dir=self.settings.parent, delete=False) as staged:
            path = Path(staged.name)
            json.dump({"archivePath": str(archive), "includeCache": include_cache}, staged)
        try:
            path.replace(self.settings)
        finally:
            path.unlink(missing_ok=True)


class ArchiveHandler(BaseHTTPRequestHandler):
    def log_message(self, format, *args):
        pass

    def local_host(self):
        host = self.headers.get("Host")
        port = self.server.server_port
        if host not in (f"127.0.0.1:{port}", f"localhost:{port}"):
            self.send_error(403)
            return None
        return host

    def reply(self, content_type, data, status=200):
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(data)

    def json_reply(self, payload, status=200):
        self.reply("application/json; charset=utf-8", json.dumps(payload).encode("utf-8"), status)

    def do_GET(self):
        if not self.local_host():
            return
        path, _, query = self.path.partition("?")
        queue = re.fullmatch(r"/api/downloads/queue/([a-z0-9-]+)", path)
        if self.path in STATIC:
            filename, content_type = STATIC[self.path]
            self.reply(content_type, (TOOLS / filename).read_bytes())
        elif self.path == "/api/health":
            self.json_reply({"viewer": VIEWER, "downloads": DOWNLOAD_PROTOCOL})
        elif self.path == "/api/downloads":
            try:
                self.server.rescan(reuse=True)
                self.json_reply(self.server.downloads.get_state(self.server.archive))
            except OSError:
                self.json_reply({"error": "The download state could not be read."}, 503)
        elif self.path == "/api/download-catalog":
            self.json_reply(self.server.downloads.footprints())
        elif self.path == "/api/downloads/order":
            try:
                self.server.rescan(reuse=True)
                self.json_reply(self.server.downloads.queue_orders(self.server.archive))
            except OSError:
                self.json_reply({"error": "The download order could not be read."}, 503)
        elif queue:
            try:
                options = parse_qs(query, max_num_fields=3)
                offset, = options.get("offset", ["0"])
                size, = options.get("size", [str(QUEUE_PAGE_SIZE)])
                view, = options.get("view", ["all"])
                self.server.rescan(reuse=True)
                self.json_reply(self.server.downloads.get_queue(self.server.archive, queue[1], int(offset), int(size), view))
            except ValueError as error:
                self.json_reply({"error": str(error)}, 400)
            except OSError:
                self.json_reply({"error": "The download queue could not be read."}, 503)
        elif self.path == "/api/archive":
            try:
                self.json_reply(self.server.rescan())
            except OSError:
                self.json_reply({"error": "An archive folder could not be read."}, 503)
        elif self.path == "/api/cache":
            try:
                self.server.rescan()
                self.json_reply({**self.server.cache_builds.inventory(),
                                 "downloadRevision": self.server.downloads.revision})
            except OSError:
                self.json_reply({"error": "The archive or Atlas cache could not be read."}, 503)
        elif self.path == "/api/cache/progress":
            self.json_reply(self.cache_progress())
        elif self.path.startswith("/preview/"):
            product = self.server.previews.get(unquote(self.path[len("/preview/"):]))
            try:
                preview = preview_image(*product) if product else None
            except (OSError, BadZipFile, KeyError, struct.error):
                preview = None
            if preview:
                self.reply(*preview)
            else:
                self.send_error(404, "No preview available for this product")
        else:
            self.send_error(404)

    def do_POST(self):
        host = self.local_host()
        if not host:
            return
        download = re.fullmatch(r"/api/downloads/([a-z0-9-]+)", self.path)
        queue = re.fullmatch(r"/api/downloads/queue/([a-z0-9-]+)", self.path)
        if self.path not in ("/api/archive", "/api/cache") and download is None and queue is None:
            self.send_error(404)
            return
        try:
            length = int(self.headers.get("Content-Length", "0"))
            limit = 512 * 1024 if queue or self.path == "/api/downloads/selection" else 16384
            if not 0 < length <= limit:
                raise ValueError("The request is missing or too long.")
            self.connection.settimeout(5)
            data = self.rfile.read(length)
            if self.headers.get("Origin") not in (None, f"http://{host}") or self.headers.get_content_type() != "application/json":
                self.send_error(403)
                return
            body = json.loads(data)
            if not isinstance(body, dict):
                raise ValueError("Send a JSON object.")
            if self.path == "/api/cache":
                builds = self.server.cache_builds
                if body.get("action") == "start":
                    self.server.rescan()
                    reserve = self.server.downloads.preferences["reserveGB"] * 1_000_000_000
                    builds.start(body.get("archivePath"), body.get("layer"), body.get("productId"), reserve)
                elif body.get("action") == "pause":
                    builds.pause()
                else:
                    raise ValueError("Choose Build or Pause.")
                snapshot = self.cache_progress()
            elif queue:
                self.server.rescan(reuse=True)
                archive = self.server.archive
                if body.get("archivePath") != str(archive):
                    raise Busy("The archive folder changed. Reorder the queue in the current archive.")
                self.server.downloads.reorder(queue[1], archive, body.get("ids"), body.get("placement"), body.get("anchor"))
                snapshot = self.server.downloads.get_state(archive)
            elif download:
                layer = download[1]
                # Check for source files added outside the viewer before starting a transfer.
                refresh = layer not in ("preferences", "selection") and body.get("action") in ("start", "resume")
                self.server.rescan(reuse=not refresh)
                archive = self.server.archive
                if layer == "preferences":
                    self.server.downloads.update_preferences(body)
                elif layer == "selection":
                    if body.get("archivePath") != str(archive):
                        raise Busy("The archive folder changed. Make the selection in the current archive.")
                    self.server.downloads.update_selection(archive, body.get("id"), body.get("selected"),
                                                           band_south=body.get("bandSouth"),
                                                           band_side=body.get("bandSide", "all"), ids=body.get("ids"))
                else:
                    if body.get("action") == "clear" and body.get("archivePath") != str(archive):
                        raise Busy("The archive folder changed. Clear the queue in the current archive.")
                    self.server.downloads.action(layer, body.get("action"), archive, self.server.overflow(archive),
                                                 self.server.extras)
                snapshot = self.server.downloads.get_state(archive)
            else:
                if not isinstance(body.get("includeCache"), bool):
                    raise ValueError("Choose a folder and whether to include installed Atlas caches.")
                archive = absolute_folder(body.get("archivePath"))
                snapshot = self.server.rescan((archive, body["includeCache"]))
        except Busy as error:
            self.json_reply({"error": str(error)}, 409)
        except ValueError as error:
            self.json_reply({"error": str(error)}, 400)
        except OSError:
            self.json_reply({"error": "The archive could not be read or the location preference could not be saved."}, 503)
        else:
            self.json_reply(snapshot)

    def cache_progress(self):
        return {**self.server.cache_builds.progress(), "downloadRevision": self.server.downloads.revision,
                "archivePath": str(self.server.archive)}

def running(address):
    try:
        with urlopen(address + "api/health", timeout=1) as response:
            data = json.loads(response.read(4096))
            return data if data.get("viewer") == VIEWER else None
    except (OSError, ValueError, AttributeError):
        return None


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, action="append", help="Source archive folder. Repeat for additional archive drives.")
    parser.add_argument("--cache", type=Path, default=ATLAS_CACHE, help="Atlas cache folder (defaults to the installed cache).")
    parser.add_argument("--port", type=int, default=PORT, help="Loopback port. Use 0 for an available port.")
    parser.add_argument("--no-browser", action="store_true", help="Print the local address without automatically opening it.")
    args = parser.parse_args()
    archive, include_cache = load_settings(SETTINGS)
    specified = [root.resolve() for root in (args.archive or [])]
    if specified:
        archive = specified[0]
    try:
        server = ArchiveServer(args.port, archive, specified[1:], cache=args.cache.resolve(), include_cache=include_cache)
    except OSError:
        address = f"http://127.0.0.1:{args.port}/"
        running_viewer = running(address) if args.port else None
        if running_viewer is None:
            raise
        if running_viewer.get("downloads") == DOWNLOAD_PROTOCOL:
            print(f"Lunar Atlas archive viewer is already running at {address}", flush=True)
            if not args.no_browser:
                webbrowser.open(address)
            return
        server = ArchiveServer(0, archive, specified[1:], cache=args.cache.resolve(), include_cache=include_cache)
    with server:
        address = f"http://127.0.0.1:{server.server_port}/"
        print(f"Lunar Atlas archive viewer at {address}  (Ctrl+C to stop)", flush=True)
        if not args.no_browser:
            webbrowser.open(address)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass


if __name__ == "__main__":
    main()
