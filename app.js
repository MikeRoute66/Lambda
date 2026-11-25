const input=document.querySelector('#termInput'),canvas=document.querySelector('#field'),ctx=canvas.getContext('2d');let steps=[],transitions=[],index=0,strategy='normal',named=loadNames();
function loadNames(){try{return JSON.parse(localStorage.getItem('lambda-loom-names')||'{}')}catch{return{}}}function saveNames(){localStorage.setItem('lambda-loom-names',JSON.stringify(named));renderNames()}
const tokenize=s=>s.replaceAll('λ','\\').match(/\\|\.|\(|\)|,|=|[A-Za-z_][A-Za-z0-9_]*|\S/g)||[];
function parse(s){let t=tokenize(s),p=0;const atom=()=>{if(t[p]==='('){p++;let x=term();if(t[p]===')')p++;return x}if(t[p]==='\\'){p++;let v=t[p++]||'x';if(t[p]==='.')p++;return{k:'abs',v,b:term()}}let v=t[p++]||'•';return{k:'var',v}};function term(){let x=atom();while(p<t.length&&![')',',','.'].includes(t[p])){if(t[p]==='('){p++;let args=[];while(p<t.length&&t[p]!==')'){args.push(term());if(t[p]===',')p++}if(t[p]===')')p++;args.forEach(a=>x={k:'app',a:x,b:a})}else x={k:'app',a:x,b:atom()}}return x}return term()}
function print(term, abbreviate = () => undefined) {
  const binders = [];
  function format(node, inApplication = false) {
    const shorthand = abbreviate(node, binders);
    if (shorthand !== undefined) return shorthand;
    if (node.k === 'var') return node.v;
    if (node.k === 'app') return '(' + format(node.a, true) + ' ' + format(node.b, true) + ')';
    binders.push(node.v);
    const abstraction = '\u03bb' + node.v + '. ' + format(node.b);
    binders.pop();
    return inApplication ? '(' + abstraction + ')' : abstraction;
  }
  return format(term);
}
function free(x,bound=new Set()){if(x.k==='var')return bound.has(x.v)?new Set():new Set([x.v]);if(x.k==='abs'){let q=new Set(bound);q.add(x.v);return free(x.b,q)}return new Set([...free(x.a,bound),...free(x.b,bound)])}
// Map rewritten nodes back to their positions in the preceding diagram.
function rewrite(original, changes, origins) {
  const node = { ...original, ...changes };
  origins.set(node, origins.get(original) ?? original);
  return node;
}

function copyArgument(node, origins) {
  if (node.k === 'app') {
    return rewrite(node, { a: copyArgument(node.a, origins), b: copyArgument(node.b, origins) }, origins);
  }
  if (node.k === 'abs') return rewrite(node, { b: copyArgument(node.b, origins) }, origins);
  return rewrite(node, {}, origins);
}

let fresh = 0;
function substitute(node, name, argument, origins, replaced) {
  if (node.k === 'var') {
    if (node.v !== name) return node;
    if (replaced) {
      replaced.add(origins.get(node) ?? node);
      return copyArgument(argument, origins);
    }
    return rewrite(node, { v: argument.v }, origins);
  }
  if (node.k === 'app') {
    return rewrite(node, {
      a: substitute(node.a, name, argument, origins, replaced),
      b: substitute(node.b, name, argument, origins, replaced)
    }, origins);
  }
  if (node.v === name) return node;
  let { v, b } = node;
  if (free(argument).has(v)) {
    const renamed = v + '\u2032' + (++fresh);
    b = substitute(b, v, { k: 'var', v: renamed }, origins);
    v = renamed;
  }
  return rewrite(node, { v, b: substitute(b, name, argument, origins, replaced) }, origins);
}

const builtInTerms = {
  inc: String.raw`\n. \f. \x. f (n f x)`,
  0: String.raw`\f. \x. x`,
  2: String.raw`\f. \x. f (f x)`,
  3: String.raw`\f. \x. f (f (f x))`
};

function expand(node, seen = new Set(), bound = new Set()) {
  if (node.k === 'var') {
    if (bound.has(node.v) || seen.has(node.v)) return node;
    const definition = Object.hasOwn(named, node.v) ? named[node.v]
      : Object.hasOwn(builtInTerms, node.v) ? builtInTerms[node.v] : undefined;
    if (definition) return expand(parse(definition), new Set([...seen, node.v]));
    return node;
  }
  if (node.k === 'app') {
    return { k: 'app', a: expand(node.a, seen, bound), b: expand(node.b, seen, bound) };
  }
  return { k: 'abs', v: node.v, b: expand(node.b, seen, new Set([...bound, node.v])) };
}

