// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

(() => {
  if (location.protocol === 'file:') return;
  const element = id => document.getElementById(id);
  const list = element('download-list'), regions = element('regions'), reserve = element('reserve');
  const polarSide = element('polar-side'), polarPreset = element('polar-preset');
  const reserveForm = element('reserve-form'), saveReserve = reserveForm.querySelector('button');
  const notice = element('download-notice'), panel = element('downloads');
  const pending = new Set(), rows = new Map();
  const activePhases = new Set(['scanning', 'running', 'stopping']);
  const queuePhases = new Set([...activePhases, 'paused']);
  let state, revision, requestId = 0, priorityVersion = '', timer;
  let selectionVersion = '', coverageVersion = '', selectionEdits = Promise.resolve();
  let lastCoverageUpdate = performance.now();

  function displayBytes(bytes) {
    if (bytes < 1000) return `${bytes} B`;
    const power = Math.min(4, Math.floor(Math.log10(bytes) / 3));
    const value = new Intl.NumberFormat(undefined, { maximumFractionDigits: 1 }).format(bytes / 1000 ** power);
    return `${value} ${['B', 'KB', 'MB', 'GB', 'TB'][power]}`;
  }

  async function request(path, data) {
    const options = data ? { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(data) } : {};
    const response = await fetch('/api/downloads' + path, { cache: 'no-store', ...options });
    const result = await response.json();
    if (!response.ok) throw new Error(result.error);
    return result;
  }

  function reportError(error) {
    notice.textContent = error.message || 'The download controls could not be refreshed.';
    notice.hidden = false;
  }

  function createRow(layer) {
    const row = document.createElement('div'), content = document.createElement('div');
    const name = document.createElement('strong'), count = document.createElement('small');
    const progress = document.createElement('progress'), detail = document.createElement('small');
    const actions = document.createElement('div'), button = document.createElement('button');
    const clear = document.createElement('button');
    row.className = 'download-row';
    actions.className = 'download-actions';
    name.textContent = layer.name;
    button.type = clear.type = 'button';
    button.addEventListener('click', () => send(layer.id, `/${layer.id}`, { action: button.dataset.action }));
    clear.className = 'clear-queue';
    clear.setAttribute('aria-label', `Clear queue for ${layer.name}`);
    clear.addEventListener('click', () => send(layer.id, `/${layer.id}`, { action: 'clear', archivePath: state.archivePath }));
    progress.setAttribute('aria-label', `${layer.name} current file`);
    content.append(name, count, progress, detail);
    actions.append(button, clear);
    row.append(content, actions);
    if (layer.id !== 'custom') {
      list.append(row);
      return { count, progress, detail, button, clear };
    }
    const dropdown = document.createElement('details'), heading = document.createElement('summary');
    const tiles = document.createElement('ul');
    tiles.id = 'custom-items';
    dropdown.append(heading, tiles);
    row.append(dropdown);
    list.prepend(row);
    return { count, progress, detail, button, clear, dropdown, heading, tiles };
  }

  function showLayer(layer) {
    if (!rows.has(layer.id)) rows.set(layer.id, createRow(layer));
    const row = rows.get(layer.id);
    const running = activePhases.has(layer.phase);
    const allSaved = layer.catalogTotal > 0 && layer.downloaded === layer.catalogTotal;
    const remaining = layer.remaining ?? layer.total;
    const action = running ? 'stop' : layer.phase === 'paused' ? 'resume' : 'start';
    const text = layer.phase === 'stopping' ? 'Stopping…' : running ? 'Stop' : allSaved ? 'Downloaded' :
      layer.phase === 'external' ? 'PowerShell' : layer.phase === 'complete' || (!remaining && layer.total > 0) ?
        'Up to date' : action === 'resume' ? 'Resume' : 'Start';
    row.button.dataset.action = action;
    row.button.textContent = text;
    row.button.setAttribute('aria-label', `${text} ${layer.name}`);
    row.button.disabled = pending.has(layer.id) || ['complete', 'external', 'stopping'].includes(layer.phase)
      || (layer.id === 'custom' && pending.has('selection')) || (!running && (allSaved || remaining === 0));
    row.clear.hidden = layer.clearable == null;
    row.clear.textContent = layer.clearing ? 'Clearing…' : 'Clear queue';
    row.clear.disabled = !layer.clearable || pending.has(layer.id) || layer.phase === 'stopping'
      || (layer.id === 'custom' && pending.has('selection'));
    const total = layer.total.toLocaleString();
    if (layer.catalogTotal != null) {
      const count = (value, label) => `${value.toLocaleString()} ${label}`;
      row.count.textContent = layer.id === 'custom' && layer.catalogTotal === 0 ? 'No tiles chosen' :
        [`${layer.downloaded.toLocaleString()} of ${layer.catalogTotal.toLocaleString()} downloaded`,
          count(layer.chosen, 'chosen'), count(layer.queued, 'queued'), count(layer.downloading, 'downloading'),
          layer.unavailable ? count(layer.unavailable, 'unavailable') : ''].filter(Boolean).join(' · ');
    } else {
      row.count.textContent = layer.completed == null ? `${total} selected · up to ${displayBytes(layer.bytes)}` :
        `${layer.completed.toLocaleString()} of ${total} saved`;
    }
    const current = layer.current;
    row.progress.hidden = !current?.total;
    if (current?.total) {
      row.progress.max = current.total;
      row.progress.value = current.bytes;
    }
    const detail = current && !layer.clearing ? [state.regions[layer.region], current.file,
      current.total ? `${displayBytes(current.bytes)} / ${displayBytes(current.total)}` : displayBytes(current.bytes),
      current.note].filter(Boolean).join(' · ') : layer.detail || (remaining ? `Up to ${displayBytes(layer.bytes)} for this queue` : '');
    const otherFolder = running && layer.archivePath !== element('archive-path').value;
    row.detail.textContent = otherFolder ? `${detail} · ${layer.archivePath}` : detail;
  }

  function showSelection() {
    const layer = state.layers.find(item => item.id === 'custom');
    if (!layer) return;
    const selection = state.selection;
    const editable = !activePhases.has(layer.phase) && !pending.has('custom');
    const version = JSON.stringify([state.archivePath, selection, editable, state.polarBands,
      state.polarBandEarthFacing, state.polarBandMinLatitude]);
    if (version === selectionVersion) return;
    selectionVersion = version;
    const row = rows.get(layer.id);
    row.dropdown.hidden = !selection.length;
    row.heading.textContent = `Selected tiles · ${selection.length.toLocaleString()}`;
    row.tiles.replaceChildren(...selection.map(item => {
      const tile = document.createElement('li'), label = document.createElement('span');
      const remove = document.createElement('button');
      label.textContent = `${item.layer} · ${item.name}`;
      remove.type = 'button';
      remove.textContent = 'Remove';
      remove.setAttribute('aria-label', `Remove ${label.textContent}`);
      remove.disabled = !editable;
      remove.addEventListener('click', () => changeSelection(item.id, false));
      tile.append(label, remove);
      return tile;
    }));
    window.dispatchEvent(new CustomEvent('lunar-archive:selection-state', {
      detail: { archivePath: state.archivePath, keys: selection.map(item => item.id), editable,
        polarBands: state.polarBands, polarBandEarthFacing: state.polarBandEarthFacing,
        polarBandMinLatitude: state.polarBandMinLatitude }
    }));
  }

  function showQueueCoverage() {
    const layers = state.layers.filter(layer => layer.archivePath === state.archivePath);
    const detail = {
      archivePath: state.archivePath,
      regions: ['global', ...state.preferences.regions.filter(region => region.enabled).map(region => region.id)],
      polarSide: state.preferences.polarSide,
      groups: layers.filter(layer => queuePhases.has(layer.phase)).map(layer => layer.id),
      transfers: layers.filter(layer => layer.currentProduct).map(layer => [layer.id, layer.currentProduct]),
      unavailable: layers.filter(layer => layer.unavailableKeys?.length).map(layer => [layer.id, layer.unavailableKeys])
    };
    const version = JSON.stringify(detail);
    if (version === coverageVersion) return;
    coverageVersion = version;
    window.dispatchEvent(new CustomEvent('lunar-archive:queue-coverage', { detail }));
  }

  function changeSelection(target, selected) {
    const archivePath = state?.archivePath;
    selectionEdits = selectionEdits.then(() => {
      if (!archivePath || state.archivePath !== archivePath) return;
      if (typeof target === 'string') {
        const included = state.selection.some(item => item.id === target);
        return send('selection', '/selection', { id: target, archivePath, selected: selected ?? !included });
      }
      return send('selection', '/selection', { ...target, archivePath });
    });
  }

  function showPreferences() {
    const settings = state.preferences;
    const version = JSON.stringify(settings);
    if (version === priorityVersion) return;
    priorityVersion = version;
    if (document.activeElement !== reserve) reserve.value = settings.reserveGB;
    polarPreset.hidden = settings.polarSide == null;
    polarSide.value = settings.polarSide ?? 'all';
    regions.replaceChildren(...settings.regions.map(({ id, enabled }, index) => {
      const item = document.createElement('li'), controls = document.createElement('div');
      const label = document.createElement('label'), check = document.createElement('input');
      const buttons = document.createElement('div');
      controls.className = 'region';
      buttons.className = 'region-buttons';
      check.type = 'checkbox';
      check.checked = enabled;
      check.addEventListener('change', () => {
        const order = settings.regions.map(entry => entry.id === id ? { id, enabled: check.checked } : entry);
        send('preferences', '/preferences', { ...settings, regions: order });
      });
      label.append(check, ` ${state.regions[id]}`);
      for (const [direction, sign] of [['up', -1], ['down', 1]]) {
        const button = document.createElement('button'), next = index + sign;
        button.type = 'button';
        button.textContent = sign < 0 ? '↑' : '↓';
        button.setAttribute('aria-label', `Move ${state.regions[id]} ${direction}`);
        button.disabled = next < 0 || next >= settings.regions.length;
        button.addEventListener('click', () => {
          const order = [...settings.regions];
          [order[index], order[next]] = [order[next], order[index]];
          send('preferences', '/preferences', { ...settings, regions: order });
        });
        buttons.append(button);
      }
      controls.append(label, buttons);
      item.append(controls);
      return item;
    }));
  }

  function show(result) {
    state = result;
    const external = result.layers.some(layer => layer.phase === 'external');
    const active = result.layers.filter(layer => activePhases.has(layer.phase) || layer.phase === 'external').length;
    const summary = active ? `${active} active ${active === 1 ? 'layer' : 'layers'}` : 'Download original maps into the selected archive.';
    element('download-summary').textContent = summary;
    element('downloads-link').textContent = active ? `Downloads · ${active}` : 'Downloads';
    panel.hidden = element('downloads-link').hidden = false;
    showPreferences();
    result.layers.forEach(showLayer);
    showSelection();
    showQueueCoverage();
    if ((revision !== undefined && result.revision !== revision) || (external && performance.now() - lastCoverageUpdate >= 30000)) {
      lastCoverageUpdate = performance.now();
      window.dispatchEvent(new Event('lunar-archive:download'));
    }
    revision = result.revision;
  }

  function schedule() {
    clearTimeout(timer);
    timer = setTimeout(poll, 1800);
  }

  async function poll() {
    if (pending.size) { schedule(); return; }
    const id = ++requestId;
    try {
      const result = await request('');
      if (id === requestId) show(result);
    } catch (error) {
      if (!panel.hidden) reportError(error);
    } finally { schedule(); }
  }

  async function send(key, path, data) {
    if (pending.has(key)) return;
    pending.add(key);
    const id = ++requestId;
    if (key === 'preferences') {
      regions.inert = true;
      polarSide.disabled = saveReserve.disabled = true;
    } else if (rows.has(key)) {
      const row = rows.get(key);
      row.button.disabled = row.clear.disabled = true;
    }
    if (key === 'selection' || key === 'custom') {
      showLayer(state.layers.find(layer => layer.id === 'custom'));
      showSelection();
    }
    notice.hidden = true;
    try {
      const result = await request(path, data);
      if (id === requestId) show(result);
      else if (key === 'selection' && state.archivePath === result.archivePath) show({ ...state, selection: result.selection });
    } catch (error) {
      reportError(error);
      if (key === 'preferences') priorityVersion = '';
      if (key === 'selection') window.dispatchEvent(new CustomEvent('lunar-archive:selection-error', { detail: error.message }));
    } finally {
      pending.delete(key);
      regions.inert = polarSide.disabled = saveReserve.disabled = pending.has('preferences');
      if (state) show(state);
      schedule();
    }
  }

  reserveForm.addEventListener('submit', event => {
    event.preventDefault();
    if (state) send('preferences', '/preferences', { ...state.preferences, reserveGB: Number(reserve.value) });
  });
  polarSide.addEventListener('change', () => {
    if (state) send('preferences', '/preferences', { ...state.preferences, polarSide: polarSide.value });
  });
  window.addEventListener('lunar-archive:inventory', poll);
  window.addEventListener('lunar-archive:selection-toggle', ({ detail }) => changeSelection(detail));
  poll();
})();
