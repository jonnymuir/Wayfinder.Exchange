#!/usr/bin/env node
// Writes a synthetic onboarding workspace big enough to measure a run: members, an address each,
// payments, and any number of extra history tables belonging to each member. Every value is made up.
// See docs/performance.md.
//
//   node scripts/generate-scale-extract.mjs <folder> [--members 40000] [--payments 12]
//     [--tables 5] [--rows 2] [--error-every 0]
//
// --error-every N gives every Nth member an unknown grade code, so its whole aggregate is held.
// The folder's schema.sql creates the new system's tables, to measure a load against SQL Server.
import { createWriteStream, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { once } from 'node:events';

const [folder, ...rest] = process.argv.slice(2);
if (!folder) {
  console.error('usage: generate-scale-extract.mjs <folder> [--members N] [--payments N] [--tables N] [--rows N] [--error-every N]');
  process.exit(1);
}

const option = (name, fallback) => {
  const at = rest.indexOf(`--${name}`);
  return at >= 0 ? Number(rest[at + 1]) : fallback;
};
const members = option('members', 40000);
const payments = option('payments', 12);
const tables = option('tables', 5);
const rowsPerTable = option('rows', 2);
const errorEvery = option('error-every', 0);

const incumbent = join(folder, 'incumbent');
const onboarding = join(folder, 'onboarding');
mkdirSync(incumbent, { recursive: true });
mkdirSync(join(onboarding, 'extract'), { recursive: true });
const history = Array.from({ length: tables }, (_, t) => `history${t}`);

// The workspace pins the tool's version, which Directory.Build.props sets.
const props = readFileSync(new URL('../Directory.Build.props', import.meta.url), 'utf8');
const version = /<Version>([^<]+)<\/Version>/.exec(props)[1];
writeFileSync(join(folder, 'workspace.yaml'), `title: A synthetic extract for measuring runs\nexchange: ${version}\n`);
writeFileSync(join(incumbent, 'source.yaml'), `key: synthetic
version: 1
files:
  members:
    key: memberNo
    columns:
      memberNo:    { header: Member No, pattern: '^M[0-9]+$' }
      firstName:   { header: First Name }
      surname:     { header: Surname }
      dateOfBirth: { header: Date of Birth, type: Date, formats: [dd/MM/yyyy] }
      joined:      { header: Joined, type: Date, formats: [dd/MM/yyyy] }
      grade:       { header: Grade, lookup: grades }
      email:       { header: Email, required: false }
  addresses:
    belongsTo: { members: memberNo }
    columns:
      memberNo: { header: Member No }
      line1:    { header: Address Line 1 }
      town:     { header: Town }
      postcode: { header: Postcode }
  payments:
    key: receiptNo
    belongsTo: { members: memberNo }
    columns:
      receiptNo: { header: Receipt No, pattern: '^R[0-9]+$' }
      memberNo:  { header: Member No }
      paidOn:    { header: Paid On, type: Date, formats: [yyyy-MM-dd] }
      amount:    { header: Amount, type: Decimal }
      method:    { header: Method, lookup: methods }
${history.map((name) => `  ${name}:
    key: ref
    belongsTo: { members: memberNo }
    columns:
      ref:      { header: Ref }
      memberNo: { header: Member No }
      onDate:   { header: On, type: Date, formats: [yyyy-MM-dd] }
      value:    { header: Value, type: Decimal }
      note:     { header: Note, required: false }
      code:     { header: Code, required: false }
`).join('')}lookups:
  grades:  { B: Beginner, I: Intermediate, A: Advanced }
  methods: { C: Cash, B: Bank transfer, S: Standing order }
`);

writeFileSync(join(incumbent, 'mapping.yaml'), `key: synthetic-to-new-system
version: 1
source: source.yaml
targets:
  people:
    from: members
    key: member_number
    id: { column: id, allocate: guid }
    columns:
      club_id:       clubId
      member_number: memberNo
      first_name:    trim(firstName)
      last_name:     trim(surname)
      date_of_birth: dateOfBirth
      email:         lower(trim(email))
  memberships:
    from: members
    key: person_id
    id: { column: id, generated: true }
    columns:
      person_id: people(memberNo)
      grade:     grade
      joined_on: joined
  addresses:
    from: addresses
    key: person_id
    id: { column: id, generated: true }
    columns:
      person_id: people(memberNo)
      line1:     line1
      town:      town
      postcode:  upper(trim(postcode))
  payments:
    from: payments
    key: receipt_number
    id: { column: id, generated: true }
    columns:
      person_id:      people(memberNo)
      receipt_number: receiptNo
      paid_on:        paidOn
      amount:         amount
      method:         method
${history.map((name) => `  ${name}:
    from: ${name}
    key: ref
    columns:
      person_id: people(memberNo)
      ref:       ref
      on_date:   onDate
      value:     round(value * 1.5, 2)
      note:      coalesce(note, members.surname)
      code:      upper(code)
`).join('')}rules:
  - { on: payments, code: AMOUNT_NOT_POSITIVE, assert: "amount > 0", message: A payment must be more than zero. }
  - { on: memberships, code: JOINED_BEFORE_BORN, assert: "joined_on > people.date_of_birth", message: The member joined before they were born. }
`);

writeFileSync(join(folder, 'schema.sql'), `-- The new system's tables for the synthetic extract, to measure a load against SQL Server.
CREATE TABLE people (id uniqueidentifier NOT NULL PRIMARY KEY, club_id int NOT NULL, member_number nvarchar(10) NOT NULL UNIQUE,
  first_name nvarchar(50) NOT NULL, last_name nvarchar(50) NOT NULL, date_of_birth date NOT NULL, email nvarchar(200) NULL);
CREATE TABLE memberships (id int IDENTITY PRIMARY KEY, person_id uniqueidentifier NOT NULL UNIQUE REFERENCES people(id),
  grade nvarchar(20) NOT NULL, joined_on date NOT NULL);
CREATE TABLE addresses (id int IDENTITY PRIMARY KEY, person_id uniqueidentifier NOT NULL UNIQUE REFERENCES people(id),
  line1 nvarchar(100) NOT NULL, town nvarchar(50) NOT NULL, postcode nvarchar(10) NOT NULL);
CREATE TABLE payments (id int IDENTITY PRIMARY KEY, person_id uniqueidentifier NOT NULL REFERENCES people(id),
  receipt_number nvarchar(12) NOT NULL UNIQUE, paid_on date NOT NULL, amount decimal(10,2) NOT NULL, method nvarchar(20) NOT NULL);
${history.map((name) => `CREATE TABLE ${name} (ref nvarchar(12) NOT NULL PRIMARY KEY, person_id uniqueidentifier NOT NULL REFERENCES people(id),
  on_date date NOT NULL, value decimal(12,2) NOT NULL, note nvarchar(50) NULL, code nvarchar(10) NULL);
`).join('')}`);

const files = ['members', 'addresses', 'payments', ...history];
writeFileSync(join(onboarding, 'onboarding.yaml'), `key: synthetic
version: 1
mapping: ../incumbent/mapping.yaml
files:
${files.map((name) => `  ${name}: ${name}.csv`).join('\n')}
constants:
  clubId: 42
`);

const pad = (n, width) => String(n).padStart(width, '0');
const memberNo = (i) => `M${pad(i, 7)}`;

async function write(name, header, rowsOf) {
  const out = createWriteStream(join(onboarding, 'extract', `${name}.csv`));
  const put = async (line) => {
    if (!out.write(`${line}\n`)) await once(out, 'drain');
  };
  await put(header);
  for (let i = 0; i < members; i++) {
    for (const line of rowsOf(i)) await put(line);
  }
  out.end();
  await once(out, 'finish');
}

let receipt = 0;
await write('members', 'Member No,First Name,Surname,Date of Birth,Joined,Grade,Email', (i) => {
  const grade = errorEvery > 0 && i % errorEvery === 0 ? 'Z' : 'BIA'[i % 3];
  return [`${memberNo(i)},Name${i},Surname${i},${pad(1 + (i % 28), 2)}/${pad(1 + (i % 12), 2)}/${1950 + (i % 50)},${pad(1 + (i % 28), 2)}/${pad(1 + (i % 12), 2)}/2015,${grade},m${i}@example.org`];
});
await write('addresses', 'Member No,Address Line 1,Town,Postcode', (i) => [`${memberNo(i)},${i} Hoop Lane,Leeds,ls6 ${i % 10}ab`]);
await write('payments', 'Receipt No,Member No,Paid On,Amount,Method', (i) =>
  Array.from({ length: payments }, (_, j) => `R${++receipt},${memberNo(i)},20${10 + (j % 16)}-${pad(1 + (j % 12), 2)}-05,${45 + (j % 7)}.00,${'CBS'[j % 3]}`));
for (const name of history) {
  let ref = 0;
  await write(name, 'Ref,Member No,On,Value,Note,Code', (i) =>
    Array.from({ length: rowsPerTable }, (_, j) => `H${++ref},${memberNo(i)},2020-${pad(1 + (j % 12), 2)}-01,${i % 1000}.25,${j % 2 ? '' : 'noted'},c${j}`));
}

const total = members * (2 + payments + tables * rowsPerTable);
console.log(`Wrote ${total} rows in ${files.length} files to ${onboarding}/onboarding.yaml`);
