// What changed: since the run before the files last changed, every input, count, check and target row that moved,
// and since the approved run, every input, count and check. A run of the same files again changes nothing here.
// Uses el, view and go from app.js.

const movedCount = c => (c ? c.inputs.length + c.counts.length + c.checks.length + c.rows.length + c.rowsNotListed : 0);

// One line for a notice after a change: what it moved.
function changeSummary(c) {
  if (!c) return '';
  const rows = c.rows.length + c.rowsNotListed;
  const parts = [
    rows ? `${rows} ${rows === 1 ? 'row' : 'rows'} changed` : 'no rows changed',
    c.checks.length ? `${c.checks.length} ${c.checks.length === 1 ? 'check' : 'checks'} moved` : null,
  ].filter(Boolean);
  return ` ${parts.join(', ')}.`;
}

function changesPage() {
  const changes = view.changes ?? {};
  return [
    el('h2', {}, 'Changes'),
    el('h3', {}, 'Since the run before'),
    changes.sincePrevious
      ? comparison(changes.sincePrevious, 'The files changed, and nothing the run gives moved.')
      : el('p', { class: 'note' }, 'Change a file and run again: this lists what the change moved.'),
    el('h3', {}, 'Since the approved run'),
    sinceApproved(changes.sinceApproved),
  ];
}

function sinceApproved(c) {
  if (view.sample) return el('p', { class: 'note' }, 'This is a sample of a large extract, so its counts are not those of the approved run. A full run compares them.');
  if (!view.approval?.approved) return el('p', { class: 'note' }, 'No run is approved yet.');
  if (!c) return el('p', { class: 'note' }, 'The approved run could not be read.');
  if (movedCount(c) === 0) return el('p', { class: 'saved' }, 'This run reads and gives exactly what the approved run did.');
  return [
    comparison(c, ''),
    el('button', { type: 'button', class: 'link', onclick: () => go('approval') }, 'Go to approval'),
  ];
}

function comparison(c, nothing) {
  if (movedCount(c) === 0) return el('p', { class: 'saved' }, nothing);
  return [
    changeTable('Inputs', c.inputs.map(i => [i.name, i.before, i.after])),
    changeTable('Counts', c.counts.map(n => [n.name, n.before, n.after])),
    changeTable('Checks', c.checks.map(x => [x.name, x.before, x.after])),
    rowChanges(c),
  ];
}

function changeTable(caption, rows) {
  if (rows.length === 0) return null;
  return el('table', { class: 'changes' },
    el('caption', {}, caption),
    el('thead', {}, el('tr', {}, ['', 'Before', 'Now'].map(h => el('th', { scope: 'col' }, h)))),
    el('tbody', {}, rows.map(([name, before, after]) => el('tr', {},
      el('th', { scope: 'row' }, name), el('td', {}, shown(before)), el('td', {}, shown(after))))));
}

const shown = value => (value === null || value === undefined ? '(none)' : String(value));

function rowChanges(c) {
  if (c.rows.length === 0) return null;
  return [
    el('table', { class: 'changes rows' },
      el('caption', {}, 'Rows'),
      el('thead', {}, el('tr', {}, ['Table', 'Key', 'Row', 'Change', 'Values'].map(h => el('th', { scope: 'col' }, h)))),
      el('tbody', {}, c.rows.map(r => el('tr', {},
        el('td', {}, r.table), el('th', { scope: 'row' }, r.key), el('td', {}, r.sourceRow ?? ''), el('td', {}, r.change),
        el('td', {}, r.values.map(v => el('span', { class: 'input' }, `${v.column}: ${shown(v.before)} → ${shown(v.after)}`))))))),
    c.rowsNotListed ? el('p', { class: 'note' }, `And ${c.rowsNotListed} more rows not listed.`) : null,
  ];
}
