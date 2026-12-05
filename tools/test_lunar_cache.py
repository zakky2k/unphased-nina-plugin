# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

from contextlib import contextmanager
import gzip
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Event
import unittest
from zipfile import ZipFile
import zlib

from lunar_cache import CacheBuilds, PILOT
from lunar_download_catalog import KAGUYA_LAYER, download_catalog, kaguya_products


@contextmanager
def inventory(catalog=None, converter=None):
    with TemporaryDirectory() as temporary:
        root = Path(temporary)
        sources = root / "archive"
        sources.mkdir()
        manager = CacheBuilds(root / "cache", catalog or download_catalog(), converter)
        manager.root.mkdir()
        try:
            yield manager, sources
        finally:
            manager.close()


def zip_cache(path, manifest=None):
    with ZipFile(path, "w") as archive:
        archive.writestr("manifest.json", json.dumps(manifest or {}))


class CacheTests(unittest.TestCase):
    def test_existing_shared_packages_and_dependency_readiness(self):
        catalog = download_catalog()
        central = next(kaguya_products(-21, -18, 9, 12))
        red = catalog["wac-304"][0]
        rgb = next(item for item in catalog["wac-152"] if item.id == red.id)
        with inventory(catalog) as (builds, sources):
            zip_cache(builds.root / PILOT, {"format": "unphased-regional-photo-v1", "key": "copernicus-kaguya-native",
                                           "source": {"products": [{"product": central.id}]}})
            builds.observe(sources, {red.key: [sources / red.files[0].path.name]})
            inspect = lambda: {p["id"]: p for layer in builds.inventory()["layers"] for p in layer["products"]}
            self.assertTrue(inspect()[central.key]["shared"])
            self.assertFalse(inspect()[central.key]["archived"])
            self.assertEqual(inspect()[red.key]["status"], "needs-source")

            index = {red.key: [sources / red.files[0].path.name],
                     rgb.key: [sources / band.path.name for band in rgb.files]}
            builds.observe(sources, index)
            self.assertEqual(inspect()[red.key]["status"], "ready")
            zip_cache(builds.root / builds.targets[red.key].path)
            self.assertEqual(inspect()[red.key]["status"], "cached")
            combined = inspect()[rgb.key]
            self.assertEqual((combined["status"], combined["shared"]), ("cached", True))
            self.assertIn("-304-", combined["path"])

    def test_fresh_cache_includes_all_native_kaguya_products(self):
        central = next(kaguya_products(-21, -18, 9, 12))
        with inventory({KAGUYA_LAYER: [central]}) as (builds, sources):
            builds.observe(sources, {central.key: [sources / central.files[-1].path.name]})
            product = builds.inventory()["layers"][0]["products"][0]
            self.assertEqual((product["status"], product["path"]), ("ready", f"kaguya-native/{central.id}.tiles"))

    def test_pause_keeps_finished_file_and_next_build_skips_it(self):
        catalog = download_catalog()
        elevation, crater = (catalog[key][0] for key in ("elevation-16", "robbins"))
        started, allow_finish = Event(), Event()
        seen = []

        def fake_converter(target, staging, originals):
            seen.append(target.product.key)
            if target.product == elevation:
                started.set()
                if not allow_finish.wait(5):
                    raise OSError("Test did not release its converter.")
                staging.write_bytes(zlib.compress(b"elevation"))
            else:
                staging.write_bytes(gzip.compress(b"catalogue"))

        with inventory({"elevation-16": [elevation], "robbins": [crater]}, fake_converter) as (builds, sources):
            index = {item.key: [sources / item.files[0].path.name] for item in (elevation, crater)}
            builds.observe(sources, index)
            try:
                builds.start(str(sources), None, None, 0)
                self.assertTrue(started.wait(5))
                builds.pause()
                allow_finish.set()
                builds.worker.join(5)
                progress = builds.progress()
                self.assertEqual((progress["phase"], progress["built"]), ("paused", 1))
                self.assertEqual(seen, [elevation.key])
                self.assertTrue((builds.root / builds.targets[elevation.key].path).is_file())

                builds.start(str(sources), None, None, 0)
                builds.worker.join(5)
                progress = builds.progress()
                self.assertEqual((progress["phase"], progress["built"], progress["total"]), ("complete", 1, 1))
                self.assertEqual(seen, [elevation.key, crater.key])
                self.assertTrue(all(layer["cached"] == 1 for layer in builds.inventory()["layers"]))
            finally:
                allow_finish.set()


if __name__ == "__main__":
    unittest.main()
