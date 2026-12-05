// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

(() => {
  if (location.protocol === 'file:') return;
  const element = id => document.getElementById(id);
  const list = element('download-list'), regions = element('regions'), reserve = element('reserve');
  const reserveForm = element('reserve-form'), saveReserve = reserveForm.querySelector('button');
  const notice = element('download-notice'), panel = element('downloads');
  const pending = new Set(), rows = new Map();
  const activePhases = new Set(['scanning', 'running', 'stopping']);
  let state, revision, requestId = 0, priorityVersion = '', timer;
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
    const button = document.createElement('button');
    row.className = 'download-row';
    name.textContent = layer.name;
    button.type = 'button';
    button.addEventListener('click', () => send(layer.id, `/${layer.id}`, { action: button.dataset.action }));
    progress.setAttribute('aria-label', `${layer.name} current file`);
    content.append(name, count, progress, detail);
    row.append(content, button);
    list.append(row);
    return { count, progress, detail, button };
  }

  function showLayer(layer) {
    if (!rows.has(layer.id)) rows.set(layer.id, createRow(layer));
    const row = rows.get(layer.id);
    const running = activePhases.has(layer.phase);
    const action = running ? 'stop' : layer.phase === 'paused' ? 'resume' : 'start';
    const text = layer.phase === 'external' ? 'PowerShell' : layer.phase === 'complete' ? 'Complete' :
      layer.phase === 'stopping' ? 'Stopping…' : action[0].toUpperCase() + action.slice(1);
    row.button.dataset.action = action;
    row.button.textContent = text;
    row.button.setAttribute('aria-label', `${text} ${layer.name}`);
    row.button.disabled = pending.has(layer.id) || ['complete', 'external', 'stopping'].includes(layer.phase)
      || (!running && layer.total === 0);
    const total = layer.total.toLocaleString();
    row.count.textContent = layer.completed == null ? `${total} selected · up to ${displayBytes(layer.bytes)}` :
      `${layer.completed.toLocaleString()} of ${total} saved${layer.unavailable ? ` · ${layer.unavailable.toLocaleString()} unavailable` : ''}`;
    const current = layer.current;
    row.progress.hidden = !current?.total;
    if (current?.total) {
      row.progress.max = current.total;
      row.progress.value = current.bytes;
    }
    const detail = current ? [state.regions[layer.region], current.file,
      current.total ? `${displayBytes(current.bytes)} / ${displayBytes(current.total)}` : displayBytes(current.bytes),
      current.note].filter(Boolean).join(' · ') : layer.detail;
    const otherFolder = running && layer.archivePath !== element('archive-path').value;
    row.detail.textContent = otherFolder ? `${detail} · ${layer.archivePath}` : detail;
  }

  function showPreferences() {
    const settings = state.preferences;
    const version = JSON.stringify(settings);
    if (version === priorityVersion) return;
    priorityVersion = version;
    if (document.activeElement !== reserve) reserve.value = settings.reserveGB;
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
        send('preferences', '/preferences', { regions: order, reserveGB: settings.reserveGB });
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
          send('preferences', '/preferences', { regions: order, reserveGB: settings.reserveGB });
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
      saveReserve.disabled = true;
    } else if (rows.has(key)) rows.get(key).button.disabled = true;
    notice.hidden = true;
    try {
      const result = await request(path, data);
      if (id === requestId) show(result);
    } catch (error) {
      reportError(error);
      if (key === 'preferences') priorityVersion = '';
    } finally {
      pending.delete(key);
      regions.inert = saveReserve.disabled = pending.has('preferences');
      if (state) show(state);
      schedule();
    }
  }

  reserveForm.addEventListener('submit', event => {
    event.preventDefault();
    if (state) send('preferences', '/preferences', { regions: state.preferences.regions, reserveGB: Number(reserve.value) });
  });
  window.addEventListener('lunar-archive:location', poll);
  poll();
})();
