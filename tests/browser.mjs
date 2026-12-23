// Сквозная проверка сайта в headless Chromium.
// npm i @sparticuz/chromium puppeteer-core; затем: node tests/browser.mjs <папка с test.ies и test.dxf>
import { createRequire } from 'module';
import path from 'path';
import fs from 'fs';
const require = createRequire(path.resolve(process.argv[2], 'x.js'));
const chromium = (await import(require.resolve('@sparticuz/chromium'))).default;
const puppeteer = (await import(require.resolve('puppeteer-core'))).default;
const dir = path.resolve(process.argv[2]), site = new URL('../docs/index.html', import.meta.url).href;
const b = await puppeteer.launch({ executablePath: await chromium.executablePath(), args: chromium.args, headless: true });
const pg = await b.newPage(), errors = [];
pg.on('pageerror', e => errors.push(e.message));
pg.on('console', m => m.type() === 'error' && errors.push(m.text()));
await pg.setViewport({ width: 1366, height: 800 });
await pg.goto(site);
let failed = 0;
const check = (name, ok, info = '') => { console.log((ok ? 'OK   ' : 'FAIL ') + name + ' ' + info); if (!ok) failed++; };
const ev = s => pg.evaluate(s);
const wait = (s, t = 30000) => pg.waitForFunction(s, { timeout: t });
const idle = () => wait('!busy && !!current()');
const shot = n => pg.screenshot({ path: path.join(dir, n + '.png') });
const click = s => pg.click(s);
const set = (sel, value) => pg.$eval(sel, (e, v) => { e.value = v; e.dispatchEvent(new Event('change', { bubbles: true })); }, value);
const upload = async (btn, file) => { const [chooser] = await Promise.all([pg.waitForFileChooser(), click(btn)]); await chooser.accept([file]); };
const world = async (x, y) => { const p = await ev(`toS(V(${x},${y}))`), r = await (await pg.$('#cv')).boundingBox(); return [r.x + p[0], r.y + p[1]]; };
const tap = async (x, y) => pg.mouse.click(...await world(x, y));

await idle();
await click('[data-act=auto]'); await wait('!busy && A().fixtures.length > 0'); await idle();
check('расстановка по нормам', await ev('current().result.ok'), await ev('A().fixtures.length + " шт, " + Math.round(current().result.average) + " лк"'));
await shot('1-lux');

const before = await ev('current().result.average');
await click('[data-tool=object]'); await ev('view="plan";ui();fit()');
await tap(0.3, 0.3); await tap(4, 3.5); await idle();
check('объект даёт тень и имеет освещённость граней', await ev(`current().result.average < ${before} && current().result.objects.length > 0`));
await click('[data-act=delsel]'); await idle();
check('объект удаляется', await ev('A().obstacles.length === 0'));

await click('[data-tool=select]');
const f0 = await ev('({...A().fixtures[0].position})');
const from = await world(f0.x, f0.y), to = await world(f0.x + .7, f0.y + .4);
await pg.mouse.move(...from); await pg.mouse.down(); await pg.mouse.move(...to, { steps: 4 }); await pg.mouse.up(); await idle();
check('перетаскивание светильника', await ev(`Math.abs(A().fixtures[0].position.x - ${f0.x} - .7) < .05`));
await click('#undo'); await idle();
check('отмена', await ev(`Math.abs(A().fixtures[0].position.x - ${f0.x}) < 1e-6`));

await set('[data-p=length]', '9'); await idle();
check('изменение размеров пересчитывает', await ev('A().length === 9 && current().result.average > 0'));

await click('[data-tab=project]'); await set('[data-pr=client]', 'ТОО <Тест>'); await click('[data-tab=plan]'); await click('[data-tab=project]');
check('данные заказчика сохраняются', await ev('document.querySelector("[data-pr=client]").value === "ТОО <Тест>"'));

