# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

from collections import Counter
from contextlib import contextmanager
from dataclasses import replace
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

from kaguya_archive import SOURCE_BYTES, product_location
from lunar_archive import classify
from lunar_download_catalog import CUSTOM_LAYER, KAGUYA_LAYER, Product, SourceFile, download_catalog, kaguya_products
from lunar_downloads import Downloads, default_preferences, marker
from lunar_preview import COPERNICUS_BOUNDS, COPERNICUS_LAYER, WacCrop
from lunar_transfer import Busy, CHUNK, Stopped, archive_lock, atomic_json, download_file, partial_path, validate_kaguya_label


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
            if self.headers.get("User-Agent") != "Unphased-Lunar-Atlas-Archive/1.0":
                self.send_error(403)
                return
            header = self.headers.get("Range")
            ranges.append(header)
            partial = bool(header) and supports_range
            start, end = header[6:].split("-", 1) if partial else ("0", "")
            offset, last = int(start), int(end) if end else len(data) - 1
            self.send_response(206 if partial else 200)
            self.send_header("Content-Length", str(last + 1 - offset))
            if partial:
                self.send_header("Content-Range", f"bytes {offset}-{last}/{len(data)}")
            self.end_headers()
            try:
                self.wfile.write(data[offset:last + 1])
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
        self.assertEqual(len(catalog), 13)
        products = catalog[KAGUYA_LAYER]
        self.assertEqual(Counter(item.region for item in products), {"near": 2400, "polar": 2400, "far": 2400})
        self.assertEqual(len({item.id for item in products}), 7200)
        self.assertTrue(all(product_location(item.id) for item in products))
        for layer in ("wac-152", "wac-304"):
            self.assertEqual(Counter(item.region for item in catalog[layer]), {"near": 4, "polar": 2, "far": 4})
        self.assertEqual(Counter(item.region for item in catalog["lola-60"]), {"polar": 2})

    def test_published_tiles_match_archive_footprints(self):
        catalog = download_catalog()
        with TemporaryDirectory() as folder:
            root = Path(folder)
            for layer, products in catalog.items():
                chosen = products if layer != KAGUYA_LAYER else [
                    item for item in products if item.west in (0, 180, 357) and item.north in (-87, 0, 63, 90)]
                for item in chosen:
                    with self.subTest(tile=item.key):
                        source = root / item.files[-1].path
                        source.parent.mkdir(parents=True, exist_ok=True)
                        if item.layer == KAGUYA_LAYER or layer.startswith("lola-"):
                            source.with_suffix(".lbl").touch()
                        if item.layer == KAGUYA_LAYER:
                            source.with_suffix(".sha256").touch()
                            self.assertEqual(item.files[-1].size, SOURCE_BYTES)
                        if item.layer == COPERNICUS_LAYER:
                            source.with_suffix(".json").touch()
                        coverage = classify(source, item.files[-1].size)
                        self.assertEqual((coverage.bounds, f"{coverage.layer}:{coverage.key}"), (item.bounds, item.key))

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


    def test_copernicus_group_reuses_six_originals_and_clips_coverage(self):
        catalog = download_catalog()
        group = catalog[COPERNICUS_LAYER]
        self.assertEqual(Counter(item.layer for item in group), {COPERNICUS_LAYER: 2, KAGUYA_LAYER: 6})
        self.assertTrue(all(item in catalog[KAGUYA_LAYER] for item in group if item.layer == KAGUYA_LAYER))
        with TemporaryDirectory() as folder:
            manager = Downloads(Path(folder) / "preferences.json", catalog, probe=set)
            footprint = next(layer for layer in manager.footprints() if layer["id"] == COPERNICUS_LAYER)
        west, south, east, north = COPERNICUS_BOUNDS
        self.assertTrue(all(west <= left < right <= east and south <= bottom < top <= north
                            for left, bottom, right, top in (item["bounds"] for item in footprint["products"])))


