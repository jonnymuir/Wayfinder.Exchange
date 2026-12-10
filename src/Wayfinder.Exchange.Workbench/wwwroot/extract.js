// The extract: each file as the source profile reads it, then as the extract holds it (each column's kinds, counts and
// a few values, shown as they are since this page runs on the operator's machine), and how the files appear to join,
// each join marked when the source profile already says so. The profile is read when the page opens, and again only
// when the files change. Uses el, api, view and render from app.js.
const extractProfile = { for: null, data: null, problem: null };

async function loadExtract() {
  const result = await api('/api/extract');
  extractProfile.data = result.ok ? result.body : null;
  extractProfile.problem = result.ok ? null : result.body.problems?.[0]?.message ?? 'The extract could not be read.';
  render();
}

function extract() {
  if (extractProfile.for !== view.fingerprint) {
    extractProfile.for = view.fingerprint;
    extractProfile.data = null;
    loadExtract();
  }
  const data = extractProfile.data;
  return [
    el('h2', {}, 'Extract'),
    extractProfile.problem ? el('p', { class: 'warning' }, extractProfile.problem) : null,
    data ? joins(data.joins) : el('p', { class: 'quiet' }, extractProfile.problem ? '' : 'Profiling the extract…'),
    view.sources.map(s => sourceFile(s, data?.files.find(f => f.name === s.file))),
  ];
}

function joins(found) {
  return [
    el('h3', {}, 'How the files join'),
    found.length === 0
      ? el('p', { class: 'note' }, 'No column of one file holds another file\'s key.')
      : el('ul', { class: 'joins' }, found.map(j => el('li', {},
        el('strong', {}, `${j.file}.${j.column} → ${j.keyFile}.${j.keyColumn}`),
        ` ${j.matched} of ${j.filled} values found. `,
        el('span', { class: j.declared ? 'note' : 'warning-text' }, j.declared ? 'The source profile says so.' : `The source profile does not say so: ${j.file} may belong to ${j.keyFile}.`)))),
  ];
}

function sourceFile(s, profiled) {
  return el('div', { class: 'box' },
    el('strong', {}, `${s.file} · ${s.rows} rows`),
    el('h4', {}, 'As the source profile reads it'),
    el('table', {}, el('tbody', {}, s.columns.map(c => el('tr', { class: c.used ? '' : 'unused' },
      el('th', { scope: 'row' }, c.name), el('td', {}, c.header), el('td', {}, c.type + (c.lookup ? `, lookup ${c.lookup}` : '')),
      el('td', {}, c.used ? 'read by the mapping' : 'not read'))))),
    profiled ? holds(profiled) : null);
}

function holds(f) {
  const p = f.profile;
  return [
    el('h4', {}, 'As the extract holds it'),
    f.firstRowsOnly ? el('p', { class: 'note' }, `A large file: profiled from its first ${f.firstRowsOnly} rows.`) : null,
    el('table', { class: 'profile' },
      el('thead', {}, el('tr', {}, ['Header', 'Filled', 'Reads as', 'Distinct', 'Longest', 'Values'].map(h => el('th', { scope: 'col' }, h)))),
      el('tbody', {}, p.columns.map(c => el('tr', {},
        el('th', { scope: 'row' }, c.header),
        el('td', {}, `${c.filled} of ${p.rowCount - p.suggestedHeaderRow}`),
        el('td', {}, Object.entries(c.kinds).map(([kind, n]) => `${kind} ${n}`).join(', ')),
        el('td', {}, c.distinct),
        el('td', {}, c.maxLength),
        el('td', { class: 'value' }, c.samples.join(' · ')))))),
  ];
}