await click('[data-tab=catalog]'); await upload('[data-act=ies]', path.join(dir, 'test.ies')); await wait('library.length === 8');
check('загрузка IES', await ev('A().luminaire === "test.ies"'));
await set('[data-price="7"]', '12000');
await click('[data-tab=plan]'); await idle();
await click('[data-act=pick]'); await wait('!!picks && !busy', 90000);
const n = await ev('picks.length');
check('подбор оборудования', n >= 2 && await ev('picks[0].result.ok'), n + ' вариантов');
await shot('2-pick');
await click('[data-pick="0"]'); await idle();
check('вариант применяется', await ev('current().result.ok'));

await upload('[data-act=dxf]', path.join(dir, 'test.dxf')); await wait('A().underlay.lines.length > 0');
await click('[data-contour="0"]'); await idle();
check('DXF: Г-образный контур', await ev('Math.abs(LC.planArea(A()) - 48) < 1e-6'), await ev('LC.planArea(A()).toFixed(1)'));
await click('[data-act=auto]'); await wait('!busy && A().fixtures.length > 0'); await idle();
check('Г-образное: светильники внутри', await ev('A().fixtures.every(f => LC.inside(A().outline, f.position.x, f.position.y))'));
await set('[data-p=roof]', '2'); await idle();
check('двускатная крыша', await ev('A().roof === 2 && current().result.average > 0'));
await click('[data-v="3dlux"]'); await shot('3-3d');
await click('[data-v=plan]');

const count = await ev('project.areas.length');
await click('[data-tool=poly]'); await ev('fit()');
for (const [x, y] of [[0, 0], [5, 5], [5, 0], [0, 5]]) await tap(x, y);
await pg.keyboard.press('Enter');
check('перекрученный контур отклоняется', await ev('Math.abs(LC.planArea(A()) - 48) < 1e-6 && /пересек/.test(document.querySelector("#msg").textContent)'));
await ev('setTool("select")');

await click('[data-act=copy]'); await idle();
check('копирование помещения', await ev(`project.areas.length === ${count + 1}`));
await click('[data-act=delarea]'); await idle();
check('удаление помещения', await ev(`project.areas.length === ${count}`));

await set('#add', await ev('String(LC.NORMS.findIndex(n => n.name === "Футбол, класс II"))')); await idle();
await click('[data-act=auto]'); await wait('!busy && A().fixtures.length > 0', 90000); await idle();
check('футбольное поле с мачтами', await ev('current().result.ok'), await ev('A().fixtures.length + " шт"'));
await click('[data-v="3dlux"]'); await shot('4-field');

await click('[data-tab=plan]'); await set('#add', '0'); await idle(); await click('[data-v=plan]');
fs.writeFileSync(path.join(dir, 'plan.png'), Buffer.from((await ev(`(() => { const c = document.createElement('canvas'); c.width = 800; c.height = 600; const x = c.getContext('2d'); x.fillStyle = '#fff'; x.fillRect(0,0,800,600); x.strokeRect(100,100,500,300); return c.toDataURL(); })()`)).split(',')[1], 'base64'));
await upload('[data-act=plan]', path.join(dir, 'plan.png')); await wait('!!A().underlay.image && tool === "calibrate"');
await ev('fit()'); await tap(1, 1); await tap(3, 1); await set('#dist', '10');
const mpp = await ev('A().underlay.mpp'); await click('[data-act=calibrate]');
check('план картинкой и масштаб по двум точкам', await ev(`Math.abs(A().underlay.mpp / ${mpp} - 5) < .05`));
await click('[data-tool=rect]'); await ev('fit()');
let c = await ev('toW(W()/2 - 100, H()/2 - 60)'); await tap(c.x, c.y); c = await ev('toW(W()/2 + 100, H()/2 + 60)'); await tap(c.x, c.y); await idle();
check('обводка комнаты по плану', await ev('LC.planArea(A()) > 1 && !!A().underlay.image'));
await click('[data-tool=lamp]'); await tap(await ev('A().length/2'), await ev('A().width/2')); await idle();
check('светильник вручную', await ev('A().fixtures.length === 1 && current().result.max > 0'));
await ev('A().fixtures.length'); await click('[data-tool=erase]'); await tap(await ev('A().length/2'), await ev('A().width/2')); await idle();
check('удаление светильника щелчком', await ev('A().fixtures.length === 0'));
const saved = await ev('JSON.stringify(project)'), rooms = await ev('project.areas.length');
fs.writeFileSync(path.join(dir, 'saved.json'), saved);
await click('#new'); await idle(); await upload('#open', path.join(dir, 'saved.json')); await wait(`project.areas.length === ${rooms}`);
check('сохранение и открытие файла', await ev('project.client === "ТОО <Тест>" && project.files.length === 1'));
await click('[data-tab=report]');
check('отчёт со спецификацией', await ev('/Спецификация/.test(page.innerHTML || document.querySelector("#page").innerHTML) && !/NaN|undefined/.test(document.querySelector("#page").innerText)'));
await shot('5-report');

