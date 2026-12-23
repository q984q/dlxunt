// Расчётное ядро: перенос Assets/Scripts/Core (C#) один к одному. Сверка: tests/compare.js
(function (root) {
'use strict';
const V = (x, y, z = 0) => ({ x, y, z });
const add = (a, b) => V(a.x + b.x, a.y + b.y, a.z + b.z), sub = (a, b) => V(a.x - b.x, a.y - b.y, a.z - b.z);
const mul = (a, k) => V(a.x * k, a.y * k, a.z * k), dot = (a, b) => a.x * b.x + a.y * b.y + a.z * b.z;
const cross = (a, b) => V(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
const len = a => Math.sqrt(dot(a, a)), norm = a => { const l = len(a); return l < 1e-12 ? V(0, 0, -1) : mul(a, 1 / l); };
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const UP = V(0, 0, 1), DEG = 180 / Math.PI;

// ---------- геометрия ----------
const outlineOf = a => a.outline && a.outline.length >= 3 ? a.outline : [V(0, 0), V(a.length, 0), V(a.length, a.width), V(0, a.width)];
function signedArea(p) { let s = 0; p.forEach((a, i) => { const b = p[(i + 1) % p.length]; s += a.x * b.y - b.x * a.y; }); return s / 2; }
const planArea = a => Math.abs(signedArea(outlineOf(a)));
function inside(p, x, y) {
  let r = false;
  for (let i = 0, j = p.length - 1; i < p.length; j = i++)
    if ((p[i].y > y) !== (p[j].y > y) && x < (p[j].x - p[i].x) * (y - p[i].y) / (p[j].y - p[i].y) + p[i].x) r = !r;
  return r;
}
function isConvex(p) {
  let sign = 0;
  for (let i = 0; i < p.length; i++) {
    const a = p[i], b = p[(i + 1) % p.length], c = p[(i + 2) % p.length];
    const z = (b.x - a.x) * (c.y - b.y) - (b.y - a.y) * (c.x - b.x);
    if (Math.abs(z) < 1e-9) continue;
    if (sign && Math.sign(z) !== sign) return false;
    sign = Math.sign(z);
  }
  return true;
}
function crossesWall(p, a, b) {
  const rx = b.x - a.x, ry = b.y - a.y;
  for (let i = 0; i < p.length; i++) {
    const c = p[i], d = p[(i + 1) % p.length], sx = d.x - c.x, sy = d.y - c.y, den = rx * sy - ry * sx;
    if (Math.abs(den) < 1e-12) continue;
    const t = ((c.x - a.x) * sy - (c.y - a.y) * sx) / den, u = ((c.x - a.x) * ry - (c.y - a.y) * rx) / den;
    if (t > 1e-4 && t < 1 - 1e-4 && u >= 0 && u <= 1) return true;
  }
  return false;
}
/** Есть ли самопересечение сторон. */
function selfIntersects(p) {
  const side = (a, b, c) => Math.sign((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x));
  const n = p.length;
  for (let i = 0; i < n; i++)
    for (let j = i + 2; j < n; j++) {
      if (i === 0 && j === n - 1) continue;
      const a = p[i], b = p[(i + 1) % n], c = p[j], d = p[(j + 1) % n];
      if (side(a, b, c) * side(a, b, d) < 0 && side(c, d, a) * side(c, d, b) < 0) return true;
    }
  return false;
}
// 1 односкатная, 2 двускатная, 3 арочная, 4 вальмовая (3 и 4 есть только на сайте)
function ceilingAt(a, x, y) {
  if (!a.roof || a.width <= 0) return a.height;
  const rise = a.ridgeHeight - a.height;
  let t = clamp(y / a.width, 0, 1);
  if (a.roof === 2) t = 1 - Math.abs(2 * t - 1);
  if (a.roof === 3) t = 1 - (2 * t - 1) ** 2;
  if (a.roof === 4) t = clamp(Math.min(x, a.length - x, y, a.width - y) / (Math.min(a.length, a.width) / 2), 0, 1);
  return a.height + rise * t;
}
function ceilingNormal(a, y, x = a.length / 2) {
  if (!a.roof) return V(0, 0, -1);
  if (a.roof >= 3) {
    const e = .01, dx = (ceilingAt(a, x + e, y) - ceilingAt(a, x - e, y)) / (2 * e), dy = (ceilingAt(a, x, y + e) - ceilingAt(a, x, y - e)) / (2 * e);
    return norm(V(dx, dy, -1));
  }
  let slope = (a.ridgeHeight - a.height) / (a.roof === 2 ? a.width / 2 : a.width);
  if (a.roof === 2 && y > a.width / 2) slope = -slope;
  return norm(V(0, slope, -1));
}
function setOutline(a, points) {
  if (points.length < 3) throw new Error('Нужно минимум 3 точки контура');
  if (selfIntersects(points)) throw new Error('Стороны контура пересекаются. Обведите углы по порядку.');
  if (Math.abs(signedArea(points)) < 0.5) throw new Error('Контур слишком мал');
  const x0 = Math.min(...points.map(p => p.x)), y0 = Math.min(...points.map(p => p.y));
  const s = V(-x0, -y0);
  a.outline = points.map(p => V(p.x - x0, p.y - y0));
  a.length = Math.max(...a.outline.map(p => p.x));
  a.width = Math.max(...a.outline.map(p => p.y));
  a.underlay.offset = add(a.underlay.offset, s);
  a.underlay.lines = a.underlay.lines.map(p => add(p, s));
  for (const o of a.obstacles) { o.min = add(o.min, s); o.max = add(o.max, s); }
  a.fixtures = [];
}

// ---------- фотометрия ----------
function lower(a, v) { let lo = 0, hi = a.length - 1; while (lo < hi) { const m = (lo + hi + 1) >> 1; if (a[m] <= v) lo = m; else hi = m - 1; } return lo; }
function intensity(l, c, g) {
  const last = l.g.length - 1;
  if (g > l.g[last] + 1e-6 || g < l.g[0] - 1e-6) return 0;
  const j = lower(l.g, g), j2 = Math.min(j + 1, last);
  const tg = j2 === j ? 0 : clamp((g - l.g[j]) / (l.g[j2] - l.g[j]), 0, 1);
  c %= 360; if (c < 0) c += 360;
  const n = l.c.length, i = lower(l.c, c), i2 = (i + 1) % n, c2 = i2 === 0 ? 360 : l.c[i2];
  const tc = n === 1 ? 0 : (c - l.c[i]) / (c2 - l.c[i]);
  const a = l.cd[i][j] + (l.cd[i][j2] - l.cd[i][j]) * tg, b = l.cd[i2][j] + (l.cd[i2][j2] - l.cd[i2][j]) * tg;
  return a + (b - a) * tc;
}
function integratedFlux(l) {
  let sum = 0; const nc = 72, ng = 360, dc = 2 * Math.PI / nc, dg = Math.PI / ng;
  for (let i = 0; i < nc; i++) for (let j = 0; j < ng; j++) { const g = (j + .5) * dg; sum += intensity(l, (i + .5) * 360 / nc, g * DEG) * Math.sin(g) * dc * dg; }
  return sum;
}
function cosine(name, flux, watts, n, w, l) {
  const g = [], row = [], i0 = flux * (n + 1) / (2 * Math.PI);
  for (let k = 0; k <= 90; k++) { g.push(k); row.push(i0 * Math.pow(Math.max(0, Math.cos(k * Math.PI / 180)), n)); }
  return { name, flux, watts, areaWidth: w, areaLength: l, c: [0], g, cd: [row] };
}
/** Уличный: широкий вдоль дороги (C0/180), узкий поперёк. */
function street(name, flux, watts) {
  const g = Array.from({ length: 91 }, (_, k) => k);
  const along = g.map(k => k <= 65 ? 1 / Math.cos(k / DEG) ** 2.5 : k <= 80 ? (80 - k) / 15 / Math.cos(65 / DEG) ** 2.5 : 0);
  const across = g.map(k => Math.cos(k / DEG) ** 1.5);
  const l = { name, flux, watts, areaWidth: .3, areaLength: .5, c: [0, 90, 180, 270], g, cd: [along, across, along, across] };
  const k = flux / integratedFlux(l); l.cd = l.cd.map(row => row.map(v => v * k));
  return l;
}
const samples = () => [
  street('Тест: уличный, 100 Вт', 13000, 100),
  cosine('Тест: панель 600x600, 36 Вт', 4000, 36, 3, .6, .6),
  cosine('Тест: даунлайт, 15 Вт', 1500, 15, 4, .15, .15),
  cosine('Тест: колокол, 150 Вт', 22000, 150, 6, .35, .35),
  cosine('Тест: прожектор 90°, 200 Вт', 28000, 200, 2, .4, .4),
  cosine('Тест: прожектор 60°, 500 Вт', 70000, 500, 5, .5, .5),
  cosine('Тест: прожектор 30°, 1200 Вт', 165000, 1200, 20, .6, .6)];

function num(s) { const v = Number(String(s ?? '').trim().replace(',', '.')); if (String(s ?? '').trim() === '' || !isFinite(v)) throw new Error('Ошибка числа в файле светильника'); return v; }
function build(name, full, g) {
  const c = [...full.keys()].sort((a, b) => a - b), rows = c.map(k => full.get(k));
  if (c[0] > 1e-9) { c.unshift(0); rows.unshift(rows[0]); }
  return { name, c, g, cd: rows };
}
const put = (m, c, row) => { c %= 360; if (c < 0) c += 360; m.set(c, row); };
function parseIes(name, text) {
  const lines = text.replace(/\r/g, '').split('\n');
  const t = lines.findIndex(l => l.trim().toUpperCase().startsWith('TILT'));
  if (t < 0) throw new Error('IES: нет строки TILT');
  const tilt = lines[t].slice(lines[t].indexOf('=') + 1).trim().toUpperCase();
  if (tilt !== 'NONE' && tilt !== 'INCLUDE') throw new Error('IES: внешний TILT-файл не поддерживается');
  const tok = lines.slice(t + 1).join(' ').split(/[\s,\u001a]+/).filter(Boolean);
  let p = 0;
  const next = () => { if (p >= tok.length) throw new Error('IES: файл обрезан'); return num(tok[p++]); };
  if (tilt === 'INCLUDE') { next(); const pairs = next(); p += pairs * 2; }
  const lamps = next(), lumens = next(), mult = next(), nv = next(), nh = next(), type = next();
  if (type !== 1) throw new Error('IES: поддерживается только тип C');
  if (!(nv > 0 && nh > 0 && nv < 2000 && nh < 2000)) throw new Error('IES: неверное число углов');
  const units = next(), w = next(), l = next(); next();
  const ballast = next(); next();
  const watts = next(), m = units === 1 ? .3048 : 1;
  const v = Array.from({ length: nv }, next), h = Array.from({ length: nh }, next);
  const data = h.map(() => Array.from({ length: nv }, () => next() * mult * ballast));
  const full = new Map(), first = h[0], last = h[nh - 1];
  h.forEach((c, i) => {
    const d = data[i];
    if (nh === 1) full.set(0, d);
    else if (last <= 90 && first >= 0) { put(full, c, d); put(full, 180 - c, d); put(full, 180 + c, d); put(full, 360 - c, d); }
    else if (first >= 90) { put(full, c, d); put(full, 180 - c, d); }
    else if (last <= 180) { put(full, c, d); put(full, 360 - c, d); }
    else put(full, c, d);
  });
  const lum = build(name, full, v);
  Object.assign(lum, { areaWidth: Math.abs(w) * m, areaLength: Math.abs(l) * m, watts });
  lum.flux = lumens > 0 ? lumens * lamps : integratedFlux(lum);
  return lum;
}
function parseLdt(name, text) {
  const s = text.replace(/\r/g, '').split('\n');
  if (s.length < 30) throw new Error('LDT: файл слишком короткий');
  const isym = num(s[2]), mc = num(s[3]), ng = num(s[5]), ln = num(s[15]) / 1000;
  let wid = num(s[16]) / 1000; if (wid <= 0) wid = ln;
  let conv = num(s[23]); if (conv <= 0) conv = 1;
  const sets = num(s[25]); let p = 26;
  const flux = num(s[p + 2 * sets]), watts = num(s[p + 5 * sets]), count = Math.abs(num(s[p]));
  if (!count) throw new Error('LDT: не указано число ламп');
  p += 6 * sets + 10;
  const c = Array.from({ length: mc }, () => num(s[p++])), g = Array.from({ length: ng }, () => num(s[p++]));
  const planes = [];
  c.forEach((a, i) => { if (isym === 0 || (isym === 1 && i === 0) || (isym === 2 && a <= 180) || (isym === 3 && a >= 90 && a <= 270) || (isym === 4 && a <= 90)) planes.push(i); });
  if (isym === 3) planes.sort((a, b) => c[a] - c[b]);
  const k = flux / 1000 * conv, full = new Map();
  for (const i of planes) {
    const row = Array.from({ length: ng }, () => num(s[p++]) * k), a = c[i];
    put(full, a, row);
    if (isym === 2 || isym === 4) put(full, 360 - a, row);
    if (isym === 3) put(full, 180 - a, row);
    if (isym === 4) { put(full, 180 - a, row); put(full, 180 + a, row); }
  }
  return Object.assign(build(name, full, g), { flux, watts, areaLength: ln, areaWidth: wid });
}
function parsePhotometry(name, text) {
  if (/\.ies$/i.test(name)) return parseIes(name, text);
  if (/\.ldt$/i.test(name)) return parseLdt(name, text);
  throw new Error('Нужен файл .ies или .ldt');
}

// ---------- расчёт ----------
function angles(f, dir) {
  const axis = norm(sub(f.aim, f.position)), side = cross(axis, UP);
  let c0;
  if (len(side) < 1e-6) c0 = V(1, 0, 0);
  else {
    const k = Math.min(1, len(side) / .17);
    c0 = k >= 1 ? norm(side) : V(1, 0, 0);
    c0 = norm(sub(c0, mul(axis, dot(c0, axis))));
  }
  const c90 = norm(cross(c0, axis)), rot = (f.rotation || 0) / DEG;
  const u = add(mul(c0, Math.cos(rot)), mul(c90, Math.sin(rot))), v = sub(mul(c90, Math.cos(rot)), mul(c0, Math.sin(rot)));
  return [Math.atan2(dot(dir, v), dot(dir, u)) * DEG, Math.acos(clamp(dot(axis, dir), -1, 1)) * DEG];
}
const guth = (tau, sigma) => Math.exp((35.2 - .31889 * tau - 1.22 * Math.exp(-2 * tau / 9)) * 1e-3 * sigma + (21 + .26667 * tau - .002963 * tau * tau) * 1e-5 * sigma * sigma);

function grid(a) {
  const margin = a.layout === 0 ? Math.min(.5, .15 * Math.min(a.length, a.width)) : 0;
  const l = a.length - 2 * margin, w = a.width - 2 * margin;
  let d = Math.max(l, w);
  if (Math.min(l, w) > 0 && d / Math.min(l, w) >= 2) d = Math.min(l, w);
  const p = Math.min(10, .2 * Math.pow(5, Math.log10(d)));
  const nx = clamp(Math.ceil(l / p), 3, 60), ny = clamp(Math.ceil(w / p), 3, 60);
  return { nx, ny, x0: margin, y0: margin, dx: l / nx, dy: w / ny, lux: new Array(nx * ny) };
}
function isCalcPoint(a, p) {
  if (!inside(outlineOf(a), p.x, p.y)) return false;
  return !a.obstacles.some(o => p.x > o.min.x && p.x < o.max.x && p.y > o.min.y && p.y < o.max.y && p.z >= o.min.z && p.z <= o.max.z);
}

class Scene {
  constructor(area, library) {
    this.area = area;
    this.library = new Map(library.map(l => [l.name, l]));
    if (!(area.length > 0 && area.width > 0 && area.height > 0)) throw new Error('Размеры должны быть больше нуля');
    this.patches = []; this.concave = null; this.radiosity = null;
    if (area.kind === 0) {
      const o = outlineOf(area);
      if (!isConvex(o)) this.concave = o;
      this.buildPatches();
    }
  }
  find(name) { const l = this.library.get(name); if (!l) throw new Error('Не найден светильник: ' + name + '. Загрузите его файл IES/LDT.'); return l; }
  buildPatches() {
    const a = this.area, outline = outlineOf(a), L = a.length, W = a.width, H = a.height;
    const size = Math.sqrt(2 * (L * W + L * H + W * H) / 450);
    const nx = Math.max(2, Math.ceil(L / size));
    let ny = Math.max(2, Math.ceil(W / size));
    if (a.roof === 2 && ny % 2 === 1) ny++;
    const cells = [];
    for (let i = 0; i < nx; i++) for (let j = 0; j < ny; j++) {
      const p = V((i + .5) * L / nx, (j + .5) * W / ny);
      if (inside(outline, p.x, p.y)) cells.push(p);
    }
    if (!cells.length) throw new Error('Не удалось разбить контур помещения');
    const cell = planArea(a) / cells.length;
    const addPatch = (center, normal, area, rho) => this.patches.push({ center, normal, area, rho: clamp(rho, 0, .95), direct: 0, total: 0 });
    for (const p of cells) {
      addPatch(p, UP, cell, a.rhoFloor);
      const n = ceilingNormal(a, p.y, p.x);
      addPatch(V(p.x, p.y, ceilingAt(a, p.x, p.y)), n, cell / -n.z, a.rhoCeiling);
    }
    const orient = Math.sign(signedArea(outline));
    outline.forEach((s, k) => {
      const edge = sub(outline[(k + 1) % outline.length], s), l = len(edge);
      if (l < 1e-6) return;
      const normal = mul(V(-edge.y, edge.x), orient / l), nu = Math.max(a.roof ? 4 : 1, Math.ceil(l / size));
      for (let i = 0; i < nu; i++) {
        const p = add(s, mul(edge, (i + .5) / nu)), h = ceilingAt(a, p.x, p.y), nv = Math.max(2, Math.ceil(h / size));
        for (let j = 0; j < nv; j++) addPatch(V(p.x, p.y, (j + .5) * h / nv), normal, l / nu * h / nv, a.rhoWalls);
      }
    });
    this.form = this.patches.map(p => this.factors(p.center, p.normal));
  }
  factors(p, normal) {
    const f = new Float64Array(this.patches.length);
    let sum = 0;
    for (let j = 0; j < f.length; j++) {
      const q = this.patches[j], dx = q.center.x - p.x, dy = q.center.y - p.y, dz = q.center.z - p.z, r2 = dx * dx + dy * dy + dz * dz;
      if (r2 < 1e-9) continue;
      const r = Math.sqrt(r2), a = (normal.x * dx + normal.y * dy + normal.z * dz) / r, b = -(q.normal.x * dx + q.normal.y * dy + q.normal.z * dz) / r;
      if (a <= 1e-9 || b <= 1e-9) continue;
      if (this.concave && crossesWall(this.concave, add(p, mul(normal, .002)), add(q.center, mul(q.normal, .002)))) continue;
      f[j] = a * b * q.area / (Math.PI * r2 + q.area);
      sum += f[j];
    }
    if (sum > 0) for (let j = 0; j < f.length; j++) f[j] /= sum;
    return f;
  }
  shadowed(a, b) {
    if (this.concave && crossesWall(this.concave, a, b)) return true;
    for (const o of this.area.obstacles) {
      let t0 = 1e-6, t1 = 1 - 1e-6, hit = true;
      for (const k of ['x', 'y', 'z']) {
        const p = a[k], d = b[k] - a[k], lo = o.min[k], hi = o.max[k];
        if (Math.abs(d) < 1e-12) { if (p > lo && p < hi) continue; hit = false; break; }
        let u = (lo - p) / d, v = (hi - p) / d;
        if (u > v) [u, v] = [v, u];
        t0 = Math.max(t0, u); t1 = Math.min(t1, v);
        if (!(t0 < t1)) { hit = false; break; }
      }
      if (hit) return true;
    }
    return false;
  }
  direct(f, lum, point, normal) {
    const d = sub(point, f.position), r2 = dot(d, d);
    if (r2 < 1e-6) return 0;
    const dir = mul(d, 1 / Math.sqrt(r2)), cos = -dot(normal, dir);
    if (cos <= 0) return 0;
    const [c, g] = angles(f, dir), i = intensity(lum, c, g);
    if (i <= 0 || this.shadowed(f.position, point)) return 0;
    return i * cos / r2;
  }
  directAll(p, n) { let e = 0; for (const f of this.area.fixtures) e += this.direct(f, this.find(f.luminaire), p, n); return e * this.area.maintenance; }
  solve() {
    const ps = this.patches, n = ps.length;
    const rad = this.radiosity = new Float64Array(n);
    ps.forEach((p, i) => { p.direct = p.total = this.directAll(p.center, p.normal); rad[i] = p.rho * p.direct; });
    for (let it = 0; it < 200 && n; it++) {
      let change = 0;
      for (let i = 0; i < n; i++) {
        let s = 0; const row = this.form[i];
        for (let j = 0; j < n; j++) s += row[j] * rad[j];
        ps[i].total = ps[i].direct + s;
        const b = ps[i].rho * ps[i].total;
        change = Math.max(change, Math.abs(b - rad[i]));
        rad[i] = b;
      }
      if (change < .01) break;
    }
  }
  indirect(p, n) {
    if (!this.patches.length) return 0;
    if (!this.radiosity) this.solve();
    const f = this.factors(p, n); let s = 0;
    for (let j = 0; j < f.length; j++) s += f[j] * this.radiosity[j];
    return s;
  }
  illuminance(p, n) { return this.directAll(p, n) + this.indirect(p, n); }
  calculate() {
    this.solve();
    const a = this.area, r = grid(a);
    Object.assign(r, { objects: [], warnings: [], ugr: 0, watts: 0, flux: 0, min: Infinity, max: 0 });
    let sum = 0, count = 0;
    for (let j = 0; j < r.ny; j++) for (let i = 0; i < r.nx; i++) {
      const p = V(r.x0 + (i + .5) * r.dx, r.y0 + (j + .5) * r.dy, a.workPlane);
      if (!isCalcPoint(a, p)) { r.lux[j * r.nx + i] = NaN; continue; }
      const e = this.illuminance(p, UP);
      r.lux[j * r.nx + i] = e; sum += e; count++;
      r.min = Math.min(r.min, e); r.max = Math.max(r.max, e);
    }
    if (!count) throw new Error('Нет расчётных точек: объекты закрывают всю расчётную плоскость или контур слишком мал');
    r.average = sum / count;
    for (const o of a.obstacles) this.measure(o, r);
    r.uniformity = r.average > 0 ? r.min / r.average : 0;
    for (const f of a.fixtures) {
      const l = this.find(f.luminaire);
      r.watts += l.watts; r.flux += l.flux;
      if (Math.abs(f.position.z - a.workPlane) < 5 * Math.max(l.areaWidth, l.areaLength) && !r.warnings.length)
        r.warnings.push('Светильник близко к расчётной плоскости: повышенная погрешность.');
    }
    r.wattsPerM2 = r.watts / planArea(a);
    if (a.maxUgr > 0 && a.kind === 0 && a.fixtures.length) r.ugr = this.ugr();
    r.luxOk = r.average >= a.targetLux;
    r.uniformityOk = r.uniformity >= a.minUniformity;
    r.ugrOk = a.maxUgr <= 0 || r.ugr <= a.maxUgr + .05;
    r.ok = r.luxOk && r.uniformityOk && r.ugrOk;
    return r;
  }
  measure(o, r) {
    const a = this.area, d = sub(o.max, o.min);
    if (d.x <= 0 || d.y <= 0 || d.z <= 0) return;
    const x = V(d.x, 0, 0), y = V(0, d.y, 0), z = V(0, 0, d.z);
    const face = (name, origin, u, v, normal) => {
      const probe = add(add(add(origin, mul(u, .5)), mul(v, .5)), mul(normal, .02));
      if (a.kind === 0 && (!inside(outlineOf(a), probe.x, probe.y) || probe.z > ceilingAt(a, probe.x, probe.y))) return;
      const nu = clamp(Math.ceil(len(u)), 3, 10), nv = clamp(Math.ceil(len(v)), 3, 10), s = { name, average: 0, min: Infinity, max: 0 };
      for (let i = 0; i < nu; i++) for (let j = 0; j < nv; j++) {
        const e = this.illuminance(add(add(add(origin, mul(u, (i + .5) / nu)), mul(v, (j + .5) / nv)), mul(normal, .005)), normal);
        s.average += e / (nu * nv); s.min = Math.min(s.min, e); s.max = Math.max(s.max, e);
      }
      r.objects.push(s);
    };
    face(o.name + ': верх', add(o.min, z), x, y, UP);
    face(o.name + ': сторона Y-', o.min, x, z, V(0, -1, 0));
    face(o.name + ': сторона Y+', add(o.min, y), x, z, V(0, 1, 0));
    face(o.name + ': сторона X-', o.min, y, z, V(-1, 0, 0));
    face(o.name + ': сторона X+', add(o.min, x), y, z, V(1, 0, 0));
  }
  ugr() {
    const a = this.area, eye = Math.min(1.2, a.height * .8), L = a.length, W = a.width, o = outlineOf(a);
    let worst = 0;
    for (const [pos, view] of [[V(.1, W / 2, eye), V(1, 0)], [V(L - .1, W / 2, eye), V(-1, 0)], [V(L / 2, .1, eye), V(0, 1)], [V(L / 2, W - .1, eye), V(0, -1)]]) {
      if (!inside(o, pos.x, pos.y)) continue;
      const side = cross(view, UP), lb = this.indirect(pos, view) / Math.PI;
      if (lb <= 0) continue;
      let sum = 0;
      for (const f of a.fixtures) {
        const lum = this.find(f.luminaire), d = sub(f.position, pos), r = len(d), dir = mul(d, 1 / r), fwd = dot(dir, view);
        if (this.concave && crossesWall(this.concave, pos, f.position)) continue;
        if (fwd <= 0 || d.z <= 0) continue;
        const [c, g] = angles(f, mul(dir, -1)), i = intensity(lum, c, g);
        const projected = lum.areaWidth * lum.areaLength * Math.cos(g / DEG);
        if (i <= 0 || projected <= 1e-6 || this.shadowed(f.position, pos)) continue;
        const lumi = i / projected, p = guth(Math.atan2(Math.abs(dot(dir, side)), dir.z) * DEG, Math.acos(Math.min(1, fwd)) * DEG);
        sum += lumi * lumi * (projected / (r * r)) / (p * p);
      }
      if (sum > 0) worst = Math.max(worst, 8 * Math.log10(.25 / lb * sum));
    }
    return Math.max(0, worst);
  }
}

// ---------- расстановка ----------
const MAX = 600;
const position = (i, n, length, inset) => n === 1 ? length / 2 : (inset + i) * length / (n - 1 + 2 * inset);
function ceilingLayout(scene, lum) {
  const a = scene.area, h = Math.min(a.mountHeight, a.height) - .02;
  if (h <= a.workPlane) throw new Error('Высота подвеса ниже расчётной плоскости');
  const estimate = Math.floor(Math.max(1, Math.floor(a.targetLux * planArea(a) / a.maintenance / lum.flux * .6)));
  const outline = outlineOf(a), options = [];
  for (let nx = 1; nx <= 40; nx++) for (let ny = 1; ny <= 40; ny++) {
    const n = nx * ny, ratio = (a.length / nx) / (a.width / ny);
    if (n >= estimate && n <= MAX && ratio < 2.2 && ratio > 1 / 2.2) options.push([nx, ny]);
  }
  const skew = o => Math.abs(Math.log((a.length / o[0]) / (a.width / o[1])));
  options.sort((p, q) => p[0] * p[1] - q[0] * q[1] || skew(p) - skew(q));
  let best = null, bestFixtures = null, bestScore = -Infinity, attempts = 0;
  for (const o of options) {
    if (best && (o[0] * o[1] > 2 * bestFixtures.length + 20 || attempts > 60)) break;
    let r = null;
    for (const inset of [.5, .35, .2]) {
      a.fixtures = [];
      for (let i = 0; i < o[0]; i++) for (let j = 0; j < o[1]; j++) {
        const px = position(i, o[0], a.length, inset), py = position(j, o[1], a.width, inset);
        if (!inside(outline, px, py)) continue;
        const p = V(px, py, Math.min(a.mountHeight, ceilingAt(a, px, py)) - .02);
        a.fixtures.push({ position: p, aim: V(p.x, p.y, 0), rotation: 0, luminaire: lum.name });
      }
      if (!a.fixtures.length) continue;
      r = scene.calculate(); attempts++;
      if (r.ok) return r;
      const score = Math.min(1, r.average / a.targetLux) * 10 + Math.min(1, r.uniformity / a.minUniformity) - (r.ugrOk ? 0 : .1) - .0001 * a.fixtures.length;
      if (score > bestScore) { bestScore = score; best = r; bestFixtures = a.fixtures; }
      if (r.average < .9 * a.targetLux) break;
    }
    if (r && r.average > 2 * a.targetLux) break;
  }
  if (!best) throw new Error('Светильник слишком слабый для этой площади');
  a.fixtures = bestFixtures;
  const result = scene.calculate();
  result.warnings.push('Автоподбор не выполнил все требования. Попробуйте другой светильник или высоту.');
  return result;
}
function mounts(a) {
  const list = [], n = Math.max(2, Math.floor(a.masts / 2));
  for (let i = 0; i < n; i++) {
    const t = n === 2 ? .15 + .7 * i : i / (n - 1);
    list.push(V(a.length * t, -a.mastOffset, a.mountHeight), V(a.length * t, a.width + a.mastOffset, a.mountHeight));
  }
  return list;
}
function aimedLayout(scene, lum) {
  const a = scene.area; a.fixtures = [];
  const gr = grid(a), points = [], outline = outlineOf(a);
  for (let i = 0; i < gr.nx; i++) for (let j = 0; j < gr.ny; j++) {
    const p = V((i + .5) * gr.dx, (j + .5) * gr.dy, a.workPlane);
    if (isCalcPoint(a, p)) points.push(p);
  }
  const cand = [];
  for (const m of mounts(a)) for (let i = 0; i <= 14; i++) for (let j = 0; j <= 8; j++) {
    const aim = V(i * a.length / 14, j * a.width / 8);
    if (Math.acos(-norm(sub(aim, m)).z) * DEG <= 70 && inside(outline, aim.x * .998 + a.length * .001, aim.y * .998 + a.width * .001))
      cand.push({ position: m, aim, rotation: 0, luminaire: lum.name });
  }
  if (!cand.length) throw new Error('Мачты слишком низкие: увеличьте высоту');
  const np = points.length, contrib = cand.map(c => Float64Array.from(points, p => scene.direct(c, lum, p, UP) * a.maintenance));
  const goal = a.targetLux * 1.12, e = new Float64Array(np), chosen = [];
  const pick = () => {
    let best = 0, bestCost = Infinity;
    for (let c = 0; c < contrib.length; c++) {
      let cost = 0; const row = contrib[c];
      for (let p = 0; p < np; p++) { const d = (e[p] + row[p]) / goal - 1; cost += d < 0 ? 4 * d * d : d * d; if (cost >= bestCost) break; }
      if (cost < bestCost) { bestCost = cost; best = c; }
    }
    return best;
  };
  const apply = (c, sign) => { for (let p = 0; p < np; p++) e[p] += sign * contrib[c][p]; };
  let count = clamp(Math.floor(a.targetLux * planArea(a) / (lum.flux * a.maintenance)), 2, MAX), best = null, bestScore = -Infinity;
  while (count <= MAX) {
    while (chosen.length < count) { const c = pick(); chosen.push(c); apply(c, 1); }
    for (let sweep = 0; sweep < 8; sweep++) {
      let moved = false;
      for (let k = 0; k < chosen.length; k++) {
        const old = chosen[k]; apply(old, -1);
        const nx = pick(); chosen[k] = nx; apply(nx, 1);
        moved = moved || nx !== old;
      }
      if (!moved) break;
    }
    let sum = 0, min = Infinity;
    for (let p = 0; p < np; p++) { sum += e[p]; min = Math.min(min, e[p]); }
    const avg = sum / np, u = min / avg, score = Math.min(1, avg / a.targetLux) * 10 + Math.min(a.minUniformity, u);
    if (score > bestScore) { bestScore = score; best = chosen.slice(); }
    if (avg >= a.targetLux && u >= a.minUniformity) break;
    if (avg > 2 * a.targetLux) break;
    count += Math.max(1, Math.floor(count / 12));
  }
  a.fixtures = best.map(c => ({ ...cand[c] }));
  const r = scene.calculate();
  if (!r.luxOk || !r.uniformityOk) r.warnings.push('Автоподбор не выполнил все требования. Измените высоту, число мачт или тип прожектора.');
  return r;
}
/** Опоры вдоль дороги: наименьшее число, при котором выполняются требования (с одной или двух сторон). */
function roadLayout(scene, lum) {
  const a = scene.area, options = [];
  if (a.mountHeight <= a.workPlane) throw new Error('Высота опор ниже расчётной плоскости');
  for (const sides of [1, 2]) for (let n = 1; n <= 40; n++) options.push([n, sides]);
  options.sort((p, q) => p[0] * p[1] - q[0] * q[1] || p[1] - q[1]);
  let best = null, bestFixtures = null, bestScore = -Infinity;
  for (const [n, sides] of options) {
    a.fixtures = [];
    for (let i = 0; i < n; i++) for (let s = 0; s < sides; s++) {
      const x = (i + .5) * a.length / n;
      a.fixtures.push({ position: V(x, s ? a.width + a.mastOffset : -a.mastOffset, a.mountHeight), aim: V(x, s ? a.width * .7 : a.width * .3, 0), rotation: 0, luminaire: lum.name });
    }
    const r = scene.calculate();
    if (r.ok) return r;
    const score = Math.min(1, r.average / a.targetLux) * 10 + Math.min(a.minUniformity, r.uniformity) - .001 * a.fixtures.length;
    if (score > bestScore) { bestScore = score; best = r; bestFixtures = a.fixtures; }
    if (r.average > 3 * a.targetLux) break;
  }
  a.fixtures = bestFixtures;
  best.warnings.push('Автоподбор не выполнил все требования. Измените высоту опор или светильник.');
  return best;
}
function autoPlace(area, library) {
  const scene = new Scene(area, library), lum = scene.find(area.luminaire), before = area.fixtures;
  if (!(lum.flux > 0)) throw new Error('У светильника не задан световой поток');
  try { return area.layout === 3 ? roadLayout(scene, lum) : area.layout === 2 ? aimedLayout(scene, lum) : ceilingLayout(scene, lum); }
  catch (e) { area.fixtures = before; throw e; }
}
/** Пробная расстановка для подбора; null - светильник не подходит по мощности. */
function tryLuminaire(area, lum, library) {
  if (!(lum.flux > 0)) return null;
  const estimate = area.targetLux * planArea(area) / (lum.flux * area.maintenance);
  if (estimate > (area.layout === 1 ? 80 : 150) || estimate < .15) return null;
  const trial = { ...area, fixtures: [], luminaire: lum.name };
  try { const result = autoPlace(trial, library); return { luminaire: lum.name, trial, result }; }
  catch (e) { return null; }
}

// ---------- нормы (ориентировочные, EN 12464-1 и EN 12193) ----------
const PANEL = 'Тест: панель 600x600, 36 Вт', DOWN = 'Тест: даунлайт, 15 Вт', BAY = 'Тест: колокол, 150 Вт';
const NORMS = [];
const room = (name, lux, u0, ugr, l, w, h, wp, lum) => NORMS.push({ name, lux, u0, ugr, length: l, width: w, height: h, wp, kind: 0, layout: 0, lum });
room('Офис', 500, .6, 19, 6, 5, 3, .75, PANEL); room('Переговорная', 500, .6, 19, 7, 5, 3, .75, PANEL);
room('Класс / аудитория', 500, .6, 19, 9, 7, 3.2, .75, PANEL); room('Коридор', 100, .4, 28, 12, 2, 2.8, 0, DOWN);
room('Лестница', 100, .4, 25, 5, 3, 3, 0, PANEL); room('Торговый зал', 300, .4, 22, 15, 10, 4, .75, PANEL);
room('Жилая комната', 150, .4, 0, 5, 4, 2.7, .75, DOWN); room('Склад', 100, .4, 25, 24, 12, 8, 0, BAY);
room('Производство (средняя точность)', 300, .6, 25, 24, 12, 6, .85, BAY);
function sport(name, lux, u, l, w, h, outdoor) {
  ['I', 'II', 'III'].forEach((cls, i) => NORMS.push({
    name: name + ', класс ' + cls, lux: lux[i], u0: u[i], ugr: 0, length: l, width: w, height: h, wp: 0, kind: outdoor ? 1 : 0, layout: outdoor ? 2 : 1,
    lum: !outdoor ? BAY : l < 50 ? 'Тест: прожектор 90°, 200 Вт' : lux[i] >= 200 ? 'Тест: прожектор 30°, 1200 Вт' : 'Тест: прожектор 60°, 500 Вт'
  }));
}
sport('Зал: баскетбол/волейбол/гандбол', [750, 500, 200], [.7, .7, .5], 28, 15, 9);
sport('Зал: теннис', [750, 500, 300], [.7, .7, .5], 24, 11, 10);
sport('Футбол', [500, 200, 75], [.7, .6, .5], 105, 68, 30, true);
sport('Теннис открытый', [500, 300, 200], [.7, .7, .6], 24, 11, 12, true);
sport('Баскетбол открытый', [500, 200, 75], [.7, .6, .5], 28, 15, 12, true);
const STREET = 'Тест: уличный, 100 Вт';
function outdoor(name, lux, u0, l, w, h, layout, lum) { NORMS.push({ name, lux, u0, ugr: 0, length: l, width: w, height: h, wp: 0, kind: 1, layout, lum }); }
outdoor('Парковка, малое движение', 5, .25, 40, 20, 8, 2, 'Тест: прожектор 90°, 200 Вт');
outdoor('Парковка, среднее движение', 10, .25, 40, 20, 8, 2, 'Тест: прожектор 90°, 200 Вт');
outdoor('Парковка, интенсивное движение', 20, .25, 40, 20, 8, 2, 'Тест: прожектор 90°, 200 Вт');
[['P1', 15], ['P2', 10], ['P3', 7.5], ['P4', 5]].forEach(([c, lux]) => outdoor('Дорога / двор, класс ' + c, lux, .2, 100, 7, 8, 3, STREET));
function applyNorm(a, n) { Object.assign(a, { norm: n.name, targetLux: n.lux, minUniformity: n.u0, maxUgr: n.ugr, workPlane: n.wp, kind: n.kind, layout: n.layout }); }
function createArea(n) {
  const a = {
    name: n.name, length: n.length, width: n.width, height: n.height, mountHeight: n.height, roof: 0, ridgeHeight: n.height + 1.5,
    rhoCeiling: .7, rhoWalls: .5, rhoFloor: .2, maintenance: .8, masts: n.length > 60 ? 4 : 6, mastOffset: n.length > 60 ? 8 : 4,
    windowArea: 0, emergencyEvery: 0, emergencyFlux: 100, neighborDist: 0, luminaire: n.lum, outline: [], fixtures: [], obstacles: [], underlay: { image: '', w: 0, h: 0, mpp: .02, offset: V(0, 0), lines: [] }
  };
  applyNorm(a, n);
  if (n.layout === 3) { a.mastOffset = .5; a.masts = 4; }
  return a;
}

// ---------- DXF ----------
function parseDxf(text) {
  const s = text.replace(/\r/g, '').split('\n'), pairs = [];
  for (let i = 0; i + 1 < s.length; i += 2) {
    const code = Number(s[i].trim());
    if (!Number.isInteger(code) || !s[i].trim()) throw new Error('Это не текстовый DXF. Сохраните чертёж как ASCII DXF.');
    pairs.push([code, s[i + 1].trim()]);
  }
  // разбор на объекты: секция ENTITIES и определения блоков
  const main = [], blocks = new Map();
  let units = 0, section = '', e = null, block = null, poly = null;
  const flush = () => {
    if (!e) return;
    const list = section === 'BLOCKS' ? block?.items : section === 'ENTITIES' ? main : null;
    if (e.type === 'BLOCK') { block = { x: e.get(10), y: e.get(20), items: [] }; blocks.set(e.name, block); }
    else if (e.type === 'VERTEX') poly?.pts.push([e.get(10), e.get(20)]);
    else if (e.type === 'SEQEND') poly = null;
    else if (list) { list.push(e); if (e.type === 'POLYLINE') poly = e; }
    e = null;
  };
  pairs.forEach(([code, v], i) => {
    if (code === 9 && v === '$INSUNITS' && pairs[i + 1]) { units = Number(pairs[i + 1][1]) || 0; return; }
    if (code === 0) {
      flush();
      if (v === 'ENDSEC') section = '';
      e = { type: v, name: '', pts: [], n: {}, get(c, d = 0) { return this.n[c] ?? d; } };
      return;
    }
    if (!e) return;
    if (code === 2) { if (e.type === 'SECTION') section = v; else e.name = v; return; }
    const n = Number(v);
    if (!isFinite(n)) return;
    if (e.type === 'LWPOLYLINE' && code === 10) e.x = n;
    else if (e.type === 'LWPOLYLINE' && code === 20) e.pts.push([e.x, n]);
    else e.n[code] = n;
  });
  flush();

  const d = { lines: [], contours: [] };
  const push = (p, q) => { if (d.lines.length > 80000) throw new Error('Слишком большой чертёж: оставьте только нужный этаж'); d.lines.push(p, q); };
  const chain = (points, closed) => {
    if (points.length < 2) return;
    if (points.length > 3 && len(sub(points[0], points[points.length - 1])) < 1e-6) { points.pop(); closed = true; }
    for (let i = 0; i < points.length - (closed ? 0 : 1); i++) push(points[i], points[(i + 1) % points.length]);
    if (closed && points.length >= 3) d.contours.push(points);
  };
  let budget = 200000;
  const emit = (list, at, depth) => {
    for (const t of list) {
      if (--budget < 0) throw new Error('Слишком большой чертёж: оставьте только нужный этаж');
      if (t.type === 'LINE') push(at(t.get(10), t.get(20)), at(t.get(11), t.get(21)));
      else if (t.type === 'LWPOLYLINE' || t.type === 'POLYLINE') chain(t.pts.map(p => at(p[0], p[1])), (t.get(70) & 1) !== 0);
      else if (t.type === 'ARC' || t.type === 'CIRCLE') {
        const from = t.type === 'ARC' ? t.get(50) : 0;
        let span = t.type === 'ARC' ? (t.get(51) - from + 360) % 360 : 360;
        if (!span) span = 360;
        const k = Math.max(2, Math.ceil(span / 15)), r = t.get(40);
        for (let i = 0; i < k; i++) {
          const q = j => { const g = (from + span * j / k) / DEG; return at(t.get(10) + r * Math.cos(g), t.get(20) + r * Math.sin(g)); };
          push(q(i), q(i + 1));
        }
      } else if (t.type === 'INSERT' && depth < 6) {
        const b = blocks.get(t.name);
        if (!b) continue;
        const g = t.get(50) / DEG, sx = t.get(41, 1), sy = t.get(42, 1), c = Math.cos(g), sn = Math.sin(g);
        emit(b.items, (x, y) => { const u = (x - b.x) * sx, v = (y - b.y) * sy; return at(t.get(10) + u * c - v * sn, t.get(20) + u * sn + v * c); }, depth + 1);
      }
    }
  };
  emit(main, (x, y) => V(x, y), 0);
  if (!d.lines.length) throw new Error('В DXF не найдено линий');
  const xs = d.lines.map(p => p.x), ys = d.lines.map(p => p.y);
  const x0 = xs.reduce((a, b) => Math.min(a, b)), y0 = ys.reduce((a, b) => Math.min(a, b));
  const ext = Math.max(xs.reduce((a, b) => Math.max(a, b)) - x0, ys.reduce((a, b) => Math.max(a, b)) - y0);
  const k = { 1: .0254, 2: .3048, 4: .001, 5: .01, 6: 1 }[units] || (ext > 500 ? .001 : 1);
  const map = p => V((p.x - x0) * k, (p.y - y0) * k);
  d.lines = d.lines.map(map);
  d.contours = d.contours.map(c => c.map(map)).sort((a, b) => Math.abs(signedArea(b)) - Math.abs(signedArea(a)));
  return d;
}

// ---------- дополнительные проверки (только на сайте) ----------
/** Окна (КЕО), аварийный свет, вертикальная освещённость, блики GR, засветка соседей. */
function extras(scene, r) {
  const a = scene.area, out = {}, sport = /класс (I|II|III)$/.test(a.norm) && !a.norm.startsWith('Дорога');
  if (a.kind === 0 && a.windowArea > 0) {
    const floor = planArea(a), o = outlineOf(a);
    let walls = 0; o.forEach((p, i) => { walls += len(sub(o[(i + 1) % o.length], p)) * a.height; });
    const win = Math.min(a.windowArea, walls), total = 2 * floor + walls;
    const R = (floor * (a.rhoCeiling + a.rhoFloor) + (walls - win) * a.rhoWalls + win * .1) / total;
    out.daylight = .7 * win * 65 / (total * (1 - R * R)); // средний КЕО по формуле BRE, %
  }
  // расчётные точки с шагом около метра
  const points = [], nx = clamp(Math.ceil(a.length), 4, 40), ny = clamp(Math.ceil(a.width), 4, 30), o = outlineOf(a);
  for (let i = 0; i < nx; i++) for (let j = 0; j < ny; j++) {
    const p = V((i + .5) * a.length / nx, (j + .5) * a.width / ny, a.workPlane);
    if (isCalcPoint(a, p) && inside(o, p.x, p.y)) points.push(p);
  }
  if (a.emergencyEvery > 0 && a.fixtures.length && points.length) {
    const lamps = a.fixtures.filter((f, i) => i % Math.round(a.emergencyEvery) === 0);
    let min = Infinity, max = 0;
    for (const p of points) {
      let e = 0; for (const f of lamps) e += scene.direct(f, scene.find(f.luminaire), p, UP);
      e *= a.maintenance * a.emergencyFlux / 100; // без отражений, как требует EN 1838
      min = Math.min(min, e); max = Math.max(max, e);
    }
    const need = /Коридор|Лестница/.test(a.norm) ? 1 : .5;
    out.emergency = { count: lamps.length, min, max, need, ok: min >= need && max <= 40 * min };
  }
  if (sport && a.fixtures.length && points.length) {
    let sum = 0, min = Infinity, n = 0;
    for (const dir of [V(1, 0), V(-1, 0), V(0, 1), V(0, -1)]) for (const p of points) {
      const e = scene.illuminance(V(p.x, p.y, 1.5), dir); sum += e; n++; min = Math.min(min, e);
    }
    out.vertical = { average: sum / n, min };
  }
  if (sport && a.kind === 1 && a.fixtures.length) {
    const veil = .035 * .2 * r.average / Math.PI; // яркость поля, отражение покрытия 0.2
    let gr = 0;
    for (const fx of [.1, .3, .5, .7, .9]) for (const fy of [.2, .5, .8]) for (let k = 0; k < 8; k++) {
      const eye = V(fx * a.length, fy * a.width, 1.5), g = k * Math.PI / 4, view = norm(V(Math.cos(g), Math.sin(g), -Math.tan(2 / DEG)));
      let lv = 0;
      for (const f of a.fixtures) {
        const dir = norm(sub(f.position, eye)), theta = Math.acos(clamp(dot(dir, view), -1, 1)) * DEG;
        if (theta > 60) continue;
        lv += 10 * scene.direct(f, scene.find(f.luminaire), eye, view) * a.maintenance / Math.max(1.5, theta) ** 2;
      }
      if (lv > 0 && veil > 0) gr = Math.max(gr, 27 + 24 * Math.log10(lv / Math.pow(veil, .9)));
    }
    const limit = /III$/.test(a.norm) ? 55 : 50;
    out.glare = { gr, limit, ok: gr <= limit };
  }
  if (a.kind === 1 && a.neighborDist > 0 && a.fixtures.length) {
    const D = a.neighborDist, L = a.length, W = a.width;
    let max = 0;
    for (let i = 0; i <= 10; i++) for (const z of [1.5, 4, 8]) {
      const t = i / 10;
      for (const [p, n] of [[V(t * L, -D, z), V(0, 1)], [V(t * L, W + D, z), V(0, -1)], [V(-D, t * W, z), V(1, 0)], [V(L + D, t * W, z), V(-1, 0)]]) {
        let e = 0; for (const f of a.fixtures) e += scene.direct(f, scene.find(f.luminaire), p, n);
        max = Math.max(max, e); // без коэффициента эксплуатации: новые светильники
      }
    }
    out.neighbor = max;
  }
  return out;
}

const LC = { V, add, sub, mul, len, norm, outlineOf, signedArea, planArea, inside, ceilingAt, ceilingNormal, setOutline, selfIntersects,
  intensity, samples, parsePhotometry, Scene, grid, autoPlace, tryLuminaire, mounts, extras, NORMS, applyNorm, createArea, parseDxf };
if (typeof module !== 'undefined') module.exports = LC; else root.LC = LC;
})(this);
