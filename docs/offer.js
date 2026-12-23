// Коммерческая часть: свой каталог, предложение, окупаемость, выгрузка, ссылка на проект.
'use strict';
const CATKEY = 'lightcalc.catalog';
/** Свой каталог живёт в браузере и общий для всех проектов. */
function catalog() {
  try { const c = JSON.parse(localStorage.getItem(CATKEY)); if (c) return { files: c.files || [], items: c.items || {}, company: c.company || {} }; } catch (e) { }
  return { files: [], items: {}, company: {} };
}
function saveCatalog(change) {
  const c = catalog(); change(c);
  try { localStorage.setItem(CATKEY, JSON.stringify(c)); } catch (e) { say('Не удалось сохранить каталог в браузере'); }
}
const OFFER = { company: '', contacts: '', logo: '', install: 0, mast: 0, other: 0, discount: 0, vat: 0, days: 14, oldKw: 0, hours: 3000, tariff: 0 };
function offerOf(p) { return p.offer || (p.offer = { ...OFFER, ...catalog().company }); }
function cleanOffer(o) {
  const out = { ...OFFER };
  for (const k in OFFER) if (o?.[k] !== undefined) out[k] = typeof OFFER[k] === 'number' ? Math.max(0, +o[k] || 0) : String(o[k]);
  if (!/^data:image\/(png|jpeg);base64,[A-Za-z0-9+/=]+$/.test(out.logo)) out.logo = '';
  return out;
}
const priceOf = name => project.prices[name] ?? catalog().items[name]?.price ?? 0;

/** Импорт цен: строки «название;цена;артикул». Название - как в списке светильников. */
function importPrices(text) {
  let done = 0; const unknown = [];
  for (const line of text.split(/\r?\n/)) {
    const [name, price, article] = line.split(/[;\t]/).map(s => (s || '').trim().replace(/^"|"$/g, ''));
    const value = Number(String(price).replace(/\s/g, '').replace(',', '.'));
    if (!name || !(value > 0)) continue;
    const found = library.find(l => l.name === name || l.name.replace(/\.(ies|ldt)$/i, '') === name);
    if (!found) { unknown.push(name); continue; }
    project.prices[found.name] = value; done++;
    saveCatalog(c => c.items[found.name] = { price: value, article: article || c.items[found.name]?.article || '' });
  }
  return { done, unknown };
}

/** Спецификация и суммы по всему проекту. */
function totals() {
  const spec = {}; let watts = 0, masts = 0;
  for (const a of project.areas) {
    for (const f of a.fixtures) { spec[f.luminaire] = (spec[f.luminaire] || 0) + 1; watts += library.find(l => l.name === f.luminaire)?.watts || 0; }
    if (a.layout === 2 && a.fixtures.length) masts += LC.mounts(a).length;
    if (a.layout === 3 && a.fixtures.length) masts += new Set(a.fixtures.map(f => f.position.x.toFixed(1) + ';' + f.position.y.toFixed(1))).size;
  }
  const o = offerOf(project), items = catalog().items;
  const rows = Object.entries(spec).map(([name, n]) => ({ name, article: items[name]?.article || '', n, price: priceOf(name), sum: priceOf(name) * n }));
  const lamps = rows.reduce((s, r) => s + r.n, 0), equipment = rows.reduce((s, r) => s + r.sum, 0);
  if (o.install && lamps) rows.push({ name: 'Монтаж светильников', article: '', n: lamps, price: o.install, sum: o.install * lamps });
  if (o.mast && masts) rows.push({ name: 'Опоры / мачты с установкой', article: '', n: masts, price: o.mast, sum: o.mast * masts });
  if (o.other) rows.push({ name: 'Кабель, щиты, прочие работы', article: '', n: 1, price: o.other, sum: o.other });
  const sum = rows.reduce((s, r) => s + r.sum, 0), discount = sum * Math.min(100, o.discount) / 100, vat = (sum - discount) * o.vat / 100, total = sum - discount + vat;
  const saved = o.oldKw > 0 ? (o.oldKw - watts / 1000) * o.hours : 0, money = saved * o.tariff;
  return { rows, equipment, sum, discount, vat, total, watts, saved, money, years: money > 0 && total > 0 ? total / money : 0, missing: rows.some(r => !r.price) };
}

