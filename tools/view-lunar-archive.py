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
from urllib.parse import unquote
from urllib.request import urlopen
import webbrowser
from zipfile import BadZipFile, ZipFile
import zlib

from kaguya_archive import SOURCE_SIZE
from lunar_archive import scan
from lunar_downloads import Downloads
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
DOWNLOAD_PROTOCOL = 1

STATIC = {
    "/": ("kaguya-archive.html", "text/html; charset=utf-8"),
    "/kaguya-archive.html": ("kaguya-archive.html", "text/html; charset=utf-8"),
    "/lunar-archive.js": ("lunar-archive.js", "text/javascript; charset=utf-8"),
    "/lunar-archive-basemap.js": ("lunar-archive-basemap.js", "text/javascript; charset=utf-8"),
    "/lunar-download-controls.js": ("lunar-download-controls.js", "text/javascript; charset=utf-8"),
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
    header = struct.pack(">IIBBBBB", PREVIEW_WIDTH, PREVIEW_WIDTH, 8, 4, 0, 0, 0)
    return (b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", header)
            + png_chunk(b"IDAT", zlib.compress(rows)) + png_chunk(b"IEND", b""))


def preview_image(path, kind):
    if kind == "kaguya":
        return "image/png", native_preview(path)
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
        self.previews = {}
        super().__init__(("127.0.0.1", port), ArchiveHandler)
        self.downloads = downloads if downloads is not None else Downloads(settings.with_name("lunar-archive-downloads.json"))

    def server_close(self):
        if hasattr(self, "downloads"):
            self.downloads.close()
        super().server_close()

    def overflow(self, archive):
        return (OVERFLOW_ARCHIVE,) if archive == DEFAULT_ARCHIVE and OVERFLOW_ARCHIVE.is_dir() else ()

    def rescan(self, change=None):
        with self.inventory_lock:
            archive, include_cache = change or (self.archive, self.include_cache)
            extras = self.extras if archive == self.archive else ()
            roots = [("Archive", archive)]
            roots.extend(("Archive overflow", root) for root in self.overflow(archive))
            roots.extend(("Additional archive", root) for root in extras)
            cache_available = self.cache.is_dir()
            if include_cache and cache_available:
                roots.append(("Installed cache", self.cache))
            layers, previews = scan(roots)
            if change:
                self.save_settings(archive, include_cache)
                self.archive, self.include_cache, self.extras = archive, include_cache, extras
            self.previews = previews
            return {"archivePath": str(archive), "archiveExists": archive.is_dir(),
                    "cachePath": str(self.cache) if cache_available else None, "includeCache": include_cache,
                    "supplementalPaths": [str(root) for _, root in roots[1:] if root != self.cache],
                    "layers": layers, "scannedAt": datetime.now().astimezone().isoformat()}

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
        if self.path in STATIC:
            filename, content_type = STATIC[self.path]
            self.reply(content_type, (TOOLS / filename).read_bytes())
        elif self.path == "/api/health":
            self.json_reply({"viewer": VIEWER, "downloads": DOWNLOAD_PROTOCOL})
        elif self.path == "/api/downloads":
            try:
                self.json_reply(self.server.downloads.get_state(self.server.archive))
            except OSError:
                self.json_reply({"error": "The download state could not be read."}, 503)
        elif self.path == "/api/archive":
            try:
                self.json_reply(self.server.rescan())
            except OSError:
                self.json_reply({"error": "An archive folder could not be read."}, 503)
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
        if self.path != "/api/archive" and download is None:
            self.send_error(404)
            return
        try:
            length = int(self.headers.get("Content-Length", "0"))
            if not 0 < length <= 16384:
                raise ValueError("The request is missing or too long.")
            self.connection.settimeout(5)
            data = self.rfile.read(length)
            if self.headers.get("Origin") not in (None, f"http://{host}") or self.headers.get_content_type() != "application/json":
                self.send_error(403)
                return
            body = json.loads(data)
            if not isinstance(body, dict):
                raise ValueError("Send a JSON object.")
            if download:
                layer = download[1]
                archive = self.server.archive
                if layer == "preferences":
                    self.server.downloads.update_preferences(body)
                else:
                    self.server.downloads.action(layer, body.get("action"), archive, self.server.overflow(archive))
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
    parser.add_argument("--port", type=int, default=PORT, help="Loopback port. Use 0 for an available port.")
    parser.add_argument("--no-browser", action="store_true", help="Print the local address without automatically opening it.")
    args = parser.parse_args()
    archive, include_cache = load_settings(SETTINGS)
    specified = [root.resolve() for root in (args.archive or [])]
    if specified:
        archive = specified[0]
    try:
        server = ArchiveServer(args.port, archive, specified[1:], include_cache=include_cache)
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
        server = ArchiveServer(0, archive, specified[1:], include_cache=include_cache)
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