function reduce(node, transition) {
  const { origins, replaced } = transition;
  if (node.k === 'app' && node.a.k === 'abs') {
    transition.redex = node;
    return substitute(node.a.b, node.a.v, node.b, origins, replaced);
  }
  if (node.k === 'app') {
    const first = strategy === 'normal' ? 'a' : 'b';
    const second = first === 'a' ? 'b' : 'a';
    const child = reduce(node[first], transition);
    if (child) return rewrite(node, { [first]: child }, origins);
    const other = reduce(node[second], transition);
    if (other) return rewrite(node, { [second]: other }, origins);
  }
  if (node.k === 'abs') {
    const body = reduce(node.b, transition);
    if (body) return rewrite(node, { b: body }, origins);
  }
  return null;
}

function makeSteps() {
  fresh = 0;
  const terms = [expand(parse(input.value))];
  const changes = [];
  for (let i = 0; i < 60; i++) {
    const transition = { origins: new WeakMap(), replaced: new Set() };
    const result = reduce(terms[i], transition);
    if (!result) break;
    terms.push(result);
    changes.push(transition);
  }
  return { terms, changes };
}

function update() {
  stopRun();
  try {
    ({ terms: steps, changes: transitions } = makeSteps());
  } catch {
    steps = [{ k: 'var', v: '?' }];
    transitions = [];
  }
  index = Math.min(index, steps.length - 1);
  showStep();
}

function showStep(transition) {
  stopAnimation();
  const term = steps[index];
  document.querySelector('#stepNo').textContent = index;
  document.querySelector('#stepTotal').textContent = Math.max(steps.length - 1, 1);
  const rawTerm = print(term);
  document.querySelector('#prettyTerm').textContent = rawTerm;
  document.querySelector('#simpleTerm').textContent = simplify(term);
  document.querySelector('#reductionStat').textContent = index;
  document.querySelector('#freeStat').textContent = free(term).size;
  document.querySelector('#strategyStat').textContent = strategy === 'normal' ? 'NORMAL' : 'APPLICATIVE';
  canvas.setAttribute('aria-label', 'Tromp diagram for ' + rawTerm);
  currentDiagram = layoutDiagram(term);
  if (transition && !window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
    animateReduction(layoutDiagram(steps[index - 1], transition), currentDiagram, transition);
  } else {
    drawCurrentStep();
    queueRunStep();
  }
}

function renderNames(){let list=document.querySelector('#namedList');list.innerHTML='';let entries=Object.entries(named);document.querySelector('#namedCount').textContent=String(entries.length).padStart(2,'0');entries.forEach(([n,s])=>{let row=document.createElement('div');row.className='named-row';row.innerHTML='<button class="named-use"></button><span><b></b><small></small></span><button class="named-delete" aria-label="Delete '+n+'">×</button>';row.querySelector('b').textContent=n;row.querySelector('small').textContent=s;row.querySelector('.named-use').onclick=()=>{input.value=n;index=0;update()};row.querySelector('.named-delete').onclick=()=>{delete named[n];saveNames();update()};list.append(row)})}
document.querySelector('#nameForm').onsubmit=e=>{e.preventDefault();let n=document.querySelector('#nameInput').value.trim(),s=document.querySelector('#definitionInput').value.trim();if(!/^[A-Za-z_][A-Za-z0-9_]*$/.test(n)||!s)return;try{parse(s);named[n]=s;document.querySelector('#nameInput').value='';document.querySelector('#definitionInput').value='';saveNames();update()}catch{}};
document.querySelector('#runBtn').onclick=()=>{index=0;update()};document.querySelector('#nextBtn').onclick=()=>{stopRun();if(index<steps.length-1){index++;showStep(transitions[index-1])}};document.querySelector('#prevBtn').onclick=()=>{stopRun();if(index>0){index--;showStep()}};document.querySelector('#resetBtn').onclick=()=>{index=0;update()};input.oninput=()=>{index=0;update()};document.querySelectorAll('.example').forEach(e=>e.onclick=()=>{document.querySelectorAll('.example').forEach(x=>x.classList.remove('active'));e.classList.add('active');input.value=e.dataset.term;index=0;update()});document.querySelectorAll('.strategy').forEach(b=>b.onclick=()=>{document.querySelectorAll('.strategy').forEach(x=>x.classList.remove('selected'));b.classList.add('selected');strategy=b.dataset.strategy;update()});document.querySelector('#themeBtn').onclick=()=>document.body.classList.toggle('dark');
function churchNumeral(term) {
  if (term.k !== 'abs' || term.b.k !== 'abs') return;
  const { v: successor, b: { v: zero, b: body } } = term;
  let count = 0;
  let node = body;
  while (successor !== zero && node.k === 'app' && node.a.k === 'var' && node.a.v === successor) {
    count++;
    node = node.b;
  }
  if (node.k === 'var' && node.v === zero) return String(count);
}

