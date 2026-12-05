// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

(() => {
  if (location.protocol === 'file:') return;
  const element = id => document.getElementById(id);
  const list = element('download-list'), regions = element('regions'), reserve = element('reserve');
  const polarSide = element('polar-side'), polarPreset = element('polar-preset');
  const reserveForm = element('reserve-form'), saveReserve = reserveForm.querySelector('button');
  const notice = element('download-notice'), panel = element('downloads');
  const queuePanel = element('globe-queues'), queueList = element('queue-list');
  const queueFilter = element('queue-filter'), currentList = element('queue-current-list');
  const queueNotice = element('queue-notice'), divider = element('queue-divider'), sizeLabel = element('queue-size');
  const pending = new Set(), rows = new Map();
  const queues = new Map();
  const activePhases = new Set(['scanning', 'running', 'stopping']);
  let state, revision, requestId = 0, priorityVersion = '', timer;
  let selectionVersion = '', coverageVersion = '', selectionEdits = Promise.resolve();
  let orderVersion, orderSnapshot, displayedOrder, displayedQueue;
  let lastCoverageUpdate = performance.now();
  const minRows = Number(divider.getAttribute('aria-valuemin'));
  const maxRows = Number(divider.getAttribute('aria-valuemax'));
  let pageSize = Number(divider.getAttribute('aria-valuenow'));
  let inspectedTile, dragged, dropRow, sizing;
  const savedQueue = lunarArchiveStorage.get('atlas-open-queue');
  let openQueueId = savedQueue === null || typeof savedQueue === 'string' ? savedQueue : 'custom';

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

  function reportError(error, target = notice) {
    target.textContent = error.message || 'The download controls could not be refreshed.';
    target.hidden = false;
  }

  function layerActions(id, name) {
    const actions = document.createElement('div'), button = document.createElement('button');
    const clear = document.createElement('button');
    actions.className = 'download-actions';
    button.type = clear.type = 'button';
    button.addEventListener('click', () => send(id, `/${id}`, { action: button.dataset.action }));
    clear.className = 'clear-queue';
    clear.setAttribute('aria-label', `Clear queue for ${name}`);
    clear.addEventListener('click', () => send(id, `/${id}`, { action: 'clear', archivePath: state.archivePath }));
    actions.append(button, clear);
    return { actions, button, clear };
  }

  function createRow(layer) {
    const row = document.createElement('div'), content = document.createElement('div');
    const name = document.createElement('strong'), count = document.createElement('small');
    const progress = document.createElement('progress'), detail = document.createElement('small');
    const queueLink = document.createElement('a');
    row.className = 'download-row';
    const controls = layerActions(layer.id, layer.name);
    name.textContent = layer.name;
    progress.setAttribute('aria-label', `${layer.name} current file`);
    queueLink.href = '#globe-queues';
    queueLink.textContent = 'View queue';
    queueLink.addEventListener('click', () => {
      openQueue(layer.id);
    });
    const queueLinkLine = document.createElement('small');
    queueLinkLine.append(queueLink);
    content.append(name, count, progress, detail, queueLinkLine);
    row.append(content, controls.actions);
    list.append(row);
    return { ...controls, count, progress, detail, queueLinkLine };
  }

  function showActions(layer, row) {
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
  }

  function showLayer(layer) {
    if (!rows.has(layer.id)) rows.set(layer.id, createRow(layer));
    const row = rows.get(layer.id);
    showActions(layer, row);
    const running = activePhases.has(layer.phase);
    const remaining = layer.remaining ?? layer.total;
    const total = layer.total.toLocaleString();
    if (layer.catalogTotal != null) {
      const count = (value, label) => `${value.toLocaleString()} ${label}`;
      row.count.textContent = [`${layer.downloaded.toLocaleString()} of ${layer.catalogTotal.toLocaleString()} downloaded`,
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
    row.queueLinkLine.hidden = !layer.queueCount;
  }

  function showSelection(layer) {
    const { selection } = state;
    const editable = !activePhases.has(layer.phase) && !pending.has('custom');
    const version = JSON.stringify([state.archivePath, selection, editable, state.polarBands,
      state.polarBandEarthFacing, state.polarBandMinLatitude]);
    if (version === selectionVersion) return;
    selectionVersion = version;
    window.dispatchEvent(new CustomEvent('lunar-archive:selection-state', {
      detail: { archivePath: state.archivePath, keys: selection.map(item => item.id), editable,
        polarBands: state.polarBands, polarBandEarthFacing: state.polarBandEarthFacing,
        polarBandMinLatitude: state.polarBandMinLatitude }
    }));
  }

  function markInspected(id) {
    inspectedTile = id;
    for (const button of queuePanel.querySelectorAll('[data-tile]')) {
      const current = Boolean(id && button.dataset.tile === id);
      button.classList.toggle('is-inspected', current);
      button.setAttribute('aria-current', String(current));
    }
  }

  function inspectTile(id) {
    if (!id) return;
    markInspected(id);
    window.dispatchEvent(new CustomEvent('lunar-archive:inspect-queue-tile', { detail: { archivePath: state.archivePath, id } }));
  }

  function createQueue(id, name) {
    const root = document.createElement('div'), current = document.createElement('button');
    const details = document.createElement('details'), heading = document.createElement('summary');
    const items = document.createElement('ul'), note = document.createElement('p'), pages = document.createElement('div');
    const previous = document.createElement('button'), next = document.createElement('button'), range = document.createElement('span');
    const movers = document.createElement('div'), help = document.createElement('p'), count = document.createElement('span');
    const up = document.createElement('button'), down = document.createElement('button');
    root.className = 'globe-queue';
    current.className = 'queue-current queue-entry';
    current.hidden = true;
    details.name = 'archive-download-queues';
    items.className = 'queue-items';
    note.className = help.className = 'queue-note secondary';
    note.setAttribute('role', 'status');
    pages.className = 'queue-pages';
    movers.className = 'queue-move';
    count.className = range.className = 'secondary';
    current.type = previous.type = next.type = up.type = down.type = 'button';
    previous.textContent = 'Previous';
    next.textContent = 'Next';
    up.textContent = 'Move up';
    down.textContent = 'Move down';
    help.textContent = 'Drag to reorder. Ctrl or Shift selects multiple tiles.';
    movers.hidden = pages.hidden = help.hidden = true;
    pages.append(previous, range, next);
    movers.append(up, count, down);
    const custom = id === 'custom' ? createCustomProgress(name, root) : undefined;
    details.append(heading, help, movers, note, items, pages);
    root.append(details);
    if (custom) queueList.prepend(root);
    else queueList.append(root);
    currentList.append(current);
    const queue = { id, root, current, details, heading, items, note, pages, previous, next, range, custom,
      movers, help, up, down, count, offset: 0, selected: new Set(), waiting: [], controls: new Map() };
    current.addEventListener('click', () => inspectTile(current.dataset.tile));
    details.addEventListener('toggle', () => {
      if (!state) return;
      rememberOpenQueue();
      if (details.open) showQueues();
      else {
        refreshQueueVisibility(queue, state.layers.find(layer => layer.id === id));
        publishQueueOrder();
      }
    });
    previous.addEventListener('click', () => readQueue(queue, queue.back));
    next.addEventListener('click', () => readQueue(queue, queue.forward));
    up.addEventListener('click', () => moveTiles(queue, [...queue.selected], 'up'));
    down.addEventListener('click', () => moveTiles(queue, [...queue.selected], 'down'));
    return queue;
  }

  function createCustomProgress(name, container) {
    const root = document.createElement('div');
    const summary = document.createElement('p'), bytes = document.createElement('p'), detail = document.createElement('p');
    const progress = document.createElement('progress'), file = document.createElement('progress');
    const controls = layerActions('custom', name);
    root.className = 'queue-progress';
    summary.className = bytes.className = detail.className = 'secondary';
    progress.setAttribute('aria-label', 'Custom queue tiles downloaded');
    file.setAttribute('aria-label', 'Current file download progress');
    controls.actions.append(element('pick-mode'));
    root.append(summary, progress, bytes, file, detail, controls.actions, element('picker'));
    container.append(root);
    return { ...controls, summary, progress, bytes, file, detail };
  }

  function showCustomProgress(queue, layer) {
    showActions(layer, queue);
    const counts = [
      `${layer.downloaded.toLocaleString()} of ${layer.catalogTotal.toLocaleString()} tiles downloaded`,
      layer.chosen && `${layer.chosen.toLocaleString()} chosen`,
      layer.queued && `${layer.queued.toLocaleString()} queued`,
      layer.downloading && `${layer.downloading} downloading`,
      layer.unavailable && `${layer.unavailable.toLocaleString()} unavailable`
    ];
    queue.summary.textContent = counts.filter(Boolean).join(' · ');
    queue.progress.max = Math.max(1, layer.catalogTotal);
    queue.progress.value = layer.downloaded;
    queue.bytes.textContent = `${displayBytes(layer.downloadedBytes)} downloaded · about ${displayBytes(layer.bytes)} remaining`;
    const current = layer.archivePath === state.archivePath ? layer.current : undefined;
    queue.file.hidden = !current?.total;
    if (current?.total) {
      queue.file.max = current.total;
      queue.file.value = current.bytes;
    }
    queue.detail.textContent = current ? [current.file,
      current.total ? `${displayBytes(current.bytes)} / ${displayBytes(current.total)}` : displayBytes(current.bytes),
      current.note].filter(Boolean).join(' · ') : layer.detail;
  }

  function fillEntry(button, entry) {
    const name = document.createElement('b'), location = document.createElement('small'), status = document.createElement('small');
    button.dataset.tile = entry.id;
    button.title = entry.name;
    name.textContent = entry.name;
    location.textContent = formatLunarBounds(entry.bounds);
    if (entry.position) {
      const position = document.createElement('span');
      position.className = 'queue-number';
      position.textContent = String(entry.position);
      status.append(position, ` ${entry.status}`);
    } else {
      status.textContent = entry.status;
    }
    button.replaceChildren(name, location, status);
    button.classList.toggle('is-inspected', inspectedTile === entry.id);
    button.setAttribute('aria-current', String(inspectedTile === entry.id));
  }

  function markMoves(queue) {
    const enabled = queue.reorderable && !pending.has(`order:${queue.id}`);
    for (const id of queue.waiting) {
      const button = queue.controls.get(id);
      button.draggable = enabled;
      button.setAttribute('aria-pressed', String(queue.selected.has(id)));
    }
    queue.help.hidden = !queue.reorderable || !queue.waiting.length;
    queue.movers.hidden = queue.help.hidden || !queue.selected.size;
    queue.count.textContent = `${queue.selected.size.toLocaleString()} selected`;
    queue.up.disabled = queue.down.disabled = !enabled;
  }

  function chooseEntry(queue, entry, event) {
    const id = entry.id;
    if (queue.reorderable && queue.waiting.includes(id)) {
      if (event.shiftKey && queue.waiting.includes(queue.anchor)) {
        const first = queue.waiting.indexOf(queue.anchor), last = queue.waiting.indexOf(id);
        queue.selected = new Set(queue.waiting.slice(Math.min(first, last), Math.max(first, last) + 1));
      } else if (event.ctrlKey || event.metaKey) {
        if (queue.selected.has(id)) queue.selected.delete(id);
        else queue.selected.add(id);
        queue.anchor = id;
      } else {
        queue.selected = new Set([id]);
        queue.anchor = id;
      }
      markMoves(queue);
    }
    if (!event.shiftKey && !event.ctrlKey && !event.metaKey) inspectTile(id);
  }

  function moveTiles(queue, ids, placement, anchor) {
    if (!ids.length || !queue.reorderable) return;
    send(`order:${queue.id}`, `/queue/${queue.id}`, { ids, placement, anchor, archivePath: state.archivePath });
  }

  function clearDropMarker() {
    dropRow?.classList.remove('drop-before', 'drop-after');
    dropRow = undefined;
  }

  function dropPlacement(row, event) {
    const box = row.getBoundingClientRect();
    return event.clientY < box.top + box.height / 2 ? 'before' : 'after';
  }

  function queueRow(queue, entry) {
    const row = document.createElement('li'), button = document.createElement('button');
    button.type = 'button';
    button.className = 'queue-entry';
    fillEntry(button, entry);
    button.addEventListener('click', event => chooseEntry(queue, entry, event));
    row.append(button);
    queue.controls.set(entry.id, button);
    if (['Queued', 'Chosen'].includes(entry.status)) {
      queue.waiting.push(entry.id);
      button.addEventListener('dragstart', event => {
        if (!queue.reorderable || pending.has(`order:${queue.id}`)) {
          event.preventDefault();
          return;
        }
        if (!queue.selected.has(entry.id)) {
          queue.selected = new Set([entry.id]);
          queue.anchor = entry.id;
          markMoves(queue);
        }
        dragged = { queue, ids: [...queue.selected] };
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData('text/plain', entry.id);
      });
      row.addEventListener('dragover', event => {
        if (dragged?.queue !== queue || dragged.ids.includes(entry.id)) return;
        event.preventDefault();
        event.dataTransfer.dropEffect = 'move';
        clearDropMarker();
        dropRow = row;
        dropRow.classList.add(`drop-${dropPlacement(row, event)}`);
      });
      row.addEventListener('dragleave', event => {
        if (dropRow === row && !row.contains(event.relatedTarget)) clearDropMarker();
      });
      row.addEventListener('drop', event => {
        if (dragged?.queue !== queue || dragged.ids.includes(entry.id)) return;
        event.preventDefault();
        clearDropMarker();
        moveTiles(queue, dragged.ids, dropPlacement(row, event), entry.id);
      });
    }
    if (queue.id === 'custom') {
      const remove = document.createElement('button');
      remove.type = 'button';
      remove.textContent = 'Remove';
      remove.disabled = !queue.editable;
      remove.setAttribute('aria-label', `Remove ${entry.name}`);
      remove.addEventListener('click', () => removeSelection(queue, entry.id));
      row.append(remove);
    }
    return row;
  }

  function removeSelection(queue, id) {
    queue.selected.delete(id);
    markMoves(queue);
    changeSelection(id, false);
  }

  async function readQueue(queue, offset) {
    const { version, archivePath } = queue;
    const token = Symbol();
    queue.token = token;
    if (!queue.items.childElementCount) queue.note.textContent = 'Reading queue…';
    try {
      const page = await request(`/queue/${queue.id}?offset=${offset}&size=${pageSize}&view=${queueFilter.value}`);
      if (queue.token !== token || archivePath !== state.archivePath || page.archivePath !== archivePath || dragged?.queue === queue) return;
      const focus = document.activeElement?.dataset.tile;
      queue.controls.clear();
      queue.waiting = [];
      queue.items.replaceChildren(...page.items.map(entry => queueRow(queue, entry)));
      if (focus && document.activeElement === document.body) queue.controls.get(focus)?.focus({ preventScroll: true });
      queue.loaded = version;
      queue.offset = page.offset;
      queue.back = Math.max(0, page.offset - page.pageSize);
      queue.forward = page.offset + page.pageSize;
      queue.previous.disabled = page.offset === 0;
      queue.next.disabled = queue.forward >= page.total;
      queue.pages.hidden = page.total <= page.pageSize;
      queue.range.textContent = `${(page.offset + 1).toLocaleString()}–${(page.offset + page.items.length).toLocaleString()} of ${page.total.toLocaleString()}`;
      queue.note.textContent = page.total ? '' : queueFilter.value === 'all' ? 'No tiles in this queue.' : 'No tiles match this filter.';
      markMoves(queue);
    } catch (error) {
      if (queue.token === token) queue.note.textContent = error.message || 'The queue could not be read.';
    } finally {
      if (queue.token === token) queue.token = undefined;
    }
  }

  function refreshQueueVisibility(queue, layer) {
    queue.root.hidden = !(queue.custom || layer.queueCount);
  }

  function openQueue(id) {
    const layer = state?.layers.find(layer => layer.id === id);
    if (!layer) return;
    if (!queues.has(id)) queues.set(id, createQueue(layer.id, layer.name));
    queues.get(id).details.open = true;
    rememberOpenQueue();
    showQueues();
  }

  function rememberOpenQueue() {
    const open = [...queues.values()].find(queue => queue.details.open)?.id;
    if (open === undefined && !queues.has(openQueueId)) return;
    const id = open ?? null;
    if (id === openQueueId) return;
    openQueueId = id;
    lunarArchiveStorage.set('atlas-open-queue', id);
  }

  function showQueues() {
    for (const layer of state.layers) {
      if (layer.id === 'custom' || layer.queueCount || layer.currentTile) {
        if (!queues.has(layer.id)) queues.set(layer.id, createQueue(layer.id, layer.name));
      }
      const queue = queues.get(layer.id);
      if (!queue) continue;
      if (queue.archivePath !== state.archivePath) {
        queue.archivePath = state.archivePath;
        queue.offset = 0;
        queue.token = undefined;
        queue.selected.clear();
        queue.anchor = undefined;
        queue.items.replaceChildren();
        queue.controls.clear();
        queue.waiting = [];
        queue.note.textContent = '';
        queue.pages.hidden = true;
        queue.details.open = layer.id === openQueueId;
      }
      refreshQueueVisibility(queue, layer);
      const current = layer.archivePath === state.archivePath ? layer.currentTile : undefined;
      queue.current.hidden = !current;
      if (current && queue.current.dataset.tile !== current.id) {
        fillEntry(queue.current, { ...current, status: `Downloading · ${layer.name}` });
      }
      if (current) queue.selected.delete(current.id);
      queue.heading.textContent = `${layer.name} · ${layer.viewCount.toLocaleString()}`;
      const busyElsewhere = activePhases.has(layer.phase) && layer.archivePath !== state.archivePath;
      queue.reorderable = !busyElsewhere && !['scanning', 'stopping', 'external'].includes(layer.phase);
      queue.editable = !!queue.custom && !activePhases.has(layer.phase) && !pending.has('custom');
      if (queue.custom) showCustomProgress(queue.custom, layer);
      const version = JSON.stringify([state.archivePath, layer.viewCount, layer.queueCount, current?.id, layer.phase,
        state.revision, state.orderRevision, pageSize, queueFilter.value, priorityVersion, layer.unavailableKeys?.length,
        queue.custom ? selectionVersion : '']);
      if (queue.version !== version) {
        queue.version = version;
        queue.token = undefined;
      }
      markMoves(queue);
      if (!queue.root.hidden && queue.details.open && queue.loaded !== version && !queue.token && dragged?.queue !== queue) {
        readQueue(queue, queue.offset);
      }
    }
    queuePanel.hidden = divider.hidden = false;
    publishQueueOrder();
  }

  function resizeQueueList(value) {
    const size = Math.max(minRows, Math.min(maxRows, value));
    if (size === pageSize) return;
    pageSize = size;
    divider.setAttribute('aria-valuenow', size);
    divider.setAttribute('aria-valuetext', `${size} rows per page`);
    sizeLabel.textContent = `${size} rows per page`;
    lunarArchiveStorage.set('atlas-queue-size', size);
    for (const queue of queues.values()) queue.offset = Math.floor(queue.offset / size) * size;
    if (state) showQueues();
  }

  function showQueueCoverage() {
    const layers = state.layers.filter(layer => layer.archivePath === state.archivePath);
    const detail = {
      archivePath: state.archivePath,
      regions: ['global', ...state.preferences.regions.filter(region => region.enabled).map(region => region.id)],
      polarSide: state.preferences.polarSide,
      groups: layers.filter(layer => layer.id !== 'custom' && layer.queueCount).map(layer => layer.id),
      transfers: layers.filter(layer => layer.currentProduct).map(layer => [layer.id, layer.currentProduct]),
      unavailable: layers.filter(layer => layer.unavailableKeys?.length).map(layer => [layer.id, layer.unavailableKeys])
    };
    const version = JSON.stringify(detail);
    if (version === coverageVersion) return;
    coverageVersion = version;
    window.dispatchEvent(new CustomEvent('lunar-archive:queue-coverage', { detail }));
  }

  function publishQueueOrder() {
    if (orderSnapshot?.archivePath !== state.archivePath) return;
    const preferred = [...queues.values()].find(queue => queue.details.open && !queue.root.hidden)?.id;
    if (displayedOrder === orderSnapshot && displayedQueue === preferred) return;
    displayedOrder = orderSnapshot;
    displayedQueue = preferred;
    window.dispatchEvent(new CustomEvent('lunar-archive:queue-order', { detail: { ...orderSnapshot, preferred } }));
  }

  async function refreshQueueOrders() {
    const { archivePath, revision, orderRevision, layers } = state;
    const version = JSON.stringify([archivePath, revision, orderRevision, coverageVersion, selectionVersion, priorityVersion]);
    if (version === orderVersion) return;
    orderVersion = version;
    const hasQueue = layers.some(layer => layer.viewCount &&
      (layer.id === 'custom' || layer.archivePath === archivePath));
    try {
      const snapshot = hasQueue ? await request('/order') : { archivePath, queues: {} };
      if (version !== orderVersion || snapshot.archivePath !== state.archivePath) return;
      orderSnapshot = snapshot;
      publishQueueOrder();
    } catch (error) {
      if (version === orderVersion) orderVersion = undefined;
    }
  }

  function changeSelection(target, selected) {
    const { settled, ...edit } = typeof target === 'string' ? {} : target;
    const archivePath = edit.archivePath ?? state?.archivePath;
    selectionEdits = selectionEdits.then(async () => {
      try {
        if (!archivePath || state.archivePath !== archivePath) return;
        if (typeof target === 'string') {
          const included = state.selection.some(item => item.id === target);
          await send('selection', '/selection', { id: target, archivePath, selected: selected ?? !included });
        } else {
          await send('selection', '/selection', { ...edit, archivePath });
        }
      } finally {
        settled?.();
      }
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
    if (state?.archivePath !== result.archivePath) markInspected(undefined);
    state = result;
    if (openQueueId !== null && !result.layers.some(layer => layer.id === openQueueId)) openQueueId = 'custom';
    const external = result.layers.some(layer => layer.phase === 'external');
    const sources = result.layers.filter(layer => layer.id !== 'custom');
    const active = sources.filter(layer => activePhases.has(layer.phase) || layer.phase === 'external').length;
    const summary = active ? `${active} active ${active === 1 ? 'layer' : 'layers'}` : 'No active catalogue downloads.';
    element('download-summary').textContent = summary;
    element('downloads-link').textContent = active ? `Layer Status · ${active}` : 'Layer Status';
    panel.hidden = element('downloads-link').hidden = false;
    showPreferences();
    sources.forEach(showLayer);
    showSelection(result.layers.find(layer => layer.id === 'custom'));
    showQueues();
    showQueueCoverage();
    refreshQueueOrders();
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
    const ordering = key.startsWith('order:');
    const message = (ordering || key === 'custom' || key === 'selection') ? queueNotice : notice;
    if (key === 'preferences') {
      regions.inert = true;
      polarSide.disabled = saveReserve.disabled = true;
    } else if (rows.has(key)) {
      const row = rows.get(key);
      row.button.disabled = row.clear.disabled = true;
    }
    if (key === 'selection' || key === 'custom') {
      const custom = state.layers.find(layer => layer.id === 'custom');
      showSelection(custom);
      showQueues();
    }
    if (ordering) markMoves(queues.get(key.slice('order:'.length)));
    message.hidden = true;
    try {
      const result = await request(path, data);
      if (id === requestId) show(result);
      else if (key === 'selection' && state.archivePath === result.archivePath) show({ ...state, selection: result.selection });
    } catch (error) {
      reportError(error, message);
      if (ordering) {
        const queue = queues.get(key.slice('order:'.length));
        queue.selected.clear();
        queue.loaded = undefined;
      }
      if (key === 'preferences') priorityVersion = '';
      if (key === 'selection') window.dispatchEvent(new CustomEvent('lunar-archive:selection-error', { detail: error.message }));
    } finally {
      pending.delete(key);
      regions.inert = polarSide.disabled = saveReserve.disabled = pending.has('preferences');
      if (state) show(state);
      schedule();
    }
  }

  const savedFilter = lunarArchiveStorage.get('atlas-queue-filter');
  if ([...queueFilter.options].some(option => option.value === savedFilter)) queueFilter.value = savedFilter;
  queueFilter.addEventListener('change', () => {
    lunarArchiveStorage.set('atlas-queue-filter', queueFilter.value);
    for (const queue of queues.values()) {
      queue.offset = 0;
      queue.selected.clear();
      queue.anchor = undefined;
    }
    if (state) showQueues();
  });
  queueList.addEventListener('dragend', () => {
    clearDropMarker();
    dragged = undefined;
    showQueues();
  });
  divider.addEventListener('pointerdown', event => {
    if (event.button !== 0 || sizing) return;
    event.preventDefault();
    const row = queueList.querySelector('details[open] .queue-entry');
    const height = row ? row.getBoundingClientRect().height + 3 : 55;
    sizing = { id: event.pointerId, y: event.pageY, size: pageSize, height };
    divider.focus({ preventScroll: true });
    divider.setPointerCapture(event.pointerId);
  });
  window.addEventListener('pointermove', event => {
    if (sizing?.id === event.pointerId) resizeQueueList(sizing.size + Math.round((event.pageY - sizing.y) / sizing.height));
  });
  for (const type of ['pointerup', 'pointercancel', 'lostpointercapture']) {
    window.addEventListener(type, event => {
      if (sizing?.id === event.pointerId) sizing = undefined;
    });
  }
  divider.addEventListener('keydown', event => {
    const steps = { ArrowUp: pageSize - 1, ArrowDown: pageSize + 1, Home: minRows, End: maxRows };
    if (!Object.hasOwn(steps, event.key)) return;
    event.preventDefault();
    resizeQueueList(steps[event.key]);
  });
  const savedSize = lunarArchiveStorage.get('atlas-queue-size');
  if (Number.isInteger(savedSize) && savedSize >= minRows && savedSize <= maxRows) resizeQueueList(savedSize);
  element('selection-link').addEventListener('click', () => openQueue('custom'));
  element('downloads-link').addEventListener('click', () => { panel.open = true; });
  window.addEventListener('lunar-archive:globe-selection', ({ detail }) => {
    if (detail.archivePath === state?.archivePath && detail.id !== inspectedTile) markInspected(detail.id);
  });
  reserveForm.addEventListener('submit', event => {
    event.preventDefault();
    if (state) send('preferences', '/preferences', { ...state.preferences, reserveGB: Number(reserve.value) });
  });
  polarSide.addEventListener('change', () => {
    if (state) send('preferences', '/preferences', { ...state.preferences, polarSide: polarSide.value });
  });
  window.addEventListener('lunar-archive:inventory', poll);
  window.addEventListener('lunar-archive:selection-toggle', ({ detail }) => changeSelection(detail));
  window.addEventListener('pagehide', rememberOpenQueue);
  poll();
})();
