// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

const lunarArchiveStorage = {
  get(key) {
    try {
      const value = localStorage.getItem(key);
      return value === null ? undefined : JSON.parse(value);
    } catch {
      return undefined;
    }
  },
  set(key, value) {
    try {
      localStorage.setItem(key, JSON.stringify(value));
    } catch {
      // The viewer also runs with browser storage disabled.
    }
  }
};

function formatLunarCoordinate(value, negative, positive) {
  const n = Math.round(value * 100) / 100;
  return n === 0 || Math.abs(n) === 180 ? `${Math.abs(n)}°` : `${Math.abs(n)}° ${n < 0 ? negative : positive}`;
}

function formatLunarBounds([west, south, east, north]) {
  const lat = n => formatLunarCoordinate(n, 'S', 'N');
  const lon = n => formatLunarCoordinate(((n + 180) % 360 + 360) % 360 - 180, 'W', 'E');
  if (north === 90 && south === -90 && east - west === 360) return 'Global coverage';
  return `${lat(south)} to ${lat(north)} · ${east - west === 360 ? 'all longitudes' : `${lon(west)} to ${lon(east)}`}`;
}

(() => {
  const element = id => document.getElementById(id);
  const canvas = element('globe'), context = canvas.getContext('2d');
  const status = element('archive-summary'), notice = element('notice'), refresh = element('refresh');
  const folder = element('archive-path'), includeCache = element('include-cache');
  const form = element('archive-location'), layerList = element('layers');
  const availabilityKey = element('availability-key');
  const regionPreview = element('region-preview'), unavailableKey = element('unavailable-key');
  const transferKey = element('transfer-key'), queueFocusKey = element('queue-focus-key');
  const globeHint = element('globe-hint');
  const lonInput = element('longitude'), latInput = element('latitude');
  const lonValue = element('longitude-value'), latValue = element('latitude-value');
  const zoomInput = element('globe-zoom'), zoomValue = element('zoom-value');
  const pickButton = element('pick-mode'), picker = element('picker'), catalogSelect = element('catalog-layer');
  const bandPicker = element('band-picker'), bandOption = element('band-picker-option');
  const bandCoverage = element('band-coverage'), bandCoverageOption = element('band-coverage-option');
  const copernicusView = element('copernicus-view');
  const disk = canvas.closest('.disk'), inspectButton = element('inspect'), globeSelection = element('globe-selection');
  const pickerHint = element('picker-hint'), selectionLink = element('selection-link'), queueTile = element('queue-tile');
  const chooser = element('product-chooser'), productSelect = element('product');
  const tileDetails = element('tile-details'), tileName = element('tile-name'), tileBounds = element('tile-bounds');
  const tileStatus = element('tile-status');
  const degrees = 180 / Math.PI;
  const clamp = (value, min, max) => Math.min(max, Math.max(min, value));
  const wrap = lon => ((lon + 180) % 360 + 360) % 360 - 180;
  const wrapColumn = column => ((column % 120) + 120) % 120;
  const cellIndex = (lat, lon) => clamp(Math.floor((90 - lat) / 3), 0, 59) * 120 + wrapColumn(Math.floor((lon + 180) / 3));
  const channelScale = [.94, .99, 1.05];
  const selectedColor = [250, 199, 110];
  const transferColor = [125, 255, 227];
  const queueFocusColor = [230, 185, 255];
  const queuedColor = [255, 220, 150];
  const unavailableColor = [174, 184, 194];
  const kaguyaLayer = 'kaguya-source';
  const copernicusLayer = 'copernicus-preview';
  const outlineColor = [126, 202, 244];
  const fileMode = location.protocol === 'file:';
  const viewKey = 'atlas-globe-view';
  const labelStyle = getComputedStyle(canvas);
  const numberInk = labelStyle.getPropertyValue('--queue-number-ink').trim();
  const numberFont = labelStyle.getPropertyValue('--queue-number-font').trim();
  let layers = [], archiveLayers = [], products = new Map(), archiveProducts = new Map(), enabled = new Set(), indexed = [];
  let sourceProducts = new Map(), queueFocus;
  let polarBands = new Map(), selectedBand;
  let copernicusKeys = new Set();
  let catalog, catalogRequest, picking = false, selectionState, queued, selectionEditable = false, queueCoverage, queueOrder;
  let picked, selected, firstScan = true, archivePath, downloadScanPending = false;
  let pickerError = '';
  let longitude = 0, latitude = 0, sine = 0, cosine = 1, zoom = 1;
  let viewRestored = false, viewSaveTimer;
  let texture, surface, geometry, animation, drag, rasterRadius, rasterZoom;
  const paintStrokes = new Set();
  const paintOverrides = new Map();

  function rescale(side) {
    canvas.width = canvas.height = side;
    surface = context.createImageData(side, side);
    geometry = new Float32Array(surface.data.length);
    const centre = side / 2, radius = (centre - 2) * zoom;
    rasterRadius = radius;
    rasterZoom = zoom;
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

  function bandMode() {
    return picking && !bandOption.hidden && bandPicker.checked;
  }

  function bandLongitudes() {
    return bandCoverage.value === 'earth-facing' ? selectionState?.polarBandEarthFacing : undefined;
  }

  function polarBandAt(lat) {
    const edge = selectionState?.polarBandMinLatitude ?? 60;
    if (lat >= edge) return Math.min(87, Math.floor(lat / 3) * 3);
    if (lat <= -edge) return Math.min(-edge - 3, Math.floor(lat / 3) * 3);
  }

  function indexCoverage() {
    indexed = new Array(60 * 120);
    products = new Map();
    polarBands = new Map();
    bandOption.hidden = !picking || catalogSelect.value !== kaguyaLayer || !selectionState?.polarBands;
    const bandEdge = selectionState?.polarBandMinLatitude ?? 60;
    element('band-picker-label').textContent = `Select polar latitude bands (${bandEdge}°–90°)`;
    bandCoverageOption.hidden = !bandMode() || !selectionState?.polarBandEarthFacing;
    inspectButton.textContent = bandMode() ? 'Inspect centre band' : 'Inspect centre';
    const activeLayers = layers.filter(layer => picking ? layer.id === catalogSelect.value : enabled.has(layer.id));
    availabilityKey.hidden = !activeLayers.some(layer => layer.downloadable);
    element('region-preview-control').hidden = availabilityKey.hidden;
    const coverage = queueCoverage?.archivePath === archivePath ? queueCoverage : undefined;
    const marked = new Set([...(coverage?.transfers ?? []), queueFocus]);
    for (const layer of activeLayers) {
      for (const product of layer.products) indexProduct(product, bandEdge, false);
    }
    for (const id of marked) {
      const product = sourceProducts.get(id);
      if (product && !products.has(product.identity)) indexProduct(product, bandEdge, true);
    }
    updateQueueOverlay();
    inspect(picked, selected?.identity, Boolean(queueFocus && selected?.id === queueFocus));
  }

  function indexProduct(product, bandEdge, highlightOnly) {
    product.highlightOnly = highlightOnly;
    products.set(product.identity, product);
    const [west, south, east, north] = product.bounds;
    if (!bandOption.hidden && !product.highlightOnly && product.downloadable && (south >= bandEdge || north <= -bandEdge)) {
      if (!polarBands.has(south)) polarBands.set(south, []);
      polarBands.get(south).push(product);
    }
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

  function updateQueueOverlay() {
    const coverage = queueCoverage?.archivePath === archivePath ? queueCoverage : undefined;
    const selection = selectionState?.archivePath === archivePath ? selectionState : undefined;
    queued = selection?.keys ?? new Set();
    selectionEditable = selection?.editable ?? false;
    selectionLink.textContent = `Custom downloads · ${queued.size.toLocaleString()}`;
    disk.classList.toggle('painting', picking && selectionEditable);
    const pickHint = bandMode() ? 'Click a band to select its missing tiles. Drag to select several bands.' :
      'Click a tile to add or remove it. Drag across tiles to add them.';
    pickerHint.textContent = pickerError || (selectionEditable ? pickHint :
      selection ? 'Stop custom downloads before changing the selection.' : 'Waiting for the download controls…');
    globeHint.textContent = picking && selectionEditable ? 'Drag to add. Alt+drag erases. Shift+drag rotates.' :
      'Drag to rotate. Select a tile to see its details.';
    const [west, east] = selectionState?.polarBandEarthFacing ?? [-90, 90];
    const copernicusUnavailable = coverage?.unavailable.get(copernicusLayer);
    const copernicusQueued = coverage?.groups.has(copernicusLayer);
    let hasUnavailable = false;
    for (const tile of products.values()) {
      if (!tile.downloadable) continue;
      const sourceLayer = tile.sourceLayer ?? tile.layerId;
      const sourceBlocked = coverage?.unavailable.get(sourceLayer)?.has(tile.id) ?? false;
      const customBlocked = coverage?.unavailable.get('custom')?.has(tile.id) ?? false;
      const polarIncluded = coverage?.polarSide !== 'earth-facing' || tile.region !== 'polar'
        || (west <= tile.bounds[0] && tile.bounds[2] <= east);
      const regionEnabled = coverage?.regions.has(tile.region) && polarIncluded;
      const regionQueued = coverage?.groups.has(sourceLayer);
      const transferring = coverage?.transfers.has(tile.id);
      const marked = sourceProducts.get(tile.id) === tile;
      tile.transferring = transferring && marked;
      tile.queueFocused = queueFocus === tile.id && marked;
      const eligible = !sourceBlocked && regionEnabled && sourceLayer !== copernicusLayer;
      const copernicusPending = copernicusQueued && copernicusKeys.has(tile.id) && !copernicusUnavailable?.has(tile.id);
      tile.regional = tile.outlined && Boolean(transferring || copernicusPending || eligible && (regionQueued || regionPreview.checked));
      tile.queueLabel = copernicusPending ? 'Queued for Copernicus Preview' :
        regionQueued ? 'Queued by region priority' : 'Matches previewed regions';
      tile.customUsable = tile.outlined && !customBlocked;
      const custom = (paintOverrides.get(tile.id) ?? queued.has(tile.id)) && !customBlocked;
      const pending = tile.outlined && (custom || tile.regional);
      tile.unavailable = tile.outlined && !pending &&
        (sourceBlocked || customBlocked || (tile.layerId === copernicusLayer && copernicusUnavailable?.has(tile.id)));
      hasUnavailable ||= tile.unavailable && !tile.highlightOnly;
      tile.shaded = pending && !tile.highlightOnly;
      tile.fillColor = tile.shaded ? queuedColor : tile.color;
      tile.alpha = tile.highlightOnly ? 0 : tile.shaded ? .67 : tile.outlined ? 0 : .34;
    }
    unavailableKey.hidden = !hasUnavailable;
    transferKey.hidden = !coverage?.transfers.size;
    showHighlightKey();
    showQueueStatus();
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
    const side = Math.max(100, Math.min(1440, Math.round(canvas.clientWidth * Math.min(devicePixelRatio, 1.5))));
    if (!surface || side !== surface.width || rasterZoom !== zoom) rescale(side);
    const point = {}, pixels = surface.data, tones = [0, 0, 0];
    const showBands = bandMode();
    const longitudes = showBands ? bandLongitudes() : undefined;
    for (let i = 0; i < pixels.length; i += 4) {
      const opacity = geometry[i + 3];
      if (!opacity) continue;
      const x = geometry[i], y = geometry[i + 1], depth = geometry[i + 2];
      project(x, y, depth, point);
      const { lat, lon } = point;
      const band = showBands ? polarBandAt(lat) : undefined;
      let terrain = .5;
      if (texture) {
        const xx = Math.floor((lon + 180) * texture.width / 360) % texture.width;
        const yy = clamp(Math.floor((90 - lat) * texture.height / 180), 0, texture.height - 1);
        terrain = texture.data[(yy * texture.width + xx) * 4] / 255;
      }
      const matches = indexed[cellIndex(lat, lon)];
      let red = 0, green = 0, blue = 0, weight = 0, edge = 0, outline = 0, unavailable = 0, gold = 0;
      let transferInk = 0, focusInk = 0;
      if (matches) for (const product of matches) {
        if (!contains(product, lat, lon)) continue;
        const [west, south, east, north] = product.bounds;
        const focused = product.queueFocused || selected === product;
        const marked = product.transferring || focused;
        const color = product.fillColor ?? product.color;
        const alpha = product.alpha;
        red += color[0] * alpha;
        green += color[1] * alpha;
        blue += color[2] * alpha;
        weight += alpha;
        if (!marked && (band !== undefined || product.highlightOnly || product.global && !product.outlined)) continue;
        let distance;
        if (product.global) {
          distance = (1 - Math.hypot(x, y)) * rasterRadius / 2;
        } else {
          const dx = longitudeOffset(lon, west);
          const span = east - west;
          const pixel = degrees / (rasterRadius * Math.max(.25, depth));
          const vertical = span < 360 ? Math.min(dx, span - dx) /
            Math.min(span * .4, pixel / Math.max(.01, Math.cos(lat / degrees))) : Infinity;
          const horizontal = Math.min(north < 90 ? north - lat : Infinity, south > -90 ? lat - south : Infinity) /
            Math.min((north - south) * .4, pixel);
          distance = Math.min(vertical, horizontal);
        }
        if (product.transferring) {
          transferInk = Math.max(transferInk, clamp(1.7 - distance / (focused ? 1.05 : 1.7), 0, 1));
        }
        if (focused) {
          focusInk = Math.max(focusInk, clamp(1.7 - distance / (product.transferring ? 3.7 : 1.7), 0, 1));
        }
        if (marked || product.highlightOnly || band !== undefined) continue;
        const boundary = clamp(1 - distance, 0, 1);
        if (product.unavailable) unavailable = Math.max(unavailable, boundary);
        else if (product.outlined && !product.shaded) outline = Math.max(outline, boundary);
        else if (!product.global || product.shaded) edge = Math.max(edge, boundary);
      }
      if (band !== undefined && (!longitudes || (longitudes[0] <= lon && lon < longitudes[1]))) {
        let distance = Math.min(band > -90 ? lat - band : Infinity, band < 87 ? band + 3 - lat : Infinity);
        if (longitudes) {
          const toMeridian = Math.min(lon - longitudes[0], longitudes[1] - lon) * Math.cos(lat / degrees);
          distance = Math.min(distance, toMeridian);
        }
        const pixel = degrees / (rasterRadius * Math.max(.25, depth));
        const line = clamp(1 - distance / pixel, 0, 1);
        if (band === selectedBand) gold = line;
        else outline = line;
      }
      const light = (.66 + .34 * Math.sqrt(depth)) * (.96 - .05 * x + .05 * y);
      const gray = light * (46 + 124 * terrain);
      const tint = Math.min(.80, weight);
      const scale = weight ? light * (.74 + .26 * terrain) * tint / weight : 0;
      const tileInk = 1 - .40 * edge;
      const reference = Math.min(Math.abs(lon - Math.round(lon / 30) * 30), Math.abs(lat - Math.round(lat / 30) * 30));
      const grid = .22 * clamp(1 - reference / .24, 0, 1);
      const neutral = 195 * grid, base = gray * (1 - tint), ink = tileInk * (1 - grid);
      const selectedLine = .9 * gold, availableLine = .72 * outline * (1 - selectedLine);
      const unavailableLine = .55 * unavailable * (1 - selectedLine - availableLine);
      const scene = 1 - selectedLine - availableLine - unavailableLine;
      const focusLine = focusInk * (1 - transferInk);
      const unmarked = 1 - transferInk - focusLine;
      tones[0] = red;
      tones[1] = green;
      tones[2] = blue;
      for (let channel = 0; channel < 3; channel++) {
        const covered = ((base * channelScale[channel] + tones[channel] * scale) * ink + neutral) * scene +
          outlineColor[channel] * availableLine + selectedColor[channel] * selectedLine + unavailableColor[channel] * unavailableLine;
        pixels[i + channel] = covered * unmarked + transferColor[channel] * transferInk + queueFocusColor[channel] * focusLine;
      }
      pixels[i + 3] = 255 * opacity;
    }
    context.putImageData(surface, 0, 0);
    drawQueueNumbers();
  }

  function drawQueueNumbers() {
    if (queueOrder?.archivePath !== archivePath || !queueOrder?.positions.size || !canvas.clientWidth) return;
    const side = canvas.width, centre = side / 2, scale = side / canvas.clientWidth;
    const transfers = queueCoverage?.archivePath === archivePath ? queueCoverage.transfers : undefined;
    context.fillStyle = numberInk;
    context.textAlign = 'center';
    context.textBaseline = 'middle';
    for (const tile of products.values()) {
      const number = queueOrder.positions.get(tile.id);
      if (!number || !tile.shaded || transfers?.has(tile.id)) continue;
      const original = sourceProducts.get(tile.id);
      if (original !== tile && original?.shaded && products.has(original.identity)) continue;
      const [west, south, east, north] = tile.bounds;
      const allLongitudes = east - west === 360;
      const lon = allLongitudes ? longitude : (west + east) / 2;
      const lat = tile.global ? latitude : allLongitudes ? (north === 90 ? 90 : -90) : (south + north) / 2;
      const phi = lat / degrees, offset = (lon - longitude) / degrees;
      const sinLat = Math.sin(phi), cosLat = Math.cos(phi), cosLon = Math.cos(offset);
      const depth = sinLat * sine + cosLat * cosLon * cosine;
      if (depth <= 0) continue;
      const x = centre + rasterRadius * cosLat * Math.sin(offset);
      const y = centre - rasterRadius * (sinLat * cosine - cosLat * cosLon * sine);
      const pixelsPerDegree = rasterRadius * depth / degrees;
      const width = (allLongitudes ? 2 * (north - south) : (east - west) * cosLat) * pixelsPerDegree;
      const height = (north - south) * pixelsPerDegree;
      const size = Math.floor(Math.min(14 * scale, height * .8, width / (number.length * .7 + .25)));
      const halfWidth = number.length * size * .35;
      if (size < 8 * scale || x < halfWidth || x > side - halfWidth || y < size / 2 || y > side - size / 2) continue;
      context.font = `600 ${size}px ${numberFont}`;
      context.fillText(number, x, y);
    }
  }

  function setView(lon, lat) {
    longitude = lon === 180 ? 180 : wrap(lon);
    latitude = clamp(lat, -90, 90);
    sine = Math.sin(latitude / degrees);
    cosine = Math.cos(latitude / degrees);
    lonInput.value = String(longitude);
    latInput.value = String(latitude);
    lonValue.value = formatLunarCoordinate(Number(lonInput.value), 'W', 'E');
    latValue.value = formatLunarCoordinate(Number(latInput.value), 'S', 'N');
    lonInput.setAttribute('aria-valuetext', lonValue.value);
    latInput.setAttribute('aria-valuetext', latValue.value);
    viewChanged();
  }

  function setZoom(percent) {
    zoomInput.value = String(percent);
    zoom = Number(zoomInput.value) / 100;
    zoomValue.value = `${zoomInput.value}%`;
    zoomInput.setAttribute('aria-valuetext', zoomValue.value);
    viewChanged();
  }

  function viewChanged() {
    requestDraw();
    if (!viewRestored) return;
    clearTimeout(viewSaveTimer);
    viewSaveTimer = setTimeout(saveView, 200);
  }

  function saveView() {
    if (viewSaveTimer === undefined) return;
    clearTimeout(viewSaveTimer);
    viewSaveTimer = undefined;
    lunarArchiveStorage.set(viewKey, { longitude, latitude, zoomPercent: Number(zoomInput.value) });
  }

  function restoreView() {
    const saved = lunarArchiveStorage.get(viewKey);
    const lon = Number.isFinite(saved?.longitude) ? saved.longitude : 0;
    const lat = Number.isFinite(saved?.latitude) ? saved.latitude : 0;
    const percent = Number.isFinite(saved?.zoomPercent) ? saved.zoomPercent : 100;
    setView(lon, lat);
    setZoom(percent);
    viewRestored = true;
    window.addEventListener('pagehide', saveView);
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'hidden') saveView();
    });
  }

  function restorePanels() {
    for (const id of ['globe-view', 'coverage-panel', 'downloads']) {
      const panel = element(id), key = `atlas-panel-${id}`;
      const saved = lunarArchiveStorage.get(key);
      if (typeof saved === 'boolean') panel.open = saved;
      let open = panel.open;
      const savePanel = () => {
        if (panel.open === open) return;
        open = panel.open;
        lunarArchiveStorage.set(key, open);
      };
      panel.addEventListener('toggle', savePanel);
      window.addEventListener('pagehide', savePanel);
    }
  }

  function focusPole(lat) {
    if (bandMode()) {
      setView(bandLongitudes() ? 0 : longitude, Math.sign(lat) * 90);
      setZoom(selectionState?.polarBandMinLatitude ? 150 : 175);
      selectOnGlobe(undefined);
    } else {
      setView(longitude, lat);
      setZoom(Math.max(2400, Number(zoomInput.value)));
    }
  }

  function focusCopernicus() {
    const layer = catalog?.find(source => source.id === copernicusLayer);
    if (!layer) return;
    const [west, south, east, north] = layer.products[0].bounds;
    const lat = (south + north) / 2, lon = (west + east) / 2;
    enabled.add(copernicusLayer);
    if (picking) catalogSelect.value = copernicusLayer;
    setView(lon, lat);
    setZoom(1300);
    showLayers(archiveLayers);
    selectOnGlobe({ lat, lon });
  }

  function focusQueueTile({ archivePath: path, id }) {
    const tile = sourceProducts.get(id);
    if (path !== archivePath || !tile) return;
    element('globe-view').open = true;
    queueFocus = id;
    const [west, south, east, north] = tile.bounds;
    const span = east - west;
    let lon = longitude, lat = latitude;
    if (tile.global) {
      setZoom(100);
    } else {
      lat = span === 360 ? north === 90 ? 90 : -90 : (south + north) / 2;
      lon = span === 360 ? longitude : wrap((west + east) / 2);
      const height = north - south;
      const width = span === 360 ? height * 2 : Math.min(180, span) * Math.cos(lat / degrees);
      const measure = Math.max(1, canvas.clientWidth / 2);
      const maxZoom = clamp(100 * degrees * 1.65 / Math.max(width, height), 100, Number(zoomInput.max));
      const minZoom = Math.min(maxZoom, 1000 * degrees / (measure * Math.min(width, height)));
      setView(lon, lat);
      setZoom(clamp(Number(zoomInput.value), minZoom, maxZoom));
    }
    indexCoverage();
    inspect({ lat, lon }, tile.identity, true);
    const bounds = canvas.getBoundingClientRect();
    const centre = bounds.top + bounds.height / 2;
    if (centre < 0 || centre >= window.innerHeight) canvas.scrollIntoView({ block: 'center' });
  }

  function showHighlightKey() {
    queueFocusKey.hidden = !selected;
    element('globe-highlights').hidden = transferKey.hidden && queueFocusKey.hidden;
  }

  function displayProduct(product) {
    selected = product;
    if (selectedBand !== undefined) {
      const [west, east] = bandLongitudes() ?? [-180, 180];
      tileName.textContent = 'Kaguya latitude band';
      tileBounds.textContent = formatLunarBounds([west, selectedBand, east, selectedBand + 3]);
    } else {
      tileName.textContent = product?.name ?? '';
      tileBounds.textContent = product ? formatLunarBounds(product.bounds) : '';
    }
    if (product) productSelect.value = product.identity;
    window.dispatchEvent(new CustomEvent('lunar-archive:globe-selection', { detail: { archivePath, id: product?.id } }));
    showHighlightKey();
    showQueueStatus();
    requestDraw();
  }

  function bandSelection() {
    const tiles = polarBands.get(selectedBand);
    if (!tiles) return undefined;
    const [west, east] = bandLongitudes() ?? [-180, 180];
    let chosen = 0, downloaded = 0, ready = 0, selected = 0, total = 0;
    for (const tile of tiles) {
      if (tile.bounds[0] < west || tile.bounds[2] > east) continue;
      total++;
      if (!tile.outlined) downloaded++;
      if (queued.has(tile.id)) {
        selected++;
        if (tile.customUsable) chosen++;
      } else if (tile.customUsable) {
        ready++;
      }
    }
    return { chosen, downloaded, ready, selected, total };
  }

  function showQueueStatus() {
    const tile = selected;
    const band = bandMode() && !tile ? bandSelection() : undefined;
    const downloading = tile && queueCoverage?.archivePath === archivePath && queueCoverage?.transfers.has(tile.id);
    tileDetails.hidden = Boolean(downloading || (!tile && !band));
    globeSelection.hidden = tileDetails.hidden && chooser.hidden;
    if (band) {
      queueTile.hidden = tileStatus.hidden = false;
      tileStatus.textContent = `${band.chosen} of ${band.total} tiles chosen · ${band.downloaded} downloaded`;
      queueTile.textContent = band.ready ? `Add ${band.ready} tiles to custom downloads` :
        band.selected ? 'Remove band from custom downloads' : band.downloaded === band.total ? 'Band downloaded' : 'No available tiles';
      queueTile.disabled = !selectionEditable || (!band.ready && !band.selected);
      return;
    }
    queueTile.hidden = Boolean(downloading || !tile?.downloadable);
    tileStatus.hidden = tileDetails.hidden;
    if (tileDetails.hidden) return;
    const included = queued.has(tile.id);
    const availability = tile.unavailable ? 'Source reported unavailable' : tile.availability ?? 'In archive';
    tileStatus.textContent = [availability, tile.regional ? tile.queueLabel : '',
      included ? 'In custom downloads' : ''].filter(Boolean).join(' · ');
    queueTile.textContent = included ? 'Remove from custom downloads' :
      tile.customUsable ? 'Add to custom downloads' : tile.outlined ? 'Unavailable' : 'Downloaded';
    queueTile.disabled = !selectionEditable || (!included && !tile.customUsable);
  }

  function inspect(point, preferredId, inspectTile = false) {
    picked = point;
    if (bandMode() && !inspectTile) {
      const [west, east] = bandLongitudes() ?? [-180, 180];
      const south = point && west <= point.lon && point.lon < east ? polarBandAt(point.lat) : undefined;
      selectedBand = polarBands.has(south) ? south : undefined;
      chooser.hidden = true;
      displayProduct(undefined);
      return;
    }
    selectedBand = undefined;
    const atCell = point ? indexed[cellIndex(point.lat, point.lon)] ?? [] : [];
    const matches = atCell.filter(product => (!picking || inspectTile || !product.highlightOnly) && contains(product, point.lat, point.lon))
      .sort((a, b) => a.area - b.area);
    productSelect.replaceChildren(...matches.map(product => new Option(`${product.layerName} · ${product.name}`, product.identity)));
    chooser.hidden = matches.length < 2;
    displayProduct(matches.find(product => product.identity === preferredId) ?? matches[0]);
    return selected;
  }

  function selectOnGlobe(point) {
    if (queueFocus) {
      queueFocus = undefined;
      picked = point;
      selected = undefined;
      indexCoverage();
      return selected;
    }
    return inspect(point);
  }

  function decorate(item, layer) {
    const [west, south, east, north] = item.bounds;
    const global = east - west === 360 && north - south === 180;
    const native = layer.id.startsWith('kaguya-') && east - west === 3;
    const area = (east - west) * (Math.sin(north / degrees) - Math.sin(south / degrees));
    const color = [1, 3, 5].map(i => Number.parseInt(layer.color.slice(i, i + 2), 16) * (item.downloadable ? .78 : 1));
    return Object.assign(item, { identity: `${layer.id}/${item.id}`, layerId: layer.id, layerName: layer.name, color, global, area,
      alpha: global ? .17 : native ? .56 : east - west <= 12 ? .62 : .34 });
  }

  function catalogProducts(source) {
    return source.products.map(item => {
      const saved = archiveProducts.get(item.id);
      const count = new Set((saved?.files ?? []).filter(file => !file.cache).map(file => file.name.toLowerCase())).size;
      const outlined = !(saved?.downloaded ?? (count >= item.originals));
      const result = decorate({ ...item, downloadable: true, outlined }, source);
      result.availability = !outlined ? 'Downloaded' :
        count ? 'Some source files saved' : 'Available to download';
      return result;
    });
  }

  function loadCatalog() {
    if (!catalogRequest) {
      catalogRequest = (async () => {
        const response = await fetch('/api/download-catalog');
        if (!response.ok) throw new Error('The download catalog could not be loaded.');
        catalog = await response.json();
        catalogSelect.replaceChildren(...catalog.map(layer => new Option(layer.name, layer.id)));
        const copernicus = catalog.find(layer => layer.id === copernicusLayer);
        copernicusKeys = new Set(copernicus?.products.map(product => product.id));
        copernicusView.hidden = !copernicus;
      })().catch(error => {
        catalogRequest = undefined;
        throw error;
      });
    }
    return catalogRequest;
  }

  async function togglePicker() {
    if (!picking && !catalog) {
      pickButton.disabled = true;
      try {
        await loadCatalog();
        showLayers(archiveLayers);
      } catch (error) {
        notice.textContent = error.message;
        notice.hidden = false;
        return;
      } finally {
        pickButton.disabled = false;
      }
    }
    picking = !picking;
    pickerError = '';
    picker.hidden = !picking;
    pickButton.setAttribute('aria-pressed', String(picking));
    indexCoverage();
  }

  function toggleQueued(product) {
    if (!selectionEditable) return;
    let target;
    if (bandMode() && !product) {
      const band = bandSelection();
      if (band?.ready || band?.selected) {
        target = { bandSouth: selectedBand, bandSide: bandLongitudes() ? 'earth-facing' : 'all', selected: band.ready > 0 };
      }
    } else if (product?.downloadable && (product.customUsable || queued.has(product.id))) {
      target = product.id;
    }
    if (target) editSelection(target);
  }

  function editSelection(detail) {
    pickerError = '';
    updateQueueOverlay();
    window.dispatchEvent(new CustomEvent('lunar-archive:selection-toggle', { detail }));
  }

  function pointAt(clientX, clientY, bounds) {
    const radius = bounds.width * (.5 - 2 / canvas.width) * zoom;
    if (radius <= 0) return;
    const x = (clientX - bounds.left - bounds.width / 2) / radius;
    const y = (bounds.top + bounds.height / 2 - clientY) / radius;
    const squared = x * x + y * y;
    if (squared > 1) return;
    const point = {};
    project(x, y, Math.sqrt(1 - squared), point);
    return point;
  }

  function brushTargets(stroke, point) {
    if (!point) return [];
    if (stroke.bands) {
      const south = polarBandAt(point.lat);
      if (stroke.bands.has(south)) return [];
      const [west, east] = bandLongitudes() ?? [-180, 180];
      if (!polarBands.has(south) || point.lon < west || point.lon >= east) return [];
      stroke.bands.add(south);
      return polarBands.get(south).filter(tile => west <= tile.bounds[0] && tile.bounds[2] <= east);
    }
    const matches = indexed[cellIndex(point.lat, point.lon)] ?? [];
    let best;
    for (const tile of matches) {
      if (tile.downloadable && !tile.highlightOnly && (!best || tile.area < best.area) &&
          contains(tile, point.lat, point.lon)) best = tile;
    }
    return best ? [best] : [];
  }

  function paintTo(stroke, clientX, clientY) {
    const bounds = canvas.getBoundingClientRect();
    const dx = clientX - stroke.lastX, dy = clientY - stroke.lastY;
    const steps = Math.max(1, Math.ceil(Math.hypot(dx, dy) / 1.5));
    let changed = false;
    for (let i = 0; i <= steps; i++) {
      const point = pointAt(stroke.lastX + i * dx / steps, stroke.lastY + i * dy / steps, bounds);
      for (const tile of brushTargets(stroke, point)) {
        const included = paintOverrides.get(tile.id) ?? queued.has(tile.id);
        if (included === stroke.selected || (stroke.selected && !tile.customUsable)) continue;
        stroke.ids.add(tile.id);
        paintOverrides.set(tile.id, stroke.selected);
        changed = true;
      }
    }
    stroke.lastX = clientX;
    stroke.lastY = clientY;
    if (changed) updateQueueOverlay();
  }

  function finishPaint(stroke) {
    paintStrokes.delete(stroke);
    paintOverrides.clear();
    for (const stroke of paintStrokes) {
      if (stroke.archivePath !== archivePath) continue;
      for (const id of stroke.ids) paintOverrides.set(id, stroke.selected);
    }
    updateQueueOverlay();
  }

  function canPaint(stroke) {
    return picking && selectionEditable && stroke.archivePath === archivePath && stroke.layer === catalogSelect.value
      && Boolean(stroke.bands) === bandMode() && stroke.bandCoverage === bandCoverage.value;
  }

  function showLayers(available) {
    archiveLayers = available;
    archiveProducts = new Map();
    const combined = new Map();
    for (const layer of available) {
      const products = layer.products.map(item => decorate(item, layer));
      for (const item of products) archiveProducts.set(item.id, item);
      combined.set(layer.id, { ...layer, products, downloaded: products.length });
    }
    for (const source of catalog ?? []) {
      const products = catalogProducts(source);
      const ids = new Set(products.map(product => product.id));
      const local = combined.get(source.id)?.products.filter(product => !ids.has(product.id)) ?? [];
      const downloaded = products.filter(product => !product.outlined).length;
      combined.set(source.id, { ...source, products: [...products, ...local], downloaded, downloadable: true });
    }
    layers = [...combined.values()];
    sourceProducts = new Map();
    for (const layer of layers) {
      for (const product of layer.products) {
        if (product.downloadable && product.sourceLayer === layer.id) sourceProducts.set(product.id, product);
      }
    }
    layerList.replaceChildren();
    for (const layer of layers) {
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
      count.textContent = layer.downloadable
        ? `${layer.downloaded.toLocaleString()} / ${layer.products.length.toLocaleString()}`
        : layer.downloaded.toLocaleString();
      if (layer.downloadable) count.title = 'Downloaded / catalogue footprints';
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
      const catalogueReady = loadCatalog().catch(() => undefined);
      const options = { cache: 'no-store' };
      if (change) Object.assign(options, { method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ archivePath: folder.value, includeCache: includeCache.checked }) });
      const response = await fetch('/api/archive', options);
      const result = await response.json();
      if (!response.ok) throw new Error(result.error);
      await catalogueReady;
      if (firstScan && (catalog?.length || result.layers.length)) {
        enabled.add(catalog?.some(layer => layer.id === kaguyaLayer) || result.layers.some(layer => layer.id === kaguyaLayer)
          ? kaguyaLayer : result.layers[0].id);
        firstScan = false;
      }
      if (archivePath !== result.archivePath) {
        queueFocus = undefined;
        paintOverrides.clear();
        pickerError = '';
      }
      archivePath = folder.value = result.archivePath;
      showLayers(result.layers);
      includeCache.checked = result.includeCache;
      element('cache-link').hidden = !result.cacheView;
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
      window.dispatchEvent(new Event('lunar-archive:inventory'));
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

  function configureColumnDivider() {
    const layout = element('archive-layout'), divider = element('column-divider');
    const sidebar = element('inventory-panel'), globe = element('globe-view');
    const style = getComputedStyle(layout);
    const globeMin = Number.parseInt(style.getPropertyValue('--globe-min'), 10);
    const queueMin = Number.parseInt(style.getPropertyValue('--queue-min'), 10);
    const storageKey = 'atlas-queue-width';
    const availableWidth = () => Math.floor(layout.getBoundingClientRect().width - divider.getBoundingClientRect().width);
    const queueWidth = () => Math.round(sidebar.getBoundingClientRect().width);
    let resizing;

    function updateWidthLabel() {
      if (!divider.clientWidth) return;
      const width = Math.round(globe.getBoundingClientRect().width);
      divider.setAttribute('aria-valuemin', globeMin);
      divider.setAttribute('aria-valuemax', availableWidth() - queueMin);
      divider.setAttribute('aria-valuenow', width);
      divider.setAttribute('aria-valuetext', `${width} pixels wide`);
    }

    function resize(width) {
      if (!divider.clientWidth) return;
      const value = clamp(Math.round(width), queueMin, availableWidth() - globeMin);
      layout.style.setProperty('--queue-width', `${value}px`);
      updateWidthLabel();
    }

    const savedWidth = lunarArchiveStorage.get(storageKey);
    if (savedWidth >= queueMin && Number.isFinite(savedWidth)) {
      layout.style.setProperty('--queue-width', `${savedWidth}px`);
    }
    new ResizeObserver(updateWidthLabel).observe(layout);

    divider.addEventListener('pointerdown', event => {
      if (event.button !== 0 || resizing) return;
      event.preventDefault();
      resizing = { id: event.pointerId, x: event.clientX, width: queueWidth() };
      divider.focus({ preventScroll: true });
      divider.setPointerCapture(event.pointerId);
    });
    window.addEventListener('pointermove', event => {
      if (resizing?.id === event.pointerId) resize(resizing.width + resizing.x - event.clientX);
    });
    for (const type of ['pointerup', 'pointercancel', 'lostpointercapture']) {
      window.addEventListener(type, event => {
        if (resizing?.id !== event.pointerId) return;
        const width = queueWidth();
        if (divider.clientWidth && width !== resizing.width) lunarArchiveStorage.set(storageKey, width);
        resizing = undefined;
      });
    }
    divider.addEventListener('keydown', event => {
      const width = queueWidth();
      const steps = { ArrowLeft: width + 24, ArrowRight: width - 24, Home: availableWidth() - globeMin, End: queueMin };
      if (!Object.hasOwn(steps, event.key)) return;
      event.preventDefault();
      resize(steps[event.key]);
      lunarArchiveStorage.set(storageKey, queueWidth());
    });
  }

  for (const control of [lonInput, latInput]) {
    control.addEventListener('input', () => setView(Number(lonInput.value), Number(latInput.value)));
  }
  zoomInput.addEventListener('input', () => setZoom(Number(zoomInput.value)));
  element('north-pole').addEventListener('click', () => focusPole(88.5));
  element('south-pole').addEventListener('click', () => focusPole(-88.5));
  element('fit-globe').addEventListener('click', () => setZoom(100));
  copernicusView.addEventListener('click', focusCopernicus);
  regionPreview.addEventListener('change', updateQueueOverlay);
  pickButton.addEventListener('click', togglePicker);
  catalogSelect.addEventListener('change', indexCoverage);
  bandPicker.addEventListener('change', () => {
    if (bandMode()) focusPole(latitude < 0 ? -90 : 90);
    indexCoverage();
  });
  bandCoverage.addEventListener('change', () => {
    if (bandLongitudes()) {
      setView(0, latitude);
      selectOnGlobe(picked && { ...picked, lon: 0 });
    } else {
      selectOnGlobe(picked);
    }
  });
  queueTile.addEventListener('click', () => toggleQueued(selected));
  element('clear-selection').addEventListener('click', () => {
    selectOnGlobe(undefined);
    element('globe-view').querySelector('summary').focus({ preventScroll: true });
  });
  window.addEventListener('lunar-archive:selection-state', ({ detail }) => {
    const availableChanged = selectionState?.polarBands !== detail.polarBands ||
      Boolean(selectionState?.polarBandEarthFacing) !== Boolean(detail.polarBandEarthFacing) ||
      selectionState?.polarBandMinLatitude !== detail.polarBandMinLatitude;
    selectionState = { ...detail, keys: new Set(detail.keys) };
    if (picking && availableChanged) indexCoverage();
    else updateQueueOverlay();
  });
  window.addEventListener('lunar-archive:queue-coverage', ({ detail }) => {
    queueCoverage = {
      archivePath: detail.archivePath,
      polarSide: detail.polarSide,
      regions: new Set(detail.regions),
      groups: new Set(detail.groups),
      transfers: new Set(detail.transfers.map(([, id]) => id)),
      unavailable: new Map(detail.unavailable.map(([layer, keys]) => [layer, new Set(keys)]))
    };
    indexCoverage();
  });
  window.addEventListener('lunar-archive:queue-order', ({ detail }) => {
    const positions = new Map();
    const order = [detail.preferred, ...Object.keys(detail.queues).filter(id => id !== detail.preferred)];
    for (const layer of order) {
      detail.queues[layer]?.forEach((id, index) => {
        if (!positions.has(id)) positions.set(id, String(index + 1));
      });
    }
    queueOrder = { archivePath: detail.archivePath, positions };
    requestDraw();
  });
  window.addEventListener('lunar-archive:inspect-queue-tile', ({ detail }) => focusQueueTile(detail));
  window.addEventListener('lunar-archive:selection-error', ({ detail }) => {
    pickerError = detail;
    updateQueueOverlay();
  });
  refresh.addEventListener('click', () => rescan(false));
  window.addEventListener('lunar-archive:download', () => {
    downloadScanPending = true;
    syncDownloadedCoverage();
  });
  folder.addEventListener('blur', syncDownloadedCoverage);
  form.addEventListener('submit', event => { event.preventDefault(); rescan(true); });
  inspectButton.addEventListener('click', () => selectOnGlobe({ lat: latitude, lon: longitude }));
  productSelect.addEventListener('change', () => {
    const tile = products.get(productSelect.value);
    if (queueFocus && queueFocus !== tile?.id) {
      queueFocus = undefined;
      updateQueueOverlay();
    }
    displayProduct(tile);
  });

  canvas.addEventListener('pointerdown', event => {
    if (event.button !== 0 || drag) return;
    canvas.setPointerCapture(event.pointerId);
    const { clientX: x, clientY: y } = event;
    drag = { id: event.pointerId, x, y, longitude, latitude, moved: false, rotateOnly: event.shiftKey };
    if (picking && selectionEditable && !event.shiftKey) {
      drag.stroke = { ids: new Set(), selected: !event.altKey, lastX: x, lastY: y, archivePath,
        layer: catalogSelect.value, bands: bandMode() ? new Set() : undefined, bandCoverage: bandCoverage.value };
      paintStrokes.add(drag.stroke);
    }
  });
  canvas.addEventListener('pointermove', event => {
    if (drag?.id !== event.pointerId) return;
    const dx = event.clientX - drag.x, dy = event.clientY - drag.y;
    if (Math.hypot(dx, dy) > 4) drag.moved = true;
    if (!drag.moved) return;
    if (drag.stroke) {
      if (canPaint(drag.stroke)) paintTo(drag.stroke, event.clientX, event.clientY);
      return;
    }
    const scale = 165 / (canvas.clientWidth * zoom);
    const longitudeScale = scale / Math.max(1 / zoom, Math.cos(drag.latitude / degrees));
    setView(drag.longitude - dx * longitudeScale, drag.latitude + dy * scale);
  });
  canvas.addEventListener('pointerup', event => {
    if (drag?.id !== event.pointerId) return;
    const { moved, stroke, rotateOnly, x, y } = drag;
    drag = undefined;
    if (fileMode) return;
    const point = pointAt(event.clientX, event.clientY, canvas.getBoundingClientRect());
    if (moved || Math.hypot(event.clientX - x, event.clientY - y) > 4) {
      if (!stroke) return;
      if (canPaint(stroke)) {
        paintTo(stroke, event.clientX, event.clientY);
        if (point) selectOnGlobe(point);
        if (stroke.ids.size) {
          editSelection({ ids: [...stroke.ids], selected: stroke.selected, archivePath: stroke.archivePath,
            settled: () => finishPaint(stroke) });
          return;
        }
      }
      finishPaint(stroke);
      return;
    }
    if (stroke) finishPaint(stroke);
    const tile = selectOnGlobe(point);
    if (point && picking && !rotateOnly) toggleQueued(tile);
  });
  canvas.addEventListener('lostpointercapture', event => {
    if (drag?.id !== event.pointerId) return;
    if (drag.stroke) finishPaint(drag.stroke);
    drag = undefined;
  });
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
  restorePanels();
  restoreView();
  if (fileMode) {
    status.textContent = 'Photographic globe';
    refresh.hidden = form.hidden = element('inventory-panel').hidden = true;
    element('column-divider').hidden = true;
    element('archive-layout').classList.add('photographic-only');
    element('file-view').hidden = false;
    canvas.closest('figure').querySelector('figcaption').textContent = 'Drag to rotate.';
  } else {
    configureColumnDivider();
    rescan(false);
  }
})();