function simplify(term) {
  const aliases = new Map();
  const names = new Set(['inc', ...Object.keys(named)]);
  for (const name of [...names].sort((a, b) => a.length - b.length)) {
    try {
      const key = diagramKey(expand(parse(name)));
      if (!aliases.has(key)) aliases.set(key, []);
      aliases.get(key).push(name);
    } catch {
      // A saved definition that cannot be expanded cannot abbreviate a term.
    }
  }

  return print(term, (node, binders) => {
    const numeral = churchNumeral(node);
    const name = aliases.get(diagramKey(node))?.find(alias => !binders.includes(alias));
    return name !== undefined && (numeral === undefined || name.length < numeral.length) ? name : numeral;
  });
}

const diagramColors = {
  wire: [255, 255, 255],
  binder: [216, 239, 56],
  application: [235, 119, 119]
};
const argumentColor = [70, 157, 255];
const replacedColor = [255, 83, 103];
let currentDiagram;
let animationFrame = null;

function layoutDiagram(term, transition) {
  const columnGap = 44;
  const rowGap = 28;
  const segments = [];
  const bindings = new Map();
  const freeLevels = new Map([...free(term)].map((name, i) => [name, -(i + 1) * rowGap]));
  let lastX = -columnGap;

  function line(node, slot, kind, points, highlight) {
    segments.push({ node, slot, points, color: diagramColors[kind], highlight });
  }

  function layout(node, top, inArgument = false) {
    const color = inArgument ? argumentColor : undefined;
    if (node.k === 'var') {
      const x = lastX += columnGap;
      const binder = bindings.get(node.v) ?? freeLevels.get(node.v);
      const highlight = transition?.replaced.has(node) ? replacedColor : color;
      line(node, 'variable', 'wire', [x, binder, x, top], highlight);
      return { x, bottom: top };
    }

    if (node.k === 'abs') {
      const previous = bindings.get(node.v);
      bindings.set(node.v, top);
      const body = layout(node.b, top + rowGap, inArgument);
      if (previous === undefined) bindings.delete(node.v);
      else bindings.set(node.v, previous);

      line(node, 'binder', 'binder', [body.x - 12, top, lastX + 12, top], color);
      return body;
    }

    const left = layout(node.a, top, inArgument);
    const right = layout(node.b, top, inArgument || node === transition?.redex);
    const bottom = Math.max(left.bottom, right.bottom) + rowGap;
    line(node, 'left', 'wire', [left.x, left.bottom, left.x, bottom], color);
    line(node, 'right', 'wire', [right.x, right.bottom, right.x, bottom], color);
    line(node, 'link', 'application', [left.x, bottom, right.x, bottom], color);
    return { x: left.x, bottom };
  }

  const { x: leftmost, bottom } = layout(term, 0);
  return { segments, minX: leftmost - 12, maxX: lastX + 12, top: -freeLevels.size * rowGap, bottom };
}

function startFrame() {
  const { width, height } = canvas.getBoundingClientRect();
  const ratio = window.devicePixelRatio || 1;
  const pixelWidth = Math.max(1, Math.round(width * ratio));
  const pixelHeight = Math.max(1, Math.round(height * ratio));
  if (canvas.width !== pixelWidth) canvas.width = pixelWidth;
  if (canvas.height !== pixelHeight) canvas.height = pixelHeight;
  ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
  ctx.clearRect(0, 0, width, height);
  ctx.lineCap = 'square';
  return { width, height };
}

function fit(diagram, { width, height }) {
  const { minX, maxX, top, bottom } = diagram;
  const scale = Math.min(1.65, Math.max(1, width - 32) / (maxX - minX),
    Math.max(1, height - 32) / (bottom - top));
  const x = (width - (maxX + minX) * scale) / 2;
  const y = (height - (bottom + top) * scale) / 2;
  return { scale, point: (value, axis) => value * scale + (axis % 2 ? y : x) };
}

function stroke(points, color, width, alpha = 1) {
  const [x1, y1, x2, y2] = points;
  ctx.strokeStyle = `rgba(${color.map(Math.round).join(',')},${alpha})`;
  ctx.lineWidth = width;
  ctx.beginPath();
  ctx.moveTo(x1, y1);
  ctx.lineTo(x2, y2);
  ctx.stroke();
}

