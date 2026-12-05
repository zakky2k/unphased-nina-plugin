# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

from collections import Counter
from contextlib import contextmanager
import hashlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import runpy
from tempfile import TemporaryDirectory
from threading import Event, Thread
import unittest
from urllib.error import HTTPError
from urllib.request import Request, urlopen

from kaguya_archive import product_location
from lunar_download_catalog import KAGUYA_LAYER, Product, SourceFile, download_catalog, kaguya_products
from lunar_downloads import Downloads, default_preferences
from lunar_transfer import Busy, CHUNK, Stopped, archive_lock, download_file, partial_path, validate_kaguya_label


@contextmanager
def serving(server):
    with server:
        thread = Thread(target=server.serve_forever, kwargs={"poll_interval": .025}, daemon=True)
        thread.start()
        try:
            yield f"http://127.0.0.1:{server.server_port}"
        finally:
            server.shutdown()
            thread.join()


@contextmanager
def source(data, supports_range):
    ranges = []

    class Publisher(BaseHTTPRequestHandler):
        def log_message(self, format, *args):
            pass

        def do_GET(self):
            header = self.headers.get("Range")
            ranges.append(header)
            offset = int(header[6:-1]) if header and supports_range else 0
            self.send_response(206 if offset else 200)
            self.send_header("Content-Length", str(len(data) - offset))
            if offset:
                self.send_header("Content-Range", f"bytes {offset}-{len(data) - 1}/{len(data)}")
            self.end_headers()
            try:
                self.wfile.write(data[offset:])
            except ConnectionError:
                pass  # The client requested Stop.

    with serving(ThreadingHTTPServer(("127.0.0.1", 0), Publisher)) as address:
        yield address + "/image", ranges


def small_product(name, region, layer="test-layer"):
    file = SourceFile(Path(name + ".img"), "https://example.test/" + name, 1)
    return Product(name, layer, region, (file,))


class DownloadCatalogTests(unittest.TestCase):
    def test_regions_and_archive_naming(self):
        catalog = download_catalog()
        self.assertEqual(len(catalog), 12)
        products = catalog[KAGUYA_LAYER]
        self.assertEqual(Counter(item.region for item in products), {"near": 2400, "polar": 2400, "far": 2400})
        self.assertEqual(len({item.id for item in products}), 7200)
        self.assertTrue(all(product_location(item.id) for item in products))
        for layer in ("wac-152", "wac-304"):
            self.assertEqual(Counter(item.region for item in catalog[layer]), {"near": 4, "polar": 2, "far": 4})
        self.assertEqual(Counter(item.region for item in catalog["lola-60"]), {"polar": 2})

    def test_copernicus_area_and_label_geometry(self):
        products = list(kaguya_products(-27, -15, 3, 15))
        self.assertEqual(len(products), 16)
        self.assertEqual({item.region for item in products}, {"near"})
        product = products[0]
        label = f'''^IMAGE = ("{product.id}.img", 1 <BYTES>)
MAP_PROJECTION_TYPE = "SIMPLE CYLINDRICAL"
MAP_RESOLUTION = 4096.000 <pixel/deg>
LINES = 12288
LINE_SAMPLES = 12288
SAMPLE_BITS = 16
SAMPLE_TYPE = MSB_UNSIGNED_INTEGER
UPPER_LEFT_LATITUDE = {product.north}.0 <deg>
UPPER_LEFT_LONGITUDE = {product.west}.0 <deg>
'''.encode("ascii")
        validate_kaguya_label(product, label)
        with self.assertRaises(ValueError):
            validate_kaguya_label(product, label.replace(b"12288", b"12280"))


