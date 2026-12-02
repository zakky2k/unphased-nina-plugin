#!/usr/bin/env python3
"""Build one bounded WAC_EMP .tiles archive from original PDS files already on disk."""

import argparse
import io
import json
from pathlib import Path
import runpy
import zipfile
from concurrent.futures import ThreadPoolExecutor
from functools import partial
from uuid import uuid4

import numpy as np
from PIL import Image


TILE = 512
COLOUR_WHITE = (.16614079726840397, .15366177844805243, .11936659139747799)
COLOUR_GAIN = (1.01291, 1.00442, 1.00949)
PDS_DIRECTORY = 'https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/'
PRODUCTS = {
    **{f'E300{hemisphere}{(west + 45) * 10:04}': (hemisphere == 'N', west)
       for hemisphere in 'NS' for west in range(0, 360, 90)},
    **{f'P900{hemisphere}0000': (hemisphere == 'N', None) for hemisphere in 'NS'},
}


def load_band(prep, archive, code, wavelength, pitch):
    north, west = PRODUCTS[code]
    polar = west is None
    name = f'WAC_EMP_{wavelength}NM_{code}_{pitch}P'
    if polar:
        hemisphere = 'north' if north else 'south'
        folder = archive / f'{hemisphere}-{pitch}'
    else:
        folder = archive / 'equatorial' / code
    path = folder / (name + '.IMG')
    band = prep['Band'](path)
    meta = band.meta
    _, bounds = geometry(code, pitch)
    height, width = bounds
    projection = 'image_map_projection.'
    pairs = meta['pairs']
    number = partial(prep['number'], pairs)
    north_edge = (90 if north else -60) if polar else (60 if north else 0)
    south_edge = (60 if north else -90) if polar else north_edge - 60
    if (meta['productId'].strip('"') != name or band.samples.shape != bounds
            or path.stat().st_size != meta['dataOffset'] + width * height * 4
            or pairs[projection + 'map_projection_type'].strip('"') !=
               ('POLAR STEREOGRAPHIC' if polar else 'EQUIRECTANGULAR')
            or number(projection + 'center_latitude') != ((90 if north else -90) if polar else 0)
            or number(projection + 'maximum_latitude') != north_edge or meta['minimumLatitude'] != south_edge
            or number(projection + 'westernmost_longitude') != (0 if polar else west)
            or number(projection + 'easternmost_longitude') != (360 if polar else west + 90)
            or meta['centreLongitude'] != 0 or meta['rotation'] != 0
            or any(number(projection + axis + '_axis_radius') != 1737.4 for axis in 'abc')
            or pairs[projection + 'positive_longitude_direction'] != 'EAST'):
        raise ValueError(f'{path} does not match the expected WAC_EMP product grid')
    if polar:
        expected, _ = geometry(code, pitch)
        if (abs(meta['mapScaleKm'] - expected['mapScaleKm']) > 1e-12
                or meta['sampleOffset'] + .5 != expected['centreColumn']
                or meta['lineOffset'] + .5 != expected['centreRow']):
            raise ValueError(f'Unexpected polar scale or origin in {path}')
    elif number(projection + 'map_resolution') != pitch:
        raise ValueError(f'Unexpected sampling pitch in {path}')
    return band, {'productId': name, 'sha256': prep['sha256'](path), 'bytes': path.stat().st_size,
                  'url': PDS_DIRECTORY + path.name}


def geometry(code, pitch):
    north, west = PRODUCTS[code]
    if west is not None:
        return ({'westSampleCentre': west + .5 / pitch, 'northSampleCentre': (60 if north else 0) - .5 / pitch,
                 'pixelsPerDegree': pitch}, (60 * pitch, 90 * pitch))
    size, centre, scale = (9312, 4655, .2) if pitch == 152 else (18669, 9335, .099747863237334)
    return ({'mapScaleKm': scale, 'north': north, 'centreColumn': centre, 'centreRow': centre,
             'orientation': 'identity', 'matrix': {'a': 1, 'b': 0, 'c': 0, 'd': 1}}, (size, size))


