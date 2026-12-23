'use strict';
const $ = q => document.querySelector(q), cv = $('#cv'), g = cv.getContext('2d');
const V = LC.V, KEY = 'lightcalc.v1';
const TABS = [['project', '1. Проект'], ['plan', '2. Чертёж и расчёт'], ['catalog', '3. Светильники'], ['report', '4. Отчёт'], ['offer', '5. Предложение']];
const TOOLS = [['select', '⬚', 'Выбор', 'v'], ['pan', '✥', 'Двигать', 'h'], ['rect', '▭', 'Комната', 'r'], ['poly', '⬠', 'Контур', 'p'], ['object', '▣', 'Объект', 'o'], ['lamp', '✳', 'Свет', 'l'], ['ruler', '↔', 'Линейка', 'm'], ['erase', '⌫', 'Удалить', 'e']];
const HELP = { select: 'Щёлкните или тяните светильник/объект. Delete — удалить. Пустое место тянет план.', pan: 'Тяните план. Колесо — масштаб.', rect: 'Два противоположных угла — новый контур этого помещения.', poly: 'Щёлкайте по углам по порядку. Enter или щелчок по первой точке — замкнуть. Shift — ровные стены.', object: 'Два противоположных угла объекта (стеллаж, стол, здание).', lamp: 'Щёлкните, чтобы поставить светильник.', ruler: 'Две точки — расстояние.', erase: 'Щёлкните по светильнику или объекту.', calibrate: 'Отметьте на плане две точки с известным расстоянием.' };

let project, cur = 0, tab = 'plan', tool = 'select', view = 'plan', sel = null, draft = [], past = [], future = [];
let cam = { x: 0, y: 0, k: 50 }, orbit = { yaw: .7, pitch: .6 }, drag = null, mouse = null;
let picks = null, busy = '', timer = 0, library = [];
const cache = new Map(), images = new Map();

const A = () => project.areas[cur];
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const fmt = (v, d = 0) => Number(v).toLocaleString('ru', { minimumFractionDigits: d, maximumFractionDigits: d });
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
function say(text) { const m = $('#msg'); m.textContent = text || ''; m.style.display = text ? 'block' : 'none'; }

