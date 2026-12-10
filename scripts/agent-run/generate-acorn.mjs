// Generates the Acorn Engineering Pension Scheme's extract from its incumbent, PensionsPro: a realistic,
// synthetic extract for a real agent run (tests/agent-run). The same seed gives the same files, byte for byte.
// Every value is invented; National Insurance numbers use the QQ prefix, which is never issued.
//
//   node scripts/agent-run/generate-acorn.mjs tests/agent-run/acorn/extract
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';

const out = process.argv[2] ?? 'tests/agent-run/acorn/extract';
const MEMBERS = 300;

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

const forenames = {
  M: ['James', 'Oliver', 'Amir', 'Daniel', 'Tomasz', 'Kwame', 'Liam', 'Rhys', 'Arjun', 'George', 'Ifeanyi', 'Callum'],
  F: ['Amelia', 'Priya', 'Grace', 'Fatima', 'Sophie', 'Niamh', 'Chloe', 'Zainab', 'Hannah', 'Olivia', 'Mei', 'Eilidh'],
};
const surnames = ['Patel', 'Okafor', 'Jones', 'Nowak', 'Campbell', 'Hughes', 'Ahmed', 'Murphy', 'Evans', 'Mensah', 'Fraser', 'Kowalski',
  'Singh', 'Byrne', 'Wright', 'Osei', 'MacLeod', 'Price', 'Rahman', 'Doyle', 'Hall', 'Chen', 'Lewis', 'Adeyemi'];
const towns = [['Leeds', 'West Yorkshire', 'LS'], ['Sheffield', 'South Yorkshire', 'S'], ['Derby', 'Derbyshire', 'DE'], ['Nottingham', 'Nottinghamshire', 'NG'],
  ['Lincoln', 'Lincolnshire', 'LN'], ['York', 'North Yorkshire', 'YO'], ['Hull', 'East Riding of Yorkshire', 'HU']];
const streets = ['Station Road', 'Church Lane', 'Mill Street', 'Victoria Avenue', 'Park Drive', 'Forge Close', 'Canal Side', 'Oak Grove'];
const ukDate = (y, m, d) => `${pad(d, 2)}/${pad(m, 2)}/${y}`;
const isoDate = (y, m, d) => `${y}-${pad(m, 2)}-${pad(d, 2)}`;
const money = n => `£${n.toLocaleString('en-GB', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
const csv = cells => cells.map(c => (/[",\n]/.test(c) ? `"${c.replace(/"/g, '""')}"` : c)).join(',');

const members = [];
for (let i = 1; i <= MEMBERS; i++) {
  const ref = `AC${pad(i, 5)}`;
  const sex = chance(0.02) ? 'U' : pick(['M', 'F']);
  const first = pick(forenames[sex === 'U' ? pick(['M', 'F']) : sex]);
  const born = [between(1958, 2003), between(1, 12), between(1, 28)];
  const joined = [Math.max(born[0] + 18, between(1985, 2025)), between(1, 12), between(1, 28)];
  const status = joined[0] > 2024 || chance(0.7) ? 'ACT' : born[0] < 1962 ? 'PEN' : 'DEF';
  const ni = chance(0.05) ? '' : `QQ${pad(between(0, 999999), 6)}${pick(['A', 'B', 'C', 'D'])}`;
  members.push({ ref, sex, first, surname: pick(surnames), born, joined, status, ni, title: sex === 'F' ? pick(['Mrs', 'Ms', 'Miss', 'Dr', '']) : pick(['Mr', 'Mr', 'Dr', '']) });
}

