// Сверка ядра сайта (docs/core.js) с ядром C#. Запуск: tests/run.sh dump | node tests/compare.js
const LC = require('../docs/core.js');
const expected = require('fs').readFileSync(0, 'utf8').split('\n').filter(l => l.includes('|'));
const lib = LC.samples();
// дороги и парковки есть только на сайте - сверять не с чем
const areas = LC.NORMS.filter(n => !/^(Парковка|Дорога)/.test(n.name)).map(LC.createArea);
const shape = LC.createArea(LC.NORMS[0]);
const V = LC.V;
LC.setOutline(shape, [V(0, 0), V(12, 0), V(12, 4), V(4, 4), V(4, 10), V(0, 10)]);
Object.assign(shape, { name: 'shape', roof: 2, ridgeHeight: 4.5, mountHeight: 4 });
shape.obstacles.push({ name: 'o', min: V(1, 1, 0), max: V(2, 3, 2) });
areas.push(shape);
let bad = expected.length === areas.length ? 0 : 1;
areas.forEach((a, i) => {
  const r = LC.autoPlace(a, lib), got = [a.fixtures.length, r.average, r.uniformity, r.ugr, r.objects[0] ? r.objects[0].average : 0];
  const want = (expected[i] || '').split('|').slice(1).map(Number);
  const rel = a.layout === 2 ? 0.02 : 1e-4; // у симметричных мачт равные варианты могут выбираться по-разному
  const same = got[0] === want[0] && got.every((v, k) => Math.abs(v - want[k]) <= Math.max(0.002, Math.abs(want[k]) * rel));
  if (!same) bad++;
  console.log((same ? 'OK   ' : 'FAIL ') + a.name + '  C#=' + want.join(' ') + '  JS=' + got.map(v => +v.toFixed(3)).join(' '));
});
console.log(bad ? 'Расхождений: ' + bad : 'Сайт и C# считают одинаково');
process.exit(bad ? 1 : 0);
