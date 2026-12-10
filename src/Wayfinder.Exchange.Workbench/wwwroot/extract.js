// The extract: each file as the source profile reads it, then as the extract holds it (each column's kinds, counts and
// a few values, shown as they are since this page runs on the operator's machine), and how the files appear to join,
// each join marked when the source profile already says so. The profile is read when the page opens, and again only
// when the files change. How each column is read can be changed here, written to that column's line of the source
// profile only when the onboarding still fits. Uses el, api, view, notice and render from app.js.
const extractProfile = { for: null, data: null, problem: null, editing: null };
const columnTypes = ['Text', 'Integer', 'Decimal', 'Boolean', 'Date'];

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
    notice ? el('p', { class: notice.kind }, notice.text) : null,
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
    el('table', { class: 'reads' }, el('tbody', {}, s.columns.flatMap(c => sourceColumn(s, c)))),
    profiled ? holds(profiled) : null);
}

function sourceColumn(s, c) {
  const id = `${s.file}.${c.name}`;
  const reads = [c.type, c.formats.length ? `as ${c.formats.join(' or ')}` : null, c.pattern ? `matching ${c.pattern}` : null,
    c.lookup ? `lookup ${c.lookup}` : null, c.required ? null : 'may be blank'].filter(Boolean).join(', ');
  const row = el('tr', { class: c.used ? '' : 'unused' },
    el('th', { scope: 'row' }, c.name), el('td', {}, c.header), el('td', {}, reads),
    el('td', {}, c.used ? 'read by the mapping' : 'not read'),
    el('td', {}, el('button', { type: 'button', class: 'link', 'aria-label': `Edit ${id}`, onclick: () => editColumn(id) }, 'Edit'),
      ' ', yamlLink(`${id} in the source profile`, 'source', c.line)));
  return extractProfile.editing === id ? [row, columnForm(s, c)] : [row];
}

function editColumn(id) {
  extractProfile.editing = extractProfile.editing === id ? null : id;
  notice = null;
  render();
}

function columnForm(s, c) {
  const id = `${s.file}.${c.name}`;
  const field = (label, value, props = {}) => el('label', {}, label, el('input', { type: 'text', value: value ?? '', spellcheck: 'false', ...props }));
  const header = field('Header', c.header);
  const type = el('label', {}, 'Type', el('select', {}, columnTypes.map(t => el('option', { value: t, selected: t === c.type ? '' : null }, t))));
  const formats = field('Formats, separated by ;', c.formats.join('; '), { placeholder: 'dd/MM/yyyy; d/M/yyyy' });
  const pattern = field('Pattern', c.pattern);
  const lookup = field('Lookup', c.lookup);
  const required = el('label', {}, el('input', { type: 'checkbox', checked: c.required ? '' : null }), ' A value is required');
  const value = label => label.querySelector('input, select');
  const save = event => {
    event.preventDefault();
    saveColumn(s.file, c.name, {
      header: value(header).value, type: value(type).value, formats: value(formats).value.split(';'),
      pattern: value(pattern).value, lookup: value(lookup).value, required: value(required).checked,
    });
  };
  return el('tr', { class: 'edit' }, el('td', { colspan: '5' },
    el('form', { class: 'source-column', onsubmit: save, 'aria-label': `How ${id} is read` },
      header, type, formats, pattern, lookup, required, el('button', { type: 'submit' }, 'Save'))));
}

async function saveColumn(file, column, edit) {
  const result = await api(`/api/sources/${encodeURIComponent(file)}/columns/${encodeURIComponent(column)}`, 'PUT', edit);
  if (result.ok) {
    view = result.body;
    extractProfile.editing = null;
    notice = { kind: 'saved', text: `Changed how ${file}.${column} is read. Saved to the source profile and ran again:${changeSummary(view.changes?.sincePrevious)}` };
  } else {
    notice = { kind: 'warning', text: `Not saved: ${result.body.problems.map(p => p.message).join(' ')}` };
  }
  render();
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