def sample(band, rows, columns):
    values = band.samples[rows, columns]
    return np.where(np.isfinite(values) & (values.view('<u4') < 0xff7ffffb), values, np.nan)


def interpolate(band, x, y):
    height, width = band.samples.shape
    inside = (x >= -.5) & (x <= width - .5) & (y >= -.5) & (y <= height - .5)
    x = np.clip(x, 0, width - 1).astype(np.float32)
    y = np.clip(y, 0, height - 1).astype(np.float32)
    ix, iy = x.astype(np.int32), y.astype(np.int32)
    x1, y1 = np.minimum(ix + 1, width - 1), np.minimum(iy + 1, height - 1)
    wx, wy = x - ix.astype(np.float32), y - iy.astype(np.float32)
    return np.where(inside, (1 - wy) * ((1 - wx) * sample(band, iy, ix) + wx * sample(band, iy, x1))
                    + wy * ((1 - wx) * sample(band, y1, ix) + wx * sample(band, y1, x1)), np.nan)


def reliable(matches):
    return [match['fractionalShiftOn152Grid'] for match in matches
            if match.get('peak', 0) >= .6 and 'fractionalShiftOn152Grid' in match]


def fit_shift(train, held_out):
    if len(train) < 6 or len(held_out) < 4:
        return None
    shift = np.median(train, axis=0)
    metrics = validate_shift(train, held_out, shift)
    return {'shift152': shift.tolist(), **metrics} if metrics is not None else None


def validate_shift(train, held_out, predicted):
    before = np.max(np.abs(held_out), axis=1)
    after = np.max(np.abs(held_out - predicted), axis=1)
    if np.quantile(after, .75) > .5 or np.median(before) - np.median(after) < .15:
        return None
    return {'trainingMatches': len(train), 'heldOutMatches': len(held_out),
            'heldOutMedianBefore152': float(np.median(before)), 'heldOutMedianAfter152': float(np.median(after)),
            'heldOutQ75After152': float(np.quantile(after, .75))}


def equatorial_shift(report_path, code):
    report = json.loads(report_path.read_text(encoding='utf-8'))
    if report['sector'] != code or len(report['windows']) != 9:
        raise ValueError('Expected the nine-window registration survey for this sector')
    train, held_out = [], []
    for i, window in enumerate(report['windows']):
        (train if i % 2 == 0 else held_out).extend(reliable(window['matches']['stated-bounds']))
    result = fit_shift(train, held_out)
    if result is None:
        raise ValueError('Registration did not pass the held-out checks. Prepare 152 ppd colour for this sector.')
    return result


def polar_shifts(prep, register, code, coarse, fine):
    north, _ = PRODUCTS[code]
    coarse_map, (size, _) = geometry(code, 152)
    fine_map, _ = geometry(code, 304)
    centre, fine_centre = coarse_map['centreColumn'], fine_map['centreColumn']
    geometry_152 = prep['Geometry'](size, coarse_map['mapScaleKm'], centre, north=north)
    scale = coarse_map['mapScaleKm'] / fine_map['mapScaleKm']
    results = []
    for latitude in (64, 68, 72, 76, 80, 84, 88):
        train, held_out = [], []
        train_basis, held_out_basis = [], []
        for longitude in range(0, 360, 45):
            col, row = geometry_152.forward(latitude if north else -latitude, longitude)
            x = np.arange(int(col) - 70, int(col) + 70)[None, :]
            y = np.arange(int(row) - 70, int(row) + 70)[:, None]
            reference = sample(coarse, y, x)
            fine_x = (x + .5 - centre) * scale + fine_centre - .5
            fine_y = (y + .5 - centre) * scale + fine_centre - .5
            matches = reliable(register(reference, interpolate(fine, fine_x, fine_y)))
            angle = np.radians(longitude)
            basis = [(1, np.sin(angle), np.cos(angle))] * len(matches)
            if longitude % 90 == 0:
                train.extend(matches)
                train_basis.extend(basis)
            else:
                held_out.extend(matches)
                held_out_basis.extend(basis)
        if len(train) < 6 or len(held_out) < 4:
            continue
        coefficients, _, rank, _ = np.linalg.lstsq(train_basis, train, rcond=None)
        if rank != 3:
            continue
        metrics = validate_shift(train, held_out, held_out_basis @ coefficients)
        if metrics is not None:
            results.append({'absoluteLatitude': latitude, 'coefficients152': coefficients.tolist(), **metrics})
    if not results:
        raise ValueError('No polar latitude band passed held-out checks. Prepare 152 ppd colour for this cap.')
    return results