class TransferTests(unittest.TestCase):
    def test_stop_and_resume_with_or_without_range(self):
        payload = bytes(range(251)) * (3 * CHUNK // 251 + 1)
        for supports_range in (True, False):
            with self.subTest(supports_range=supports_range), TemporaryDirectory() as folder:
                path = Path(folder) / "original.img"
                stop = Event()
                with source(payload, supports_range) as (url, requests):
                    item = SourceFile(Path(path.name), url, len(payload), hashlib.sha256(payload).hexdigest())

                    def interrupt(name, size, total, note):
                        if size:
                            stop.set()

                    with self.assertRaises(Stopped):
                        download_file(item, path, stop, interrupt, urlopen)
                    offset = partial_path(path).stat().st_size
                    self.assertGreater(offset, 0)
                    self.assertLess(offset, len(payload))
                    self.assertFalse(path.exists())
                    stop.clear()
                    progress = []
                    download_file(item, path, stop, lambda *args: progress.append(args), urlopen)
                    download_file(item, path, stop, lambda *args: None, urlopen, verify_existing=True)

                self.assertEqual(requests, [None, f"bytes={offset}-"])
                self.assertEqual(path.read_bytes(), payload)
                self.assertFalse(partial_path(path).exists())
                self.assertEqual(progress[0][1], offset if supports_range else 0)

    def test_wrong_hash_stays_partial(self):
        with TemporaryDirectory() as folder, source(b"corrupt", True) as (url, _):
            path = Path(folder) / "original.img"
            item = SourceFile(Path(path.name), url, 7, hashlib.sha256(b"correct").hexdigest())
            with self.assertRaisesRegex(ValueError, "SHA-256 mismatch"):
                download_file(item, path, Event(), lambda *args: None, urlopen)
            self.assertFalse(path.exists())
            self.assertEqual(partial_path(path).read_bytes(), b"corrupt")

    def test_archive_has_one_owner_for_a_layer(self):
        with TemporaryDirectory() as folder:
            root = Path(folder)
            with archive_lock(root, KAGUYA_LAYER), self.assertRaises(Busy):
                with archive_lock(root, KAGUYA_LAYER, Path("JAXA/Kaguya/TC-Ortho-v2.0")):
                    self.fail("Two owners acquired the Kaguya archive lock")
            with archive_lock(root, KAGUYA_LAYER):
                pass


class QueueTests(unittest.TestCase):
    def test_reorder_disable_resume_and_save_preferences(self):
        layer = "test-layer"
        products = [small_product(name, region) for name, region in (
            ("near1", "near"), ("near2", "near"), ("polar", "polar"), ("far", "far"))]
        first_transfer, proceed = Event(), Event()
        order = []

        def transfer(product, root, stop, progress):
            order.append(product.id)
            if product.id == "near1":
                first_transfer.set()
                if not proceed.wait(5):
                    raise OSError("Test did not release first transfer")
            (root / product.files[0].path).write_bytes(b"x")

        with TemporaryDirectory() as folder:
            root = Path(folder)
            settings = root / "preferences.json"
            manager = Downloads(settings, {layer: products}, transfer=transfer, probe=set)
            try:
                manager.action(layer, "start", root)
                self.assertTrue(first_transfer.wait(5))
                manager.update_preferences({"regions": [{"id": name, "enabled": name != "far"}
                                                        for name in ("polar", "near", "far")], "reserveGB": 0})
                proceed.set()
                manager.jobs[layer].thread.join(5)
                state = manager.get_state(root)
                self.assertEqual(order, ["near1", "polar", "near2"])
                self.assertEqual(state["layers"][0]["phase"], "paused")
                self.assertEqual(state["layers"][0]["completed"], 3)
                self.assertEqual(Downloads(settings, {}, probe=set).preferences, state["preferences"])
                manager.update_preferences({"regions": [{"id": name, "enabled": True}
                                                        for name in ("polar", "near", "far")], "reserveGB": 0})
                manager.action(layer, "resume", root)
                manager.jobs[layer].thread.join(5)
                self.assertEqual(order, ["near1", "polar", "near2", "far"])
                state = manager.get_state(root)
                self.assertEqual(state["layers"][0]["phase"], "complete")
                self.assertEqual(state["revision"], 4)
            finally:
                proceed.set()
                manager.close()

    def test_local_api_start_stop_resume(self):
        ArchiveServer = runpy.run_path(str(Path(__file__).with_name("view-lunar-archive.py")))["ArchiveServer"]
        layer = "test-layer"
        product = small_product("test", "near")
        transferring = Event()
        attempts = 0

        def transfer(product, root, stop, progress):
            nonlocal attempts
            attempts += 1
            if attempts == 1:
                progress("test.img", 0, 1, None)
                transferring.set()
                if stop.wait(5):
                    raise Stopped
                raise OSError("Test did not stop the download")
            (root / "test.img").write_bytes(b"x")

        with TemporaryDirectory() as folder:
            root = Path(folder)
            settings = root / "viewer.json"
            manager = Downloads(root / "preferences.json", {layer: [product]}, transfer=transfer, probe=set)
            with serving(ArchiveServer(0, root, cache=root / "cache", settings=settings, downloads=manager)) as address:
                def request(route="", data=None, origin=address):
                    headers = {"Content-Type": "application/json", "Origin": origin}
                    content = json.dumps(data).encode() if data is not None else None
                    with urlopen(Request(address + "/api/downloads" + route, data=content, headers=headers), timeout=5) as response:
                        return json.load(response)

                self.assertEqual(request()["preferences"], default_preferences())
                with self.assertRaises(HTTPError) as denied:
                    request(f"/{layer}", {"action": "start"}, "https://example.test")
                self.assertEqual(denied.exception.code, 403)
                request(f"/{layer}", {"action": "start"})
                self.assertTrue(transferring.wait(5))
                self.assertEqual(request()["layers"][0]["current"]["file"], "test.img")
                request(f"/{layer}", {"action": "stop"})
                manager.jobs[layer].thread.join(5)
                self.assertEqual(request()["layers"][0]["phase"], "paused")
                request(f"/{layer}", {"action": "resume"})
                manager.jobs[layer].thread.join(5)
                self.assertEqual(request()["layers"][0]["phase"], "complete")
                self.assertEqual((root / "test.img").read_bytes(), b"x")


if __name__ == "__main__":
    unittest.main()
