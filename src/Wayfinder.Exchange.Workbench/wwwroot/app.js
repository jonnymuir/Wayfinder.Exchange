// The mapping workbench: shows an onboarding column by column and lets a person change a column's expression.
// Every value from the data goes into the page as text, never as HTML.
const token = new URLSearchParams(location.search).get('token');
let view = null;
let current = 'overview';
let notice = null;
// 'canvas' shows the onboarding as screens; 'yaml' shows its files as text (yaml.js).
let mode = 'canvas';

const absent = value => value === undefined || value === null || value === false;

function setProperty(node, name, value) {
  if (name === 'class') node.className = value;
  else if (name.startsWith('on')) node.addEventListener(name.slice(2), value);
  else node.setAttribute(name, value);
}

function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  Object.entries(props).filter(([, value]) => !absent(value)).forEach(([name, value]) => setProperty(node, name, value));
  node.append(...children.flat().filter(child => !absent(child)).map(child => (child instanceof Node ? child : String(child))));
  return node;
}

async function api(path, method = 'GET', body) {
  const response = await fetch(path, {
    method,
    headers: { 'X-Workbench-Token': token, 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  // An unexpected failure has no JSON body; say so rather than leave the page waiting.
  const answer = await response.json().catch(() => ({ problems: [{ code: 'WORKBENCH_FAILED', message: `The workbench could not do that (${response.status}).` }] }));
  return { ok: response.ok, body: answer };
}

async function refresh(method = 'GET') {
  const result = await api(method === 'GET' ? '/api/state' : '/api/run', method);
  view = result.body;
  render();
}

function go(section) {
  current = section;
  notice = null;
  render();
}

function render() {
  renderHeader();
  renderNav();
  const main = document.getElementById('main');
  if (mode === 'yaml') {
    // Never detach the page the editor is on: the editor would lose its CodeMirror view.
    const page = yamlPage();
    if (!showsOnly(main, page)) main.replaceChildren(page);
    return;
  }
  main.replaceChildren(...[sampleNote(), content()].flat(Infinity).filter(node => !absent(node)));
}

const showsOnly = (parent, child) => parent.childNodes.length === 1 && parent.firstChild === child;

// Leaving the YAML view drops changes not yet saved, so it asks first.
function mayLeaveYaml() {
  return unsaved().length === 0 || confirm(`${unsaved().join(', ')} has changes that are not saved. Leave them?`);
}

async function switchMode(next) {
  if (next === mode) return;
  if (next === 'canvas' && !mayLeaveYaml()) return;
  if (next === 'yaml') await loadFiles();
  else yaml.drafts.clear();
  document.getElementById('yaml-page')?.remove();
  mode = next;
  notice = null;
  render();
}

function modeSwitch() {
  const option = (value, label) => el('button', { type: 'button', 'aria-pressed': String(mode === value), onclick: () => switchMode(value) }, label);
  return el('div', { class: 'mode', role: 'group', 'aria-label': 'View' }, option('canvas', 'Canvas'), option('yaml', 'YAML'));
}

function sampleNote() {
  const s = view.sample;
  if (!s) return null;
  return el('p', { class: 'note sample' },
    `The extract is large, so this is a sample: ${s.members} of its ${s.of} members, with every row that belongs to them. `
    + 'Control totals and reconciliations count the whole extract, so a full run checks them: wayfinder-exchange run.');
}

function renderHeader() {
  const o = view.onboarding;
  document.getElementById('header').replaceChildren(
    el('div', { class: 'title' },
      el('h1', {}, o.title || o.key || 'Onboarding'),
      el('p', { class: 'quiet' }, o.key ? `${o.key} v${o.version} · mapping ${o.mapping} · source ${o.source}` : '')),
    el('div', { class: 'actions' },
      modeSwitch(),
      el('span', { class: `pill ${o.passed ? 'good' : 'bad'}` }, o.passed ? 'Passed' : 'Not passed'),
      el('button', { type: 'button', class: 'run', onclick: runAgain }, 'Run again')));
}

async function runAgain() {
  if (mode === 'yaml') await loadFiles();
  await refresh('POST');
}

function navItem(section, label, detail) {
  return el('li', {}, el('button', { type: 'button', class: section === current ? 'current' : '', onclick: () => go(section) },
    el('span', {}, label), detail === undefined ? null : el('span', { class: 'count' }, detail)));
}

function renderNav() {
  if (mode === 'yaml') {
    document.getElementById('nav').replaceChildren(yamlNav());
    return;
  }
  const failing = view.checks ? countFailing(view.checks) : 0;
  document.getElementById('nav').replaceChildren(el('ul', {},
    navItem('overview', 'Overview'),
    el('li', { class: 'heading' }, 'Tables'),
    view.tables.map(t => navItem(`table:${t.table}`, t.table, `${t.wouldLoad}/${t.rows}`)),
    el('li', { class: 'heading' }, 'Proof'),
    navItem('checks', 'Checks', failing ? `${failing} failing` : 'all hold'),
    navItem('issues', 'Issues', view.issues.length),
    navItem('extract', 'Extract'),
    view.approval ? navItem('approval', 'Approval', approvalState(view.approval)) : null));
}

function approvalState(a) {
  if (!a.approved) return 'not yet';
  return a.differences.length ? 'changed' : 'approved';
}

function content() {
  if (view.tables.length === 0) return problems();
  if (current.startsWith('table:')) return table(view.tables.find(t => t.table === current.slice(6)));
  if (current === 'approval' && !view.approval) current = 'overview';
  return { overview, checks, issues, extract, approval }[current]();
}

function problems() {
  return [
    el('h2', {}, 'The onboarding does not fit, so it cannot run'),
    el('p', {}, 'Fix these in the files, then run again.'),
    el('ul', { class: 'problems' }, view.problems.map(p => el('li', {}, el('code', {}, p.code), ` at ${p.path}: ${p.message}`))),
  ];
}

function countFailing(checks) {
  return checks.controls.filter(c => !c.reconciled).length
    + checks.reconciliations.filter(r => !r.reconciled).length
    + checks.examples.filter(e => !e.passed).length;
}

function problemList() {
  if (view.problems.length === 0) return null;
  return el('div', { class: 'warning' },
    el('strong', {}, 'The mapping does not fit the new system yet'),
    el('ul', {}, view.problems.map(p => el('li', {}, el('code', {}, p.code), ` ${p.message}`))));
}

function overview() {
  const unused = view.sources.flatMap(s => s.columns.filter(c => !c.used).map(c => `${s.file}.${c.name}`));
  const unfilled = view.tables.flatMap(t => t.unfilledRequired.map(c => `${t.table}.${c}`));
  return [
    problemList(),
    el('h2', {}, 'From the extract to the new system'),
    el('div', { class: 'flow' },
      el('div', { class: 'column' }, el('h3', {}, 'Extract'), view.sources.map(s => el('div', { class: 'box' }, el('strong', {}, s.file), el('span', {}, `${s.rows} rows`)))),
      el('div', { class: 'arrow', 'aria-hidden': 'true' }, '→'),
      el('div', { class: 'column' }, el('h3', {}, 'New system'), view.tables.map(t =>
        el('button', { type: 'button', class: 'box link', onclick: () => go(`table:${t.table}`) },
          el('strong', {}, t.table), el('span', {}, `${t.wouldLoad} of ${t.rows} would load · from ${t.from}`))))),
    unfilled.length ? el('p', { class: 'warning' }, `The new system needs values nothing fills: ${unfilled.join(', ')}.`) : null,
    unused.length ? el('p', { class: 'note' }, `Nothing reads these extract columns, which is often a missed mapping: ${unused.join(', ')}.`) : null,
    view.checks ? el('p', {}, `${countFailing(view.checks) || 'No'} checks failing, ${view.issues.length} rows with issues.`) : null,
  ];
}

function table(t) {
  return [
    el('h2', {}, t.table),
    el('p', { class: 'quiet' }, `One row per ${t.from} row. Found again by ${t.key}. Id: ${t.id}. ${t.wouldLoad} of ${t.rows} rows would load.`),
    notice ? el('p', { class: notice.kind }, notice.text) : null,
    t.unfilledRequired.length ? el('p', { class: 'warning' }, `The new system needs values nothing fills: ${t.unfilledRequired.join(', ')}.`) : null,
    el('table', { class: 'mapping' },
      el('thead', {}, el('tr', {}, el('th', {}, 'Column'), el('th', {}, 'Filled by'), t.samples.map(s => el('th', {}, `${s.sourceRow}`, el('span', { class: `status ${s.status.toLowerCase()}` }, s.status))))),
      el('tbody', {}, t.columns.map(c => columnRow(t, c)))),
    addColumn(t),
  ];
}

async function change(method, path, body, done) {
  const result = await api(path, method, body);
  if (result.ok) {
    view = result.body;
    notice = { kind: 'saved', text: `${done} Saved to ${view.onboarding.mappingFile} and ran again.` };
  } else {
    notice = { kind: 'warning', text: `Not saved: ${result.body.problems.map(p => `${p.code}: ${p.message}`).join(' ')}` };
  }
  render();
}

const columnsPath = t => `/api/tables/${encodeURIComponent(t.table)}/columns`;

// Wayfinder's own calculation expression editor (wayfinder-expression-editor.js): highlighting, an error mark
// at the exact character, and completions for the language's functions plus this table's names.
function expressionEditor(t, label, value) {
  const editor = el('wayfinder-calculation-expression-editor', { 'label-text': label });
  editor.value = value;
  editor.completions = t.choices.map(choice => ({ name: choice.name, detail: choice.detail }));
  return editor;
}

// While a person types, the expression is run over the sample rows without saving; a column's cells show
// what it would give. The last answer wins, so a slow one never overwrites a newer one.
function previewing(t, column, cells, note) {
  let timer = null;
  let asked = 0;
  return value => {
    clearTimeout(timer);
    timer = setTimeout(async () => {
      const mine = ++asked;
      const result = await api(`${columnsPath(t)}/${encodeURIComponent(column)}/preview`, 'POST', { expression: value });
      if (mine !== asked) return;
      const previewed = result.ok ? result.body.tables.find(other => other.table === t.table) : null;
      note.replaceChildren(previewed ? '' : `Not valid yet: ${result.body.problems.map(p => p.message).join(' ')}`);
      if (!previewed) return;
      cells.forEach((cell, i) => {
        const row = previewed.samples[i];
        if (row) cell.replaceChildren(...sample(row, { name: column }).filter(node => !absent(node)));
      });
    }, 300);
  };
}

function addColumn(t) {
  const listId = `unfilled-${t.table}`;
  const name = el('input', { type: 'text', list: listId, 'aria-label': `Name of a new column in ${t.table}`, placeholder: 'column', spellcheck: 'false' });
  const expression = expressionEditor(t, `What fills a new column in ${t.table}`, '');
  const add = event => {
    event.preventDefault();
    change('POST', columnsPath(t), { name: name.value.trim(), expression: expression.value }, `Added ${t.table}.${name.value.trim()}.`);
  };
  return el('form', { class: 'add', onsubmit: add },
    el('h3', {}, 'Add a column'),
    el('datalist', { id: listId }, t.unfilledRequired.map(c => el('option', { value: c }))),
    name, expression, el('button', { type: 'submit' }, 'Add'));
}

function columnRow(t, column) {
  const editor = expressionEditor(t, `What fills ${t.table}.${column.name}`, column.expression);
  const path = `${columnsPath(t)}/${encodeURIComponent(column.name)}`;
  const cells = t.samples.map(s => el('td', {}, sample(s, column)));
  const note = el('span', { class: 'note preview', role: 'status' });
  const preview = previewing(t, column.name, cells, note);
  editor.addEventListener('expression-input', event => preview(event.detail.value));
  editor.addEventListener('focusout', () => {
    if (editor.value !== column.expression) change('PUT', path, { expression: editor.value }, `Changed ${t.table}.${column.name}.`);
  });
  const remove = () => change('DELETE', path, undefined, `Removed ${t.table}.${column.name}.`);
  return el('tr', {},
    el('th', { scope: 'row' }, column.name,
      column.databaseType ? el('span', { class: 'type' }, `${column.databaseType}${column.required ? ', required' : ''}`) : null,
      el('button', { type: 'button', class: 'remove', onclick: remove, 'aria-label': `Remove ${t.table}.${column.name}` }, 'Remove')),
    el('td', {}, editor, note, column.reference ? el('span', { class: 'note' }, 'a reference to another table\'s row') : null),
    cells);
}

function sample(row, column) {
  const inputs = Object.entries(row.inputs[column.name] || {}).map(([name, value]) => `${name} ${value === null ? '(blank)' : `“${value}”`}`);
  const value = row.values[column.name];
  return [
    inputs.length ? el('span', { class: 'input' }, inputs.join(', ')) : null,
    el('span', { class: 'value' }, value === null || value === undefined ? '(blank)' : value),
  ];
}

function checks() {
  const c = view.checks;
  const mark = ok => el('span', { class: `pill ${ok ? 'good' : 'bad'}` }, ok ? 'holds' : 'off');
  if (view.sample) {
    return [
      el('h2', {}, 'Checks'),
      el('p', {}, 'Control totals and reconciliations count the whole extract, so they are checked by a full run, not this sample.'),
      examples(c),
    ];
  }
  return [
    el('h2', {}, 'Checks'),
    el('h3', {}, 'Control totals'),
    el('table', {}, el('tbody', {}, c.controls.map(x => el('tr', {}, el('th', {}, x.name), el('td', {}, `${x.actual} of ${x.expected}`), el('td', {}, mark(x.reconciled)))))),
    el('h3', {}, 'Reconciliations'),
    c.reconciliations.map(r => el('div', { class: 'box' }, el('strong', {}, r.name), mark(r.reconciled),
      el('table', {}, el('tbody', {}, r.groups.map(g => el('tr', {}, el('th', {}, g.group), el('td', {}, `${g.actual} of ${g.expected}`), el('td', {}, g.difference === 0 ? '' : `off by ${g.difference}`))))))),
    examples(c),
  ];
}

function examples(c) {
  const mark = ok => el('span', { class: `pill ${ok ? 'good' : 'bad'}` }, ok ? 'holds' : 'off');
  return [
    el('h3', {}, 'Worked examples'),
    c.examples.map(e => el('div', { class: 'box' }, el('strong', {}, e.name), mark(e.passed),
      e.problem ? el('p', {}, e.problem) : null,
      el('ul', {}, e.mismatches.map(m => el('li', {}, `${m.table}.${m.column}: expected ${m.expected}, got ${m.actual ?? 'nothing'}`))))),
  ];
}

function issues() {
  if (view.issues.length === 0) return [el('h2', {}, 'Issues'), el('p', {}, 'Every row would load.')];
  return [
    el('h2', {}, 'Issues'),
    el('p', {}, Object.entries(view.issuesByCode).map(([code, count]) => `${code} ${count}`).join(' · ')),
    el('table', {}, el('thead', {}, el('tr', {}, el('th', {}, 'Where'), el('th', {}, 'Row'), el('th', {}, 'Why'))),
      el('tbody', {}, view.issues.map(i => el('tr', {}, el('td', {}, i.table), el('td', {}, i.sourceRow),
        el('td', {}, i.issues.map(x => el('div', {}, el('code', {}, x.code), ` ${x.message}`))))))),
  ];
}

function extract() {
  return [
    el('h2', {}, 'Extract'),
    view.sources.map(s => el('div', { class: 'box' }, el('strong', {}, `${s.file} · ${s.rows} rows`),
      el('table', {}, el('tbody', {}, s.columns.map(c => el('tr', { class: c.used ? '' : 'unused' },
        el('th', {}, c.name), el('td', {}, c.header), el('td', {}, c.type + (c.lookup ? `, lookup ${c.lookup}` : '')),
        el('td', {}, c.used ? 'read by the mapping' : 'not read')))))) ),
  ];
}

refresh();

// The run as a reviewer approves it: what ran it, the commit, every input by hash. Saved as approved-run.json
// beside the onboarding, it is what a load loads exactly (run --load --expect approved-run.json).
function approval() {
  const a = view.approval;
  const commit = a.commit
    ? `${a.commit.id.slice(0, 12)}${a.commit.clean ? '' : ', with changes not yet committed'}`
    : 'not committed';
  return [
    el('h2', {}, 'Approval'),
    el('p', {}, 'A load loads exactly the approved run: a run whose files or extract are not those named here is refused. '
      + `Save this run as ${a.approvedFile}, then commit it in the same pull request as the files it ran, so reviewers approve the numbers and the rules together.`),
    notice ? el('p', { class: notice.kind }, notice.text) : null,
    approvedStatus(a),
    el('table', { class: 'inputs' },
      el('thead', {}, el('tr', {}, el('th', { scope: 'col' }, 'Input'), el('th', { scope: 'col' }, 'Which'), el('th', { scope: 'col' }, 'SHA-256'))),
      el('tbody', {},
        el('tr', {}, el('th', { scope: 'row' }, 'Wayfinder Exchange'), el('td', {}, a.exchange), el('td', {})),
        el('tr', {}, el('th', { scope: 'row' }, 'Commit'), el('td', {}, commit), el('td', {})),
        a.inputs.map(i => el('tr', {}, el('th', { scope: 'row' }, i.name), el('td', {}, i.what), el('td', { class: 'value' }, i.hash))))),
    approveAction(a),
  ];
}

// Nothing to save when the approved run is already this one.
function approveAction(a) {
  if (a.cannotApprove) return el('p', { class: 'note' }, a.cannotApprove);
  if (a.approved && a.differences.length === 0) return null;
  return el('button', { type: 'button', class: 'approve', onclick: approve }, a.approved ? 'Save this run as the approved run instead' : 'Save this run as the approved run');
}

function approvedStatus(a) {
  if (!a.approved) return el('p', { class: 'note' }, `No run is approved yet: there is no ${a.approvedFile} beside the onboarding.`);
  if (a.differences.length === 0) return el('p', { class: 'saved' }, `This run reads exactly what ${a.approvedFile} approved.`);
  return el('div', { class: 'warning' },
    el('strong', {}, `The files have moved on from ${a.approvedFile}, so a load expecting it would be refused`),
    el('ul', {}, a.differences.map(d => el('li', {}, `${d.name}: approved ${short(d.before)}, now ${short(d.after)}`))));
}

const short = hash => (hash ? hash.slice(0, 12) : 'none');

async function approve() {
  const result = await api('/api/approve', 'POST');
  if (result.ok) {
    view = result.body;
    notice = { kind: 'saved', text: `Saved ${view.approval.approvedFile} beside the onboarding. Commit it with the files it ran.` };
  } else {
    notice = { kind: 'warning', text: `Not saved: ${result.body.problems.map(p => p.message).join(' ')}` };
  }
  render();
}