// ---------- проект, история, сохранение ----------
const fresh = () => ({ name: 'Новый проект', client: '', address: '', author: '', areas: [LC.createArea(LC.NORMS[0])], prices: {}, files: [] });
/** Приводит загруженный проект к ожидаемым типам: файл мог быть изменён вручную. */
function sanitize(p) {
  if (!p || !Array.isArray(p.areas) || !p.areas.length) throw new Error('В файле нет помещений');
  const str = v => String(v ?? ''), n = (v, d) => isFinite(+v) && v !== null && v !== '' ? +v : d;
  const pt = q => V(n(q?.x, 0), n(q?.y, 0), n(q?.z, 0));
  const out = { name: str(p.name), client: str(p.client), address: str(p.address), author: str(p.author), prices: {}, files: [] };
  for (const k in p.prices || {}) out.prices[k] = n(p.prices[k], 0);
  if (p.offer) out.offer = cleanOffer(p.offer);
  out.files = (p.files || []).map(f => ({ name: str(f.name), text: str(f.text) }));
  out.areas = p.areas.map(a => {
    const d = LC.createArea(LC.NORMS[0]);
    for (const k in d) if (typeof d[k] === 'number') d[k] = n(a[k], d[k]); else if (typeof d[k] === 'string') d[k] = str(a[k] ?? d[k]);
    d.outline = (a.outline || []).map(pt);
    d.fixtures = (a.fixtures || []).map(f => ({ position: pt(f.position), aim: pt(f.aim), rotation: n(f.rotation, 0), luminaire: str(f.luminaire) }));
    d.obstacles = (a.obstacles || []).map(o => ({ name: str(o.name), min: pt(o.min), max: pt(o.max) }));
    const u = a.underlay || {};
    d.underlay = { image: /^data:image\//.test(u.image) ? u.image : '', w: n(u.w, 0), h: n(u.h, 0), mpp: n(u.mpp, .02), offset: pt(u.offset), lines: (u.lines || []).map(pt), contours: (u.contours || []).map(c => c.map(pt)) };
    return d;
  });
  return out;
}
function loadLibrary() {
  library = LC.samples();
  const own = catalog().files.filter(f => !project.files.some(p => p.name === f.name));
  for (const f of own.concat(project.files)) {
    try { const l = LC.parsePhotometry(f.name, f.text); library = library.filter(x => x.name !== l.name).concat(l); }
    catch (e) { say(f.name + ': ' + e.message); }
  }
}
let storageWarned = false;
function store() {
  try { localStorage.setItem(KEY, JSON.stringify(project)); }
  catch (e) { if (!storageWarned) say('Автосохранение в браузере не работает (проект слишком большой?). Используйте «Сохранить файл».'); storageWarned = true; }
}
const snapshot = () => JSON.stringify({ project, cur });
function remember() { past.push(snapshot()); if (past.length > 60) past.shift(); future = []; }
function travel(from, to) {
  if (!from.length) return;
  to.push(snapshot());
  const s = JSON.parse(from.pop());
  project = s.project; cur = clamp(s.cur, 0, project.areas.length - 1);
  sel = null; draft = []; picks = null; loadLibrary(); changed();
}
function embed() {
  const used = new Set(project.areas.flatMap(a => [a.luminaire, ...a.fixtures.map(f => f.luminaire)]));
  for (const f of catalog().files) if (used.has(f.name) && !project.files.some(p => p.name === f.name)) project.files.push(f);
  for (const name of used) if (!(name in project.prices) && catalog().items[name]) project.prices[name] = catalog().items[name].price;
}
function changed() { embed(); store(); ui(); }

// ---------- расчёт с кэшем ----------
const keyOf = a => { const { underlay, name, ...rest } = a; return JSON.stringify([rest, library.length]); };
function compute(a) {
  const key = keyOf(a);
  if (cache.has(key)) return cache.get(key);
  let entry;
  try {
    const scene = new LC.Scene(a, library), result = scene.calculate();
    entry = { scene, result, mesh: null, extra: LC.extras(scene, result) };
  } catch (e) { entry = { error: e.message }; }
  if (cache.size > 30) cache.delete(cache.keys().next().value);
  cache.set(key, entry);
  return entry;
}
const current = () => cache.get(keyOf(A()));
function schedule() {
  clearTimeout(timer);
  if (current() || drag) return;
  timer = setTimeout(() => { compute(A()); ui(); }, 120);
}
/** Освещённость поверхностей для цветовых видов (считается один раз на результат). */
function mesh(entry, a) {
  if (entry.mesh) return entry.mesh;
  const s = entry.scene, o = LC.outlineOf(a), m = { floor: [], walls: [], step: Math.max(a.length, a.width) / 44 };
  for (let x = 0; x < a.length - 1e-9; x += m.step) for (let y = 0; y < a.width - 1e-9; y += m.step) {
    const w = Math.min(m.step, a.length - x), h = Math.min(m.step, a.width - y), c = V(x + w / 2, y + h / 2, a.workPlane);
    if (LC.inside(o, c.x, c.y)) m.floor.push({ x, y, w, h, e: s.illuminance(c, V(0, 0, 1)) });
  }
  if (a.kind === 0) {
    const sign = Math.sign(LC.signedArea(o));
    o.forEach((p, i) => {
      const q = o[(i + 1) % o.length], d = LC.sub(q, p), l = LC.len(d);
      if (l < 1e-6) return;
      const n = LC.mul(V(-d.y, d.x), sign / l), nu = clamp(Math.ceil(l / 1.2), 2, 14), nv = 4;
      for (let u = 0; u < nu; u++) for (let v = 0; v < nv; v++) {
        const at = (s2, t) => { const b = LC.add(p, LC.mul(d, s2)); return V(b.x, b.y, LC.ceilingAt(a, b.x, b.y) * t); };
        const c = LC.add(at((u + .5) / nu, (v + .5) / nv), LC.mul(n, .01));
        m.walls.push({ n, pts: [at(u / nu, v / nv), at((u + 1) / nu, v / nv), at((u + 1) / nu, (v + 1) / nv), at(u / nu, (v + 1) / nv)], e: s.illuminance(c, n) });
      }
    });
  }
  return entry.mesh = m;
}

// ---------- рисование ----------
function color(t) {
  const s = [[13, 5, 64], [0, 77, 230], [0, 191, 153], [77, 217, 26], [255, 217, 0], [255, 77, 0], [204, 0, 0]];
  t = clamp(t, 0, 1) * 6; const i = Math.min(5, Math.floor(t)), k = t - i;
  return `rgb(${s[i].map((v, c) => Math.round(v + (s[i + 1][c] - v) * k))})`;
}
const shade = (e, a, base) => `rgb(${base.map(c => Math.round(c * clamp(Math.pow(1 - Math.exp(-2.2 * e * .5 / Math.max(1, a.targetLux * .45)), .6), .06, 1)))})`;
const W = () => cv.clientWidth, H = () => cv.clientHeight;
const toS = p => [W() / 2 + (p.x - cam.x) * cam.k, H() / 2 - (p.y - cam.y) * cam.k];
const toW = (x, y) => V((x - W() / 2) / cam.k + cam.x, -(y - H() / 2) / cam.k + cam.y);
const FURNITURE = [['Стол', 1.6, .8, .75], ['Шкаф', 1, .5, 2], ['Стеллаж', 6, 1.1, 4], ['Станок', 2, 1.2, 1.5], ['Колонна', .4, .4, 99], ['Перегородка', 4, .1, 2]];
function fit() {
  const a = A(), u = a.underlay;
  let x0 = 0, y0 = 0, x1 = a.length, y1 = a.width;
  if (a.layout >= 2) { y0 -= a.mastOffset; y1 += a.mastOffset; }
  if (u.image) { x0 = Math.min(x0, u.offset.x); y0 = Math.min(y0, u.offset.y); x1 = Math.max(x1, u.offset.x + u.w * u.mpp); y1 = Math.max(y1, u.offset.y + u.h * u.mpp); }
  for (const p of u.lines) { x0 = Math.min(x0, p.x); y0 = Math.min(y0, p.y); x1 = Math.max(x1, p.x); y1 = Math.max(y1, p.y); }
  cam = { x: (x0 + x1) / 2, y: (y0 + y1) / 2, k: clamp(Math.min(W() / (x1 - x0) * .82, H() / (y1 - y0) * .78), .5, 300) || 50 };
  if (view.startsWith('3d')) cam.k *= .8;
  draw();
}
function path(pts) { g.beginPath(); pts.forEach((p, i) => i ? g.lineTo(p[0], p[1]) : g.moveTo(p[0], p[1])); g.closePath(); }
function dotAt(p, r, fill) { g.beginPath(); g.arc(p[0], p[1], r, 0, 7); g.fillStyle = fill; g.fill(); g.strokeStyle = '#000'; g.lineWidth = 1; g.stroke(); }
function draw() {
  const d = devicePixelRatio || 1;
  if (!W()) return;
  cv.width = W() * d; cv.height = H() * d; g.setTransform(d, 0, 0, d, 0, 0);
  g.font = '11px system-ui'; g.textAlign = 'center';
  if (view.startsWith('3d')) return draw3d();
  const a = A(), u = a.underlay, o = LC.outlineOf(a), entry = current();
  g.strokeStyle = '#ffffff0d'; g.beginPath();
  const m = cam.k < 4 ? 20 : cam.k < 18 ? 5 : 1, lo = toW(0, H()), hi = toW(W(), 0);
  for (let x = Math.floor(lo.x / m) * m; x < hi.x; x += m) { const s = toS(V(x, 0))[0]; g.moveTo(s, 0); g.lineTo(s, H()); }
  for (let y = Math.floor(lo.y / m) * m; y < hi.y; y += m) { const s = toS(V(0, y))[1]; g.moveTo(0, s); g.lineTo(W(), s); }
  g.stroke();
  if (u.image) {
    let img = images.get(u.image);
    if (!img) { img = new Image(); img.onload = draw; img.src = u.image; images.set(u.image, img); }
    if (img.complete) { const s = toS(V(u.offset.x, u.offset.y + u.h * u.mpp)); g.globalAlpha = .75; g.drawImage(img, s[0], s[1], u.w * u.mpp * cam.k, u.h * u.mpp * cam.k); g.globalAlpha = 1; }
  }
  g.strokeStyle = '#8fb4d9'; g.beginPath();
  for (let i = 0; i + 1 < u.lines.length; i += 2) { g.moveTo(...toS(u.lines[i])); g.lineTo(...toS(u.lines[i + 1])); }
  g.stroke();
  path(o.map(toS)); g.fillStyle = u.image ? '#2c334055' : '#2c3340'; g.fill();
  if (view === 'lux' && entry?.result) {
    const mm = mesh(entry, a);
    g.save(); path(o.map(toS)); g.clip();
    for (const c of mm.floor) { const s = toS(V(c.x, c.y + c.h)); g.fillStyle = color(c.e / (a.targetLux * 1.5)); g.fillRect(s[0], s[1], c.w * cam.k + .7, c.h * cam.k + .7); }
    g.restore();
    const r = entry.result, stepX = Math.max(1, Math.ceil(30 / (r.dx * cam.k))), stepY = Math.max(1, Math.ceil(16 / (r.dy * cam.k)));
    g.fillStyle = '#fff'; g.strokeStyle = '#000'; g.lineWidth = 2.5;
    for (let i = 0; i < r.nx; i += stepX) for (let j = 0; j < r.ny; j += stepY) {
      const e = r.lux[j * r.nx + i]; if (isNaN(e)) continue;
      const s = toS(V(r.x0 + (i + .5) * r.dx, r.y0 + (j + .5) * r.dy));
      g.strokeText(Math.round(e), s[0], s[1]); g.fillText(Math.round(e), s[0], s[1]);
    }
  }
  path(o.map(toS)); g.strokeStyle = '#ffb020'; g.lineWidth = 3; g.stroke(); g.lineWidth = 1;
  a.obstacles.forEach((ob, k) => {
    const s = toS(V(ob.min.x, ob.max.y)), w = (ob.max.x - ob.min.x) * cam.k, h = (ob.max.y - ob.min.y) * cam.k;
    g.fillStyle = '#6b7383cc'; g.fillRect(s[0], s[1], w, h);
    g.strokeStyle = sel?.[0] === 'obj' && sel[1] === k ? '#ff4fd8' : '#000'; g.lineWidth = 2; g.strokeRect(s[0], s[1], w, h); g.lineWidth = 1;
  });
  if (a.layout === 2) for (const mt of LC.mounts(a)) { const s = toS(mt); g.fillStyle = '#aab3c4'; g.fillRect(s[0] - 7, s[1] - 7, 14, 14); }
  a.fixtures.forEach((f, k) => {
    const on = sel?.[0] === 'lamp' && sel[1] === k, s = toS(f.position);
    if (on || (a.layout === 2 && a.fixtures.length < 80)) { g.strokeStyle = on ? '#ff4fd8' : '#ffffff30'; g.beginPath(); g.moveTo(...s); g.lineTo(...toS(f.aim)); g.stroke(); }
    dotAt(s, on ? 8 : 5, on ? '#ff4fd8' : '#fff3c4');
  });
  g.fillStyle = '#ffd27a';
  o.forEach((p, k) => { const q = o[(k + 1) % o.length], s = toS(V((p.x + q.x) / 2, (p.y + q.y) / 2)); g.fillText(LC.len(LC.sub(q, p)).toFixed(2) + ' м', s[0], s[1] - 5); });
  if (draft.length) {
    const pts = mouse && !(draft.length === 2 && (tool === 'ruler' || tool === 'calibrate')) ? [...draft, mouse] : draft;
    g.strokeStyle = '#ff4fd8'; g.lineWidth = 2; g.beginPath(); pts.forEach((p, i) => i ? g.lineTo(...toS(p)) : g.moveTo(...toS(p))); g.stroke(); g.lineWidth = 1;
    draft.forEach(p => dotAt(toS(p), 4, '#ff4fd8'));
    if (pts.length > 1) {
      const p = pts[pts.length - 2], q = pts[pts.length - 1], s = toS(q);
      g.fillStyle = '#fff'; g.fillText(tool === 'rect' || tool === 'object' ? `${Math.abs(q.x - p.x).toFixed(2)} × ${Math.abs(q.y - p.y).toFixed(2)} м` : LC.len(LC.sub(q, p)).toFixed(2) + ' м', s[0], s[1] - 12);
    }
  }
}
function draw3d() {
  const a = A(), entry = current(), lux = view === '3dlux';
  if (!entry?.result) { g.fillStyle = '#fff'; g.fillText(entry?.error || 'Считаю…', W() / 2, H() / 2); return; }
  const m = mesh(entry, a), cy = Math.cos(orbit.yaw), sy = Math.sin(orbit.yaw), cp = Math.cos(orbit.pitch), sp = Math.sin(orbit.pitch);
  const toCam = V(sy * cp, -cy * cp, sp); // направление на наблюдателя
  const P = p => { const x = p.x - cam.x, y = p.y - cam.y, z = p.z, rx = x * cy + y * sy, ry = -x * sy + y * cy; return [W() / 2 + rx * cam.k, H() / 2 - (ry * sp + z * cp) * cam.k]; };
  const depth = p => p.x * toCam.x + p.y * toCam.y + p.z * toCam.z;
  const paint = e => lux ? color(e / (a.targetLux * 1.5)) : null;
  const poly = (pts, fill) => { path(pts.map(P)); g.fillStyle = fill; g.fill(); g.strokeStyle = fill; g.stroke(); };
  for (const c of m.floor) poly([V(c.x, c.y), V(c.x + c.w, c.y), V(c.x + c.w, c.y + c.h), V(c.x, c.y + c.h)], paint(c.e) || shade(c.e, a, a.kind ? [90, 200, 80] : [235, 200, 150]));
  const faces = [];
  for (const w of m.walls) if (w.n.x * toCam.x + w.n.y * toCam.y > 0) faces.push({ wall: true, pts: w.pts, fill: paint(w.e) || shade(w.e, a, [245, 242, 232]) });
  for (const o of a.obstacles) {
    const x = [o.min.x, o.max.x], y = [o.min.y, o.max.y], z = [o.min.z, o.max.z], q = (i, j, k) => V(x[i], y[j], z[k]);
    const top = entry.result.objects.find(r => r.name === o.name + ': верх');
    const add = (n, pts, e) => { if (n.x * toCam.x + n.y * toCam.y + n.z * toCam.z > 0) faces.push({ pts, fill: (lux && paint(e)) || shade(e, a, [190, 190, 210]) }); };
    const side = s => entry.result.objects.find(r => r.name === o.name + ': сторона ' + s)?.average || 0;
    add(V(0, 0, 1), [q(0, 0, 1), q(1, 0, 1), q(1, 1, 1), q(0, 1, 1)], top?.average || 0);
    add(V(0, -1), [q(0, 0, 0), q(1, 0, 0), q(1, 0, 1), q(0, 0, 1)], side('Y-'));
    add(V(0, 1), [q(0, 1, 0), q(1, 1, 0), q(1, 1, 1), q(0, 1, 1)], side('Y+'));
    add(V(-1, 0), [q(0, 0, 0), q(0, 1, 0), q(0, 1, 1), q(0, 0, 1)], side('X-'));
    add(V(1, 0), [q(1, 0, 0), q(1, 1, 0), q(1, 1, 1), q(1, 0, 1)], side('X+'));
  }
  const d = f => f.pts.reduce((s, p) => s + depth(p), 0) / f.pts.length;
  faces.sort((p, q) => d(p) - d(q)).forEach(f => { g.globalAlpha = f.wall ? .7 : 1; poly(f.pts, f.fill); });
  g.globalAlpha = 1;
  g.strokeStyle = '#ffb020'; path(LC.outlineOf(a).map(P)); g.stroke();
  if (a.layout >= 2) for (const mt of a.layout === 2 ? LC.mounts(a) : a.fixtures.map(f => f.position)) { g.strokeStyle = '#aab3c4'; g.lineWidth = 3; g.beginPath(); g.moveTo(...P(V(mt.x, mt.y))); g.lineTo(...P(mt)); g.stroke(); g.lineWidth = 1; }
  a.fixtures.forEach((f, k) => dotAt(P(f.position), sel?.[0] === 'lamp' && sel[1] === k ? 7 : 4, sel?.[0] === 'lamp' && sel[1] === k ? '#ff4fd8' : '#fff3c4'));
}

// ---------- панели ----------
const input = (label, path, value, step = .1) => `<div class="row">${label}<input type="number" step="${step}" data-p="${path}" value="${+(+value).toFixed(3)}"></div>`;
const select = (label, path, items, value) => `<div class="row">${label}<select data-p="${path}">${items.map(([v, t]) => `<option value="${esc(v)}" ${String(v) === String(value) ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select></div>`;
function ui() {
  const a = A(), entry = current();
  $('#pname').value = project.name;
  $('#undo').disabled = !past.length; $('#redo').disabled = !future.length;
  $('#tabs').innerHTML = TABS.map(([id, t]) => `<button class="${id === tab ? 'on' : ''}" data-tab="${id}">${t}</button>`).join('');
  $('#tools').innerHTML = TOOLS.map(([id, icon, t, k]) => `<button class="${id === tool ? 'on' : ''}" data-tool="${id}" title="${t} (${k.toUpperCase()})">${icon}<small>${t}</small></button>`).join('');
  $('#tree').innerHTML = '<h4>Помещения и площадки</h4>' + project.areas.map((q, i) => {
    const r = cache.get(keyOf(q))?.result;
    return `<div class="item ${i === cur ? 'on' : ''}" data-area="${i}"><span>${esc(q.name)}</span><span class="${r ? r.ok ? 'ok' : 'no' : ''}">${r ? '●' : '○'}</span></div>`;
  }).join('') + `<select class="wide" id="add"><option value="">+ Добавить…</option>${LC.NORMS.map((n, i) => `<option value="${i}">${esc(n.name)}</option>`).join('')}</select>
  <button class="wide" data-act="copy">Копировать</button><button class="wide" data-act="delarea" ${project.areas.length < 2 ? 'disabled' : ''}>Удалить помещение</button>
  <button class="wide" data-act="calcall">Рассчитать все</button><p class="hint">● зелёная — проходит по нормам<br>○ — ещё не считалось</p>`;
  props(a, entry); footer(a, entry); page();
  document.querySelectorAll('[data-v]').forEach(b => b.classList.toggle('on', b.dataset.v === view));
  $('#help').textContent = view.startsWith('3d') ? '3D: левая кнопка — вращать, правая — двигать, колесо — масштаб.' : HELP[tool];
  draw(); schedule();
}
function props(a, entry) {
  let h = '';
  if (busy) h += `<p class="hint"><b>${esc(busy)}</b></p>`;
  if (picks) {
    h += `<h4>Подбор для: ${esc(a.name)}</h4>${picks.length ? '' : '<p class="hint">Ни один светильник не подходит по мощности.</p>'}` + picks.map((v, i) => {
      const cost = priceOf(v.luminaire) * v.trial.fixtures.length;
      const tags = variantTags(i);
      return `<div class="card" data-pick="${i}" style="margin-bottom:6px">${tags ? `<div class="tag">${tags}</div>` : ''}<b>${esc(v.luminaire)}</b><div class="${v.result.ok ? 'ok' : 'no'}">${v.result.ok ? 'Проходит' : 'Не проходит: ' + [!v.result.luxOk && 'мало света', !v.result.uniformityOk && 'неравномерно', !v.result.ugrOk && 'слепит (UGR ' + fmt(v.result.ugr, 1) + ')'].filter(Boolean).join(', ')}</div>${v.trial.fixtures.length} шт. · ${fmt(v.result.watts / 1000, 2)} кВт · ${fmt(v.result.average)} лк · U0 ${fmt(v.result.uniformity, 2)}${cost ? '<br>' + fmt(cost) + ' ₸' : ''}</div>`;
    }).join('') + '<button class="wide" data-act="closepick">Закрыть</button>';
    $('#props').innerHTML = h; return;
  }
  if (tool === 'calibrate') {
    h += `<h4>Масштаб плана</h4><p class="hint">Отметьте две точки, расстояние между которыми знаете.</p><div class="row">Расстояние, м<input type="number" id="dist" value="5" min="0.1"></div><button class="main" data-act="calibrate" ${draft.length === 2 ? '' : 'disabled'}>Применить</button><button class="wide" data-act="canceltool">Отмена</button>`;
    $('#props').innerHTML = h; return;
  }
  if (sel?.[0] === 'lamp' && a.fixtures[sel[1]]) {
    const f = a.fixtures[sel[1]], p = `fixtures.${sel[1]}`;
    h += `<h4>Светильник № ${sel[1] + 1}</h4>${select('Тип', p + '.luminaire', library.map(l => [l.name, l.name]), f.luminaire)}${input('X, м', p + '.position.x', f.position.x)}${input('Y, м', p + '.position.y', f.position.y)}${input('Высота, м', p + '.position.z', f.position.z)}${input('Прицел X', p + '.aim.x', f.aim.x)}${input('Прицел Y', p + '.aim.y', f.aim.y)}${input('Прицел Z', p + '.aim.z', f.aim.z)}${input('Поворот, °', p + '.rotation', f.rotation, 5)}<button class="wide" data-act="delsel">Удалить светильник</button><button class="wide" data-act="unsel">← К помещению</button>`;
  } else if (sel?.[0] === 'obj' && a.obstacles[sel[1]]) {
    const o = a.obstacles[sel[1]], p = `obstacles.${sel[1]}`;
    h += `<h4>Объект</h4><div class="row">Название<input data-p="${p}.name" value="${esc(o.name)}"></div>${input('X от', p + '.min.x', o.min.x)}${input('X до', p + '.max.x', o.max.x)}${input('Y от', p + '.min.y', o.min.y)}${input('Y до', p + '.max.y', o.max.y)}${input('Низ, м', p + '.min.z', o.min.z)}${input('Верх, м', p + '.max.z', o.max.z)}<button class="wide" data-act="delsel">Удалить объект</button><button class="wide" data-act="unsel">← К помещению</button>`;
    const faces = entry?.result?.objects.filter(r => r.name.startsWith(o.name + ':')) || [];
    if (faces.length) h += '<h4>Освещённость граней (сред. / мин.)</h4>' + faces.map(r => `<div class="row">${esc(r.name.slice(o.name.length + 2))}<b>${fmt(r.average)} / ${fmt(r.min)} лк</b></div>`).join('');
  } else {
    const lum = library.find(l => l.name === a.luminaire);
    h += `<h4>Оборудование</h4>${select('Светильник', 'luminaire', [...library.map(l => [l.name, l.name]), ...(lum ? [] : [[a.luminaire, 'нет: ' + a.luminaire]])], a.luminaire)}
    <button class="main" data-act="auto">⚡ Расставить по нормам</button><button class="main" data-act="pick">Подобрать оборудование</button><button class="wide" data-act="clear">Убрать все светильники</button>
    <h4>Помещение</h4><div class="row">Название<input data-p="name" value="${esc(a.name)}"></div>${select('Назначение', 'norm', LC.NORMS.map(n => [n.name, n.name]), a.norm)}
    ${a.outline.length ? '<p class="hint">Контур задан чертежом.</p><button class="wide" data-act="rectangle">Сделать прямоугольным</button>' : input('Длина, м', 'length', a.length) + input('Ширина, м', 'width', a.width)}
    ${a.kind === 0 ? input('Высота, м', 'height', a.height) + select('Крыша', 'roof', [[0, 'Плоская'], [1, 'Односкатная'], [2, 'Двускатная'], [3, 'Арочная'], [4, 'Вальмовая']], a.roof) + (a.roof ? input('Верх крыши, м', 'ridgeHeight', a.ridgeHeight) : '') : ''}
    ${input('Подвес, м', 'mountHeight', a.mountHeight)}${input('Расч. плоскость, м', 'workPlane', a.workPlane, .05)}${input('Коэф. эксплуатации', 'maintenance', a.maintenance, .05)}
    ${a.layout === 2 ? input('Мачт, шт.', 'masts', a.masts, 2) + input('Вынос мачт, м', 'mastOffset', a.mastOffset, 1) : ''}${a.layout === 3 ? input('Опора от края, м', 'mastOffset', a.mastOffset, .5) : ''}
    <h4>Мебель и стеллажи</h4><select class="wide" id="furn"><option value="">+ Поставить…</option>${FURNITURE.map((f, i) => `<option value="${i}">${f[0]}</option>`).join('')}<option value="racks">Ряды стеллажей по всему помещению</option></select>
    <h4>Дополнительные проверки</h4>${a.kind === 0 ? input('Площадь окон, м²', 'windowArea', a.windowArea, 1) : input('До соседей, м', 'neighborDist', a.neighborDist, 5)}${input('Аварийный: каждый N-й', 'emergencyEvery', a.emergencyEvery, 1)}${a.emergencyEvery ? input('Поток в аварии, %', 'emergencyFlux', a.emergencyFlux, 5) : ''}
    ${extraHtml(entry?.extra)}
    <h4>Требования</h4>${input('Em, лк', 'targetLux', a.targetLux, 10)}${input('U0', 'minUniformity', a.minUniformity, .05)}${a.kind === 0 ? input('UGR (0 — нет)', 'maxUgr', a.maxUgr, 1) + '<h4>Отражение</h4>' + input('Потолок', 'rhoCeiling', a.rhoCeiling, .05) + input('Стены', 'rhoWalls', a.rhoWalls, .05) + input('Пол', 'rhoFloor', a.rhoFloor, .05) : ''}
    <h4>Чертёж</h4><button class="wide" data-act="plan">План PNG/JPG</button><button class="wide" data-act="dxf">Чертёж DXF</button>
    ${a.underlay.image ? '<button class="wide" data-act="rescale">Задать масштаб плана</button>' : ''}${a.underlay.image || a.underlay.lines.length ? '<button class="wide" data-act="noplan">Убрать чертёж</button><p class="hint">Для следующей комнаты с этого чертежа нажмите «Копировать» и обведите её.</p>' : ''}
    ${(a.underlay.contours || []).slice(0, 12).map((c, i) => `<button class="wide" data-contour="${i}">Контур DXF ${i + 1}: ${fmt(Math.abs(LC.signedArea(c)), 1)} м²</button>`).join('')}`;
  }
  $('#props').innerHTML = h;
}
function extraRows(x) {
  if (!x) return [];
  const rows = [];
  if (x.daylight) rows.push(['Дневной свет, КЕО (оценка)', fmt(x.daylight, 1) + ' %']);
  if (x.emergency) rows.push([`Аварийный свет (${x.emergency.count} шт.), Emin ≥ ${fmt(x.emergency.need, 1)} лк`, fmt(x.emergency.min, 2) + ' лк', x.emergency.ok]);
  if (x.vertical) rows.push(['Вертикальная Ev на 1,5 м, сред. / мин.', `${fmt(x.vertical.average)} / ${fmt(x.vertical.min)} лк`]);
  if (x.glare) rows.push([`Блики GR (оценка), до ${x.glare.limit}`, fmt(x.glare.gr, 1), x.glare.ok]);
  if (x.neighbor !== undefined) rows.push(['Свет у соседей, макс. (город: до 10 лк)', fmt(x.neighbor, 1) + ' лк', x.neighbor <= 10]);
  return rows;
}
const extraHtml = x => extraRows(x).map(([k, v, ok]) => `<div class="row">${k}<b class="${ok === undefined ? '' : ok ? 'ok' : 'no'}">${v}</b></div>`).join('');
function footer(a, entry) {
  const r = entry?.result;
  if (!r) { $('#res').innerHTML = `<div class="stat"><small>Результат</small><strong class="${entry?.error ? 'no' : ''}">${esc(entry?.error || 'Считаю…')}</strong></div>`; return; }
  const price = a.fixtures.reduce((s, f) => s + priceOf(f.luminaire), 0);
  const items = [['Em · норма ' + a.targetLux, fmt(r.average) + ' лк', r.luxOk], ['U0 · норма ' + a.minUniformity, fmt(r.uniformity, 2), r.uniformityOk]];
  if (a.maxUgr > 0 && a.kind === 0) items.push(['UGR (оценка) · до ' + a.maxUgr, a.fixtures.length ? fmt(r.ugr, 1) : '—', r.ugrOk]);
  items.push(['Emin / Emax', `${fmt(r.min)} / ${fmt(r.max)}`], [`Мощность · ${fmt(r.wattsPerM2, 1)} Вт/м²`, fmt(r.watts / 1000, 2) + ' кВт'], ['Светильники', a.fixtures.length + ' шт.'], ['Стоимость', price ? fmt(price) + ' ₸' : '—']);
  $('#res').innerHTML = items.map(([k, v, ok]) => `<div class="stat"><small>${k}</small><strong class="${ok === undefined ? '' : ok ? 'ok' : 'no'}">${v}</strong></div>`).join('') + r.warnings.map(w => `<div class="stat hint">${esc(w)}</div>`).join('');
}
function page() {
  const p = $('#page');
  p.style.display = tab === 'plan' ? 'none' : 'block';
  if (tab === 'project') p.innerHTML = `<h2>Проект</h2><div style="max-width:460px">${[['client', 'Заказчик'], ['address', 'Адрес объекта'], ['author', 'Исполнитель']].map(([k, t]) => `<div class="row">${t}<input style="width:300px" data-pr="${k}" value="${esc(project[k])}"></div>`).join('')}</div>
    <p class="hint">Проект сохраняется в этом браузере автоматически. Чтобы передать клиенту, нажмите «Сохранить файл»: клиент открывает сайт и нажимает «Открыть».</p>`;
  if (tab === 'catalog') {
    const c = catalog();
    p.innerHTML = `<h2>Светильники — для: ${esc(A().name)}</h2><p class="hint">«Тест» — условные модели, не настоящие товары. Загруженные IES/LDT, цены и артикулы остаются в вашем каталоге для следующих проектов. Нажмите на карточку, чтобы выбрать.</p><button class="main" style="width:auto" data-act="ies">Загрузить IES / LDT</button> <button data-act="prices">Загрузить прайс (CSV: название;цена;артикул)</button>
    <div class="cards">${library.map((l, i) => `<div class="card ${A().luminaire === l.name ? 'on' : ''}" data-lum="${i}"><b>${esc(l.name)}</b><div class="hint">${fmt(l.flux)} лм · ${fmt(l.watts, 1)} Вт · ${l.watts ? fmt(l.flux / l.watts) : '—'} лм/Вт</div><div class="row">Цена, ₸<input type="number" min="0" data-price="${i}" value="${priceOf(l.name) || ''}"></div><div class="row">Артикул<input data-article="${i}" value="${esc(c.items[l.name]?.article || '')}"></div>${c.files.some(f => f.name === l.name) ? `<button data-remove="${i}">Убрать из каталога</button>` : ''}</div>`).join('')}</div>`;
  }
  if (tab === 'offer') p.innerHTML = offerPage();
  if (tab === 'report') p.innerHTML = report();
}
function planSvg(a, r) {
  const pad = a.layout >= 2 ? a.mastOffset + 1 : .3, w = a.length + 2 * pad, h = a.width + 2 * pad, k = 640 / Math.max(w, h * 1.4);
  const X = x => ((x + pad) * k).toFixed(1), Y = y => ((h - y - pad) * k).toFixed(1);
  let s = `<svg width="${(w * k).toFixed(0)}" height="${(h * k).toFixed(0)}" style="max-width:100%;height:auto;background:#fff" viewBox="0 0 ${(w * k).toFixed(0)} ${(h * k).toFixed(0)}">`;
  for (let j = 0; j < r.ny; j++) for (let i = 0; i < r.nx; i++) { const e = r.lux[j * r.nx + i]; if (isNaN(e)) continue; s += `<rect x="${X(r.x0 + i * r.dx)}" y="${Y(r.y0 + (j + 1) * r.dy)}" width="${(r.dx * k + .5).toFixed(1)}" height="${(r.dy * k + .5).toFixed(1)}" fill="${color(e / (a.targetLux * 1.5))}"/>`; }
  s += `<polygon fill="none" stroke="#000" stroke-width="2" points="${LC.outlineOf(a).map(q => X(q.x) + ',' + Y(q.y)).join(' ')}"/>`;
  for (const o of a.obstacles) s += `<rect x="${X(o.min.x)}" y="${Y(o.max.y)}" width="${((o.max.x - o.min.x) * k).toFixed(1)}" height="${((o.max.y - o.min.y) * k).toFixed(1)}" fill="#888" stroke="#000"/>`;
  for (const f of a.fixtures) s += `<circle cx="${X(f.position.x)}" cy="${Y(f.position.y)}" r="4" fill="#fff" stroke="#000"/>`;
  return s + '</svg>';
}
function report() {
  const spec = {};
  let body = '';
  for (const a of project.areas) {
    const e = compute(a);
    if (!e.result) { body += `<h3>${esc(a.name)}</h3><p class="no">${esc(e.error)}</p>`; continue; }
    const r = e.result;
    for (const f of a.fixtures) spec[f.luminaire] = (spec[f.luminaire] || 0) + 1;
    const row = (n, v, norm, ok) => `<tr><td>${n}</td><td class="${ok ? 'ok' : 'no'}">${ok ? 'да' : 'НЕТ'} · ${v}</td><td>${norm}</td></tr>`;
    body += `<h3 style="margin-top:24px">${esc(a.name)}</h3><p>${fmt(a.length, 2)} × ${fmt(a.width, 2)} м, площадь ${fmt(LC.planArea(a), 1)} м², подвес ${fmt(a.mountHeight, 2)} м, плоскость ${fmt(a.workPlane, 2)} м, коэф. эксплуатации ${a.maintenance}</p>
    <table><tr><th>Показатель</th><th>Расчёт</th><th>Требование</th></tr>${row('Em, лк', fmt(r.average), '≥ ' + a.targetLux, r.luxOk)}${row('U0', fmt(r.uniformity, 2), '≥ ' + a.minUniformity, r.uniformityOk)}${a.maxUgr > 0 && a.kind === 0 ? row('UGR (оценка)', fmt(r.ugr, 1), '≤ ' + a.maxUgr, r.ugrOk) : ''}</table>
    ${extraRows(e.extra).length ? `<table><tr><th>Дополнительно</th><th>Значение</th></tr>${extraRows(e.extra).map(([k, v, ok]) => `<tr><td>${k}</td><td class="${ok === undefined ? '' : ok ? 'ok' : 'no'}">${v}${ok === false ? ' — не соответствует' : ''}</td></tr>`).join('')}</table>` : ''}
    ${planSvg(a, r)}<p class="hint">Цветом показана расчётная зона (с отступом от стен, где он предусмотрен нормой).</p><p>Emin ${fmt(r.min)} лк, Emax ${fmt(r.max)} лк, ${a.fixtures.length} шт., ${fmt(r.watts / 1000, 2)} кВт</p>
    ${r.objects.length ? `<table><tr><th>Поверхность объекта</th><th>Em, лк</th><th>Emin</th></tr>${r.objects.map(o => `<tr><td>${esc(o.name)}</td><td>${fmt(o.average)}</td><td>${fmt(o.min)}</td></tr>`).join('')}</table>` : ''}
    <details><summary>Координаты и прицелы (${a.fixtures.length})</summary><table><tr><th>№</th><th>Тип</th><th>X; Y; Z</th><th>Прицел X; Y</th></tr>${a.fixtures.map((f, i) => `<tr><td>${i + 1}</td><td>${esc(f.luminaire)}</td><td>${[f.position.x, f.position.y, f.position.z].map(v => fmt(v, 2)).join('; ')}</td><td>${fmt(f.aim.x, 2)}; ${fmt(f.aim.y, 2)}</td></tr>`).join('')}</table></details>`;
  }
  let total = 0, missing = false;
  const rows = Object.entries(spec).map(([name, n]) => { const price = priceOf(name); total += price * n; missing = missing || !price; return `<tr><td>${esc(name)}</td><td>${n}</td><td>${price ? fmt(price) : '—'}</td><td>${price ? fmt(price * n) : '—'}</td></tr>`; }).join('');
  return `<div class="noprint"><button class="main" style="width:auto" data-act="print">Печать / сохранить в PDF</button></div>
  <h2>Светотехнический расчёт: ${esc(project.name)}</h2><p>${[project.client && 'Заказчик: ' + project.client, project.address && 'Объект: ' + project.address, project.author && 'Исполнитель: ' + project.author, 'Дата: ' + new Date().toLocaleDateString('ru')].filter(Boolean).map(esc).join('<br>')}</p>
  <p class="hint">Предварительный расчёт. Помещения — пустые объёмы с матовыми поверхностями, объекты дают тень. UGR — оценка. Нормы сверьте с действующими EN 12464-1, EN 12193 и СП РК.</p>${body}
  <h3 style="margin-top:24px">Спецификация</h3><table><tr><th>Светильник</th><th>Кол-во</th><th>Цена, ₸</th><th>Сумма, ₸</th></tr>${rows}<tr><th>Итого</th><th></th><th></th><th>${fmt(total)}</th></tr></table>
  ${missing ? '<p class="no">Не у всех позиций указана цена — итог неполный.</p>' : ''}<p class="hint">Только светильники: монтаж, опоры и кабель не включены.</p>`;
}

// ---------- действия ----------
function setOffer(key, value) {
  remember(); offerOf(project)[key] = value;
  if (['company', 'contacts', 'logo'].includes(key)) saveCatalog(c => c.company[key] = value);
  changed();
}
/** Метки трёх вариантов среди прошедших по нормам. */
function variantTags(i) {
  const ok = picks.map((v, k) => ({ k, n: v.trial.fixtures.length, cost: priceOf(v.luminaire) * v.trial.fixtures.length, w: v.result.watts, u: v.result.uniformity, ok: v.result.ok })).filter(v => v.ok);
  if (ok.length < 2) return '';
  const o = offerOf(project), priced = ok.every(v => v.cost > 0), best = f => ok.reduce((a, b) => f(b) < f(a) ? b : a).k;
  const energy = v => v.w / 1000 * o.hours * (o.tariff || 0) * 5;
  const tags = [];
  if (best(v => priced ? v.cost : v.n) === i) tags.push(priced ? 'Эконом' : 'Меньше всего светильников');
  if (best(v => priced && o.tariff ? v.cost + energy(v) : v.w) === i) tags.push(priced && o.tariff ? 'Оптимальный (цена + 5 лет энергии)' : 'Энергосберегающий');
  if (best(v => -v.u) === i) tags.push('Самый ровный свет');
  return tags.join(' · ');
}
function setTool(t) { tool = t; draft = []; picks = null; tab = 'plan'; if (view.startsWith('3d')) view = 'plan'; ui(); }
function setContour(points) {
  const a = A(), copy = JSON.parse(JSON.stringify(a));
  try { LC.setOutline(copy, points); }
  catch (e) { say(e.message); draft = []; ui(); return false; }
  remember();
  cam.x += copy.underlay.offset.x - a.underlay.offset.x; cam.y += copy.underlay.offset.y - a.underlay.offset.y;
  copy.underlay.contours = (a.underlay.contours || []).map(c => c.map(p => LC.add(p, LC.sub(copy.underlay.offset, a.underlay.offset))));
  project.areas[cur] = copy; sel = null; draft = []; tool = 'select';
  say('Контур задан: ' + fmt(LC.planArea(copy), 1) + ' м². Нажмите «Расставить по нормам».');
  changed(); return true;
}
function hit(w) {
  const a = A(), tol = 10 / cam.k;
  for (let i = a.fixtures.length - 1; i >= 0; i--) if (Math.hypot(a.fixtures[i].position.x - w.x, a.fixtures[i].position.y - w.y) < tol) return ['lamp', i];
  for (let i = a.obstacles.length - 1; i >= 0; i--) { const o = a.obstacles[i]; if (w.x > o.min.x && w.x < o.max.x && w.y > o.min.y && w.y < o.max.y) return ['obj', i]; }
  return null;
}
function remove(h) { if (!h) return; remember(); A()[h[0] === 'lamp' ? 'fixtures' : 'obstacles'].splice(h[1], 1); sel = null; changed(); }
function snap(w, shift) {
  let best = 8 / cam.k, out = V(Math.round(w.x * 20) / 20, Math.round(w.y * 20) / 20);
  if (tool !== 'calibrate') for (const q of [...A().underlay.lines, ...LC.outlineOf(A())]) { const d = Math.hypot(q.x - w.x, q.y - w.y); if (d < best) { best = d; out = V(q.x, q.y); } }
  if (shift && draft.length) { const l = draft[draft.length - 1]; if (Math.abs(out.x - l.x) > Math.abs(out.y - l.y)) out.y = l.y; else out.x = l.x; }
  return out;
}
cv.onpointerdown = e => {
  const raw = toW(e.offsetX, e.offsetY), w = snap(raw, e.shiftKey);
  cv.setPointerCapture(e.pointerId);
  drag = { x: e.clientX, y: e.clientY };
  if (view.startsWith('3d')) { drag.mode = e.button ? 'pan' : 'orbit'; return; }
  if (tool === 'pan' || e.button) { drag.mode = 'pan'; return; }
  if (tool === 'select') {
    sel = hit(raw); picks = null;
    drag.mode = sel ? 'move' : 'pan'; drag.from = raw; drag.before = snapshot();
    ui(); return;
  }
  drag = null;
  if (tool === 'erase') remove(hit(raw));
  else if (tool === 'lamp') {
    const a = A(), p = V(w.x, w.y, a.layout === 2 ? a.mountHeight : Math.min(a.mountHeight, a.kind ? a.mountHeight : LC.ceilingAt(a, w.x, w.y)) - .02);
    if (a.kind === 0 && !LC.inside(LC.outlineOf(a), w.x, w.y)) return say('Ставьте светильник внутри помещения');
    remember(); a.fixtures.push({ position: p, aim: V(w.x, w.y, 0), rotation: 0, luminaire: a.luminaire }); sel = ['lamp', a.fixtures.length - 1]; changed();
  } else if (tool === 'poly') {
    if (draft.length > 2 && Math.hypot(w.x - draft[0].x, w.y - draft[0].y) < 12 / cam.k) setContour(draft);
    else { draft.push(w); draw(); }
  } else {
    if (draft.length === 2) draft = [];
    draft.push(w);
    if (draft.length === 2 && (tool === 'rect' || tool === 'object')) {
      const [p, q] = draft, x0 = Math.min(p.x, q.x), y0 = Math.min(p.y, q.y), x1 = Math.max(p.x, q.x), y1 = Math.max(p.y, q.y);
      draft = [];
      if (x1 - x0 < .05 || y1 - y0 < .05) return draw();
      if (tool === 'rect') setContour([V(x0, y0), V(x1, y0), V(x1, y1), V(x0, y1)]);
      else { remember(); const a = A(); a.obstacles.push({ name: 'Объект ' + (a.obstacles.length + 1), min: V(x0, y0, 0), max: V(x1, y1, 1) }); sel = ['obj', a.obstacles.length - 1]; tool = 'select'; changed(); }
    } else if (tool === 'calibrate') ui(); else draw();
  }
};
cv.onpointermove = e => {
  if (!drag) { if (draft.length) { mouse = snap(toW(e.offsetX, e.offsetY), e.shiftKey); draw(); } return; }
  const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
  if (drag.mode === 'orbit') { orbit.yaw -= dx * .008; orbit.pitch = clamp(orbit.pitch + dy * .006, .15, 1.45); }
  else if (drag.mode === 'pan') {
    if (view.startsWith('3d')) { const c = Math.cos(orbit.yaw), s = Math.sin(orbit.yaw); cam.x -= (dx * c + dy * s) / cam.k; cam.y -= (dx * s - dy * c) / cam.k; }
    else { cam.x -= dx / cam.k; cam.y += dy / cam.k; }
  } else if (drag.mode === 'move' && sel) {
    const now = toW(e.offsetX, e.offsetY), mx = now.x - drag.from.x, my = now.y - drag.from.y;
    if (!drag.moved && Math.hypot(mx, my) * cam.k < 3) return;
    drag.moved = true; drag.from = now;
    const a = A();
    if (sel[0] === 'lamp') { const f = a.fixtures[sel[1]]; f.position.x += mx; f.position.y += my; if (a.layout !== 2) { f.aim.x += mx; f.aim.y += my; } }
    else { const o = a.obstacles[sel[1]]; for (const p of [o.min, o.max]) { p.x += mx; p.y += my; } }
  }
  drag.x = e.clientX; drag.y = e.clientY; draw();
};
cv.onpointerup = cv.onpointercancel = () => {
  const d = drag; drag = null;
  if (d?.moved) { past.push(d.before); future = []; changed(); }
};
cv.onwheel = e => { e.preventDefault(); cam.k = clamp(cam.k * (e.deltaY < 0 ? 1.12 : .89), .5, 400); draw(); };
cv.oncontextmenu = e => e.preventDefault();

function pickFile(accept, done) {
  const f = $('#file'); f.value = ''; f.accept = accept;
  f.onchange = () => { const file = f.files[0]; if (file) done(file); };
  f.click();
}
async function readText(file) {
  const bytes = await file.arrayBuffer();
  try { return new TextDecoder('utf-8', { fatal: true }).decode(bytes); } catch (e) { return new TextDecoder('windows-1251').decode(bytes); }
}
const actions = {
  ies: () => pickFile('.ies,.ldt', async file => {
    try {
      const text = await readText(file), l = LC.parsePhotometry(file.name, text);
      if (!(l.flux > 0)) throw new Error('в файле нет светового потока');
      remember(); project.files = project.files.filter(f => f.name !== file.name).concat({ name: file.name, text });
      saveCatalog(c => c.files = c.files.filter(f => f.name !== file.name).concat({ name: file.name, text }));
      loadLibrary(); cache.clear(); A().luminaire = l.name; say(`Загружен ${l.name}: ${fmt(l.flux)} лм, ${fmt(l.watts, 1)} Вт`); changed();
    } catch (e) { say('Не удалось прочитать файл: ' + e.message); }
  }),
  plan: () => pickFile('image/png,image/jpeg', file => {
    const img = new Image(), url = URL.createObjectURL(file);
    img.onload = () => {
      const k = Math.min(1, 1600 / Math.max(img.width, img.height)), c = document.createElement('canvas');
      c.width = Math.round(img.width * k); c.height = Math.round(img.height * k);
      const x = c.getContext('2d'); x.fillStyle = '#fff'; x.fillRect(0, 0, c.width, c.height); x.drawImage(img, 0, 0, c.width, c.height);
      URL.revokeObjectURL(url);
      remember(); const a = A();
      a.underlay = { image: c.toDataURL('image/jpeg', .8), w: c.width, h: c.height, mpp: Math.max(a.length, a.width) / Math.max(c.width, c.height), offset: V(0, 0), lines: [], contours: [] };
      view = 'plan'; tool = 'calibrate'; draft = []; changed(); fit();
    };
    img.onerror = () => say('Это не картинка PNG/JPG');
    img.src = url;
  }),
  dxf: () => pickFile('.dxf', async file => {
    try {
      const d = LC.parseDxf(await readText(file));
      if (d.lines.length > 40000) throw new Error('слишком много линий, оставьте в чертеже только нужный этаж');
      remember(); A().underlay = { image: '', w: 0, h: 0, mpp: .02, offset: V(0, 0), lines: d.lines, contours: d.contours.slice(0, 12) };
      view = 'plan'; tool = 'poly'; draft = []; say(`Чертёж загружен. Замкнутых контуров: ${d.contours.length}. Выберите контур справа или обведите сами.`); changed(); fit();
    } catch (e) { say('Не удалось открыть DXF: ' + e.message); }
  }),
  prices: () => pickFile('.csv,.txt', async file => {
    remember(); const r = importPrices(await readText(file));
    say(`Цены загружены: ${r.done}.` + (r.unknown.length ? '\nНе найдены в списке: ' + r.unknown.slice(0, 8).join(', ') : '')); changed();
  }),
  logo: () => pickFile('image/png,image/jpeg', file => {
    const img = new Image(), url = URL.createObjectURL(file);
    img.onload = () => {
      const k = Math.min(1, 240 / img.width, 90 / img.height), c = document.createElement('canvas');
      c.width = Math.max(1, Math.round(img.width * k)); c.height = Math.max(1, Math.round(img.height * k));
      c.getContext('2d').drawImage(img, 0, 0, c.width, c.height); URL.revokeObjectURL(url);
      setOffer('logo', c.toDataURL('image/png'));
    };
    img.onerror = () => say('Это не картинка PNG/JPG');
    img.src = url;
  }),
  nologo: () => setOffer('logo', ''),
  csv: () => download(fileName() + ' смета.csv', csvText(), 'text/csv;charset=utf-8'),
  rescale: () => setTool('calibrate'),
  noplan: () => { remember(); A().underlay = { image: '', w: 0, h: 0, mpp: .02, offset: V(0, 0), lines: [], contours: [] }; changed(); },
  calibrate: () => {
    const known = +$('#dist').value, measured = draft.length === 2 ? LC.len(LC.sub(draft[1], draft[0])) : 0;
    if (!(known > 0 && measured > 0)) return say('Укажите расстояние и две разные точки');
    remember(); A().underlay.mpp *= known / measured; tool = 'poly'; draft = []; say('Масштаб задан. Обведите помещение.'); changed(); fit();
  },
  canceltool: () => setTool('select'),
  rectangle: () => { remember(); const a = A(); a.outline = []; a.fixtures = []; sel = null; changed(); },
  auto: () => {
    busy = 'Расставляю…'; ui();
    setTimeout(() => {
      remember();
      try {
        const r = LC.autoPlace(A(), library);
        say(r.ok ? `Расставлено: ${A().fixtures.length} шт. Все требования выполнены.` : 'Расставлено, но не все требования выполнены: попробуйте другой светильник, высоту или «Подобрать оборудование».');
      } catch (e) { past.pop(); say(e.message); }
      busy = ''; sel = null; if (view === 'plan') view = 'lux'; changed();
    }, 30);
  },
  pick: async () => {
    const a = A(), found = [];
    for (let i = 0; i < library.length; i++) {
      busy = `Подбираю ${i + 1} из ${library.length}…`; ui();
      await new Promise(r => setTimeout(r, 30));
      const v = LC.tryLuminaire(a, library[i], library);
      if (v) found.push(v);
    }
    busy = '';
    if (a !== A()) return ui(); // пользователь переключился
    const cost = v => (project.prices[v.luminaire] || 0) * v.trial.fixtures.length;
    found.sort((p, q) => q.result.ok - p.result.ok || (cost(p) && cost(q) ? cost(p) - cost(q) : 0) || p.result.watts - q.result.watts);
    picks = found; sel = null; ui();
  },
  closepick: () => { picks = null; ui(); },
  clear: () => { remember(); A().fixtures = []; sel = null; changed(); },
  delsel: () => remove(sel),
  unsel: () => { sel = null; ui(); },
  copy: () => { remember(); const c = JSON.parse(JSON.stringify(A())); c.name += ' (копия)'; project.areas.splice(cur + 1, 0, c); cur++; sel = null; picks = null; changed(); },
  delarea: () => { if (project.areas.length < 2) return; remember(); project.areas.splice(cur, 1); cur = Math.max(0, cur - 1); sel = null; picks = null; changed(); fit(); },
  calcall: async () => {
    const bad = [];
    for (const a of project.areas) {
      busy = 'Считаю: ' + a.name; ui(); await new Promise(r => setTimeout(r, 30));
      if (!compute(a).result?.ok) bad.push(a.name);
    }
    busy = ''; say(bad.length ? 'Не проходят по нормам:\n' + bad.join('\n') : 'Все помещения проходят по нормам.'); ui();
  },
  print: () => { document.querySelectorAll('#page details').forEach(d => d.open = true); window.print(); }
};
document.addEventListener('click', e => {
  if (e.target.id === 'msg') return say('');
  const b = e.target.closest('[data-tab],[data-tool],[data-area],[data-v],[data-act],[data-pick],[data-contour],[data-lum],[data-remove],#share,#undo,#redo,#fit,#zin,#zout,#new,#open,#savef');
  if (!b || e.target.tagName === 'INPUT' || (busy && !b.dataset.tab)) return;
  const d = b.dataset;
  if (b.id === 'undo') return travel(past, future);
  if (b.id === 'redo') return travel(future, past);
  if (b.id === 'fit') return fit();
  if (b.id === 'zin' || b.id === 'zout') { cam.k = clamp(cam.k * (b.id === 'zin' ? 1.25 : .8), .5, 400); return draw(); }
  if (b.id === 'new') { remember(); project = fresh(); cur = 0; sel = null; picks = null; loadLibrary(); tab = 'plan'; say('Новый проект. Прежний можно вернуть кнопкой «Отменить».'); changed(); return fit(); }
  if (b.id === 'open') return pickFile('.json', async file => {
    try { const p = sanitize(JSON.parse(await readText(file))); remember(); project = p; cur = 0; sel = null; picks = null; loadLibrary(); cache.clear(); say('Проект открыт'); changed(); fit(); }
    catch (err) { say('Не удалось открыть проект: ' + err.message); }
  });
  if (b.id === 'savef') return download(fileName() + '.json', JSON.stringify(project), 'application/json');
  if (b.id === 'share') return void projectLink().then(async link => {
    const note = (A().underlay.image || A().underlay.lines.length ? '\nКартинка плана и DXF в ссылку не входят.' : '') + (link.length > 30000 ? '\nСсылка очень длинная: мессенджер может её обрезать, надёжнее отправить файл.' : '');
    try { await navigator.clipboard.writeText(link); say('Ссылка скопирована. Отправьте её клиенту.' + note); }
    catch (e) { prompt('Скопируйте ссылку:', link); }
  }).catch(e => say('Не удалось создать ссылку: ' + e.message));
  if (d.remove != null) { const name = library[+d.remove].name; saveCatalog(c => c.files = c.files.filter(f => f.name !== name)); loadLibrary(); say(project.files.some(f => f.name === name) ? 'Убран из каталога. В этом проекте он остаётся.' : 'Убран из каталога.'); return ui(); }
  if (d.tab) { tab = d.tab; return ui(); }
  if (d.tool) return setTool(d.tool);
  if (d.v) { view = d.v; tab = 'plan'; draft = []; ui(); return fit(); }
  if (d.area != null) { cur = +d.area; sel = null; picks = null; draft = []; ui(); return fit(); }
  if (d.pick != null) { const v = picks[+d.pick]; remember(); A().luminaire = v.luminaire; A().fixtures = v.trial.fixtures; picks = null; view = 'lux'; say('Применён: ' + v.luminaire); return changed(); }
  if (d.contour != null) { setContour(A().underlay.contours[+d.contour]); return; }
  if (d.lum != null) { remember(); A().luminaire = library[+d.lum].name; return changed(); }
  if (d.act) actions[d.act]();
});
document.addEventListener('change', e => {
  const t = e.target, d = t.dataset;
  if (t.id === 'pname') { remember(); project.name = t.value; return changed(); }
  if (t.id === 'add') { if (t.value === '') return; remember(); project.areas.push(LC.createArea(LC.NORMS[+t.value])); cur = project.areas.length - 1; sel = null; picks = null; tab = 'plan'; changed(); return fit(); }
  if (d.pr) { remember(); project[d.pr] = t.value; return changed(); }
  if (d.price != null) { remember(); const name = library[+d.price].name, price = Math.max(0, +t.value || 0); project.prices[name] = price; saveCatalog(c => c.items[name] = { ...c.items[name], price }); return changed(); }
  if (d.article != null) { const name = library[+d.article].name; saveCatalog(c => c.items[name] = { price: 0, ...c.items[name], article: t.value }); return ui(); }
  if (d.of) return setOffer(d.of, typeof OFFER[d.of] === 'number' ? Math.max(0, +t.value || 0) : t.value);
  if (t.id === 'furn') {
    if (t.value === '') return;
    remember(); const a = A(), box = (name, x, y, w, d2, h) => a.obstacles.push({ name: name + ' ' + (a.obstacles.length + 1), min: V(x, y, 0), max: V(x + w, y + d2, h) });
    if (t.value === 'racks') {
      const depth = 1.1, aisle = 3, rows = Math.floor((a.width - aisle) / (depth + aisle)), h = Math.max(1, Math.min(4, a.mountHeight - 1.5));
      if (rows < 1 || a.length < 4) { past.pop(); say('Помещение слишком мало для стеллажей с проходами 3 м'); return ui(); }
      for (let i = 0; i < Math.min(rows, 12); i++) box('Стеллаж', 1.5, aisle + i * (depth + aisle), a.length - 3, depth, h);
      say('Стеллажи поставлены рядами с проходами 3 м. Теперь нажмите «Расставить по нормам».');
    } else {
      const [name, w, d2, h] = FURNITURE[+t.value];
      box(name, Math.max(0, (a.length - w) / 2), Math.max(0, (a.width - d2) / 2), w, d2, Math.min(h, a.kind ? 10 : a.height));
      sel = ['obj', a.obstacles.length - 1]; tool = 'select'; say('Объект в центре: перетащите его на место.');
    }
    return changed();
  }
  if (!d.p) return;
  const a = A(), keys = d.p.split('.'), key = keys.pop(), target = keys.reduce((o, k) => o[k], a);
  let value = t.value;
  if (d.p === 'norm') { remember(); const n = LC.NORMS.find(n => n.name === value); LC.applyNorm(a, n); return changed(); }
  if (typeof target[key] === 'number') {
    const limits = { length: [1, 300], width: [1, 300], height: [2, 60], ridgeHeight: [a.height, 80], mountHeight: [1, 80], workPlane: [0, 5], maintenance: [.3, 1], masts: [4, 12], mastOffset: [0, 40], targetLux: [1, 5000], minUniformity: [0, .9], maxUgr: [0, 40], rhoCeiling: [0, .9], rhoWalls: [0, .9], rhoFloor: [0, .9], roof: [0, 4], windowArea: [0, 10000], emergencyEvery: [0, 50], emergencyFlux: [1, 100], neighborDist: [0, 500] };
    const [lo, hi] = limits[d.p] || [-500, 1000];
    if (value === '' || !isFinite(+value)) return ui();
    value = clamp(+value, lo, hi);
  }
  remember(); target[key] = value;
  if (d.p === 'height') { if (a.mountHeight > value) a.mountHeight = value; a.ridgeHeight = Math.max(a.ridgeHeight, value); }
  if (d.p === 'roof' && value && a.ridgeHeight <= a.height) a.ridgeHeight = a.height + 1.5;
  changed();
});
addEventListener('keydown', e => {
  if (/INPUT|SELECT|TEXTAREA/.test(e.target.tagName) || busy) return;
  const k = e.code.startsWith('Key') ? e.code.slice(3).toLowerCase() : e.key.toLowerCase(); // работает и в русской раскладке
  if (e.ctrlKey || e.metaKey) {
    if (k === 'z') { e.preventDefault(); travel(past, future); } else if (k === 'y') { e.preventDefault(); travel(future, past); }
    return;
  }
  if (tab !== 'plan') return;
  if (k === 'delete' || k === 'backspace') remove(sel);
  else if (k === 'escape') { draft = []; sel = null; ui(); }
  else if (k === 'enter' && tool === 'poly' && draft.length > 2) setContour(draft);
  else { const t = TOOLS.find(t => t[3] === k); if (t) setTool(t[0]); }
});
addEventListener('resize', draw);

// ---------- версия ----------
$('#ver').textContent = 'v' + VERSION;
$('#ver').onclick = () => say('Что нового:\n' + CHANGES.map(([v, t]) => v + ' — ' + t).join('\n'));
async function checkUpdate() {
  if (!location.protocol.startsWith('http')) return;
  try {
    const latest = (await (await fetch('version.json?t=' + Date.now(), { cache: 'no-store' })).json()).version;
    if (latest === VERSION || !/^[\d.]+$/.test(latest)) return;
    $('#update').innerHTML = `<button>Вышла версия ${latest} — обновить</button>`;
    $('#update').style.display = 'block';
    $('#update').onclick = () => { store(); location.replace(location.pathname + '?v=' + latest + location.hash); };
  } catch (e) { /* нет сети - проверим позже */ }
}
checkUpdate(); setInterval(checkUpdate, 60000); addEventListener('focus', checkUpdate);

try { const saved = localStorage.getItem(KEY); project = saved ? sanitize(JSON.parse(saved)) : fresh(); }
catch (e) { project = fresh(); }
loadLibrary(); ui(); fit();

async function openFromHash() {
  if (!location.hash.startsWith('#p=')) return;
  const hash = location.hash;
  history.replaceState(null, '', location.pathname + location.search);
  try {
    const p = sanitize(await readLink(hash));
    const busyProject = project.areas.some(a => a.fixtures.length);
    if (busyProject && !confirm(`Открыть проект «${p.name}» из ссылки? Текущий проект «${project.name}» будет заменён.`)) return;
    remember(); project = p; cur = 0; sel = null; picks = null; loadLibrary(); cache.clear(); say('Открыт проект из ссылки'); changed(); fit();
  } catch (e) { say('Ссылка повреждена: ' + e.message); }
}
addEventListener('hashchange', openFromHash); openFromHash();