const state = await ev('JSON.stringify([project.areas.length, project.client, project.files.length])');
await pg.reload(); await wait('!!project');
check('проект переживает обновление страницы', await ev(`JSON.stringify([project.areas.length, project.client, project.files.length]) === ${JSON.stringify(state)}`));
check('проект проходит повторное открытие', await ev('JSON.stringify(sanitize(JSON.parse(JSON.stringify(project))).areas.map(a => a.fixtures.length)) === JSON.stringify(project.areas.map(a => a.fixtures.length))'));
await pg.setViewport({ width: 390, height: 800, hasTouch: true }); await pg.reload(); await wait('!!project'); await idle(); await ev('fit()');
check('экран телефона: чертёж во всю ширину', await ev('W() > 380 && document.documentElement.scrollWidth <= 391'));
await shot('6-phone');
await click('[data-tab=catalog]');
fs.writeFileSync(path.join(dir, 'price.csv'), 'Тест: панель 600x600, 36 Вт;15 000;P-36\nнет такого;1;x\n');
await upload('[data-act=prices]', path.join(dir, 'price.csv')); await wait('priceOf("Тест: панель 600x600, 36 Вт") === 15000');
check('прайс из CSV', await ev('catalog().items["Тест: панель 600x600, 36 Вт"].article === "P-36"'));
await click('#new'); await idle();
check('каталог переходит в новый проект', await ev('library.length === 8 && priceOf("Тест: панель 600x600, 36 Вт") === 15000'));
await click('[data-tab=plan]'); await click('[data-act=auto]'); await wait('!busy && A().fixtures.length > 0'); await idle();
await click('[data-tab=offer]');
for (const [k, v] of [['company', 'Свет <b>'], ['install', '2000'], ['discount', '10'], ['oldKw', '1'], ['tariff', '30']]) await set(`[data-of=${k}]`, v);
const t = await ev('totals()'), lamps = await ev('A().fixtures.length');
check('предложение: сумма и окупаемость', Math.abs(t.total - lamps * 17000 * .9) < 1e-6 && t.years > 0, `${t.total} ₸, ${t.years.toFixed(1)} лет`);
check('предложение: разметка из названий не выполняется', await ev('!document.querySelector("#offer p b b") && document.querySelector("#offer").innerText.includes("Свет <b>")'));
check('смета CSV', await ev('csvText().includes("Монтаж") && csvText().charCodeAt(0) === 0xfeff'));
await shot('7-offer');
const link = await ev('projectLink()');
await click('#new'); await idle(); await pg.evaluate(l => { location.hash = l.split('#')[1]; }, link); await wait('project.offer && project.offer.install === 2000');
check('ссылка на проект', await ev(`A().fixtures.length === ${lamps} && location.hash === ''`), link.length + ' символов');
await pg.setViewport({ width: 1366, height: 800 }); await click('[data-tab=plan]');
const add = async n => { await set('#add', await ev(`String(LC.NORMS.findIndex(x => x.name === ${JSON.stringify(n)}))`)); await idle(); };
const place = async () => { await click('[data-act=auto]'); await wait('!busy && A().fixtures.length > 0', 90000); await idle(); };
await add('Дорога / двор, класс P2'); await place();
check('дорога: опоры вдоль', await ev('current().result.ok'), await ev('A().fixtures.length + " опор, " + current().result.average.toFixed(1) + " лк"'));
await set('[data-p=neighborDist]', '15'); await idle();
check('засветка соседей', await ev('current().extra.neighbor > 0'), await ev('current().extra.neighbor.toFixed(1) + " лк"'));
await click('[data-v="3dlux"]'); await shot('8-road'); await click('[data-v=plan]');
await add('Парковка, среднее движение'); await place();
check('парковка', await ev('current().result.ok'), await ev('A().fixtures.length + " шт"'));
await add('Футбол, класс III'); await place();
check('спорт: Ev и GR', await ev('current().extra.vertical.average > 0 && current().extra.glare.gr > 10 && current().extra.glare.gr < 90'), await ev('"GR " + current().extra.glare.gr.toFixed(1) + ", Ev " + current().extra.vertical.average.toFixed(0)'));
await add('Склад'); await set('#furn', 'racks'); await idle(); await place();
check('ряды стеллажей', await ev('A().obstacles.length >= 2 && current().result.objects.length > 0'), await ev('A().obstacles.length + " ряда, " + A().fixtures.length + " светильников"'));
await set('[data-p=emergencyEvery]', '2'); await set('[data-p=windowArea]', '20'); await idle();
check('аварийный свет и окна', await ev('current().extra.emergency.count > 0 && current().extra.daylight > 0'), await ev('"Emin " + current().extra.emergency.min.toFixed(2) + " лк, КЕО " + current().extra.daylight.toFixed(1)'));
for (const [v, name] of [['3', 'арочная'], ['4', 'вальмовая']]) {
  await set('[data-p=roof]', v); await idle();
  check(name + ' крыша', await ev('current().result.average > 0 && LC.ceilingAt(A(), A().length / 2, A().width / 2) === A().ridgeHeight && LC.ceilingAt(A(), 0, 0) === A().height'));
}
await click('[data-v="3dlux"]'); await shot('9-hip');
check('DXF: блоки и дуги', await ev(`(() => { const dxf = ['0','SECTION','2','BLOCKS','0','BLOCK','2','B','10','0','20','0','0','LINE','10','0','20','0','11','1','21','0','0','ENDBLK','0','ENDSEC','0','SECTION','2','ENTITIES','0','INSERT','2','B','10','5','20','5','41','2','50','90','0','ARC','10','0','20','0','40','3','50','0','51','90','0','ENDSEC','0','EOF'].join('\\n'); const d = LC.parseDxf(dxf); return d.lines.length === 14 && Math.abs(d.lines[0].y - d.lines[1].y + 2) < 1e-9; })()`));
await click('[data-tab=report]');
check('отчёт с дополнительными проверками', await ev('/Аварийный свет/.test(document.querySelector("#page").innerText) && /GR/.test(document.querySelector("#page").innerText) && !/NaN|undefined/.test(document.querySelector("#page").innerText)'));
check('номер версии на странице', await ev('document.querySelector("#ver").textContent === "v" + VERSION') && JSON.parse(fs.readFileSync(new URL('../docs/version.json', import.meta.url))).version === await ev('VERSION'));
check('нет ошибок в консоли', errors.length === 0, errors.join(' | '));
console.log(failed ? 'Ошибок: ' + failed : 'Все проверки пройдены');
await b.close();
process.exit(failed ? 1 : 0);
