// Exceptions: the run's problems grouped by code, so a person decides about each kind together. Each row says the
// member it holds and offers its fixes: an override of its source cell, written into the onboarding with a reason
// and who decided, or the rule behind it, opened in the YAML view. Uses el, api, view, notice, render, go and
// switchMode from app.js, and yaml from yaml.js.
const triage = { open: null, by: '' };

const blocking = groups => groups.filter(g => g.severity !== 'warning').reduce((sum, g) => sum + g.rows, 0);

function exceptions() {
  const groups = view.exceptions;
  if (groups.length === 0) return [el('h2', {}, 'Exceptions'), el('p', {}, 'Every row would load, with nothing to look at.')];
  return [
    el('h2', {}, 'Exceptions'),
    el('p', {}, `${blocking(groups)} rows stop a member loading. Decide about each kind together: fix the rule behind it, `
      + 'or, for a single value the incumbent holds wrongly, override it with the reason and who decided.'),
    notice ? el('p', { class: notice.kind }, notice.text) : null,
    groups.map(exceptionGroup),
  ];
}

function exceptionGroup(g) {
  return el('details', { class: `group ${g.severity}`, open: g.severity !== 'warning' ? '' : null },
    el('summary', {}, el('code', {}, g.code), ` ${g.rows} ${g.rows === 1 ? 'row' : 'rows'}`, el('span', { class: `severity ${g.severity}` }, g.severity)),
    g.rows > g.shown.length ? el('p', { class: 'note' }, `The first ${g.shown.length} of ${g.rows}.`) : null,
    el('table', { class: 'exceptions' },
      el('thead', {}, el('tr', {}, ['Where', 'Row', 'Member', 'What is wrong', 'Fix'].map(h => el('th', { scope: 'col' }, h)))),
      el('tbody', {}, g.shown.flatMap((row, i) => exceptionRow(g, row, `${g.code}:${i}`)))));
}

function exceptionRow(g, row, id) {
  const line = el('tr', {},
    el('td', {}, row.where), el('td', {}, row.sourceRow),
    el('td', {}, row.member ? el('button', { type: 'button', class: 'link', onclick: () => showMember(row.member) }, row.member) : ''),
    el('td', {}, row.message),
    el('td', { class: 'fixes' },
      row.override ? el('button', { type: 'button', onclick: () => toggleOverride(id) }, 'Override') : null,
      row.rule ? el('button', { type: 'button', onclick: () => openRule(row.rule) }, 'Fix the rule') : null));
  return triage.open === id ? [line, overrideForm(row.override)] : [line];
}

function toggleOverride(id) {
  triage.open = triage.open === id ? null : id;
  notice = null;
  render();
}

function overrideForm(o) {
  const value = el('input', { type: 'text', value: o.rawValue ?? '', 'aria-label': `New value of ${o.column}`, spellcheck: 'false' });
  const reason = el('input', { type: 'text', 'aria-label': 'Why', placeholder: 'Why: what shows the right value', class: 'reason' });
  const by = el('input', { type: 'text', value: triage.by, 'aria-label': 'Decided by', placeholder: 'Decided by' });
  const submit = event => {
    event.preventDefault();
    triage.by = by.value.trim();
    addOverride({ file: o.file, key: o.key, column: o.column, value: value.value, reason: reason.value, by: triage.by });
  };
  return el('tr', { class: 'override' }, el('td', { colspan: '5' },
    el('form', { class: 'override', onsubmit: submit },
      el('p', { class: 'note' }, `${o.file} ${o.key}, ${o.column}${o.cell ? ` (${o.cell})` : ''}: the value as the extract would hold it.`),
      value, reason, by, el('button', { type: 'submit' }, 'Add the override'))));
}

async function addOverride(request) {
  const result = await api('/api/overrides', 'POST', request);
  if (result.ok) {
    view = result.body;
    triage.open = null;
    notice = { kind: 'saved', text: `Overrode ${request.file} ${request.key} ${request.column}. Saved to the onboarding and ran again:${changeSummary(view.changes?.sincePrevious)}` };
  } else {
    notice = { kind: 'warning', text: `Not saved: ${result.body.problems.map(p => p.message).join(' ')}` };
  }
  render();
}

// The rule is in a file: open it in the YAML view and say where.
async function openRule(rule) {
  await switchMode('yaml');
  yaml.path = yaml.files.find(f => f.role === rule.role)?.path ?? yaml.path;
  notice = { kind: 'saved', text: `The rule is ${rule.line ? `at line ${rule.line}: ` : 'at '}${rule.path}.` };
  document.getElementById('yaml-page')?.remove();
  render();
}
