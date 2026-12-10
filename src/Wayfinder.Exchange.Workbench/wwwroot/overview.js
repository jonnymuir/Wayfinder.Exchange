// The overview: what is left before this onboarding can load, each item going to where it is fixed, then what is
// worth a look, then the extract and the new system side by side. Uses el, view, go and countFailing from app.js,
// and blocking from triage.js.

function overview() {
  return [
    problemList(),
    el('h2', {}, 'What is left'),
    leftList(),
    advice(),
    el('h2', {}, 'From the extract to the new system'),
    flow(),
  ];
}

function problemList() {
  if (view.problems.length === 0) return null;
  return el('div', { class: 'warning' },
    el('strong', {}, 'The mapping does not fit the new system yet'),
    el('ul', {}, view.problems.map(p => el('li', {}, el('code', {}, p.code), ` ${p.message}`))));
}

// Every item that stops a load, in the order they are best fixed: the mapping, the rows, the checks, the approval.
function leftItems() {
  return [
    ...view.tables.flatMap(t => t.unfilledRequired.map(c => ({ text: `${t.table}.${c} is required and nothing fills it.`, to: `table:${t.table}` }))),
    ...view.exceptions.filter(g => g.severity !== 'warning').map(g => ({ code: g.code, text: blockingText(g), to: 'exceptions' })),
    ...failingChecks().map(text => ({ text, to: 'checks' })),
    approvalItem(),
  ].filter(Boolean);
}

// A row that belongs to no member, such as one whose parent is missing, holds nobody back: it just will not load.
function blockingText(g) {
  const rows = `${g.rows} ${g.rows === 1 ? 'row' : 'rows'}`;
  return g.shown.every(row => !row.member) ? `${rows} will not load, belonging to no member.` : `${rows} ${g.rows === 1 ? 'stops' : 'stop'} members loading.`;
}

function failingChecks() {
  const c = view.checks;
  if (!c) return [];
  return [
    ...c.controls.filter(x => !x.reconciled).map(x => `Control total ${x.name} is ${x.actual}, not ${x.expected}.`),
    ...c.reconciliations.filter(r => !r.reconciled).map(r => `Reconciliation ${r.name} does not reconcile.`),
    ...c.examples.filter(e => !e.passed).map(e => `Worked example ${e.name} does not hold.`),
  ];
}

// Approval comes last: only a run that passes can be approved.
function approvalItem() {
  const a = view.approval;
  if (!a || !view.onboarding.passed) return null;
  if (a.cannotApprove) return { text: a.cannotApprove, to: 'approval' };
  if (!a.approved) return { text: 'Approve this run, then commit it with the files it ran.', to: 'approval' };
  if (a.differences.length) return { text: 'The files have moved on from the approved run: approve this run instead.', to: 'approval' };
  return null;
}

function leftList() {
  const items = leftItems();
  if (items.length === 0) {
    return el('p', { class: 'saved' }, 'Nothing is left: this run passes and is the approved run. Load it with wayfinder-exchange run --load --expect approved-run.json.');
  }
  return el('ol', { class: 'left' }, items.map(item => el('li', {},
    el('button', { type: 'button', class: 'link', onclick: () => go(item.to) }, item.code ? el('code', {}, item.code) : null, item.code ? ' ' : null, item.text))));
}

// Worth a look, but not stopping a load.
function advice() {
  const unused = view.sources.flatMap(s => s.columns.filter(c => !c.used).map(c => `${s.file}.${c.name}`));
  const warnings = view.exceptions.filter(g => g.severity === 'warning').reduce((sum, g) => sum + g.rows, 0);
  const notes = [
    unused.length ? { text: `Nothing reads these extract columns, which is often a missed mapping: ${unused.join(', ')}.`, to: 'extract' } : null,
    warnings ? { text: `${warnings} ${warnings === 1 ? 'row loads' : 'rows load'} with a warning.`, to: 'exceptions' } : null,
  ].filter(Boolean);
  if (notes.length === 0) return null;
  return [
    el('h3', {}, 'Worth a look'),
    el('ul', { class: 'advice' }, notes.map(n => el('li', {}, el('button', { type: 'button', class: 'link', onclick: () => go(n.to) }, n.text)))),
  ];
}

function flow() {
  return el('div', { class: 'flow' },
    el('div', { class: 'column' }, el('h3', {}, 'Extract'), view.sources.map(s => el('div', { class: 'box' }, el('strong', {}, s.file), el('span', {}, `${s.rows} rows`)))),
    el('div', { class: 'arrow', 'aria-hidden': 'true' }, '→'),
    el('div', { class: 'column' }, el('h3', {}, 'New system'), view.tables.map(t =>
      el('button', { type: 'button', class: 'box go', onclick: () => go(`table:${t.table}`) },
        el('strong', {}, t.table), el('span', {}, `${t.wouldLoad} of ${t.rows} would load · from ${t.from}`)))));
}