class TransferTests(unittest.TestCase):
    def test_wac_window_resumes_by_row_and_can_use_an_archived_sector(self):
        crop = WacCrop(1, 643, 5, 11, 4, 3, 10, -20, "")
        payload = bytes(index % 251 for index in range(crop.source_bytes))
        expected = b"".join(payload[crop.row_offset(row):crop.row_offset(row) + crop.row_bytes]
                            for row in range(crop.height))
        crop = replace(crop, sha256=hashlib.sha256(expected).hexdigest())
        with TemporaryDirectory() as folder, source(payload, True) as (url, requests):
            root = Path(folder)
            item = SourceFile(crop.path, url, crop.size, crop.sha256, crop)
            remote = root / "remote.img"
            stop = Event()

            def pause(name, received, size, note):
                if received:
                    stop.set()

            with self.assertRaises(Stopped):
                download_file(item, remote, stop, pause, urlopen)
            self.assertEqual(partial_path(remote).stat().st_size, crop.row_bytes)
            stop.clear()
            download_file(item, remote, stop, lambda *args: None, urlopen)
            last = crop.row_offset(crop.height - 1) + crop.row_bytes - 1
            self.assertEqual(requests, [f"bytes={crop.row_offset(0)}-{last}", f"bytes={crop.row_offset(1)}-{last}"])
            self.assertEqual(remote.read_bytes(), expected)
            self.assertEqual(json.loads(remote.with_suffix(".json").read_text())["sha256"], crop.sha256)

            original = root / crop.source_path
            original.parent.mkdir(parents=True)
            original.write_bytes(payload)
            local = root / "local.img"
            download_file(item, local, stop, lambda *args: None, urlopen, source_roots=(root,))
            self.assertEqual(local.read_bytes(), expected)
            self.assertEqual(len(requests), 2)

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
    def test_batch_selection_is_ordered_and_rejects_unknown_tiles_as_one_edit(self):
        products = [small_product(name, "near") for name in ("first", "second", "saved", "unavailable")]
        first, second, saved, unavailable = products
        with TemporaryDirectory() as folder:
            root = Path(folder)
            manager = Downloads(root / "preferences.json", {first.layer: products}, probe=set)
            manager.archived[root].add(saved.key)
            atomic_json(marker(root, CUSTOM_LAYER), {"unavailable": [unavailable.key]})

            manager.update_selection(root, None, True, ids=[second.key, saved.key, first.key, unavailable.key])
            self.assertEqual(manager.read_selections()[str(root)], [second.key, first.key])
            with self.assertRaises(ValueError):
                manager.update_selection(root, None, False, ids=[first.key, "unknown"])
            self.assertEqual(manager.read_selections()[str(root)], [second.key, first.key])
            manager.update_selection(root, None, False, ids=[first.key, second.key])
            self.assertEqual(manager.read_selections()[str(root)], [])

    def test_queue_pages_use_region_priority_and_exclude_saved_or_unavailable_products(self):
        near = [small_product(f"near{index:02}", "near") for index in range(32)]
        polar = small_product("polar", "polar")
        far = small_product("far", "far")
        with TemporaryDirectory() as folder:
            root = Path(folder)
            layer = polar.layer
            manager = Downloads(root / "preferences.json", {layer: [*reversed(near), far, polar]}, probe=set)
            self.assertEqual(manager.get_queue(root, layer)["items"], [])
            atomic_json(marker(root, layer), {"queued": True, "unavailable": [near[1].id]})
            manager.archived[root].add(near[0].key)
            manager.update_preferences({"regions": [{"id": name, "enabled": name != "far"}
                                                     for name in ("polar", "near", "far")], "reserveGB": 0})

            page = manager.get_queue(root, layer, size=20, view="queued")
            self.assertEqual(page["total"], 31)
            self.assertEqual([item["id"] for item in page["items"]], [polar.key, *(item.key for item in near[2:21])])
            self.assertEqual([item["position"] for item in page["items"]], list(range(1, 21)))
            self.assertEqual({item["status"] for item in page["items"]}, {"Queued"})
            self.assertEqual(manager.get_state(root)["layers"][0]["queueCount"], 31)
            tail = manager.get_queue(root, layer, 90, size=20, view="queued")
            self.assertEqual((tail["offset"], [item["id"] for item in tail["items"]]),
                             (20, [item.key for item in near[21:]]))
            self.assertEqual([item["position"] for item in tail["items"]], list(range(21, 32)))
            self.assertEqual(manager.get_queue(root, layer, view="downloaded")["items"], [])
            self.assertEqual(manager.get_queue(root, layer, view="chosen")["items"], [])
            self.assertEqual(manager.get_queue(root, layer)["total"], 31)
            self.assertEqual(manager.get_queue(root / "other", layer)["items"], [])

    def test_move_waiting_tiles_as_block_during_transfer_and_resume_the_same_file(self):
        first, second, third, fourth, fifth = [small_product(name, "near") for name in "abcde"]
        products = [first, second, third, fourth, fifth]
        layer = first.layer
        entered = Event()
        starts = []

        def wait_for_stop(product, root, stop, progress):
            starts.append(product.key)
            progress(product.files[0].path.name, 1, 2, None)
            entered.set()
            if stop.wait(5):
                raise Stopped
            raise OSError("The test did not pause the active transfer.")

        def finish(product, root, stop, progress):
            starts.append(product.key)
            (root / product.files[0].path).write_bytes(b"x")

        with TemporaryDirectory() as folder:
            root = Path(folder)
            settings = root / "preferences.json"
            manager = Downloads(settings, {layer: products}, transfer=wait_for_stop, probe=set)
            try:
                manager.action(layer, "start", root)
                self.assertTrue(entered.wait(5))
                manager.reorder(layer, root, [fifth.key, fourth.key], "before", second.key)
                running = manager.get_state(root)["layers"][0]
                self.assertEqual(running["currentTile"], manager.queue_item(first, "Downloading"))
                self.assertEqual([item["id"] for item in manager.get_queue(root, layer, view="queued")["items"]],
                                 [fourth.key, fifth.key, second.key, third.key])
                self.assertEqual(manager.queue_orders(root)["queues"][layer],
                                 [fourth.key, fifth.key, second.key, third.key])
                with self.assertRaises(Busy):
                    manager.reorder(layer, root, [first.key], "down", None)
                self.assertEqual(starts, [first.key])
                manager.action(layer, "stop", root)
                manager.jobs[layer].thread.join(5)
            finally:
                manager.close()
            fresh = Downloads(settings, {layer: products}, transfer=finish, probe=set)
            try:
                fresh.action(layer, "resume", root)
                fresh.jobs[layer].thread.join(5)
                self.assertEqual(starts, [first.key, first.key, fourth.key, fifth.key, second.key, third.key])
            finally:
                fresh.close()

    def test_custom_queue_moves_chosen_tiles_before_start(self):
        products = [small_product(name, "near") for name in "abcde"]
        ids = [item.key for item in products]
        with TemporaryDirectory() as folder:
            root = Path(folder)
            manager = Downloads(root / "preferences.json", {products[0].layer: products}, probe=set)
            manager.update_selection(root, None, True, ids=ids)
            manager.reorder(CUSTOM_LAYER, root, [ids[1], ids[3]], "down", None)
            page = manager.get_queue(root, CUSTOM_LAYER, view="chosen")
            self.assertEqual([item["id"] for item in page["items"]], [ids[index] for index in (0, 2, 4, 1, 3)])
            self.assertEqual({item["status"] for item in page["items"]}, {"Chosen"})
            self.assertEqual(manager.get_queue(root, CUSTOM_LAYER, view="queued")["items"], [])
            manager.reorder(CUSTOM_LAYER, root, [ids[1], ids[3]], "up", None)
            self.assertEqual([item["id"] for item in manager.get_queue(root, CUSTOM_LAYER)["items"]],
                             [ids[index] for index in (0, 2, 1, 3, 4)])

    def test_polar_band_selection_is_persisted_and_skips_downloaded_tiles(self):
        bands = list(kaguya_products(-180, 180, 84, 90)) + list(kaguya_products(-180, 180, -90, -87))
        catalog = {KAGUYA_LAYER: bands}
        north = [item for item in bands if item.bounds[1] == 87]
        south = [item for item in bands if item.bounds[1] == -90]
        north_earth = [item for item in north if -90 <= item.bounds[0] and item.bounds[2] <= 90]
        south_earth = [item for item in south if -90 <= item.bounds[0] and item.bounds[2] <= 90]
        self.assertEqual((len(north_earth), len(south_earth)), (60, 60))
        existing = next(item for item in north_earth if item.bounds[0] == 0)
        archive_server = runpy.run_path(str(Path(__file__).with_name("view-lunar-archive.py")))["ArchiveServer"]
        with TemporaryDirectory() as folder:
            root = Path(folder)
            settings = root / "preferences.json"
            stored = root / existing.files[-1].path
            stored.parent.mkdir(parents=True)
            with stored.open("wb") as stream:
                stream.truncate(SOURCE_BYTES)
            for suffix in (".lbl", ".sha256"):
                stored.with_suffix(suffix).touch()
            manager = Downloads(settings, catalog, probe=set)
            prefs = default_preferences()
            for region in prefs["regions"]:
                region["enabled"] = False
            manager.update_preferences(prefs)
            with serving(archive_server(0, root, cache=root / "cache", downloads=manager)) as address:
                def select(band, chosen, side=None):
                    options = {"bandSouth": band, "selected": chosen, "archivePath": str(root)}
                    if side is not None:
                        options["bandSide"] = side
                    body = json.dumps(options).encode()
                    request = Request(address + "/api/downloads/selection", data=body,
                                      headers={"Content-Type": "application/json", "Origin": address})
                    with urlopen(request, timeout=5) as response:
                        return json.load(response)

                with self.assertRaises(HTTPError) as outside:
                    select(48, True)
                self.assertEqual(outside.exception.code, 400)
                with self.assertRaises(HTTPError) as invalid_side:
                    select(87, True, "far")
                self.assertEqual(invalid_side.exception.code, 400)
                state = select(87, True)
                self.assertEqual([item["id"] for item in state["selection"]], [item.key for item in north if item != existing])
                layer = state["layers"][0]
                self.assertEqual((layer["catalogTotal"], layer["downloaded"], layer["chosen"], layer["queued"]),
                                 (360, 1, 119, 0))
                self.assertEqual(select(87, True)["selection"], state["selection"])
                far = [item.key for item in north if item not in north_earth]
                self.assertEqual([item["id"] for item in select(87, False, "earth-facing")["selection"]], far)
                near = [item.key for item in north_earth if item != existing]
                self.assertEqual([item["id"] for item in select(87, True, "earth-facing")["selection"]], far + near)
                self.assertEqual([item["id"] for item in select(-90, True, "earth-facing")["selection"]],
                                 far + near + [item.key for item in south_earth])
                self.assertEqual(len(select(-90, True)["selection"]), 239)
                actual = [item["id"] for item in select(87, False)["selection"]]
                self.assertEqual(actual, [item.key for item in south_earth] + [item.key for item in south if item not in south_earth])
                reopened = Downloads(settings, catalog, probe=set)
                self.assertEqual(len(reopened.get_state(root)["selection"]), 120)

    def test_polar_preset_selects_one_hemisphere_without_narrowing_the_ring_picker(self):
        catalog = download_catalog()
        with TemporaryDirectory() as folder:
            root = Path(folder)
            manager = Downloads(root / "preferences.json", catalog, probe=set)
            preferences = default_preferences()
            for entry in preferences["regions"]:
                entry["enabled"] = entry["id"] == "polar"
            manager.update_preferences(preferences | {"polarSide": "earth-facing"})
            state = manager.get_state(root)
            layers = {layer["id"]: layer for layer in state["layers"]}
            self.assertEqual(layers[KAGUYA_LAYER]["total"], 1200)
            self.assertEqual((layers["wac-152"]["total"], layers["lola-60"]["total"]), (0, 0))
            self.assertEqual(layers[COPERNICUS_LAYER]["total"], 8)
            self.assertEqual(state["polarBandMinLatitude"], 51)
            manager.update_selection(root, None, True, 51, "earth-facing")
            manager.update_selection(root, None, True, -54)
            self.assertEqual(len(manager.get_state(root)["selection"]), 180)

            near = next(item for item in catalog[KAGUYA_LAYER] if item.bounds[0] == 0 and item.bounds[1] == 87)
            far = next(item for item in catalog[KAGUYA_LAYER] if item.bounds[0] == 120 and item.bounds[1] == 87)
            executed = []
            runner = Downloads(root / "preferences.json", {KAGUYA_LAYER: [far, near]}, probe=set,
                               transfer=lambda item, *_: executed.append(item.key))
            try:
                runner.action(KAGUYA_LAYER, "start", root)
                runner.jobs[KAGUYA_LAYER].thread.join(5)
                self.assertEqual(executed, [near.key])
                self.assertEqual(runner.get_state(root)["layers"][0]["phase"], "paused")
                runner.update_preferences(preferences)
                runner.action(KAGUYA_LAYER, "resume", root)
                runner.jobs[KAGUYA_LAYER].thread.join(5)
                self.assertEqual(executed, [near.key, far.key])
            finally:
                runner.close()

    def test_download_state_sees_existing_originals_and_refresh(self):
        published = download_catalog()
        catalog = {layer: published[layer] for layer in ("nasa-2019-8k", "elevation-16")}
        archive_server = runpy.run_path(str(Path(__file__).with_name("view-lunar-archive.py")))["ArchiveServer"]
        with TemporaryDirectory() as folder:
            root = Path(folder)
            archive, extra, cache = (root / name for name in ("sources", "old-sources", "cache"))
            for path in (archive, extra, cache):
                path.mkdir()
            photo = catalog["nasa-2019-8k"][0].files[0]
            elevation = catalog["elevation-16"][0].files[0]
            with (extra / photo.path.name).open("wb") as stream:
                stream.truncate(photo.size)
            (cache / "elevation-16.zlib").write_bytes(b"prepared")
            manager = Downloads(root / "preferences.json", catalog, probe=set)
            with serving(archive_server(0, archive, extras=(extra,), cache=cache, downloads=manager)) as address:
                def layer_counts():
                    with urlopen(address + "/api/downloads", timeout=5) as response:
                        return {row["id"]: (row["downloaded"], row["catalogTotal"], row["remaining"], row["phase"])
                                for row in json.load(response)["layers"]}

                counts = layer_counts()
                self.assertEqual(counts["nasa-2019-8k"], (1, 1, 0, "complete"))
                self.assertEqual(counts["elevation-16"], (0, 1, 1, "idle"))
                self.assertFalse(manager.jobs)
                with (archive / elevation.path.name).open("wb") as stream:
                    stream.truncate(elevation.size)
                with urlopen(address + "/api/archive", timeout=5) as response:
                    self.assertTrue(response.read())
                self.assertEqual(layer_counts()["elevation-16"], (1, 1, 0, "complete"))

    def test_unavailable_footprint_stays_marked_after_restart(self):
        tile = small_product("missing", "polar", KAGUYA_LAYER)
        catalog = {KAGUYA_LAYER: [tile]}

        def transfer(product, root, stop, progress):
            raise HTTPError(product.files[0].url, 404, "Missing", None, None)

        with TemporaryDirectory() as folder:
            root = Path(folder)
            settings = root / "preferences.json"
            manager = Downloads(settings, catalog, transfer=transfer, probe=set)
            try:
                manager.action(KAGUYA_LAYER, "start", root)
                manager.jobs[KAGUYA_LAYER].thread.join(5)
                layer = manager.get_state(root)["layers"][0]
                self.assertEqual((layer["phase"], layer["unavailable"], layer["unavailableKeys"]),
                                 ("complete", 1, [tile.key]))
                reopened = Downloads(settings, catalog, probe=set)
                self.assertEqual(reopened.get_state(root)["layers"][0]["unavailableKeys"], [tile.key])
            finally:
                manager.close()

    def test_custom_queue_persists_order_and_locks_shared_layers(self):
        first = Product("same", "other", "polar",
                        (SourceFile(Path("other/same.img"), "https://example.test/other", 1),))
        second = Product("same", "tiles", "far",
                         (SourceFile(Path("tiles/same.img"), "https://example.test/tiles", 1),))
        other = small_product("ignored", "near", "tiles")
        catalog = {"tiles": [second, other], "other": [first]}
        begin, ready = Event(), Event()
        order = []

        def transfer(product, root, stop, progress):
            order.append(product.key)
            if product == first:
                begin.set()
                if not ready.wait(5):
                    raise OSError("Test did not resume the transfer")
            output = root / product.files[0].path
            output.parent.mkdir(exist_ok=True)
            output.write_bytes(b"x")

        with TemporaryDirectory() as folder:
            root = Path(folder)
            settings = root / "preferences.json"
            manager = Downloads(settings, catalog, transfer=transfer, probe=set)
            try:
                for item in (first, second, first):
                    manager.update_selection(root, item.key, True)
                manager = Downloads(settings, catalog, transfer=transfer, probe=set)
                archive_two = root / "other-archive"
                self.assertEqual(manager.get_state(archive_two)["selection"], [])
                self.assertEqual([item["id"] for item in manager.get_state(root)["selection"]], [first.key, second.key])
                prefs = default_preferences()
                for region in prefs["regions"]:
                    region["enabled"] = False
                manager.update_preferences(prefs)
                manager.action(CUSTOM_LAYER, "start", root)
                self.assertTrue(begin.wait(5))
                running = {layer["id"]: layer for layer in manager.get_state(root)["layers"]}
                self.assertEqual((running["other"]["downloading"], running["tiles"]["queued"]), (1, 1))
                with self.assertRaises(Busy):
                    manager.action("tiles", "start", root)
                with self.assertRaises(Busy):
                    manager.update_selection(root, other.key, True)
                ready.set()
                manager.jobs[CUSTOM_LAYER].thread.join(5)
                finished = {layer["id"]: layer for layer in manager.get_state(root)["layers"]}
                group = finished[CUSTOM_LAYER]
                self.assertEqual((order, group["phase"], group["completed"]), ([first.key, second.key], "complete", 2))
                for layer, total in (("other", 1), ("tiles", 2)):
                    source = finished[layer]
                    self.assertEqual((source["downloaded"], source["catalogTotal"], source["queued"], source["downloading"]),
                                     (1, total, 0, 0))
                manager.update_selection(root, first.key, False)
                self.assertEqual([item["id"] for item in manager.get_state(root)["selection"]], [second.key])
            finally:
                ready.set()
                manager.close()

    def test_clear_active_custom_queue_preserves_files_and_other_archives(self):
        first, current, last = [small_product(name, "near") for name in ("saved", "partial", "next")]
        catalog = {"test-layer": [first, current, last]}
        transferring = Event()
        attempts = []

        def transfer(product, root, stop, progress):
            attempts.append(product.key)
            path = root / product.files[0].path
            if product == first:
                path.write_bytes(b"x")
                return
            partial_path(path).write_bytes(b"resume data")
            transferring.set()
            if stop.wait(5):
                raise Stopped
            raise OSError("Test did not clear the queue")

        with TemporaryDirectory() as folder:
            root = Path(folder)
            settings = root / "preferences.json"
            other_archive = root / "other-archive"
            manager = Downloads(settings, catalog, transfer=transfer, probe=set)
            try:
                for product in catalog["test-layer"]:
                    manager.update_selection(root, product.key, True)
                manager.update_selection(other_archive, last.key, True)
                manager.action(CUSTOM_LAYER, "start", root)
                self.assertTrue(transferring.wait(5))
                thread = manager.jobs[CUSTOM_LAYER].thread
                with self.assertRaises(Busy):
                    manager.action(CUSTOM_LAYER, "clear", other_archive)
                second_viewer = Downloads(settings, catalog, probe=set)
                with self.assertRaises(Busy):
                    second_viewer.action(CUSTOM_LAYER, "clear", root)
                manager.action(CUSTOM_LAYER, "clear", root)
                thread.join(5)
                self.assertFalse(thread.is_alive())
                state = manager.get_state(root)
                custom = state["layers"][-1]
                self.assertEqual((state["selection"], custom["phase"], custom["queued"], custom["clearable"]),
                                 ([], "idle", 0, False))
                self.assertEqual(state["layers"][0]["downloaded"], 1)
                self.assertEqual(second_viewer.get_state(root)["selection"], [])
                self.assertEqual([item["id"] for item in second_viewer.get_state(other_archive)["selection"]], [last.key])
                self.assertEqual((root / first.files[0].path).read_bytes(), b"x")
                self.assertEqual(partial_path(root / current.files[0].path).read_bytes(), b"resume data")
                self.assertEqual(attempts, [first.key, current.key])
            finally:
                manager.close()

    def test_clear_regional_queue_resets_to_start_and_preserves_known_unavailable_tiles(self):
        available, missing = [small_product(name, "polar", KAGUYA_LAYER) for name in ("eligible", "missing")]
        catalog = {KAGUYA_LAYER: [available, missing]}
        attempted = []

        def transfer(product, root, stop, progress):
            attempted.append(product.key)

        with TemporaryDirectory() as folder:
            root = Path(folder)
            settings = root / "preferences.json"
            atomic_json(marker(root, KAGUYA_LAYER), {"unavailable": [missing.id]})
            manager = Downloads(settings, catalog, transfer=transfer, probe=set)
            before = manager.get_state(root)["layers"][0]
            self.assertEqual((before["phase"], before["queued"], before["clearable"]), ("paused", 1, True))
            manager.action(KAGUYA_LAYER, "clear", root)
            reopened = Downloads(settings, catalog, transfer=transfer, probe=set)
            after = reopened.get_state(root)["layers"][0]
            self.assertEqual((after["phase"], after["chosen"], after["queued"], after["remaining"], after["clearable"]),
                             ("idle", 0, 0, 1, False))
            self.assertEqual(after["unavailableKeys"], [missing.key])
            self.assertEqual(reopened.preferences, manager.preferences)
            reopened.action(KAGUYA_LAYER, "start", root)
            reopened.jobs[KAGUYA_LAYER].thread.join(5)
            self.assertEqual(attempted, [available.key])

    def test_clear_copernicus_preview_keeps_source_catalogue_selection(self):
        product = small_product("shared", "near", KAGUYA_LAYER)
        catalog = {KAGUYA_LAYER: [product], COPERNICUS_LAYER: [product]}
        with TemporaryDirectory() as folder:
            root = Path(folder)
            manager = Downloads(root / "preferences.json", catalog, probe=set)
            manager.action(COPERNICUS_LAYER, "clear", root)
            source, preview, _ = manager.get_state(root)["layers"]
            self.assertEqual(source["chosen"], 1)
            self.assertEqual((preview["chosen"], preview["queued"], preview["clearable"]), (0, 0, False))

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
                running = manager.get_state(root)["layers"][0]
                self.assertEqual((running["chosen"], running["queued"], running["downloading"]), (0, 3, 1))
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
                with urlopen(address + "/api/download-catalog", timeout=5) as response:
                    footprint = json.load(response)[0]["products"][0]
                    self.assertEqual((footprint["id"], footprint["region"]), (product.key, product.region))
                with self.assertRaises(HTTPError) as changed:
                    request("/selection", {"id": product.key, "selected": True, "archivePath": str(root / "other")})
                self.assertEqual(changed.exception.code, 409)
                state = request("/selection", {"ids": [product.key], "selected": True, "archivePath": str(root)})
                self.assertEqual([item["id"] for item in state["selection"]], [product.key])
                self.assertEqual(request("/queue/custom?view=chosen&size=5")["items"], [
                    {"id": product.key, "name": product.name, "bounds": list(product.bounds),
                     "status": "Chosen", "position": 1}])
                self.assertEqual(request("/order"), {"archivePath": str(root), "queues": {"custom": [product.key]}})
                reordered = request("/queue/custom", {"archivePath": str(root), "ids": [product.key], "placement": "up"})
                self.assertEqual(reordered["selection"], state["selection"])
                with self.assertRaises(HTTPError) as denied:
                    request(f"/{layer}", {"action": "start"}, "https://example.test")
                self.assertEqual(denied.exception.code, 403)
                request(f"/{layer}", {"action": "start"})
                self.assertTrue(transferring.wait(5))
                running = request()["layers"][0]
                self.assertEqual((running["current"]["file"], running["currentProduct"]), ("test.img", product.key))
                self.assertEqual(running["currentTile"],
                                 {"id": product.key, "name": product.name, "bounds": list(product.bounds), "status": "Downloading"})
                self.assertEqual(request(f"/queue/{layer}?view=downloaded")["items"], [])
                request(f"/{layer}", {"action": "stop"})
                manager.jobs[layer].thread.join(5)
                self.assertEqual(request()["layers"][0]["phase"], "paused")
                request(f"/{layer}", {"action": "resume"})
                manager.jobs[layer].thread.join(5)
                finished = request()["layers"][0]
                self.assertEqual((finished["phase"], finished["currentProduct"]), ("complete", None))
                with self.assertRaises(HTTPError) as changed:
                    request("/custom", {"action": "clear", "archivePath": str(root / "other")})
                self.assertEqual(changed.exception.code, 409)
                cleared = request("/custom", {"action": "clear", "archivePath": str(root)})
                self.assertEqual(cleared["selection"], [])
                self.assertEqual(cleared["layers"][-1]["clearable"], False)
                self.assertEqual((root / "test.img").read_bytes(), b"x")


if __name__ == "__main__":
    unittest.main()