function drawCurrentStep() {
  const transform = fit(currentDiagram, startFrame());
  for (const segment of currentDiagram.segments) {
    stroke(segment.points.map(transform.point), segment.color, 2 * transform.scale);
  }
  document.querySelector('#termCaption').textContent = runMessage || (index
    ? '\u03b2-reduction complete for this step.' : 'Ready to reduce.');
}

function stopAnimation() {
  if (animationFrame !== null) cancelAnimationFrame(animationFrame);
  animationFrame = null;
}

function animateReduction(before, after, { origins }) {
  const byNode = new Map();
  for (const segment of before.segments) {
    if (!byNode.has(segment.node)) byNode.set(segment.node, new Map());
    byNode.get(segment.node).set(segment.slot, segment);
  }
  const retained = new Set();
  const moves = after.segments.map(target => {
    const source = byNode.get(origins.get(target.node) ?? target.node).get(target.slot);
    retained.add(source);
    return { source, target };
  });
  const removed = before.segments.filter(segment => !retained.has(segment));
  const mix = (from, to, amount) => from + (to - from) * amount;
  const ease = time => {
    const t = Math.min(1, Math.max(0, time));
    return t * t * (3 - 2 * t);
  };
  const duration = 1150;
  let start;
  document.querySelector('#termCaption').textContent = 'Applying \u03b2-reduction\u2026';

  function frame(now) {
    start ??= now;
    const elapsed = now - start;
    if (elapsed >= duration) {
      animationFrame = null;
      drawCurrentStep();
      queueRunStep();
      return;
    }

    const viewport = startFrame();
    const from = fit(before, viewport);
    const to = fit(after, viewport);
    const highlight = ease(elapsed / 150);
    const travel = ease((elapsed - 230) / 700);
    const fade = ease((elapsed - 360) / 460);
    const settle = ease((elapsed - 800) / 350);
    for (const { source, target } of moves) {
      const points = source.points.map((value, axis) =>
        mix(from.point(value, axis), to.point(target.points[axis], axis), travel));
      const accent = source.highlight ?? source.color;
      const color = source.color.map((channel, i) =>
        mix(mix(channel, accent[i], highlight), target.color[i], settle));
      stroke(points, color, 2 * mix(from.scale, to.scale, travel));
    }
    for (const segment of removed) {
      const accent = segment.highlight ?? segment.color;
      const color = segment.color.map((channel, i) => mix(channel, accent[i], highlight));
      stroke(segment.points.map(from.point), color, 2 * from.scale, 1 - fade);
    }
    animationFrame = requestAnimationFrame(frame);
  }
  animationFrame = requestAnimationFrame(frame);
}

const autoRunButton = document.querySelector('#autoRunBtn');
const caption = document.querySelector('#termCaption');
let run = null;
let runTimer;
let runMessage = '';

function diagramKey(term) {
  const bindings = [];
  function encode(node) {
    if (node.k === 'var') {
      const binder = bindings.lastIndexOf(node.v);
      return binder < 0 ? ['free', node.v] : ['bound', bindings.length - 1 - binder];
    }
    if (node.k === 'app') return ['app', encode(node.a), encode(node.b)];
    bindings.push(node.v);
    const body = encode(node.b);
    bindings.pop();
    return ['abs', body];
  }
  return JSON.stringify(encode(term));
}

function stopRun(message = '') {
  clearTimeout(runTimer);
  run = null;
  runMessage = message;
  autoRunButton.textContent = 'RUN';
  if (message) caption.textContent = message;
}

function queueRunStep() {
  if (!run) return;
  const key = diagramKey(steps[index]);
  if (run.has(key)) {
    stopRun('Run stopped: diagram repeated.');
    return;
  }
  run.add(key);
  runTimer = setTimeout(() => {
    if (index === steps.length - 1) {
      const transition = { origins: new WeakMap(), replaced: new Set() };
      const result = reduce(steps[index], transition);
      if (!result) {
        stopRun('Run complete: normal form reached.');
        return;
      }
      steps.push(result);
      transitions.push(transition);
    }
    index++;
    showStep(transitions[index - 1]);
  }, 40);
}

autoRunButton.onclick = () => {
  if (run) {
    stopRun();
    return;
  }
  stopAnimation();
  runMessage = '';
  run = new Set();
  autoRunButton.textContent = 'STOP';
  queueRunStep();
};

renderNames();
update();
new ResizeObserver(() => {
  if (animationFrame === null) drawCurrentStep();
}).observe(canvas);
