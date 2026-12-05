// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

(() => {
  const element = id => document.getElementById(id);
  const canvas = element('globe'), context = canvas.getContext('2d');
  const status = element('archive-summary'), notice = element('notice'), refresh = element('refresh');
  const folder = element('archive-path'), includeCache = element('include-cache');
  const form = element('archive-location'), layerList = element('layers');
  const lonInput = element('longitude'), latInput = element('latitude');
  const lonValue = element('longitude-value'), latValue = element('latitude-value');
  const chooser = element('product-chooser'), productSelect = element('product');
  const tileName = element('tile-name'), tileBounds = element('tile-bounds');
  const fileList = element('tile-files'), preview = element('tile-preview'), previewLabel = element('preview-label');
  const degrees = 180 / Math.PI;
  const clamp = (value, min, max) => Math.min(max, Math.max(min, value));
  const wrap = lon => ((lon + 180) % 360 + 360) % 360 - 180;
  const wrapColumn = column => ((column % 120) + 120) % 120;
  const cellIndex = (lat, lon) => clamp(Math.floor((90 - lat) / 3), 0, 59) * 120 + wrapColumn(Math.floor((lon + 180) / 3));
  const channelScale = [.94, .99, 1.05];
  const selectedColor = [250, 199, 110];
  const fileMode = location.protocol === 'file:';
  let layers = [], products = new Map(), enabled = new Set(), indexed = [];
  let picked, selected, firstScan = true, archivePath, downloadScanPending = false;
  let longitude = 0, latitude = 0, sine = 0, cosine = 1;
  let texture, surface, geometry, animation, drag;

  function coordinate(n, negative, positive) {
    n = Math.round(n * 100) / 100;
    return n === 0 || Math.abs(n) === 180 ? `${Math.abs(n)}°` : `${Math.abs(n)}° ${n < 0 ? negative : positive}`;
  }

  function rescale(side) {
    canvas.width = canvas.height = side;
    surface = context.createImageData(side, side);
    geometry = new Float32Array(surface.data.length);
    const centre = side / 2, radius = centre - 2;
    for (let row = 0; row < side; row++) {
      const y = (centre - row - .5) / radius;
      for (let col = 0; col < side; col++) {
        const x = (col + .5 - centre) / radius;
        const distance = Math.hypot(x, y);
        if (distance > 1 + .5 / radius) continue;
        const i = (row * side + col) * 4;
        geometry[i] = x;
        geometry[i + 1] = y;
        geometry[i + 2] = Math.sqrt(Math.max(0, 1 - distance * distance));
        geometry[i + 3] = clamp((1 - distance) * radius + .5, 0, 1);
      }
    }
  }

  function project(x, y, depth, point) {
    point.lat = Math.asin(clamp(y * cosine + depth * sine, -1, 1)) * degrees;
    point.lon = wrap(longitude + Math.atan2(x, depth * cosine - y * sine) * degrees);
  }

  function indexCoverage() {
    indexed = new Array(60 * 120);
    for (const layer of layers) {
      if (!enabled.has(layer.id)) continue;
      for (const product of layer.products) {
        const [west, south, east, north] = product.bounds;
        const firstColumn = Math.floor((west + 180) / 3), endColumn = Math.ceil((east + 180) / 3);
        const firstRow = Math.max(0, Math.floor((90 - north) / 3)), endRow = Math.min(60, Math.ceil((90 - south) / 3));
        for (let row = firstRow; row < endRow; row++) {
          for (let col = firstColumn; col < endColumn; col++) {
            const cell = row * 120 + wrapColumn(col);
            const entries = indexed[cell] ?? (indexed[cell] = []);
            if (entries.at(-1) !== product) entries.push(product);
          }
        }
      }
    }
    inspect(picked, selected?.id);
    requestDraw();
  }

  function longitudeOffset(lon, west) {
    const offset = lon - west;
    return offset < 0 ? offset + 360 : offset >= 360 ? offset - 360 : offset;
  }

  function contains(product, lat, lon) {
    const [west, south, east, north] = product.bounds;
    return lat <= north && (lat > south || south === -90) && longitudeOffset(lon, west) < east - west;
  }

  function requestDraw() {
    if (!animation) animation = requestAnimationFrame(draw);
  }

  function draw() {
    animation = undefined;
    const side = Math.max(100, Math.min(775, Math.round(canvas.clientWidth * Math.min(devicePixelRatio, 1.6))));
    if (!surface || side !== surface.width) rescale(side);
    const point = {}, pixels = surface.data;
    for (let i = 0; i < pixels.length; i += 4) {
      const opacity = geometry[i + 3];
      if (!opacity) continue;
      const x = geometry[i], y = geometry[i + 1], depth = geometry[i + 2];
      project(x, y, depth, point);
      const { lat, lon } = point;
      let terrain = .5;
      if (texture) {
        const xx = Math.floor((lon + 180) * texture.width / 360) % texture.width;
        const yy = clamp(Math.floor((90 - lat) * texture.height / 180), 0, texture.height - 1);
        terrain = texture.data[(yy * texture.width + xx) * 4] / 255;
      }
      const matches = indexed[cellIndex(lat, lon)];
      let red = 0, green = 0, blue = 0, weight = 0, edge = 0, highlight = false;
      if (matches) for (const product of matches) {
        if (!contains(product, lat, lon)) continue;
        const [west, south, east, north] = product.bounds;
        const active = selected === product && !product.global;
        highlight ||= active;
        const color = active ? selectedColor : product.color;
        const alpha = active ? .8 : product.alpha;
        red += color[0] * alpha;
        green += color[1] * alpha;
        blue += color[2] * alpha;
        weight += alpha;
        if (!product.global) {
          const dx = longitudeOffset(lon, west);
          const span = east - west;
          const vertical = span < 360 ? Math.min(dx, span - dx) : Infinity;
          const gap = Math.min(vertical, north - lat, lat - south);
          edge = Math.max(edge, clamp(1 - gap / (product.native ? .2 : .36), 0, 1));
        }
      }
      const light = (.66 + .34 * Math.sqrt(depth)) * (.96 - .05 * x + .05 * y);
      const gray = light * (46 + 124 * terrain);
      const tint = Math.min(highlight ? .8 : .66, weight);
      const scale = weight ? light * (.74 + .26 * terrain) * tint / weight : 0;
      const tileInk = 1 - .40 * edge;
      const reference = Math.min(Math.abs(lon - Math.round(lon / 30) * 30), Math.abs(lat - Math.round(lat / 30) * 30));
      const grid = .22 * clamp(1 - reference / .24, 0, 1);
      const neutral = 195 * grid, base = gray * (1 - tint), ink = tileInk * (1 - grid);
      pixels[i] = (base * channelScale[0] + red * scale) * ink + neutral;
      pixels[i + 1] = (base * channelScale[1] + green * scale) * ink + neutral;
      pixels[i + 2] = (base * channelScale[2] + blue * scale) * ink + neutral;
      pixels[i + 3] = 255 * opacity;
    }
    context.putImageData(surface, 0, 0);
  }

  function setView(lon, lat) {
    longitude = lon === 180 ? 180 : wrap(lon);
    latitude = clamp(lat, -90, 90);
    sine = Math.sin(latitude / degrees);
    cosine = Math.cos(latitude / degrees);
    lonInput.value = String(Math.round(longitude));
    latInput.value = String(Math.round(latitude));
    lonValue.value = coordinate(Number(lonInput.value), 'W', 'E');
    latValue.value = coordinate(Number(latInput.value), 'S', 'N');
    lonInput.setAttribute('aria-valuetext', lonValue.value);
    latInput.setAttribute('aria-valuetext', latValue.value);
    requestDraw();
  }

  function formatBounds([west, south, east, north]) {
    const lat = n => coordinate(n, 'S', 'N'), lon = n => coordinate(wrap(n), 'W', 'E');
    if (north === 90 && south === -90 && east - west === 360) return 'Global coverage';
    return `${lat(south)} to ${lat(north)} · ${east - west === 360 ? 'all longitudes' : `${lon(west)} to ${lon(east)}`}`;
  }

  function formatBytes(n) {
    if (n >= 1000000000) return `${(n / 1000000000).toFixed(2)} GB`;
    if (n >= 1000000) return `${(n / 1000000).toFixed(1)} MB`;
    return `${Math.max(1, Math.round(n / 1000)).toLocaleString()} KB`;
  }

  function displayProduct(product) {
    selected = product;
    tileName.textContent = product?.name ?? (picked ? 'No enabled coverage at this location.' : 'Select a coloured region.');
    tileBounds.textContent = product ? formatBounds(product.bounds) : '';
    if (product) productSelect.value = product.id;
    fileList.replaceChildren(...(product?.files ?? []).map(file => {
      const item = document.createElement('li'), location = document.createElement('small');
      item.textContent = file.name;
      item.title = file.path;
      location.textContent = `${file.location} · ${file.cache ? 'Prepared' : 'Original'} · ${formatBytes(file.bytes)}`;
      item.append(location);
      return item;
    }));
    if (preview.getAttribute('src') !== (product?.preview ?? null)) {
      preview.hidden = previewLabel.hidden = true;
      if (product?.preview) preview.src = product.preview;
      else preview.removeAttribute('src');
    }
    requestDraw();
  }

  function inspect(point, preferredId) {
    picked = point;
    const atCell = point ? indexed[cellIndex(point.lat, point.lon)] ?? [] : [];
    const matches = atCell.filter(product => contains(product, point.lat, point.lon));
    productSelect.replaceChildren(...matches.map(product => new Option(`${product.layerName} · ${product.name}`, product.id)));
    chooser.hidden = matches.length < 2;
    displayProduct(matches.find(product => product.id === preferredId) ?? matches[0]);
  }

  function showLayers(available) {
    layers = available;
    products = new Map();
    layerList.replaceChildren();
    for (const layer of layers) {
      const color = [1, 3, 5].map(i => Number.parseInt(layer.color.slice(i, i + 2), 16));
      for (const item of layer.products) {
        const [west, south, east, north] = item.bounds;
        const global = east - west === 360 && north - south === 180;
        const native = layer.id.startsWith('kaguya-') && east - west === 3;
        Object.assign(item, { layerName: layer.name, color, global, native,
          alpha: global ? .17 : native ? .56 : east - west <= 12 ? .62 : .34 });
        products.set(item.id, item);
      }
      const label = document.createElement('label'), checked = document.createElement('input');
      const swatch = document.createElement('span'), name = document.createElement('span'), count = document.createElement('span');
      label.className = 'layer';
      checked.type = 'checkbox';
      checked.checked = enabled.has(layer.id);
      checked.value = layer.id;
      checked.addEventListener('change', () => {
        if (checked.checked) enabled.add(layer.id);
        else enabled.delete(layer.id);
        indexCoverage();
      });
      swatch.className = 'swatch';
      swatch.style.background = layer.color;
      swatch.setAttribute('aria-hidden', 'true');
      name.className = 'layer-name';
      name.textContent = layer.name;
      count.className = 'count';
      count.textContent = layer.products.length.toLocaleString();
      label.append(checked, swatch, name, count);
      layerList.append(label);
    }
    if (!layers.length) {
      const empty = document.createElement('p');
      empty.className = 'secondary';
      empty.textContent = 'No completed Atlas products in this folder.';
      layerList.append(empty);
    }
    indexCoverage();
  }

  async function rescan(change) {
    refresh.disabled = element('apply').disabled = true;
    notice.hidden = true;
    try {
      const options = { cache: 'no-store' };
      if (change) Object.assign(options, { method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ archivePath: folder.value, includeCache: includeCache.checked }) });
      const response = await fetch('/api/archive', options);
      const result = await response.json();
      if (!response.ok) throw new Error(result.error);
      if (firstScan && result.layers.length) {
        enabled.add(result.layers.find(layer => layer.id === 'kaguya-source')?.id ?? result.layers[0].id);
        firstScan = false;
      }
      showLayers(result.layers);
      archivePath = folder.value = result.archivePath;
      includeCache.checked = result.includeCache;
      element('cache-option').hidden = !result.cachePath;
      const timestamp = new Date(result.scannedAt).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });
      const totals = result.layers.reduce((n, layer) => n + layer.products.length, 0);
      status.textContent = `${result.layers.length} map sets · ${totals.toLocaleString()} regions · scanned ${timestamp}`;
      const locations = element('locations');
      const extras = [...result.supplementalPaths];
      if (result.includeCache && result.cachePath) extras.push(result.cachePath);
      locations.textContent = extras.length ? `Also reading ${extras.join(' · ')}` : '';
      locations.hidden = !extras.length;
      if (!result.archiveExists) {
        notice.textContent = 'The archive folder is unavailable. Enter its current location above.';
        notice.hidden = false;
      }
      if (change) window.dispatchEvent(new Event('lunar-archive:location'));
    } catch (error) {
      notice.textContent = error.message || 'Could not refresh the local archive.';
      notice.hidden = false;
    } finally {
      refresh.disabled = element('apply').disabled = false;
      syncDownloadedCoverage();
    }
  }

  function syncDownloadedCoverage() {
    if (!downloadScanPending || refresh.disabled || folder.value !== archivePath || document.activeElement === folder) return;
    downloadScanPending = false;
    rescan(false);
  }

  for (const control of [lonInput, latInput]) {
    control.addEventListener('input', () => setView(Number(lonInput.value), Number(latInput.value)));
  }
  refresh.addEventListener('click', () => rescan(false));
  window.addEventListener('lunar-archive:download', () => {
    downloadScanPending = true;
    syncDownloadedCoverage();
  });
  folder.addEventListener('blur', syncDownloadedCoverage);
  form.addEventListener('submit', event => { event.preventDefault(); rescan(true); });
  element('inspect').addEventListener('click', () => inspect({ lat: latitude, lon: longitude }));
  productSelect.addEventListener('change', () => displayProduct(products.get(productSelect.value)));
  preview.addEventListener('load', () => { preview.hidden = previewLabel.hidden = false; });
  preview.addEventListener('error', () => { preview.hidden = previewLabel.hidden = true; });

  canvas.addEventListener('pointerdown', event => {
    if (event.button !== 0 || drag) return;
    canvas.setPointerCapture(event.pointerId);
    drag = { id: event.pointerId, x: event.clientX, y: event.clientY, longitude, latitude, moved: false };
  });
  canvas.addEventListener('pointermove', event => {
    if (drag?.id !== event.pointerId) return;
    const dx = event.clientX - drag.x, dy = event.clientY - drag.y;
    if (Math.hypot(dx, dy) > 4) drag.moved = true;
    if (!drag.moved) return;
    const scale = 165 / canvas.clientWidth;
    setView(drag.longitude - dx * scale, drag.latitude + dy * scale);
  });
  canvas.addEventListener('pointerup', event => {
    if (drag?.id !== event.pointerId) return;
    const moved = drag.moved;
    drag = undefined;
    if (moved || fileMode) return;
    const bounds = canvas.getBoundingClientRect();
    const radius = bounds.width * (.5 - 2 / canvas.width);
    const x = (event.clientX - bounds.left - bounds.width / 2) / radius;
    const y = (bounds.top + bounds.height / 2 - event.clientY) / radius;
    const squared = x * x + y * y;
    if (squared > 1) return;
    const point = {};
    project(x, y, Math.sqrt(1 - squared), point);
    inspect(point);
  });
  canvas.addEventListener('lostpointercapture', () => { drag = undefined; });
  new ResizeObserver(requestDraw).observe(canvas);

  const moon = new Image();
  moon.addEventListener('load', () => {
    const input = document.createElement('canvas');
    input.width = moon.naturalWidth;
    input.height = moon.naturalHeight;
    const drawing = input.getContext('2d', { willReadFrequently: true });
    drawing.drawImage(moon, 0, 0);
    texture = drawing.getImageData(0, 0, input.width, input.height);
    requestDraw();
  });
  moon.src = lunarArchiveBasemap;
  setView(0, 0);
  if (fileMode) {
    status.textContent = 'Photographic globe';
    refresh.hidden = form.hidden = element('inventory-panel').hidden = true;
    element('file-view').hidden = false;
    canvas.closest('figure').querySelector('figcaption').textContent = 'Drag to rotate.';
  } else {
    rescan(false);
  }
})();