def high_frequency_ratio(red):
    # Remove the fine mosaic's own low-frequency lighting and gain. Render a two-pixel halo
    # around each tile so that the filter never restarts at a tile boundary.
    weights = (1, 4, 6, 4, 1)
    height, width = (size - 4 for size in red.shape)

    def blurred(values):
        across = sum(weight * values[:, offset:offset + width] for offset, weight in enumerate(weights))
        return sum(weight * across[offset:offset + height] for offset, weight in enumerate(weights))

    valid = np.isfinite(red)
    support = blurred(valid.astype(np.float32))
    low = blurred(np.where(valid, red, 0)) / np.maximum(support, 1)
    ratio = (np.maximum(red[2:-2, 2:-2], .001) / np.maximum(low, .001)) ** (1 / 2.2)
    return np.where((support >= 224) & np.isfinite(ratio), np.clip(ratio, .85, 1.15), 1)


def make_tile(position, shape, grid, bands, fine, registration, polar, encode):
    height, width = shape
    top, left = position
    halo = 0 if fine is None else 2
    y = np.arange(top - halo, min(top + TILE, height) + halo)[:, None]
    x = np.arange(left - halo, min(left + TILE, width) + halo)[None, :]
    if fine is None:
        rgb = [sample(band, y, x) for band in bands]
        modulation = 1
    else:
        scale = .2 / grid['mapScaleKm'] if polar else 2
        if polar:
            cx = grid['centreColumn']
            coarse_x = (x + .5 - cx) / scale + 4655 - .5
            coarse_y = (y + .5 - cx) / scale + 4655 - .5
            offset_x, offset_y = x + .5 - cx, y + .5 - cx
            pixels_from_pole = np.hypot(offset_x, offset_y)
            radius = pixels_from_pole * grid['mapScaleKm']
            latitude = 90 - np.degrees(2 * np.arctan(radius / (2 * 1737.4)))
            rings = np.array([ring['absoluteLatitude'] for ring in registration])
            shifts = np.array([ring['coefficients152'] for ring in registration]) * scale
            inverse_radius = np.divide(1, pixels_from_pole, out=np.zeros_like(pixels_from_pole), where=pixels_from_pole > 0)
            sine = offset_x * inverse_radius
            cosine = (offset_y if grid['north'] else -offset_y) * inverse_radius
            dx, dy = [np.interp(latitude, rings, shifts[:, 0, axis])
                      + sine * np.interp(latitude, rings, shifts[:, 1, axis])
                      + cosine * np.interp(latitude, rings, shifts[:, 2, axis]) for axis in (0, 1)]
            distance = np.minimum.reduce([np.abs(latitude - ring) for ring in rings])
            strength = np.clip((2.5 - distance) / 1.5, 0, 1)
        else:
            coarse_x, coarse_y = (x + .5) / 2 - .5, (y + .5) / 2 - .5
            dx, dy = np.asarray(registration['shift152']) * scale
            border = np.minimum(np.minimum(x, width - 1 - x), np.minimum(y, height - 1 - y))
            strength = np.clip(border / 32, 0, 1)
        red_detail = interpolate(fine, x + dx, y + dy)
        modulation = 1 + (high_frequency_ratio(red_detail) - 1) * strength[2:-2, 2:-2]
        rgb = [interpolate(band, coarse_x[:, 2:-2], coarse_y[2:-2, :]) for band in bands]
        x, y = x[:, 2:-2], y[2:-2, :]

    valid = np.logical_and.reduce([np.isfinite(channel) for channel in rgb])
    rgba = np.empty((y.size, x.size, 4), dtype=np.uint8)
    for index, (channel, white, gain) in enumerate(zip(rgb, COLOUR_WHITE, COLOUR_GAIN)):
        rgba[..., index] = np.clip(np.round(encode(np.where(valid, channel, 0), white) * gain * modulation), 0, 255)
    rgba[..., 3] = 255 * valid
    with io.BytesIO() as data:
        Image.fromarray(rgba).save(data, 'PNG', compress_level=3)
        return f'{left // TILE}-{top // TILE}', data.getvalue()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--archive', type=Path, required=True)
    parser.add_argument('--sector', choices=PRODUCTS, required=True)
    parser.add_argument('--ppd', type=int, choices=(152, 304), required=True)
    parser.add_argument('--registration', type=Path, help='Nine-window sector survey for equatorial 304 ppd')
    parser.add_argument('--out', type=Path, required=True)
    args = parser.parse_args()
    _, west = PRODUCTS[args.sector]
    polar = west is None
    if args.ppd == 304 and not polar and args.registration is None:
        parser.error('equatorial 304 ppd requires --registration from check-wac-emp-sector-registration.py')

    tools = Path(__file__).parent
    prep = runpy.run_path(str(tools / 'prepare-wac-emp-polar.py'))
    inputs = [load_band(prep, args.archive, args.sector, wavelength, 152) for wavelength in (643, 566, 415)]
    bands, sources = zip(*inputs)
    fine, registration = None, None
    if args.ppd == 304:
        fine, detail_source = load_band(prep, args.archive, args.sector, 643, 304)
        sources = (*sources, detail_source)
        if polar:
            register = runpy.run_path(str(tools / 'prepare-copernicus-photo-pilot.py'))['registration']
            registration = polar_shifts(prep, register, args.sector, bands[0], fine)
        else:
            registration = equatorial_shift(args.registration, args.sector)
    grid, shape = geometry(args.sector, args.ppd)
    height, width = shape
    key = f'wac-emp-{args.sector.lower()}-{args.ppd}'
    manifest = {'format': 'unphased-wac-sector-v1', 'key': key, 'width': width, 'height': height,
                'tileSize': TILE, 'geometry': grid, 'colourMatch': {'gains': [1, 1, 1]},
                'sources': sources, 'registration': registration}
    if polar:
        manifest.update(coverageLatitudeDegrees=60, blendFromDegrees=60, blendToDegrees=61)
    if fine is not None:
        manifest['brightnessDetail'] = 'registered red high-pass with a five-pixel binomial filter'
    args.out.mkdir(parents=True, exist_ok=True)
    output = args.out / (key + '.tiles')
    staging = output.with_suffix(f'.{uuid4().hex}.part')
    render = partial(make_tile, shape=shape, grid=grid, bands=bands, fine=fine,
                     registration=registration, polar=polar, encode=prep['encode'])
    try:
        with zipfile.ZipFile(staging, 'x', allowZip64=False) as archive, ThreadPoolExecutor(4) as executor:
            for top in range(0, height, TILE):
                for name, png in executor.map(render, ((top, left) for left in range(0, width, TILE))):
                    archive.writestr(name, png)
            archive.writestr('manifest.json', json.dumps(manifest, indent=2))
        staging.replace(output)
    finally:
        staging.unlink(missing_ok=True)
    print(f'{output} ({output.stat().st_size:,} bytes)')
    print(json.dumps(registration))


if __name__ == '__main__':
    main()