// What makes it realistic: the way an incumbent's export really looks.
const raggedNi = ni => `${ni.slice(0, 2).toLowerCase()} ${ni.slice(2, 4)} ${ni.slice(4, 6)} ${ni.slice(6, 8)} ${ni.slice(8).toLowerCase()}`;
const memberRows = members.map((m, n) => {
  const special = {
    AC00031: { dob: '31/02/1971' },
    AC00077: { status: 'XXX' },
    AC00105: { dob: '03/04/1880' },
  }[m.ref] ?? {};
  return [
    m.ref,
    m.ni && n % 9 === 4 ? raggedNi(m.ni) : m.ni,
    m.title,
    n % 7 === 3 ? `${m.first}  ` : m.first,
    n % 11 === 5 ? m.surname.toUpperCase() : m.surname,
    m.sex,
    special.dob ?? ukDate(m.born[0], m.born[1], m.born[2]),
    ukDate(...m.joined),
    special.status ?? m.status,
    ukDate(Math.max(m.joined[0], 2015), between(1, 12), between(1, 28)),
    chance(0.15) ? '' : `${m.first.toLowerCase()}.${m.surname.toLowerCase()}${n}@example.org`,
  ];
});

const addresses = [];
for (const [n, m] of members.entries()) {
  if (n % 60 === 17) continue; // a few members with no address on file
  const [town, county, area] = pick(towns);
  const outward = `${area}${between(1, 29)}`;
  const inward = `${between(1, 9)}${pick(['AB', 'DF', 'GH', 'JN', 'PQ', 'RT', 'WX'])}`;
  const postcode = n % 13 === 6 ? `${outward}${inward}`.toLowerCase() : n % 17 === 9 ? `${outward}${inward}` : `${outward} ${inward}`;
  addresses.push([m.ref, `${between(1, 240)} ${pick(streets)}`, chance(0.2) ? `Flat ${between(1, 12)}` : '', '', town, chance(0.85) ? county : '', postcode]);
}

const salaries = [];
for (const m of members) {
  let salary = between(18, 72) * 500;
  const first = Math.max(m.joined[0], 2019);
  for (let year = first; year <= 2026; year += between(1, 3)) {
    salaries.push([m.ref, isoDate(year, 4, 6), money(salary)]);
    salary = Math.round(salary * (1 + between(1, 6) / 100));
  }
}

const contributions = [];
let txn = 1;
for (const m of members.filter(x => x.status === 'ACT')) {
  const pay = between(1500, 6000) / 100;
  for (let month = 1; month <= 11; month++) {
    if (m.joined[0] === 2026 && month < m.joined[1]) continue;
    contributions.push([`T${pad(txn++, 6)}`, m.ref, ukDate(2026, month, 28), (pay).toFixed(2), (pay * 2).toFixed(2)]);
  }
}
contributions.push([`T${pad(txn++, 6)}`, 'AC99999', ukDate(2026, 6, 30), '125.00', '250.00']); // a suspense-account item

mkdirSync(out, { recursive: true });
const write = (name, lines) => writeFileSync(path.join(out, name), `${lines.join('\r\n')}\r\n`);
write('members.csv', [
  'PensionsPro member export,,,,,,,,,,',
  'Scheme: Acorn Engineering Pension Scheme   Run date: 30/11/2026,,,,,,,,,,',
  'Mbr Ref,NI No,Title,Forenames,Surname,Sex,DOB,Date Joined Scheme,Status,Status Date,Email Address',
  ...memberRows.map(csv),
]);
write('addresses.csv', [csv(['Mbr Ref', 'Address 1', 'Address 2', 'Address 3', 'Town', 'County', 'Post Code']), ...addresses.map(csv)]);
write('salary.tsv', [['Mbr Ref', 'Effective Date', 'Pensionable Salary'].join('\t'), ...salaries.map(r => r.join('\t'))]);
write('contributions.csv', [csv(['Txn Id', 'Mbr Ref', 'Date Paid', 'EE Amount', 'ER Amount']), ...contributions.map(csv)]);

const sum = (rows, i) => rows.reduce((s, r) => s + Math.round(Number(r[i]) * 100), 0) / 100;
const real = contributions.filter(r => r[1] !== 'AC99999');
console.log(JSON.stringify({
  members: members.length, addresses: addresses.length, salaries: salaries.length, contributions: real.length,
  employee: sum(real, 3).toFixed(2), employer: sum(real, 4).toFixed(2),
  statuses: Object.fromEntries(['ACT', 'DEF', 'PEN'].map(s => [s, members.filter(m => m.status === s).length])),
}, null, 2));
