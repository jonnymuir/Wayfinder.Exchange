// Shows a change made on disk, by an editor, an agent or git, without Run again: every view carries the fingerprint
// of the files it shows, every few seconds the page asks for the workbench's, and when they differ, shows the files
// again. It waits while a person is typing, so nothing they are in the middle of is redrawn; text typed in the YAML
// view and not saved is kept, and saving it then is refused rather than overwrite the change. Uses token, mode,
// notice, refresh and render from app.js, and loadFiles from yaml.js.
const watch = { seen: null, every: 2000 };

// A person typing in a box, an expression or a file: redrawing now would lose their place.
function typing() {
  const active = document.activeElement;
  return Boolean(active && document.getElementById('main').contains(active)
    && active.matches('input, textarea, wayfinder-calculation-expression-editor, wayfinder-definition-editor'));
}

// The workbench's fingerprint of the files now, or null when it cannot be asked.
async function fingerprintNow() {
  const response = await fetch('/api/fingerprint', { headers: { 'X-Workbench-Token': token } }).catch(() => null);
  return response?.ok ? (await response.json()).fingerprint : null;
}

// Shown out of date: a view has been shown, the files moved since, and nobody is typing.
const outOfDate = now => now !== null && watch.seen !== null && now !== watch.seen && !typing();

async function checkFiles() {
  if (document.hidden) return;
  if (!outOfDate(await fingerprintNow())) return;
  if (mode === 'yaml') await loadFiles();
  await refresh();
  notice = { kind: 'saved', text: 'The files changed on disk, so this shows them as they are now.' };
  render();
}

// Every view that comes back, after a change made here or not, says which files it shows.
function seenIn(body) {
  const fingerprint = body?.fingerprint ?? body?.view?.fingerprint;
  if (fingerprint) watch.seen = fingerprint;
}

setInterval(checkFiles, watch.every);