function offerPage() {
  const o = offerOf(project), t = totals();
  const field = (label, key, type = 'number') => `<div class="row">${label}<input style="width:240px" type="${type}" min="0" data-of="${key}" value="${esc(o[key] || '')}"></div>`;
  return `<div class="noprint" style="max-width:520px"><h4>Ваша компания</h4>${field('Название', 'company', 'text')}${field('Телефон, e-mail', 'contacts', 'text')}
  <button data-act="logo">Загрузить логотип</button> ${o.logo ? '<button data-act="nologo">Убрать логотип</button>' : ''}
  <h4>Цены и условия</h4>${field('Монтаж одного светильника, ₸', 'install')}${field('Одна опора / мачта, ₸', 'mast')}${field('Кабель и прочее, ₸', 'other')}${field('Скидка, %', 'discount')}${field('НДС сверху, %', 'vat')}${field('Действует дней', 'days')}
  <h4>Окупаемость (если заменяете старый свет)</h4>${field('Мощность старого света, кВт', 'oldKw')}${field('Часов работы в год', 'hours')}${field('Тариф, ₸ за кВт·ч', 'tariff')}
  <p><button class="main" data-act="print">Печать / сохранить в PDF</button><button class="wide" data-act="csv">Выгрузить смету в Excel (CSV)</button></p></div>
  <div id="offer">${o.logo ? `<img alt="" src="${o.logo}" style="max-height:70px;max-width:220px">` : ''}<h2>Коммерческое предложение</h2>
  <p>${[o.company, o.contacts, project.client && 'Для: ' + project.client, project.address && 'Объект: ' + project.address, 'Дата: ' + new Date().toLocaleDateString('ru'), o.days && `Действительно ${o.days} дн.`].filter(Boolean).map(esc).join('<br>')}</p>
  <table><tr><th>Наименование</th><th>Артикул</th><th>Кол-во</th><th>Цена, ₸</th><th>Сумма, ₸</th></tr>${t.rows.map(r => `<tr><td>${esc(r.name)}</td><td>${esc(r.article)}</td><td>${r.n}</td><td>${r.price ? fmt(r.price) : '—'}</td><td>${r.sum ? fmt(r.sum) : '—'}</td></tr>`).join('')}
  ${t.discount ? `<tr><td colspan="4">Скидка ${o.discount}%</td><td>−${fmt(t.discount)}</td></tr>` : ''}${t.vat ? `<tr><td colspan="4">НДС ${o.vat}%</td><td>${fmt(t.vat)}</td></tr>` : ''}<tr><th colspan="4">Итого</th><th>${fmt(t.total)}</th></tr></table>
  ${!t.rows.length ? '<p class="no">Сначала расставьте светильники.</p>' : t.missing ? '<p class="no">Не у всех позиций указана цена — итог неполный.</p>' : ''}
  <p>Установленная мощность: ${fmt(t.watts / 1000, 2)} кВт.</p>
  ${o.oldKw > 0 ? t.money > 0 ? `<p><b>Экономия: ${fmt(t.saved)} кВт·ч в год = ${fmt(t.money)} ₸.</b>${t.years ? ` Окупаемость около ${fmt(t.years, 1)} лет.` : ''}</p>` : t.saved <= 0 ? '<p class="no">Новый свет потребляет не меньше старого — экономии нет.</p>' : '<p class="hint">Укажите тариф, чтобы посчитать окупаемость.</p>' : ''}
  </div>`;
}

/** Excel с русскими настройками: разделитель «;» и BOM. Формулы из названий не выполняются. */
function csvText() {
  const cell = v => { let s = String(v); if (/^[=+\-@]/.test(s)) s = "'" + s; return '"' + s.replace(/"/g, '""') + '"'; };
  const t = totals(), money = v => Math.round(v * 100) / 100;
  const lines = [['Наименование', 'Артикул', 'Кол-во', 'Цена', 'Сумма'], ...t.rows.map(r => [r.name, r.article, r.n, money(r.price), money(r.sum)])];
  if (t.discount) lines.push(['Скидка', '', '', '', money(-t.discount)]);
  if (t.vat) lines.push(['НДС', '', '', '', money(t.vat)]);
  lines.push(['Итого', '', '', '', money(t.total)]);
  return '\ufeff' + lines.map(l => l.map(v => typeof v === 'number' ? String(v).replace('.', ',') : cell(v)).join(';')).join('\r\n');
}
function download(name, text, type) {
  const url = URL.createObjectURL(new Blob([text], { type })), link = document.createElement('a');
  link.href = url; link.download = name; document.body.appendChild(link); link.click(); link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
const fileName = () => project.name.replace(/[^\p{L}\p{N} _-]/gu, '') || 'project';

// ---------- ссылка на проект: всё внутри самой ссылки, без сервера ----------
const toB64 = bytes => { let s = ''; for (let i = 0; i < bytes.length; i += 8192) s += String.fromCharCode(...bytes.subarray(i, i + 8192)); return btoa(s).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, ''); };
const fromB64 = s => Uint8Array.from(atob(s.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0));
const pipe = async (bytes, stream) => new Uint8Array(await new Response(new Blob([bytes]).stream().pipeThrough(stream)).arrayBuffer());
async function projectLink() {
  const light = JSON.stringify(project, (k, v) => k === 'underlay' ? undefined : v);
  const packed = await pipe(new TextEncoder().encode(light), new CompressionStream('deflate-raw'));
  return location.href.split(/[?#]/)[0] + '#p=' + toB64(packed);
}
async function readLink(hash) {
  const bytes = await pipe(fromB64(hash.slice(3)), new DecompressionStream('deflate-raw'));
  return JSON.parse(new TextDecoder().decode(bytes));
}
