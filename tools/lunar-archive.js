// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

(() => {
  const element = id => document.getElementById(id);
  const canvas = element('globe'), context = canvas.getContext('2d');
  const status = element('archive-summary'), notice = element('notice'), refresh = element('refresh');
  const folder = element('archive-path'), includeCache = element('include-cache');
  const form = element('archive-location'), layerList = element('layers');
  const availabilityKey = element('availability-key');
  const queueView = element('queue-view'), unavailableKey = element('unavailable-key');
  const lonInput = element('longitude'), latInput = element('latitude');
  const lonValue = element('longitude-value'), latValue = element('latitude-value');
  const zoomInput = element('globe-zoom'), zoomValue = element('zoom-value');
  const pickButton = element('pick-mode'), picker = element('picker'), catalogSelect = element('catalog-layer');
  const bandPicker = element('band-picker'), bandOption = element('band-picker-option');
  const bandCoverage = element('band-coverage'), bandCoverageOption = element('band-coverage-option');
  const copernicusView = element('copernicus-view');
  const disk = canvas.closest('.disk'), inspectButton = element('inspect'), tileHeading = element('tile-heading');
  const pickerHint = element('picker-hint'), selectionLink = element('selection-link'), queueTile = element('queue-tile');
  const chooser = element('product-chooser'), productSelect = element('product');
  const tileName = element('tile-name'), tileBounds = element('tile-bounds');
  const tileStatus = element('tile-status');
  const fileList = element('tile-files'), preview = element('tile-preview'), previewLabel = element('preview-label');
  const degrees = 180 / Math.PI;
  const clamp = (value, min, max) => Math.min(max, Math.max(min, value));
  const wrap = lon => ((lon + 180) % 360 + 360) % 360 - 180;
  const wrapColumn = column => ((column % 120) + 120) % 120;
  const cellIndex = (lat, lon) => clamp(Math.floor((90 - lat) / 3), 0, 59) * 120 + wrapColumn(Math.floor((lon + 180) / 3));
  const channelScale = [.94, .99, 1.05];
  const selectedColor = [250, 199, 110];
  const queuedColor = [255, 220, 150];
  const unavailableColor = [174, 184, 194];
  const kaguyaLayer = 'kaguya-source';
  const copernicusLayer = 'copernicus-preview';
  const outlineColor = [126, 202, 244];
  const fileMode = location.protocol === 'file:';
  let layers = [], archiveLayers = [], products = new Map(), archiveProducts = new Map(), enabled = new Set(), indexed = [];
  let polarBands = new Map(), selectedBand;
  let copernicusKeys = new Set();
  let catalog, catalogRequest, picking = false, selectionState, queued, selectionEditable = false, queueCoverage;
  let picked, selected, firstScan = true, archivePath, downloadScanPending = false;
  let longitude = 0, latitude = 0, sine = 0, cosine = 1, zoom = 1;
  let texture, surface, geometry, animation, drag, rasterRadius, rasterZoom;

  function coordinate(n, negative, positive) {
    n = Math.round(n * 100) / 100;
    return n === 0 || Math.abs(n) === 180 ? `${Math.abs(n)}°` : `${Math.abs(n)}° ${n < 0 ? negative : positive}`;
  }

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
    disk.classList.toggle('band-picking', bandMode());
    inspectButton.textContent = bandMode() ? 'Inspect centre band' : 'Inspect centre';
    const activeLayers = layers.filter(layer => picking ? layer.id === catalogSelect.value : enabled.has(layer.id));
    availabilityKey.hidden = !activeLayers.some(layer => layer.downloadable);
    element('queue-view-control').hidden = availabilityKey.hidden;
    const visible = activeLayers.flatMap(layer => layer.products);
    for (const product of visible) {
      products.set(product.identity, product);
      const [west, south, east, north] = product.bounds;
      if (!bandOption.hidden && product.downloadable && (south >= bandEdge || north <= -bandEdge)) {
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
    updateQueueOverlay();
    inspect(picked, selected?.identity);
  }

  function updateQueueOverlay() {
    const coverage = queueCoverage?.archivePath === archivePath ? queueCoverage : undefined;
    const selection = selectionState?.archivePath === archivePath ? selectionState : undefined;
    queued = selection?.keys ?? new Set();
    selectionEditable = selection?.editable ?? false;
    selectionLink.textContent = `Custom downloads · ${queued.size.toLocaleString()}`;
    const pickHint = bandMode() ? 'Click an outlined polar band to add its missing tiles. Click again to remove them.' :
      'Click a footprint to add it. Click it again to remove it.';
    pickerHint.textContent = selectionEditable ? pickHint :
      selection ? 'Stop custom downloads before changing the selection.' : 'Waiting for the download controls…';
    const mode = queueView.value;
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
      const groupShown = coverage?.groups.has(sourceLayer) || mode === 'preview';
      const transferring = coverage?.transfers.get(sourceLayer) === tile.id;
      const mainQueue = !sourceBlocked && (transferring || (sourceLayer !== copernicusLayer && regionEnabled && groupShown));
      const previewQueue = copernicusKeys.has(tile.id) && !copernicusUnavailable?.has(tile.id) &&
        (copernicusQueued || (tile.layerId === copernicusLayer && mode === 'preview'));
      tile.regional = tile.outlined && Boolean(mainQueue || previewQueue);
      tile.customUsable = tile.outlined && !customBlocked;
      const custom = queued.has(tile.id) && !customBlocked;
      const pending = tile.outlined && (custom || tile.regional);
      tile.unavailable = tile.outlined && !pending &&
        (sourceBlocked || customBlocked || (tile.layerId === copernicusLayer && copernicusUnavailable?.has(tile.id)));
      hasUnavailable ||= tile.unavailable;
      tile.shaded = pending && mode !== 'hidden';
      tile.fillColor = tile.shaded ? queuedColor : tile.color;
      tile.alpha = tile.shaded ? .67 : tile.outlined ? 0 : .34;
    }
    element('queued-key').hidden = mode === 'hidden';
    unavailableKey.hidden = !hasUnavailable;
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
    const side = Math.max(100, Math.min(775, Math.round(canvas.clientWidth * Math.min(devicePixelRatio, 1.6))));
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
      if (matches) for (const product of matches) {
        if (!contains(product, lat, lon)) continue;
        const [west, south, east, north] = product.bounds;
        const active = selected === product;
        const color = product.fillColor ?? product.color;
        const alpha = product.alpha;
        red += color[0] * alpha;
        green += color[1] * alpha;
        blue += color[2] * alpha;
        weight += alpha;
        if (band !== undefined) continue;
        if (product.global && !product.outlined && !active) continue;
        let boundary;
        if (product.global) {
          boundary = clamp(1 - (1 - Math.hypot(x, y)) * rasterRadius / 2, 0, 1);
        } else {
          const dx = longitudeOffset(lon, west);
          const span = east - west;
          const pixel = degrees / (rasterRadius * Math.max(.25, depth));
          const vertical = span < 360 ? Math.min(dx, span - dx) /
            Math.min(span * .4, pixel / Math.max(.01, Math.cos(lat / degrees))) : Infinity;
          const horizontal = Math.min(north < 90 ? north - lat : Infinity, south > -90 ? lat - south : Infinity) /
            Math.min((north - south) * .4, pixel);
          boundary = clamp(1 - Math.min(vertical, horizontal), 0, 1);
        }
        if (active) gold = Math.max(gold, boundary);
        else if (product.unavailable) unavailable = Math.max(unavailable, boundary);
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
      tones[0] = red;
      tones[1] = green;
      tones[2] = blue;
      for (let channel = 0; channel < 3; channel++) {
        pixels[i + channel] = ((base * channelScale[channel] + tones[channel] * scale) * ink + neutral) * scene +
          outlineColor[channel] * availableLine + selectedColor[channel] * selectedLine + unavailableColor[channel] * unavailableLine;
      }
      pixels[i + 3] = 255 * opacity;
    }
    context.putImageData(surface, 0, 0);
  }

  function setView(lon, lat) {
    longitude = lon === 180 ? 180 : wrap(lon);
    latitude = clamp(lat, -90, 90);
    sine = Math.sin(latitude / degrees);
    cosine = Math.cos(latitude / degrees);
    lonInput.value = String(longitude);
    latInput.value = String(latitude);
    lonValue.value = coordinate(Number(lonInput.value), 'W', 'E');
    latValue.value = coordinate(Number(latInput.value), 'S', 'N');
    lonInput.setAttribute('aria-valuetext', lonValue.value);
    latInput.setAttribute('aria-valuetext', latValue.value);
    requestDraw();
  }

  function setZoom(percent) {
    zoomInput.value = String(percent);
    zoom = Number(zoomInput.value) / 100;
    zoomValue.value = `${zoomInput.value}%`;
    zoomInput.setAttribute('aria-valuetext', zoomValue.value);
    requestDraw();
  }

  function focusPole(lat) {
    if (bandMode()) {
      setView(bandLongitudes() ? 0 : longitude, Math.sign(lat) * 90);
      setZoom(selectionState?.polarBandMinLatitude ? 150 : 175);
      inspect(undefined);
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
    inspect({ lat, lon });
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
    tileHeading.textContent = bandMode() ? 'Latitude band' : 'Source files';
    if (bandMode()) {
      const [west, east] = bandLongitudes() ?? [-180, 180];
      tileName.textContent = selectedBand === undefined ? 'Select a polar band on the globe.' : 'Kaguya originals';
      tileBounds.textContent = selectedBand === undefined ? '' : formatBounds([west, selectedBand, east, selectedBand + 3]);
    } else {
      tileName.textContent = product?.name ?? (picked ? 'No visible tile at this location.' : 'Select a tile on the globe.');
      tileBounds.textContent = product ? formatBounds(product.bounds) : '';
    }
    if (product) productSelect.value = product.identity;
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
    if (bandMode()) {
      const band = bandSelection();
      queueTile.hidden = tileStatus.hidden = !band;
      if (!band) return;
      tileStatus.textContent = `${band.chosen} of ${band.total} tiles chosen · ${band.downloaded} downloaded`;
      queueTile.textContent = band.ready ? `Add ${band.ready} tiles to custom downloads` :
        band.selected ? 'Remove band from custom downloads' : band.downloaded === band.total ? 'Band downloaded' : 'No available tiles';
      queueTile.disabled = !selectionEditable || (!band.ready && !band.selected);
      return;
    }
    const tile = selected;
    queueTile.hidden = !tile?.downloadable;
    tileStatus.hidden = !tile?.availability;
    if (!tile) return;
    const included = queued.has(tile.id);
    const availability = tile.unavailable ? 'Source reported unavailable' : tile.availability;
    tileStatus.textContent = [availability, tile.regional ?
      (tile.layerId === copernicusLayer ? 'Selected for download' : 'Selected by region priority') : '',
      included ? 'In custom downloads' : ''].filter(Boolean).join(' · ');
    queueTile.textContent = included ? 'Remove from custom downloads' :
      tile.customUsable ? 'Add to custom downloads' : tile.outlined ? 'Unavailable' : 'Downloaded';
    queueTile.disabled = !selectionEditable || (!included && !tile.customUsable);
  }

  function inspect(point, preferredId) {
    picked = point;
    if (bandMode()) {
      const [west, east] = bandLongitudes() ?? [-180, 180];
      const south = point && west <= point.lon && point.lon < east ? polarBandAt(point.lat) : undefined;
      selectedBand = polarBands.has(south) ? south : undefined;
      chooser.hidden = true;
      displayProduct(undefined);
      return;
    }
    selectedBand = undefined;
    const atCell = point ? indexed[cellIndex(point.lat, point.lon)] ?? [] : [];
    const matches = atCell.filter(product => contains(product, point.lat, point.lon))
      .sort((a, b) => a.area - b.area);
    productSelect.replaceChildren(...matches.map(product => new Option(`${product.layerName} · ${product.name}`, product.identity)));
    chooser.hidden = matches.length < 2;
    displayProduct(matches.find(product => product.identity === preferredId) ?? matches[0]);
    return selected;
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
      const result = decorate({ ...item, files: saved?.files, preview: saved?.preview, downloadable: true, outlined }, source);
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
    picker.hidden = !picking;
    pickButton.setAttribute('aria-pressed', String(picking));
    indexCoverage();
  }

  function toggleQueued(product) {
    if (!selectionEditable) return;
    let target;
    if (bandMode()) {
      const band = bandSelection();
      if (band?.ready || band?.selected) {
        target = { bandSouth: selectedBand, bandSide: bandLongitudes() ? 'earth-facing' : 'all', selected: band.ready > 0 };
      }
    } else if (product?.downloadable && (product.customUsable || queued.has(product.id))) {
      target = product.id;
    }
    if (target) window.dispatchEvent(new CustomEvent('lunar-archive:selection-toggle', { detail: target }));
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

  for (const control of [lonInput, latInput]) {
    control.addEventListener('input', () => setView(Number(lonInput.value), Number(latInput.value)));
  }
  zoomInput.addEventListener('input', () => setZoom(Number(zoomInput.value)));
  element('north-pole').addEventListener('click', () => focusPole(88.5));
  element('south-pole').addEventListener('click', () => focusPole(-88.5));
  element('fit-globe').addEventListener('click', () => setZoom(100));
  copernicusView.addEventListener('click', focusCopernicus);
  queueView.addEventListener('change', updateQueueOverlay);
  pickButton.addEventListener('click', togglePicker);
  catalogSelect.addEventListener('change', indexCoverage);
  bandPicker.addEventListener('change', () => {
    if (bandMode()) focusPole(latitude < 0 ? -90 : 90);
    indexCoverage();
  });
  bandCoverage.addEventListener('change', () => {
    if (bandLongitudes()) {
      setView(0, latitude);
      inspect(picked && { ...picked, lon: 0 });
    } else {
      inspect(picked);
    }
  });
  queueTile.addEventListener('click', () => toggleQueued(selected));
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
      transfers: new Map(detail.transfers),
      unavailable: new Map(detail.unavailable.map(([layer, keys]) => [layer, new Set(keys)]))
    };
    updateQueueOverlay();
  });
  window.addEventListener('lunar-archive:selection-error', ({ detail }) => { pickerHint.textContent = detail; });
  refresh.addEventListener('click', () => rescan(false));
  window.addEventListener('lunar-archive:download', () => {
    downloadScanPending = true;
    syncDownloadedCoverage();
  });
  folder.addEventListener('blur', syncDownloadedCoverage);
  form.addEventListener('submit', event => { event.preventDefault(); rescan(true); });
  inspectButton.addEventListener('click', () => inspect({ lat: latitude, lon: longitude }));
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
    const scale = 165 / (canvas.clientWidth * zoom);
    const longitudeScale = scale / Math.max(1 / zoom, Math.cos(drag.latitude / degrees));
    setView(drag.longitude - dx * longitudeScale, drag.latitude + dy * scale);
  });
  canvas.addEventListener('pointerup', event => {
    if (drag?.id !== event.pointerId) return;
    const moved = drag.moved;
    drag = undefined;
    if (moved || fileMode) return;
    const bounds = canvas.getBoundingClientRect();
    const radius = bounds.width * (.5 - 2 / canvas.width) * zoom;
    const x = (event.clientX - bounds.left - bounds.width / 2) / radius;
    const y = (bounds.top + bounds.height / 2 - event.clientY) / radius;
    const squared = x * x + y * y;
    if (squared > 1) return;
    const point = {};
    project(x, y, Math.sqrt(1 - squared), point);
    const tile = inspect(point);
    if (picking) toggleQueued(tile);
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
  setZoom(100);
  if (fileMode) {
    status.textContent = 'Photographic globe';
    refresh.hidden = form.hidden = element('inventory-panel').hidden = true;
    element('file-view').hidden = false;
    canvas.closest('figure').querySelector('figcaption').textContent = 'Drag to rotate.';
  } else {
    rescan(false);
  }
})();
