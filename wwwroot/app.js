'use strict';
const $ = id => document.getElementById(id);
const expressions = {
  identity: 'λx.x', true: 'λx.λy.x', church: '2',
  s: 'λx.λy.λz.(x z) (y z)', y: 'λf.(λx.f (x x)) (λx.f (x x))', free: 'λx.x y',
  add: '+ 2 3', negative: '-3', grouping: '+ 2 (* 3 4)', quotient: '/ 4 2', square: '(λx.* x x) 5', power: '^ 2 3',
  higher: '+ * *', operatorAdd: '+', operatorMultiply: '*'
};
let svgText = '', diagram = null, zoom = 1, width = 220, height = 200, revision = 0;
let pending = null, playback = null;
let finalExpression = '', savedEntries = [];
const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
function status(text, error = false) {
  $('status').textContent = text;
  $('status').classList.toggle('error', error);
}
function setZoom(value) {
  if (!Number.isFinite(value) || value <= 0) return;
  zoom = Math.min(4, value);
  if (diagram) { diagram.style.width = `${width * zoom}px`; diagram.style.height = `${height * zoom}px`; }
  $('zoom-value').value = Number((zoom * 100).toPrecision(6));
  $('zoom-out').disabled = false;
  $('zoom-in').disabled = zoom >= 4;
}
function fit() {
  if (!diagram) return;
  setZoom(Math.min(2, ($('viewport').clientWidth - 90) / width, ($('viewport').clientHeight - 140) / height));
}
function checkAbort(signal) {
  if (signal.aborted) throw new DOMException('Playback cancelled.', 'AbortError');
}
function wait(milliseconds, signal) {
  return new Promise((resolve, reject) => {
    if (signal.aborted) { reject(new DOMException('Playback cancelled.', 'AbortError')); return; }
    const finish = () => { signal.removeEventListener('abort', abort); resolve(); };
    const timer = setTimeout(finish, milliseconds);
    const abort = () => { clearTimeout(timer); signal.removeEventListener('abort', abort); reject(new DOMException('Playback cancelled.', 'AbortError')); };
    signal.addEventListener('abort', abort, { once: true });
  });
}
async function advance(state, signal) {
  // Read/display one frame at a time. No reductions are dropped at fast pace.
  let remaining = Number($('playback-speed').value) * 0.25;
  while (remaining > 0 || state.paused) {
    checkAbort(signal);
    if (state.paused && state.credits > 0) { state.credits--; state.singleStep = true; return; }
    await wait(40, signal);
    if (!state.paused) remaining -= 40;
  }
}
function parseDiagram(text) {
  const parsed = new DOMParser().parseFromString(text, 'image/svg+xml');
  const root = parsed.documentElement;
  if (root.localName !== 'svg' || parsed.querySelector('parsererror')) throw new Error('The server returned an invalid diagram.');
  return document.importNode(root, true);
}
function showDiagram(text) {
  const root = parseDiagram(text);
  svgText = text; diagram = document.importNode(root, true);
  [, , width, height] = root.getAttribute('viewBox').split(' ').map(Number);
  $('diagram-stage').replaceChildren(diagram);
  $('stroke-count').textContent = root.querySelectorAll('line').length;
  $('free-count').textContent = root.querySelectorAll('text').length;
  fit();
}
// Paths identify occurrences, not object identities: duplicated arguments may
// share a C# object but still need separate destinations on the screen.
function sourceNode(node, part, motion) {
  if (part === 'output') return 'r';
  const body = motion.redex + 'fb';
  for (const target of motion.targets) {
    const destination = motion.redex + target.slice(body.length);
    if (node.startsWith(destination)) return motion.redex + 'a' + node.slice(destination.length);
  }
  return node.startsWith(motion.redex) ? body + node.slice(motion.redex.length) : node;
}
async function animateReduction(result, state, signal) {
  if (!diagram || !result.motion || reducedMotion.matches) { showDiagram(result.svg); return; }
  checkAbort(signal);
  const oldSvg = svgText, previous = diagram, next = parseDiagram(result.svg), motion = result.motion;
  const destinationLayout = [...next.querySelectorAll('line[data-node]')].map(line => ({ node: line.dataset.node, x: Number(line.getAttribute('x1')), y: Number(line.getAttribute('y2')) }));
  const oldSize = previous.viewBox.baseVal, newSize = next.viewBox.baseVal;
  const startWidth = oldSize.width, startHeight = oldSize.height;
  const endWidth = newSize.width, endHeight = newSize.height;
  const startZoom = zoom;
  const endZoom = Math.min(2, ($('viewport').clientWidth - 90) / endWidth, ($('viewport').clientHeight - 140) / endHeight);
  const oldElements = new Map();
  previous.querySelectorAll('[data-node]').forEach(element => oldElements.set(`${element.dataset.node}:${element.dataset.part}`, element));
  const used = new Set(), tracks = [];
  function track(element, source, transported = false, leaving = false) {
    const attrs = element.localName === 'line' ? ['x1', 'y1', 'x2', 'y2'] : ['x', 'y'];
    const end = attrs.map(attr => Number(element.getAttribute(attr)));
    const start = source ? attrs.map(attr => Number(source.getAttribute(attr))) : end;
    tracks.push({ element, attrs, start, end, entering: !source, transported, leaving });
    attrs.forEach((attr, index) => element.setAttribute(attr, start[index]));
  }
  next.querySelectorAll('[data-node]').forEach(element => {
    const node = sourceNode(element.dataset.node, element.dataset.part, motion);
    const key = `${node}:${element.dataset.part}`, source = oldElements.get(key);
    if (source) used.add(key);
    const transported = node.startsWith(motion.redex + 'a') && element.dataset.part !== 'output';
    if (transported) element.classList.add('substitution-copy');
    track(element, source, transported);
  });
  // Removed binders/applicators fold away; an unused argument visibly disappears.
  const ghosts = document.createElementNS('http://www.w3.org/2000/svg', 'g');
  ghosts.setAttribute('stroke', '#800020'); ghosts.setAttribute('fill', '#ffffff');
  ghosts.setAttribute('stroke-width', '2.5'); next.append(ghosts);
  oldElements.forEach((element, key) => {
    if (used.has(key)) return;
    const clone = element.cloneNode(true); ghosts.append(clone);
    track(clone, element, false, true);
  });
  // A dashed flight path makes each semantic substitution destination explicit.
  const routes = document.createElementNS('http://www.w3.org/2000/svg', 'g');
  next.insertBefore(routes, next.querySelector('g'));
  const argumentLines = [...previous.querySelectorAll('line[data-node]')].filter(line => line.dataset.node.startsWith(motion.redex + 'a'));
  if (argumentLines.length) {
    const sx = Math.min(...argumentLines.map(line => Number(line.getAttribute('x1'))));
    const sy = Math.max(...argumentLines.map(line => Number(line.getAttribute('y2'))));
    motion.targets.forEach(target => {
      const destination = motion.redex + target.slice((motion.redex + 'fb').length);
      const lines = destinationLayout.filter(line => line.node.startsWith(destination));
      if (!lines.length) return;
      const tx = Math.min(...lines.map(line => line.x));
      const ty = Math.max(...lines.map(line => line.y));
      const path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
      path.setAttribute('class', 'substitution-trail');
      path.setAttribute('d', `M ${sx} ${sy} Q ${(sx + tx) / 2} ${Math.min(sy, ty) - 45} ${tx} ${ty}`);
      routes.append(path);
    });
  }
  diagram = next; $('diagram-stage').replaceChildren(next);
  state.inMotion = true;
  $('projection-mode').textContent = motion.targets.length ? `SUBSTITUTE ${motion.parameter} / ${motion.targets.length} DESTINATION${motion.targets.length === 1 ? '' : 'S'}` : `DISCARD UNUSED ARGUMENT / ${motion.parameter}`;
  try {
    await new Promise((resolve, reject) => {
      let progress = 0, last = performance.now(), request;
      const abort = () => { cancelAnimationFrame(request); signal.removeEventListener('abort', abort); reject(new DOMException('Playback cancelled.', 'AbortError')); };
      signal.addEventListener('abort', abort, { once: true });
      function tick(now) {
        if (signal.aborted) { abort(); return; }
        const delta = Math.min(50, now - last); last = now;
        if (!state.paused || state.singleStep) progress = Math.min(1, progress + delta / (Number($('playback-speed').value) * 0.75));
        const t = progress * progress * (3 - 2 * progress);
        tracks.forEach(item => {
          const arc = item.transported ? -30 * Math.sin(Math.PI * t) : 0;
          item.attrs.forEach((attr, index) => item.element.setAttribute(attr, item.start[index] + (item.end[index] - item.start[index]) * t + (attr[0] === 'y' ? arc : 0)));
          item.element.setAttribute('opacity', item.leaving ? 1 - t : item.entering ? t : 1);
        });
        routes.setAttribute('opacity', Math.sin(Math.PI * t));
        next.setAttribute('viewBox', `0 0 ${startWidth + (endWidth - startWidth) * t} ${startHeight + (endHeight - startHeight) * t}`);
        next.style.width = `${startWidth * startZoom + (endWidth * endZoom - startWidth * startZoom) * t}px`;
        next.style.height = `${startHeight * startZoom + (endHeight * endZoom - startHeight * startZoom) * t}px`;
        if (progress < 1) request = requestAnimationFrame(tick);
        else { signal.removeEventListener('abort', abort); resolve(); }
      }
      request = requestAnimationFrame(tick);
    });
    checkAbort(signal); showDiagram(result.svg);
  } catch (error) {
    if (diagram === next) showDiagram(oldSvg);
    throw error;
  } finally { state.inMotion = false; state.singleStep = false; }
}
function invalidate() {
  clearFinal();
  revision++;
  if (pending) pending.abort();
  $('export').disabled = true;
  $('evaluation-result').hidden = true;
  $('playback-controls').hidden = true;
  $('view-state').textContent = 'INPUT CHANGED';
  $('expression').removeAttribute('aria-invalid');
  document.querySelectorAll('[data-preset]').forEach(button => {
    const active = expressions[button.dataset.preset] === $('expression').value;
    button.classList.toggle('active', active); button.setAttribute('aria-pressed', String(active));
  });
  status('Expression changed. Generate to update the viewport.');
}
async function play(response, state, version, signal) {
  if (!response.body) throw new Error('Streaming is unavailable in this browser.');
  const reader = response.body.getReader(), decoder = new TextDecoder();
  let buffer = '', complete = false, expectedStep = 0;
  async function frame(line) {
    checkAbort(signal);
    if (version !== revision) throw new DOMException('Stale playback.', 'AbortError');
    if (!line.trim()) return;
    const result = JSON.parse(line);
    if (complete) throw new Error('Unexpected data after evaluation completed.');
    if (result.type === 'error') throw new Error(result.message);
    if (result.type === 'step') {
      if (result.steps !== expectedStep) throw new Error('An evaluation step is missing. Please retry.');
      if (expectedStep > 0) await advance(state, signal);
      checkAbort(signal);
      if (expectedStep > 0) await animateReduction(result, state, signal);
      else showDiagram(result.svg);
      expectedStep++;
      $('step-number').value = `STEP ${result.steps}`;
      $('view-state').textContent = state.paused ? 'PAUSED' : 'REDUCING';
      $('projection-mode').textContent = `BETA REDUCTION / STEP ${result.steps}`;
      $('result-heading').textContent = result.steps === 0 ? 'INITIAL EXPRESSION // STEP 0' : `REDUCTION // STEP ${result.steps}`;
      $('numeric-result').textContent = 'Evaluation in progress — intermediate expression.';
      $('normal-form').textContent = result.expression;
      $('evaluation-result').hidden = false;
      status(`Beta reduction ${result.steps}. ${state.paused ? 'Paused; use Step or Resume.' : 'Playing every substitution.'}`);
    } else if (result.type === 'complete') {
      if (result.steps !== expectedStep - 1) throw new Error('The evaluation trace is incomplete.');
      complete = true;
      $('view-state').textContent = 'COMPLETE';
      $('projection-mode').textContent = 'RESULT / NORMAL FORM';
      $('result-heading').textContent = `NORMAL FORM // ${result.betaSteps} BETA REDUCTIONS`;
      $('numeric-result').textContent = result.value === null ? 'FUNCTION RESULT — the lambda term below is ready to use.' : `${result.value.includes('/') ? 'ENCODED FRACTION' : 'INTEGER RESULT'}: ${result.value}`;
      $('export').disabled = false;
      finalExpression = $('normal-form').textContent;
      $('copy-result').disabled = false;
      $('save-result-option').disabled = false;
      status(`Evaluation complete: ${result.betaSteps} beta reductions.${result.value === null ? ' Result is a lambda function.' : ` Result: ${result.value}.`}`);
    } else throw new Error('Unknown evaluation event.');
  }
  try {
    while (true) {
      const chunk = await reader.read();
      buffer += decoder.decode(chunk.value || new Uint8Array(), { stream: !chunk.done });
      let newline;
      while ((newline = buffer.indexOf('\n')) !== -1) {
        const line = buffer.slice(0, newline); buffer = buffer.slice(newline + 1);
        await frame(line);
      }
      if (chunk.done) break;
    }
    if (buffer.trim()) await frame(buffer);
    if (!complete) throw new Error('Evaluation connection ended before completion.');
  } finally {
    try { await reader.cancel(); } catch (_) { /* Already closed/aborted. */ }
    reader.releaseLock();
  }
}
async function render(evaluate = false) {
  if (location.protocol === 'file:') return;
  if (pending) pending.abort();
  clearFinal();
  const controller = new AbortController(); pending = controller;
  const state = { paused: false, credits: 0, inMotion: false, singleStep: false }; playback = evaluate ? state : null;
  const version = ++revision;
  $('draw').disabled = true; $('evaluate').disabled = true; $('export').disabled = true;
  $('evaluation-result').hidden = true;
  $('playback-controls').hidden = !evaluate;
  $('pause').textContent = 'PAUSE'; $('step-number').value = 'STEP 0';
  $('view-state').textContent = evaluate ? 'EVALUATING' : 'GENERATING';
  status(evaluate ? 'Starting expression playback…' : 'Mapping expression…');
  let hasResponse = false;
  try {
    const response = await fetch(evaluate ? '/api/evaluate/stream' : '/api/diagram', {
      method: 'POST', headers: { 'Content-Type': 'text/plain; charset=utf-8' },
      body: $('expression').value, signal: controller.signal
    });
    if (!response.ok) throw new Error(await response.text() || 'Could not process the expression.');
    hasResponse = true;
    if (evaluate) { await play(response, state, version, controller.signal); }
    else {
      const text = await response.text();
      checkAbort(controller.signal);
      if (version !== revision) return;
      showDiagram(text);
      $('expression').removeAttribute('aria-invalid');
      $('view-state').textContent = 'RENDERED'; $('export').disabled = false;
      $('projection-mode').textContent = 'INPUT / STRUCTURAL VIEW';
      status('Diagram ready. Explore the connections, or export your vector.');
    }
  } catch (error) {
    if (version !== revision) return;
    if (error.name === 'AbortError') {
      $('view-state').textContent = 'STOPPED';
      $('numeric-result').textContent = 'Stopped — this is an intermediate expression, not a final result.';
      status('Playback stopped. Evaluate to restart from the input.');
    } else {
      $('view-state').textContent = hasResponse ? 'EVALUATION STOPPED' : 'CHECK INPUT';
      if (!hasResponse) $('expression').setAttribute('aria-invalid', 'true');
      $('numeric-result').textContent = 'Evaluation did not complete. The displayed step is not a final result.';
      status(error instanceof TypeError ? 'Connection lost. Make sure the C# server is running, then try again.' : error.message, true);
    }
  } finally {
    if (pending === controller) {
      pending = null; playback = null;
      $('draw').disabled = false; $('evaluate').disabled = false;
      $('playback-controls').hidden = true;
    }
  }
}
$('expression-form').addEventListener('submit', event => { event.preventDefault(); render(); });
$('evaluate').addEventListener('click', () => render(true));
$('pause').addEventListener('click', () => {
  if (!playback) return;
  playback.paused = !playback.paused; playback.credits = 0;
  playback.singleStep = false;
  $('pause').textContent = playback.paused ? 'RESUME' : 'PAUSE';
  $('view-state').textContent = playback.paused ? 'PAUSED' : 'REDUCING';
  status(playback.paused ? 'Playback paused. Use Step for one reduction, or Resume.' : 'Playing every reduction.');
});
$('next-step').addEventListener('click', () => {
  if (!playback) return;
  playback.paused = true;
  if (playback.inMotion) playback.singleStep = true;
  else playback.credits++;
  $('pause').textContent = 'RESUME';
});
$('stop').addEventListener('click', () => { if (pending) pending.abort(); });
$('quit-app').addEventListener('click', async () => {
  if (location.protocol === 'file:') return;
  if (pending) pending.abort();
  $('quit-app').disabled = true;
  try {
    const response = await fetch('/api/shutdown', { method: 'POST', body: '' });
    if (!response.ok) throw new Error('Could not close the app.');
    revision++;
    $('draw').disabled = true; $('evaluate').disabled = true; $('export').disabled = true;
    $('view-state').textContent = 'OFFLINE'; $('playback-controls').hidden = true;
    status('App closed. You can close this browser tab.');
  } catch (error) { status(error.message, true); $('quit-app').disabled = false; }
});
$('expression').addEventListener('input', invalidate);
$('expression').addEventListener('keydown', event => { if ((event.ctrlKey || event.metaKey) && event.key === 'Enter') { event.preventDefault(); render(); } });
$('insert-lambda').addEventListener('click', () => {
  const input = $('expression');
  input.setRangeText('λ', input.selectionStart, input.selectionEnd, 'end'); input.focus(); invalidate();
});
$('presets').addEventListener('click', event => {
  const button = event.target.closest('[data-preset]'); if (!button) return;
  $('expression').value = expressions[button.dataset.preset]; invalidate(); render();
});
$('zoom-in').addEventListener('click', () => setZoom(zoom * 1.25));
$('zoom-out').addEventListener('click', () => setZoom(zoom / 1.25));
$('zoom-value').addEventListener('change', () => {
  const value = Number($('zoom-value').value);
  if (!Number.isFinite(value) || value <= 0) { status('Enter a zoom percentage greater than zero.', true); setZoom(zoom); return; }
  setZoom(value / 100);
});
$('fit').addEventListener('click', fit);
$('export').addEventListener('click', () => {
  if (!svgText || $('export').disabled) return;
  const url = URL.createObjectURL(new Blob([svgText], { type: 'image/svg+xml' }));
  const link = document.createElement('a'); link.href = url; link.download = 'lambda-diagram.svg';
  document.body.append(link); link.click(); link.remove(); setTimeout(() => URL.revokeObjectURL(url), 1000);
  status('SVG exported.');
});
function clearFinal() {
  finalExpression = '';
  $('copy-result').disabled = true; $('copy-result').textContent = 'COPY EXPRESSION';
  $('save-result-option').disabled = true;
  if ($('save-source').value === 'result') $('save-source').value = 'input';
}
async function copyText(text) {
  try { if (navigator.clipboard && navigator.clipboard.writeText) { await navigator.clipboard.writeText(text); return; } } catch (_) { /* Try the selection-based browser fallback. */ }
  const field = document.createElement('textarea'); field.value = text; field.readOnly = true;
  field.style.position = 'fixed'; field.style.left = '-9999px'; document.body.append(field); field.select();
  let copied = false;
  try { copied = document.execCommand('copy'); } finally { field.remove(); $('copy-result').focus(); }
  if (!copied) throw new Error('Copy was blocked by your browser. Select the final expression and copy it manually.');
}
$('copy-result').addEventListener('click', async () => {
  if (!finalExpression || $('copy-result').disabled) return;
  try { await copyText(finalExpression); $('copy-result').textContent = 'COPIED'; status('Final lambda expression copied.'); }
  catch (error) { status(error.message, true); }
});
function savedStatus(text, error = false) { $('saved-status').textContent = text; $('saved-status').classList.toggle('error', error); }
function updateSaveLabel() {
  $('save-expression').textContent = savedEntries.some(entry => entry.name === $('expression-name').value.trim()) ? 'UPDATE NAME' : 'SAVE NAME';
}
function showSaved(entries) {
  savedEntries = entries; $('saved-list').replaceChildren();
  if (!entries.length) { const hint = document.createElement('p'); hint.className = 'saved-hint'; hint.textContent = 'No saved expressions yet.'; $('saved-list').append(hint); }
  for (const entry of entries) {
    const row = document.createElement('div'); row.className = 'saved-item';
    const load = document.createElement('button'); load.type = 'button'; load.className = 'saved-load'; load.textContent = entry.name; load.title = entry.expression.slice(0, 160);
    load.addEventListener('click', () => { $('expression').value = entry.name; invalidate(); render(); });
    const remove = document.createElement('button'); remove.type = 'button'; remove.className = 'saved-delete'; remove.textContent = '×'; remove.setAttribute('aria-label', `Delete saved expression ${entry.name}`);
    remove.addEventListener('click', async () => {
      remove.disabled = true;
      try { showSaved(await savedRequest('/api/expressions/delete', { name: entry.name })); savedStatus(`Deleted ${entry.name}.`); }
      catch (error) { savedStatus(error.message, true); remove.disabled = false; }
    });
    row.append(load, remove); $('saved-list').append(row);
  }
  updateSaveLabel();
}
async function savedRequest(url, fields) {
  const response = await fetch(url, fields ? { method: 'POST', body: new URLSearchParams(fields) } : {});
  if (!response.ok) throw new Error(await response.text() || 'Could not access saved expressions.');
  return response.json();
}
$('expression-name').addEventListener('input', updateSaveLabel);
$('save-expression-form').addEventListener('submit', async event => {
  event.preventDefault();
  const name = $('expression-name').value.trim();
  const source = $('save-source').value === 'result' ? finalExpression : $('expression').value;
  if (!source) { savedStatus('Generate a final result or enter an expression first.', true); return; }
  $('save-expression').disabled = true;
  try { showSaved(await savedRequest('/api/expressions', { name, expression: source })); savedStatus(`Saved ${name}. Type it in any expression; changes apply on the next generation.`); }
  catch (error) { savedStatus(error.message, true); }
  finally { $('save-expression').disabled = false; }
});
if (location.protocol === 'file:') {
  $('local-file-notice').hidden = false;
  $('draw').disabled = true; $('evaluate').disabled = true;
  $('view-state').textContent = 'OPEN LOCAL APP';
  $('save-expression').disabled = true;
  status('Start LambdaDiagrams.exe and open http://localhost:5080 to generate diagrams.');
} else { render(); savedRequest('/api/expressions').then(showSaved).catch(error => savedStatus(error.message, true)); }
