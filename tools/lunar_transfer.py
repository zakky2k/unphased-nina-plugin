# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Transfer and validate archive originals, keeping unfinished files for resume."""

from contextlib import contextmanager
import hashlib
from http.client import HTTPException
import json
import os
from pathlib import Path
import re
import shutil
from tempfile import NamedTemporaryFile
from urllib.error import HTTPError
from urllib.request import HTTPRedirectHandler, Request, build_opener

from kaguya_archive import has_complete_source
from lunar_download_catalog import KAGUYA_LAYER, KAGUYA_PATH

CHUNK = 256 * 1024
LABEL_LIMIT = 65536
RETRYABLE = {408, 429, 500, 502, 503, 504}


class Stopped(Exception):
    pass


class Busy(OSError):
    pass


class SourceRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        if req.type == "https" and not newurl.startswith("https:"):
            raise HTTPError(req.full_url, code, "The source redirected outside HTTPS.", headers, fp)
        return super().redirect_request(req, fp, code, msg, headers, newurl)


SOURCE_OPENER = build_opener(SourceRedirect()).open


def atomic_text(path, contents):
    path.parent.mkdir(parents=True, exist_ok=True)
    with NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, delete=False) as stream:
        temporary = Path(stream.name)
        stream.write(contents)
    try:
        temporary.replace(path)
    finally:
        temporary.unlink(missing_ok=True)


def atomic_json(path, value):
    atomic_text(path, json.dumps(value, indent=2) + "\n")


def read_json(path, default):
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return default


def partial_path(path):
    return path.with_name(path.name + ".part")


def file_size(path):
    try:
        return path.stat().st_size
    except FileNotFoundError:
        return 0


def completed(product, root):
    if product.layer == KAGUYA_LAYER:
        image = root / product.files[-1].path
        return has_complete_source(image, file_size(image))
    return all(file_size(root / item.path) == item.size and
               (item.crop is None or (root / item.path).with_suffix(".json").is_file()) for item in product.files)


def stored_bytes(product, root):
    return sum(min(item.size, file_size(root / item.path) or file_size(partial_path(root / item.path)))
               for item in product.files if item.size is not None)


def archive_destination(product, roots, reserve, reservations):
    choices = [(stored_bytes(product, root), root) for root in roots]
    for have, root in sorted(choices, key=lambda item: -item[0]):
        key = os.path.splitdrive(str(root))[0].casefold() or root.stat().st_dev
        needed = product.bytes - have + LABEL_LIMIT
        if shutil.disk_usage(root).free - reserve - reservations.get(key, 0) >= needed:
            return root, key, needed
    raise OSError("There is insufficient archive space above the free space reserve. Free space and resume.")


def state_folder(root, layer, kaguya_prefix=KAGUYA_PATH):
    parent = root / kaguya_prefix if layer == KAGUYA_LAYER else root
    return parent / ".lunar-downloads"


