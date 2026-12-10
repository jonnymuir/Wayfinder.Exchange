// Generates the Juggling Licence Office's extract from its old case system, JuggleBase: a realistic, synthetic
// extract for a real agent run (tests/agent-run). The same seed gives the same files, byte for byte. Every value
// is invented, in the juggling world of the GOV.UK Design System's examples.
//
//   node scripts/agent-run/generate-juggling-licences.mjs tests/agent-run/juggling-licences/extract
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';

const out = process.argv[2] ?? 'tests/agent-run/juggling-licences/extract';
const HOLDERS = 300;

// mulberry32: small, seedable, the same on every machine.
let seed = 20261210;
function random() {
  seed = (seed + 0x6d2b79f5) | 0;
  let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
  t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
  return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
}
const pick = list => list[Math.floor(random() * list.length)];
const between = (lo, hi) => lo + Math.floor(random() * (hi - lo + 1));
const chance = p => random() < p;
const pad = (n, width) => String(n).padStart(width, '0');

const forenames = ['James', 'Amelia', 'Oliver', 'Priya', 'Amir', 'Grace', 'Daniel', 'Fatima', 'Tomasz', 'Sophie', 'Kwame', 'Niamh',
  'Liam', 'Chloe', 'Rhys', 'Zainab', 'Arjun', 'Hannah', 'George', 'Olivia', 'Ifeanyi', 'Mei', 'Callum', 'Eilidh'];
const surnames = ['Patel', 'Okafor', 'Jones', 'Nowak', 'Campbell', 'Hughes', 'Ahmed', 'Murphy', 'Evans', 'Mensah', 'Fraser', 'Kowalski',
  'Singh', 'Byrne', 'Wright', 'Osei', 'MacLeod', 'Price', 'Rahman', 'Doyle', 'Hall', 'Chen', 'Lewis', 'Adeyemi'];
const towns = [['Leeds', 'West Yorkshire', 'LS'], ['Sheffield', 'South Yorkshire', 'S'], ['Derby', 'Derbyshire', 'DE'], ['Nottingham', 'Nottinghamshire', 'NG'],
  ['Lincoln', 'Lincolnshire', 'LN'], ['York', 'North Yorkshire', 'YO'], ['Hull', 'East Riding of Yorkshire', 'HU']];
