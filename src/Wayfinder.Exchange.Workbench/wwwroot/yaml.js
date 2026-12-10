// The YAML view: the files the onboarding reads, each in Wayfinder's YAML editor, saved as typed. The file on
// disk is the only copy: the canvas changes single lines of it, this view saves its whole text, and a save
// names the text it was edited from, so it never overwrites a change made since by an agent, git or an editor.
// Uses el, api, view, notice and render from app.js.
const yaml = { files: [], path: null, drafts: new Map(), editor: null };

async function loadFiles() {
  const result = await api('/api/files');
  yaml.files = result.ok ? result.body : [];
  if (!yaml.files.some(f => f.path === yaml.path)) yaml.path = (yaml.files.find(f => f.role === 'mapping') ?? yaml.files[0])?.path ?? null;
}

const openFile = () => yaml.files.find(f => f.path === yaml.path);
const unsaved = () => [...yaml.drafts.keys()];
const roleName = role => ({ workspace: 'Workspace', onboarding: 'Onboarding', mapping: 'Mapping', source: 'Source profile' })[role] ?? role;

function yamlNav() {
  return el('ul', {},
    el('li', { class: 'heading' }, 'Files'),
    yaml.files.map(f => el('li', {}, el('button', { type: 'button', class: f.path === yaml.path ? 'current' : '', onclick: () => chooseFile(f.path) },
      el('span', {}, roleName(f.role)),
      el('span', { class: 'count' }, yaml.drafts.has(f.path) ? 'unsaved' : problemCount(f.problems.length))))));
}

const problemCount = n => (n === 0 ? '' : n === 1 ? '1 problem' : `${n} problems`);

function chooseFile(path) {
  yaml.path = path;
  notice = null;
  render();
}

// Builds the page for the open file once; later renders only refresh its status, so the editor keeps its cursor.
function yamlPage() {
  const file = openFile();
  if (!file) return el('p', {}, 'The onboarding has no files to show.');
  const existing = document.getElementById('yaml-page');
  return existing?.dataset.path === file.path ? reuseYamlPage(existing, file) : newYamlPage(file);
}

function reuseYamlPage(page, file) {
  // Nothing typed here: show the file as it is on disk now, which an agent, git or a save may have changed.
  if (!yaml.drafts.has(file.path)) {
    if (yaml.editor.value !== file.text) yaml.editor.value = file.text;
    yaml.editor.diagnostics = file.problems;
  }
  refreshYamlPage(page, file);
  return page;
}

const isSaveKey = event => (event.metaKey || event.ctrlKey) && event.key === 's';

function newYamlPage(file) {
  const editor = el('wayfinder-definition-editor', { 'label-text': file.path, class: 'yaml' });
  editor.value = yaml.drafts.get(file.path) ?? file.text;
  editor.diagnostics = file.problems;
  editor.addEventListener('definition-input', event => edited(file, event.detail.value));
  editor.addEventListener('keydown', event => {
    if (!isSaveKey(event)) return;
    event.preventDefault();
    saveFile();
  });
  yaml.editor = editor;
  const page = el('section', { id: 'yaml-page', 'data-path': file.path },
    el('h2', {}, file.path),
    el('div', { class: 'yaml-status' }),
    el('div', { class: 'yaml-actions' },
      el('button', { type: 'button', class: 'save', onclick: saveFile }, 'Save'),
      el('button', { type: 'button', class: 'revert', onclick: revertFile }, 'Revert')),
    editor);
  refreshYamlPage(page, file);
  return page;
}

function edited(file, text) {
  if (text === file.text) yaml.drafts.delete(file.path);
  else yaml.drafts.set(file.path, text);
  refreshYamlPage(document.getElementById('yaml-page'), openFile());
  renderNav();
}

function refreshYamlPage(page, file) {
  const dirty = yaml.drafts.has(file.path);
  page.querySelector('.save').disabled = !dirty;
  page.querySelector('.revert').disabled = !dirty;
  page.querySelector('.yaml-status').replaceChildren(...[
    notice ? el('p', { class: notice.kind }, notice.text) : null,
    el('p', { class: 'quiet' }, dirty ? 'Changed here, not saved. Save (Ctrl+S or Cmd+S) writes the file and runs again.'
      : `As it is on disk. ${view.onboarding.passed ? 'The onboarding passes.' : 'The onboarding does not pass yet.'}`),
    file.problems.length ? el('ul', { class: 'problems' }, file.problems.map(p => el('li', {}, `Line ${p.line}: ${p.message}`))) : null,
  ].filter(node => node !== null));
}

async function saveFile() {
  const file = openFile();
  if (!file || !yaml.drafts.has(file.path)) return;
  const result = await api('/api/files', 'PUT', { path: file.path, text: yaml.drafts.get(file.path), baseHash: file.hash });
  yaml.files = result.body.files ?? yaml.files;
  const problem = result.body.problems?.[0];
  if (result.ok) saved(file, result.body.view);
  else if (problem?.code === 'FILE_CHANGED') changedSinceOpened(file, problem);
  else refused(result.body.problems ?? []);
  render();
}

function saved(file, ranView) {
  view = ranView;
  yaml.drafts.delete(file.path);
  notice = { kind: 'saved', text: `Saved ${file.path} and ran again.` };
}

// Someone else changed the file: drop what was typed here and show theirs, rather than overwrite it.
function changedSinceOpened(file, problem) {
  yaml.drafts.delete(file.path);
  notice = { kind: 'warning', text: problem.message };
  document.getElementById('yaml-page')?.remove();
}

function refused(problems) {
  notice = { kind: 'warning', text: `Not saved: ${problems.map(p => p.message).join(' ')}` };
  const line = Number(/^line (\d+)$/.exec(problems[0]?.path ?? '')?.[1]);
  if (line && yaml.editor) yaml.editor.diagnostics = [{ line, severity: 'error', message: problems[0].message }];
}

function revertFile() {
  yaml.drafts.delete(yaml.path);
  notice = null;
  document.getElementById('yaml-page')?.remove();
  render();
}

// Goes from the canvas to the YAML view: opens the file with this role at this line, cursor there and in view.
async function showInYaml(role, line, text) {
  await switchMode('yaml');
  if (mode !== 'yaml') return;
  yaml.path = yaml.files.find(f => f.role === role)?.path ?? yaml.path;
  notice = text ? { kind: 'saved', text } : null;
  document.getElementById('yaml-page')?.remove();
  render();
  if (line) yaml.editor?.revealLine(line);
}
