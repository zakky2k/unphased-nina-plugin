// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

(() => {
  const element = id => document.getElementById(id);
  const canvas = element('cache-map'), context = canvas.getContext('2d');
  const catalogueRows = element('cache-layers'), productRows = element('product-rows');
  const filter = element('product-filter'), pageCount = element('page-count');
  const previous = element('previous-page'), next = element('next-page');
  const buildAll = element('build-all'), buildLayer = element('build-layer'), buildTile = element('build-tile');
  const pause = element('pause-cache'), refreshButton = element('refresh-cache'), notice = element('notice');
  const activePhases = new Set(['building', 'pausing']);
  const pageSize = 12;
  const states = {
    cached: ['Cached', '#75c4f6', .63],
    ready: ['Ready to build', '#f3c878', .72],
    'needs-source': ['Needs source files', '#ef9b8a', .8],
    conflict: ['Cache file needs attention', '#ef9b8a', .8],
    missing: ['Original missing', '#9eabba', 0]
  };
  let inventory, job, activeLayer = 'kaguya-source', selectedId, page = 0;
  let loading = false, sending = false;
  const photo = new Image();

  const number = value => value.toLocaleString();
  const layer = () => inventory?.layers.find(item => item.id === activeLayer);
  const selected = () => layer()?.products.find(item => item.id === selectedId);
  const canBuild = id => id === 'kaguya-source' ? inventory?.imageTools : inventory?.nativeTools;

  async function request(url, data) {
    const options = { cache: 'no-store' };
    if (data) Object.assign(options, { method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(data) });
    const response = await fetch(url, options);
    const result = await response.json();
    if (!response.ok) throw new Error(result.error ?? 'The Atlas cache request failed.');
    return result;
  }

  function showError(text) {
    notice.textContent = text;
    notice.hidden = !text;
  }

  function updateButtons() {
    const blocked = loading || sending || activePhases.has(job?.phase);
    const current = layer(), tile = selected();
    const available = inventory?.layers.reduce((count, item) => count + (canBuild(item.id) ? item.ready : 0), 0) ?? 0;
    buildAll.textContent = available ? `Build all ready caches (${number(available)})` : 'Build all ready caches';
    buildAll.disabled = blocked || available === 0;
    buildLayer.disabled = blocked || !current?.ready || !canBuild(current.id);
    buildTile.disabled = blocked || tile?.status !== 'ready' || !canBuild(current?.id);
    refreshButton.disabled = loading || sending;
    pause.hidden = !activePhases.has(job?.phase);
    pause.disabled = sending || job?.phase === 'pausing';
  }

  function showProgress(progress) {
    job = progress;
    const pane = element('cache-job');
    pane.hidden = progress.phase === 'idle';
    const title = { building: 'Building Atlas caches', pausing: 'Pausing the cache build', paused: 'Cache build paused',
      complete: 'Cache build complete', failed: 'Cache build finished with errors' };
    element('job-heading').textContent = title[progress.phase] ?? 'Cache build';
    const completed = progress.built + progress.skipped + progress.failed;
    element('job-counts').textContent = `${number(completed)} of ${number(progress.total)} processed · ${number(progress.built)} built · ${number(progress.skipped)} skipped · ${number(progress.failed)} failed`;
    const bar = element('job-progress');
    bar.max = Math.max(1, progress.total);
    bar.value = completed;
    const current = progress.current ? `${progress.current.layer} · ${progress.current.name}` : '';
    const source = progress.sourceArchive && progress.sourceArchive !== inventory?.archivePath ?
      `Archive folder for this build: ${progress.sourceArchive}` : '';
    element('job-current').textContent = [current, source].filter(Boolean).join(' · ');
    element('status-detail').textContent = progress.detail;
    const messages = element('errors');
    messages.replaceChildren(...progress.errors.map(text => {
      const item = document.createElement('li');
      item.textContent = text;
      return item;
    }));
    messages.hidden = progress.errors.length === 0;
    updateButtons();
  }

  function showCatalogues() {
    catalogueRows.replaceChildren(...inventory.layers.map(item => {
      const row = document.createElement('tr');
      row.classList.toggle('selected', item.id === activeLayer);
      const label = row.insertCell(), button = document.createElement('button');
      button.type = 'button';
      button.className = 'row-action';
      button.textContent = item.name;
      button.setAttribute('aria-pressed', String(item.id === activeLayer));
      button.addEventListener('click', () => {
        activeLayer = item.id;
        selectedId = undefined;
        page = 0;
        showCatalogues();
        showProducts();
      });
      label.append(button);
      for (const value of [item.archived, item.cached, item.ready]) {
        const cell = row.insertCell();
        cell.className = 'num';
        cell.textContent = number(value);
      }
      return row;
    }));
  }

  function mapRectangle(bounds) {
    const [west, south, east, north] = bounds;
    return [(west + 180) * canvas.width / 360, (90 - north) * canvas.height / 180,
      (east - west) * canvas.width / 360, (north - south) * canvas.height / 180];
  }

  function drawCoverage() {
    context.globalAlpha = 1;
    context.fillStyle = '#283440';
    context.fillRect(0, 0, canvas.width, canvas.height);
    if (photo.complete && photo.naturalWidth) {
      context.globalAlpha = .72;
      context.drawImage(photo, 0, 0, canvas.width, canvas.height);
    }
    for (const item of layer()?.products ?? []) {
      const rect = mapRectangle(item.bounds), [, color, opacity] = states[item.status];
      context.fillStyle = color;
      if (opacity) {
        context.globalAlpha = opacity;
        context.fillRect(...rect);
      }
      context.strokeStyle = color;
      context.globalAlpha = opacity ? .4 : .19;
      context.lineWidth = .6;
      context.strokeRect(...rect);
    }
    if (selected()) {
      context.globalAlpha = 1;
      context.strokeStyle = '#fff';
      context.lineWidth = 2;
      context.strokeRect(...mapRectangle(selected().bounds));
    }
    context.globalAlpha = 1;
  }

  function showTile() {
    const tile = selected();
    element('tile-details').hidden = !tile;
    if (tile) {
      element('tile-name').textContent = tile.name;
      element('tile-description').textContent = tile.status === 'cached' ?
        `${tile.shared ? 'Covered by' : 'Installed as'} ${tile.path}` :
        tile.status === 'conflict' ? `Existing file needs attention · ${tile.path}` :
        tile.status === 'needs-source' ? 'The 304 ppd WAC cache also needs the three 152 ppd colour bands.' :
        states[tile.status][0];
    }
    drawCoverage();
    updateButtons();
  }

  function showProducts() {
    const current = layer();
    element('products-title').textContent = current?.name ?? 'Products';
    const items = (current?.products ?? []).filter(item => {
      const kind = filter.value;
      return kind === 'all' || (kind === 'local' && (item.archived || item.status === 'cached')) ||
        (kind === 'attention' && ['conflict', 'needs-source'].includes(item.status)) || kind === item.status;
    });
    const pages = Math.ceil(items.length / pageSize);
    page = Math.max(0, Math.min(page, pages - 1));
    productRows.replaceChildren(...items.slice(page * pageSize, (page + 1) * pageSize).map(item => {
      const row = document.createElement('tr');
      row.classList.toggle('selected', item.id === selectedId);
      const cell = row.insertCell(), button = document.createElement('button');
      button.type = 'button';
      button.className = 'row-action';
      button.textContent = item.name;
      button.addEventListener('click', () => {
        selectedId = item.id;
        showProducts();
      });
      cell.append(button);
      const status = row.insertCell();
      status.className = item.status;
      status.textContent = item.shared ? 'Cached in shared package' : states[item.status][0];
      return row;
    }));
    pageCount.textContent = pages ? `${number(page + 1)} of ${number(pages)}` : 'No matching products';
    previous.disabled = page === 0;
    next.disabled = page + 1 >= pages;
    showTile();
  }

  async function refresh() {
    if (loading) return;
    loading = true;
    updateButtons();
    try {
      inventory = await request('/api/cache');
      if (!layer()) activeLayer = inventory.layers[0]?.id;
      element('cache-archive-path').textContent = inventory.archivePath;
      element('cache-path').textContent = inventory.cachePath;
      const totals = inventory.layers.reduce((n, item) => [n[0] + item.cached, n[1] + item.ready], [0, 0]);
      element('cache-summary').textContent = `${number(totals[0])} cached products · ${number(totals[1])} ready to build`;
      if (!inventory.imageTools || !inventory.nativeTools) {
        const missing = [!inventory.imageTools && 'Kaguya image tools', !inventory.nativeTools && 'Windows cache builder'].filter(Boolean);
        showError(`The archive can be inspected. Repack or open the Windows bundle to use the ${missing.join(' and ')}.`);
      }
      showCatalogues();
      showProducts();
      showProgress(inventory.progress);
    } catch (error) {
      showError(error.message);
    } finally {
      loading = false;
      updateButtons();
    }
  }

  async function poll() {
    if (!loading && !sending && inventory) {
      try {
        const result = await request('/api/cache/progress');
        showProgress(result);
        if (result.revision !== inventory.progress.revision || result.downloadRevision !== inventory.downloadRevision ||
            result.archivePath !== inventory.archivePath) await refresh();
      } catch (error) {
        showError(error.message);
      }
    }
    setTimeout(poll, 1600);
  }

  async function action(data) {
    if (!inventory || sending) return;
    sending = true;
    showError('');
    updateButtons();
    try {
      showProgress(await request('/api/cache', { archivePath: inventory.archivePath, ...data }));
    } catch (error) {
      showError(error.message);
    } finally {
      sending = false;
      updateButtons();
    }
  }

  refreshButton.addEventListener('click', () => { showError(''); refresh(); });
  buildAll.addEventListener('click', () => action({ action: 'start' }));
  buildLayer.addEventListener('click', () => action({ action: 'start', layer: activeLayer }));
  buildTile.addEventListener('click', () => action({ action: 'start', productId: selectedId }));
  pause.addEventListener('click', () => action({ action: 'pause' }));
  filter.addEventListener('change', () => { page = 0; showProducts(); });
  previous.addEventListener('click', () => { page--; showProducts(); });
  next.addEventListener('click', () => { page++; showProducts(); });
  canvas.addEventListener('click', event => {
    const box = canvas.getBoundingClientRect();
    const lon = 360 * (event.clientX - box.left) / box.width - 180;
    const lat = 90 - 180 * (event.clientY - box.top) / box.height;
    selectedId = layer()?.products.find(({ bounds: [west, south, east, north] }) =>
      lon >= west && lon < east && lat > south && lat <= north)?.id;
    showProducts();
  });
  photo.addEventListener('load', drawCoverage);
  photo.src = lunarArchiveBasemap;
  refresh().then(poll);
})();