@contextmanager
def archive_lock(root, layer, kaguya_prefix=KAGUYA_PATH):
    folder = state_folder(root, layer, kaguya_prefix)
    folder.mkdir(parents=True, exist_ok=True)
    with (folder / f"{layer}.lock").open("a+b") as stream:
        try:
            if os.name == "nt":
                import msvcrt
                stream.seek(0)
                msvcrt.locking(stream.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                fcntl.flock(stream, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as error:
            raise Busy(f"A download for this layer already holds the archive lock in {root}.") from error
        yield


def check_stop(stop):
    if stop.is_set():
        raise Stopped


def checksum(path, stop):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        while chunk := stream.read(CHUNK):
            check_stop(stop)
            digest.update(chunk)
    check_stop(stop)
    return digest.hexdigest()


def validate_kaguya_label(product, data):
    text = data.decode("ascii", errors="replace")
    image = re.escape(product.id + ".img")
    fields = (
        rf'^\^IMAGE\s*=\s*\("{image}",\s*1\s*<BYTES>\)',
        r'^\s*MAP_PROJECTION_TYPE\s*=\s*"SIMPLE CYLINDRICAL"',
        r"^\s*MAP_RESOLUTION\s*=\s*4096\.0+\s+<pixel/deg>",
        r"^\s*LINES\s*=\s*12288\s*$",
        r"^\s*LINE_SAMPLES\s*=\s*12288\s*$",
        r"^\s*SAMPLE_BITS\s*=\s*16\s*$",
        r"^\s*SAMPLE_TYPE\s*=\s*MSB_UNSIGNED_INTEGER\s*$",
        rf"^UPPER_LEFT_LATITUDE\s*=\s*{product.north}\.0+\s+<deg>",
        rf"^UPPER_LEFT_LONGITUDE\s*=\s*{product.west}\.0+\s+<deg>",
    )
    if not all(re.search(field, text, re.MULTILINE | re.IGNORECASE) for field in fields):
        raise ValueError(f"Unexpected PDS label for {product.id}.")


def open_source(url, opener=SOURCE_OPENER, method="GET", **headers):
    request = Request(url, headers={"Accept-Encoding": "identity", "User-Agent": "Unphased-Lunar-Atlas-Archive/1.0",
                                    **headers}, method=method)
    response = opener(request, timeout=15)
    if url.startswith("https:") and not response.geturl().startswith("https:"):
        response.close()
        raise ValueError("The source redirected outside HTTPS.")
    return response


def receive(item, path, stop, progress, opener):
    limit = item.size if item.size is not None else LABEL_LIMIT
    offset = file_size(path) if item.size is not None else 0
    if offset and offset == item.size:
        return
    if offset > limit:
        raise ValueError(f"The partial file is larger than expected: {path.name}.")
    headers = {"Range": f"bytes={offset}-"} if offset else {}
    try:
        response = open_source(item.url, opener, **headers)
    except HTTPError as error:
        if not offset or error.code not in (400, 416):
            raise
        error.close()
        response = open_source(item.url, opener)
    with response:
        check_stop(stop)
        reason = None
        if response.status == 206 and offset:
            expected = f"bytes {offset}-{limit - 1}/{limit}"
            if response.headers.get("Content-Range") != expected:
                raise ValueError(f"The server returned a different byte range for {path.name}.")
            mode = "ab"
        elif response.status == 200:
            if offset:
                reason = "Source restarted the current file from byte zero."
            offset, mode = 0, "wb"
        else:
            raise ValueError(f"Unexpected HTTP {response.status} for {path.name}.")
        length = response.headers.get("Content-Length")
        if length is not None and (int(length) > limit - offset or item.size is not None and int(length) != limit - offset):
            raise ValueError(f"The published size changed for {path.name}.")
        received = offset
        progress(item.path.name, received, item.size, reason)
        with path.open(mode) as stream:
            while True:
                check_stop(stop)
                chunk = response.read1(min(CHUNK, limit - received + 1))
                if not chunk:
                    break
                received += len(chunk)
                if received > limit:
                    raise ValueError(f"Received too many bytes for {path.name}.")
                stream.write(chunk)
                progress(item.path.name, received, item.size, reason)
        if item.size is not None and received != item.size:
            raise OSError(f"Transfer ended at {received:,} of {item.size:,} bytes for {item.path.name}.")


def receive_wac_crop(item, path, stop, progress, opener, source_roots):
    crop = item.crop
    written = file_size(path)
    if written > crop.size:
        raise ValueError(f"The partial WAC window is larger than expected: {path.name}.")
    first_row = written // crop.row_bytes
    if first_row == crop.height:
        return
    original = next((candidate for root in source_roots
                     if file_size(candidate := root / crop.source_path) == crop.source_bytes), None)
    start = crop.row_offset(first_row)
    end = crop.row_offset(crop.height - 1) + crop.row_bytes - 1
    note = "Extracting from the archived WAC sector" if original else None
    incoming = original.open("rb") if original else open_source(item.url, opener, Range=f"bytes={start}-{end}")
    with incoming, path.open("a+b") as output:
        if not original and (incoming.status != 206 or incoming.headers.get("Content-Range") !=
                             f"bytes {start}-{end}/{crop.source_bytes}"):
            raise ValueError(f"The publisher did not return the requested WAC sector window: {item.path.name}.")
        output.truncate(first_row * crop.row_bytes)
        progress(item.path.name, first_row * crop.row_bytes, crop.size, note)
        for row in range(first_row, crop.height):
            check_stop(stop)
            if original:
                incoming.seek(crop.row_offset(row))
            strip = incoming.read(crop.row_bytes)
            if len(strip) != crop.row_bytes:
                raise OSError(f"The WAC window ended early: {item.path.name}.")
            output.write(strip)
            progress(item.path.name, (row + 1) * crop.row_bytes, crop.size, note)
            if not original and row + 1 < crop.height:
                gap = crop.stride - crop.row_bytes
                if len(incoming.read(gap)) != gap:
                    raise OSError(f"The WAC sector range ended between rows: {item.path.name}.")


def download_file(item, path, stop, progress, opener, validate=None, verify_existing=False, source_roots=()):
    metadata = path.with_suffix(".json") if item.crop else None
    if path.exists():
        size = file_size(path)
        if item.size is not None and size != item.size or item.size is None and not 0 < size <= LABEL_LIMIT:
            raise ValueError(f"Unexpected size for existing file {path.name}. Inspect it before resuming.")
        if validate is not None:
            validate(path.read_bytes())
        missing_metadata = metadata is not None and not metadata.is_file()
        if (verify_existing or missing_metadata) and item.sha256 and checksum(path, stop) != item.sha256.lower():
            raise ValueError(f"SHA-256 mismatch for existing file {path.name}.")
        if missing_metadata:
            atomic_json(metadata, item.crop.metadata(item.url))
        return
    path.parent.mkdir(parents=True, exist_ok=True)
    staged = partial_path(path)
    for attempt in range(3):
        try:
            if item.crop:
                receive_wac_crop(item, staged, stop, progress, opener, source_roots)
            else:
                receive(item, staged, stop, progress, opener)
            break
        except HTTPError as error:
            error.close()
            if error.code not in RETRYABLE or attempt == 2:
                raise
        except (OSError, HTTPException):
            if attempt == 2:
                raise
        if stop.wait(2 ** attempt):
            raise Stopped
    check_stop(stop)
    if validate is not None:
        validate(staged.read_bytes())
    if item.sha256 and checksum(staged, stop) != item.sha256.lower():
        raise ValueError(f"SHA-256 mismatch for {item.path.name}. Inspect its partial file before resuming.")
    if path.exists():
        raise Busy(f"Another download created {path.name} while this transfer was running.")
    if metadata is not None:
        atomic_json(metadata, item.crop.metadata(item.url))
    staged.replace(path)


def download_product(product, root, stop, progress, opener=SOURCE_OPENER, verify_existing=False, source_roots=()):
    check_stop(stop)
    kaguya = product.layer == KAGUYA_LAYER
    for item in product.files:
        validator = (lambda data: validate_kaguya_label(product, data)) if kaguya and item.path.suffix == ".lbl" else None
        download_file(item, root / item.path, stop, progress, opener, validator, verify_existing, source_roots or (root,))
    if kaguya:
        image = root / product.files[-1].path
        digest_file = image.with_suffix(".sha256")
        if verify_existing or not digest_file.is_file():
            progress(image.name, product.bytes, product.bytes, "Checking SHA-256")
            digest = checksum(image, stop)
            if digest_file.exists() and digest_file.read_text(encoding="ascii").strip().lower() != digest:
                raise ValueError(f"SHA-256 mismatch for {image.name}.")
            if not digest_file.exists():
                atomic_text(digest_file, digest.upper() + "\n")
