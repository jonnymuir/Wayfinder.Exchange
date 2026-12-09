// A member: one person (or whatever the incumbent's top-level record is), found by business key, with their rows in
// every extract file and every new-system table, and each value beside the source values it was made from. A member
// loads whole or not at all, so this is what a person decides about. A member who loads can become a worked example.
// Uses el, api, view, notice, render, go and sample from app.js.
const member = { key: '', shown: null, problem: null };

async function showMember(key) {
  member.key = key.trim();
  member.problem = null;
  const result = await api(`/api/members/${encodeURIComponent(member.key)}`);
  member.shown = result.ok ? result.body : null;
  if (!result.ok) member.problem = result.body.problems?.[0]?.message ?? 'No such member.';
  notice = null;
  current = 'member';
  render();
}

function memberPage() {
  const search = el('input', { type: 'search', value: member.key, 'aria-label': 'Business key', placeholder: 'JC0004', spellcheck: 'false' });
  const find = event => {
    event.preventDefault();
    showMember(search.value);
  };
  return [
    el('h2', {}, 'Member'),
    el('form', { class: 'find', onsubmit: find }, search, el('button', { type: 'submit' }, 'Find')),
    member.problem ? el('p', { class: 'warning' }, member.problem) : null,
    notice ? el('p', { class: notice.kind }, notice.text) : null,
    member.shown ? memberDetail(member.shown) : null,
  ];
}

function memberDetail(m) {
  return [
    el('h3', {}, `${m.key} `, el('span', { class: `pill ${m.status === 'Clean' || m.status === 'Warning' ? 'good' : 'bad'}` }, m.status)),
    el('h3', {}, 'In the extract'),
    m.sources.map(memberSource),
    el('h3', {}, 'In the new system'),
    m.tables.map(memberTable),
    exampleForm(m),
  ];
}

// Each override reads "column, decided by who".
const overridden = (row, column) => row.overrides.some(o => o.split(',')[0] === column);

function memberSource(s) {
  const columns = Object.keys(s.rows[0].values);
  const head = el('thead', {}, el('tr', {}, el('th', { scope: 'col' }, 'Row'), columns.map(c => el('th', { scope: 'col' }, c))));
  const body = el('tbody', {}, s.rows.map(r => el('tr', {},
    el('th', { scope: 'row' }, r.row, el('span', { class: `status ${r.status.toLowerCase()}` }, r.status)),
    columns.map(c => el('td', { class: overridden(r, c) ? 'value overridden' : 'value', title: overridden(r, c) ? 'Overridden' : null }, r.values[c] ?? '')))));
  const notes = s.rows.flatMap(r => [
    ...r.issues.map(i => el('p', { class: 'warning' }, `${r.row}: ${i}`)),
    ...r.overrides.map(o => el('p', { class: 'note' }, `${r.row}: overridden, ${o}`)),
  ]);
  return el('div', { class: 'box' }, el('strong', {}, s.file), el('table', { class: 'member' }, head, body), notes);
}

// Each column with every row's value and the source values that made it, as a table's own view shows its samples.
function memberTable(t) {
  const columns = Object.keys(t.rows[0].values);
  return el('div', { class: 'box' }, el('strong', {}, t.table),
    el('table', { class: 'member' },
      el('thead', {}, el('tr', {}, el('th', { scope: 'col' }, 'Column'),
        t.rows.map(r => el('th', { scope: 'col' }, r.sourceRow, el('span', { class: `status ${r.status.toLowerCase()}` }, r.status))))),
      el('tbody', {}, columns.map(c => el('tr', {}, el('th', { scope: 'row' }, c), t.rows.map(r => el('td', {}, sample(r, { name: c }))))))));
}

function exampleForm(m) {
  if (m.cannotMakeExample) return el('p', { class: 'note' }, m.cannotMakeExample);
  const name = el('input', { type: 'text', 'aria-label': 'Name of the worked example', placeholder: 'What it shows, such as: Cleo loads as she is', class: 'reason' });
  const make = async event => {
    event.preventDefault();
    const result = await api(`/api/members/${encodeURIComponent(m.key)}/example`, 'POST', { name: name.value });
    if (result.ok) {
      view = result.body;
      notice = { kind: 'saved', text: `Added the worked example "${name.value.trim()}" to the onboarding, and ran again.` };
    } else {
      notice = { kind: 'warning', text: `Not saved: ${result.body.problems.map(p => p.message).join(' ')}` };
    }
    render();
  };
  return el('form', { class: 'override', onsubmit: make },
    el('p', { class: 'note' }, `Make ${m.key} a worked example: every value they load as, in each table made from their ${m.file} row, becomes something the onboarding must keep giving.`),
    name, el('button', { type: 'submit' }, 'Make this a worked example'));
}