const streets = ['Station Road', 'Church Lane', 'Mill Street', 'Victoria Avenue', 'Park Drive', 'Forge Close', 'Canal Side', 'Oak Grove'];
const props = { BAL: ['3 balls', '4 balls', '5 balls', '7 balls'], CLB: ['3 clubs', '4 clubs', '5 clubs'], RNG: ['3 rings', '5 rings'], DIA: ['1 diabolo', '2 diabolos'] };
const ukDate = (y, m, d) => `${pad(d, 2)}/${pad(m, 2)}/${y}`;
const isoDate = (y, m, d) => `${y}-${pad(m, 2)}-${pad(d, 2)}`;
const csv = cells => cells.map(c => (/[",\n]/.test(c) ? `"${c.replace(/"/g, '""')}"` : c)).join(',');

const holders = [];
for (let i = 1; i <= HOLDERS; i++) {
  const ref = `H${pad(i, 5)}`;
  const discipline = chance(0.03) ? 'U' : pick(['BAL', 'BAL', 'CLB', 'RNG', 'DIA']);
  const born = [between(1958, 2006), between(1, 12), between(1, 28)];
  const licensed = [Math.max(born[0] + 16, between(1995, 2025)), between(1, 12), between(1, 28)];
  const status = licensed[0] > 2024 || chance(0.72) ? 'ACT' : chance(0.85) ? 'LAP' : 'SUS';
  const licence = chance(0.05) ? '' : `JG${pad(between(0, 999999), 6)}${pick(['A', 'B', 'C', 'D'])}`;
  const first = pick(forenames);
  holders.push({ ref, discipline, first, surname: pick(surnames), born, licensed, status, licence, title: pick(['Mr', 'Mrs', 'Ms', 'Miss', 'Dr', 'Mx', '']) });
}

// What makes it realistic: the way an old case system's export really looks.
const raggedLicence = l => `${l.slice(0, 2).toLowerCase()} ${l.slice(2, 4)} ${l.slice(4, 6)} ${l.slice(6, 8)} ${l.slice(8).toLowerCase()}`;
const holderRows = holders.map((h, n) => {
  const special = { H00031: { dob: '31/02/1971' }, H00077: { status: 'XXX' }, H00105: { dob: '03/04/1880' } }[h.ref] ?? {};
  return [
    h.ref,
    h.licence && n % 9 === 4 ? raggedLicence(h.licence) : h.licence,
    h.title,
    n % 7 === 3 ? `${h.first}  ` : h.first,
    n % 11 === 5 ? h.surname.toUpperCase() : h.surname,
    h.discipline,
    special.dob ?? ukDate(...h.born),
    ukDate(...h.licensed),
    special.status ?? h.status,
    ukDate(Math.max(h.licensed[0], 2015), between(1, 12), between(1, 28)),
    chance(0.15) ? '' : `${h.first.toLowerCase()}.${h.surname.toLowerCase()}${n}@example.org`,
  ];
});

const addresses = [];
for (const [n, h] of holders.entries()) {
  if (n % 60 === 17) continue; // a few holders with no address on file
  const [town, county, area] = pick(towns);
  const outward = `${area}${between(1, 29)}`;
  const inward = `${between(1, 9)}${pick(['AB', 'DF', 'GH', 'JN', 'PQ', 'RT', 'WX'])}`;
  const postcode = n % 13 === 6 ? `${outward}${inward}`.toLowerCase() : n % 17 === 9 ? `${outward}${inward}` : `${outward} ${inward}`;
  addresses.push([h.ref, `${between(1, 240)} ${pick(streets)}`, chance(0.2) ? `Flat ${between(1, 12)}` : '', '', town, chance(0.85) ? county : '', postcode]);
}

const assessments = [];
for (const h of holders) {
  const kit = props[h.discipline] ?? props.BAL;
  let run = between(20, 900);
  for (let year = Math.max(h.licensed[0], 2019); year <= 2026; year += between(1, 3)) {
    assessments.push([h.ref, isoDate(year, between(3, 10), between(1, 28)), pick(kit), `${run.toLocaleString('en-GB')} catches`]);
    run = Math.round(run * (1 + between(5, 60) / 100));
  }
}

const fees = [];
let receipt = 1;
for (const h of holders.filter(x => x.status === 'ACT')) {
  for (let year = Math.max(h.licensed[0], 2019); year <= 2026; year++) {
    const late = chance(0.1);
    fees.push([`R${pad(receipt++, 6)}`, h.ref, ukDate(year, h.licensed[1], late ? 28 : between(1, 20)), year < 2023 ? '45.00' : '60.00', late ? '10.00' : '0.00']);
  }
}
fees.push([`R${pad(receipt++, 6)}`, 'H99999', ukDate(2026, 6, 30), '60.00', '0.00']); // a suspense-account item

mkdirSync(out, { recursive: true });
const write = (name, lines) => writeFileSync(path.join(out, name), `${lines.join('\r\n')}\r\n`);
write('holders.csv', [
  'JuggleBase licence holder export,,,,,,,,,,',
  'Office: Juggling Licence Office (North)   Run date: 30/11/2026,,,,,,,,,,',
  'Holder Ref,Licence No,Title,Forenames,Surname,Discipline,DOB,First Licensed,Status,Status Date,Email Address',
  ...holderRows.map(csv),
]);
write('addresses.csv', [csv(['Holder Ref', 'Address 1', 'Address 2', 'Address 3', 'Town', 'County', 'Post Code']), ...addresses.map(csv)]);
write('assessments.tsv', [['Holder Ref', 'Assessed On', 'Props', 'Longest Run'].join('\t'), ...assessments.map(r => r.join('\t'))]);
write('fees.csv', [csv(['Receipt Id', 'Holder Ref', 'Date Paid', 'Licence Fee', 'Late Fee']), ...fees.map(csv)]);

const sum = (rows, i) => rows.reduce((s, r) => s + Math.round(Number(r[i]) * 100), 0) / 100;
const real = fees.filter(r => r[1] !== 'H99999');
console.log(JSON.stringify({
  holders: holders.length, addresses: addresses.length, assessments: assessments.length, fees: real.length,
  licenceFees: sum(real, 3).toFixed(2), lateFees: sum(real, 4).toFixed(2), suspense: fees.at(-1)[0],
}, null, 2));
