# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Command-line entry point for the same Kaguya transfers used by the archive viewer."""

import argparse
from contextlib import ExitStack
from http.client import HTTPException
import math
from pathlib import Path
import sys
from threading import Event
import time
from urllib.error import HTTPError

from kaguya_archive import SOURCE_BYTES
from lunar_download_catalog import KAGUYA_LAYER, KAGUYA_PATH, kaguya_products
from lunar_downloads import GB, legacy_downloads
from lunar_transfer import (LABEL_LIMIT, archive_destination, archive_lock, atomic_json, completed,
                            download_product, open_source, read_json, state_folder, validate_kaguya_label)


def check_product(product):
    label, image = product.files
    with open_source(label.url) as response:
        data = response.read(LABEL_LIMIT + 1)
        if len(data) > LABEL_LIMIT:
            raise ValueError(f"Oversized PDS label for {product.id}.")
        validate_kaguya_label(product, data)
    with open_source(image.url, method="HEAD") as response:
        if response.headers.get("Content-Length") != str(SOURCE_BYTES):
            raise ValueError(f"Unexpected published IMG size for {product.id}.")


def get_destination(product, roots, reserve, wait):
    while True:
        try:
            return archive_destination(product, roots, reserve, {})[0]
        except OSError:
            if not wait:
                raise
            print("Waiting for room above the reserve to download the next product…", flush=True)
            time.sleep(30)


def run(args):
    roots = (args.archive.resolve(),) + ((args.overflow.resolve(),) if args.overflow else ())
    if len(set(roots)) != len(roots):
        raise ValueError("Give a different overflow archive folder.")
    bounds = (-90, 90, -90, 90) if args.near_side else args.bounds or (-27, -15, 3, 15)
    products = list(kaguya_products(*bounds, prefix=Path()))
    if args.near_side:
        products.sort(key=lambda product: (-product.priority, product.id))
    target = min(len(products), math.floor(args.budget_tb * 1e12 / SOURCE_BYTES)) if args.near_side else len(products)
    saved = {item.id: folder for folder in reversed(roots) for item in products if completed(item, folder)}
    pending = max(0, target - len(saved))
    print(f"{len(products):,} candidate products · {len(saved):,} saved · {pending:,} to fetch at full size · {roots[0]}")
    if args.list_only:
        selected = [item for item in products if item.id not in saved][:pending] if args.near_side else products
        for item in selected:
            print(item.files[-1].url)
        return 0
    if not args.check_only and KAGUYA_LAYER in legacy_downloads(args.owner_pid):
        raise OSError("A PowerShell Kaguya download is already active. Resume after it stops.")

    checkpoint = state_folder(roots[0], KAGUYA_LAYER, Path()) / f"{KAGUYA_LAYER}.json"
    stop = Event()
    done = missing = failed = 0
    with ExitStack() as locks:
        if not args.check_only:
            for root in sorted(roots, key=str):
                locks.enter_context(archive_lock(root, KAGUYA_LAYER, Path()))
        stored = read_json(checkpoint, {})
        missing_ids = stored.get("unavailable", []) if isinstance(stored, dict) else []
        unavailable = {item for item in missing_ids if isinstance(item, str)} - saved.keys() if isinstance(missing_ids, list) else set()
        for item in products:
            if args.check_only and done >= target:
                break
            if not args.check_only and item.id not in saved and (item.id in unavailable or pending == 0):
                continue
            last_progress = 0.0

            def progress(name, size, total, note):
                nonlocal last_progress
                if args.show_progress and time.monotonic() - last_progress >= 1:
                    last_progress = time.monotonic()
                    suffix = f" / {total:,}" if total else ""
                    print(f"{name} · {size:,}{suffix} bytes" + (f" · {note}" if note else ""), flush=True)

            try:
                if args.check_only:
                    check_product(item)
                else:
                    root = saved.get(item.id) or get_destination(item, roots, args.reserve_gb * GB, args.wait_for_space)
                    download_product(item, root, stop, progress, verify_existing=True)
                    if item.id not in saved:
                        pending -= 1
                done += 1
                print(f"Verified {item.id}", flush=True)
            except HTTPError as error:
                error.close()
                if error.code == 404:
                    missing += 1
                    print(f"Unavailable from JAXA: {item.id}", flush=True)
                    if not args.check_only:
                        unavailable.add(item.id)
                        atomic_json(checkpoint, {"unavailable": sorted(unavailable)})
                else:
                    failed += 1
                    print(f"{item.id}: {error}", file=sys.stderr, flush=True)
            except (OSError, ValueError, HTTPException) as error:
                failed += 1
                print(f"{item.id}: {error}", file=sys.stderr, flush=True)
    print(f"{done:,} verified · {missing:,} unavailable · {failed:,} failed", flush=True)
    return 1 if failed else 0


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    region = parser.add_mutually_exclusive_group()
    region.add_argument("--bounds", nargs=4, type=float, metavar=("WEST", "EAST", "SOUTH", "NORTH"))
    region.add_argument("--near-side", action="store_true")
    parser.add_argument("--archive", type=Path, default=Path.home() / "Documents/Lunar Atlas Source Archive" / KAGUYA_PATH)
    parser.add_argument("--overflow", type=Path)
    parser.add_argument("--budget-tb", type=float, default=1)
    parser.add_argument("--reserve-gb", type=int, default=0)
    parser.add_argument("--wait-for-space", action="store_true")
    parser.add_argument("--show-progress", action="store_true")
    parser.add_argument("--owner-pid", type=int, default=0, help=argparse.SUPPRESS)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--list-only", action="store_true")
    mode.add_argument("--check-only", action="store_true")
    args = parser.parse_args()
    if not 0.001 <= args.budget_tb <= 2 or not 0 <= args.reserve_gb <= 10000:
        parser.error("Budget must be 0.001–2 TB and reserve 0–10,000 GB.")
    try:
        return run(args)
    except KeyboardInterrupt:
        print("Stopped. Current partial files are saved.")
        return 130
    except (OSError, ValueError) as error:
        print(error, file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
