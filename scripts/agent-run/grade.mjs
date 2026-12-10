// Grades an agent's onboarding against what a correct one gives (tests/agent-run/<scenario>/grading/expect.json),
// from the run.json and result.json that `wayfinder-exchange run --out` writes. The agent never sees the
// expectations. Prints each check and exits 1 if any fails.
//
//   node scripts/agent-run/grade.mjs <run folder> <expect.json>
import { readFileSync } from 'node:fs';
import path from 'node:path';

const [runFolder, expectFile] = process.argv.slice(2);
const run = JSON.parse(readFileSync(path.join(runFolder, 'run.json'), 'utf8'));
const result = JSON.parse(readFileSync(path.join(runFolder, 'result.json'), 'utf8'));
const expect = JSON.parse(readFileSync(expectFile, 'utf8'));

const rows = table => result.targets.find(t => t.table === table)?.rows ?? [];
// Numbers compare as numbers, so 34540 and 34540.00 agree; text compares exactly; null is nothing.
const same = (actual, expected) =>
  expected === null ? actual === null || actual === undefined || actual === ''
    : typeof expected === 'number' ? Number(actual) === expected
      : actual === expected;
const matches = (row, where) => Object.entries(where).every(([column, value]) => same(row.values[column], value));

const checks = [];
const check = (name, ok, detail = '') => checks.push({ name, ok, detail });

check('the run passed (every override applied, every check held)', run.passed === expect.passed, `passed: ${run.passed}`);
for (const [table, count] of Object.entries(expect.wouldLoad)) {
  const loads = rows(table).filter(r => r.wouldLoad).length;
  check(`${table}: ${count} rows load`, loads === count, `${loads} load`);
}
for (const item of expect.notLoaded) {
  const loaded = rows(item.table).filter(r => r.wouldLoad && matches(r, item.where));
  check(`${item.table} ${JSON.stringify(item.where)} does not load`, loaded.length === 0, `${loaded.length} loaded`);
}
for (const item of expect.rows) {
  const found = rows(item.table).filter(r => r.wouldLoad && matches(r, item.where));
  const wrong = found.length === 0 ? [] : Object.entries(item.values).filter(([column, value]) => !same(found[0].values[column], value))
    .map(([column, value]) => `${column}: expected ${JSON.stringify(value)}, got ${JSON.stringify(found[0].values[column])}`);
  check(`${item.table} ${JSON.stringify(item.where)} ${Object.keys(item.values).length ? 'has the right values' : 'loads'}`,
    found.length > 0 && wrong.length === 0, found.length === 0 ? 'no such row loads' : wrong.join('; '));
}

for (const c of checks) console.log(`${c.ok ? 'PASS' : 'FAIL'}  ${c.name}${c.ok || !c.detail ? '' : `  (${c.detail})`}`);
const failed = checks.filter(c => !c.ok).length;
console.log(`\n${checks.length - failed} of ${checks.length} checks hold.`);
process.exit(failed === 0 ? 0 : 1);
