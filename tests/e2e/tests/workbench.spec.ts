import { execFileSync, spawn, type ChildProcess } from 'node:child_process';
import { cpSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { expect, test } from '@playwright/test';

// The mapping workbench as a person uses it: the real command line, a copy of the juggling club workspace,
// and Wayfinder's own expression editor in every "filled by" box.
const repo = path.resolve(process.cwd(), '../..');
let workspace = '';
let workbench: ChildProcess | undefined;
let address = '';

const mappingFile = () => path.join(workspace, 'incumbents', 'oldclub', 'mapping.yaml');

test.beforeAll(async () => {
  execFileSync('dotnet', ['build', path.join(repo, 'src', 'Wayfinder.Exchange.Cli'), '-c', 'Release'], { stdio: 'ignore' });
  workspace = mkdtempSync(path.join(tmpdir(), 'exchange-workbench-'));
  cpSync(path.join(repo, 'docs', 'examples', 'juggling-club'), workspace, { recursive: true });
  workbench = spawn('dotnet', ['run', '--project', path.join(repo, 'src', 'Wayfinder.Exchange.Cli'), '-c', 'Release', '--no-build', '--',
    'workbench', path.join(workspace, 'onboardings', 'juggling-club', 'onboarding.yaml'), '--port', '5196']);
  address = await new Promise<string>((resolve, reject) => {
    let output = '';
    workbench!.stdout!.on('data', chunk => {
      output += String(chunk);
      const url = /is at (http\S+)/.exec(output)?.[1];
      if (url) resolve(url);
    });
    workbench!.on('exit', code => reject(new Error(`The workbench stopped (${code}): ${output}`)));
  });
});

test.afterAll(() => {
  workbench?.kill();
  rmSync(workspace, { recursive: true, force: true });
});

test.beforeEach(async ({ page }) => {
  await page.goto(address);
  await page.locator('nav').getByRole('button', { name: /^addresses/ }).click();
});

const editor = (page: import('@playwright/test').Page, name: string) => page.getByRole('textbox', { name });

test('a filled-by box completes the source fields and the language functions, with what each does', async ({ page }) => {
  const postcode = editor(page, 'What fills addresses.postcode');
  await postcode.click();
  await page.keyboard.press('End');
  await page.keyboard.type(' or isBl');
  const tooltip = page.locator('.cm-tooltip-autocomplete');
  await expect(tooltip.getByText('True for nothing, or text of only spaces.')).toBeVisible();

  await page.keyboard.press('Escape');
  await page.keyboard.type(' members.sur');
  await expect(tooltip.getByText('members.csv: Surname (Text)')).toBeVisible();
});

test('the editor\'s hint shows only on the box being edited, not under every row', async ({ page }) => {
  const hints = page.getByText('Start typing, or press Ctrl+Space, for fields, functions, and keywords.');
  await expect(editor(page, 'What fills addresses.town')).toBeVisible();
  await expect(hints.filter({ visible: true })).toHaveCount(0);
  await editor(page, 'What fills addresses.town').click();
  await expect(hints.filter({ visible: true })).toHaveCount(1);
});

test('an expression that stops making sense is marked where it goes wrong, and is not saved', async ({ page }) => {
  const before = readFileSync(mappingFile(), 'utf8');
  const town = editor(page, 'What fills addresses.town');
  await town.click();
  await page.keyboard.press('End');
  await page.keyboard.type('(');

  await expect(page.locator('.cm-lintRange-error')).toBeVisible();
  await expect(page.getByRole('status').filter({ hasText: 'Not valid yet' })).toBeVisible();
  await page.getByRole('heading', { name: 'addresses' }).click();
  await expect(page.getByText('Not saved')).toBeVisible();
  expect(readFileSync(mappingFile(), 'utf8')).toBe(before);
});

test('the sample rows show what an expression gives as it is typed, and leaving the box saves it', async ({ page }) => {
  const town = editor(page, 'What fills addresses.town');
  const firstTown = page.locator('table.mapping tr', { has: town }).locator('td .value').first();
  const was = await firstTown.textContent();
  await town.click();
  await page.keyboard.press('ControlOrMeta+a');
  await page.keyboard.type('upper(town)');

  await expect(firstTown).toHaveText(was!.toUpperCase());
  expect(readFileSync(mappingFile(), 'utf8')).toContain('      town:      town\n');

  await page.getByRole('heading', { name: 'addresses' }).click();
  await expect(page.getByText(/^Changed addresses\.town\. Saved to incumbents\/oldclub\/mapping\.yaml and ran again: \d+ rows changed\.$/)).toBeVisible();
  expect(readFileSync(mappingFile(), 'utf8')).toContain('      town:      upper(town)\n');
});

test('a reviewer sees every input by hash, and saving the run makes it the approved run a load expects', async ({ page }) => {
  const approved = path.join(workspace, 'onboardings', 'juggling-club', 'approved-run.json');
  await page.locator('nav').getByRole('button', { name: /^Approval/ }).click();
  await expect(page.getByRole('heading', { name: 'Approval' })).toBeVisible();
  await expect(page.getByText('No run is approved yet')).toBeVisible();
  await expect(page.locator('table.inputs').getByRole('rowheader', { name: 'extract payments' })).toBeVisible();

  await page.getByRole('button', { name: 'Save this run as the approved run' }).click();

  await expect(page.getByText('Saved approved-run.json beside the onboarding.')).toBeVisible();
  await expect(page.getByText('This run reads exactly what approved-run.json approved.')).toBeVisible();
  await expect(page.getByRole('button', { name: /approved run/ })).toHaveCount(0);
  expect(JSON.parse(readFileSync(approved, 'utf8')).passed).toBe(true);
});

test('the YAML view shows each file as it is, saves it as typed, and refuses text that is not YAML', async ({ page }) => {
  await page.getByRole('button', { name: 'YAML', exact: true }).click();
  await page.locator('nav').getByRole('button', { name: /^Mapping/ }).click();
  const editor = page.getByRole('textbox', { name: 'incumbents/oldclub/mapping.yaml' });
  await expect(editor).toContainText('first_name:');

  await editor.click();
  await page.keyboard.press('ControlOrMeta+End');
  await page.keyboard.type('# reviewed with the club\n');
  await expect(page.locator('nav').getByRole('button', { name: /^Mapping\s*unsaved/ })).toBeVisible();
  await page.keyboard.press('ControlOrMeta+s');
  await expect(page.getByText('Saved incumbents/oldclub/mapping.yaml and ran again.')).toBeVisible();
  expect(readFileSync(mappingFile(), 'utf8')).toMatch(/# reviewed with the club\n$/);

  const before = readFileSync(mappingFile(), 'utf8');
  await editor.click();
  await page.keyboard.press('ControlOrMeta+End');
  await page.keyboard.type('targets: [\n');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText(/^Not saved: The mapping, line/)).toBeVisible();
  expect(readFileSync(mappingFile(), 'utf8')).toBe(before);

  page.once('dialog', dialog => dialog.accept());
  await page.getByRole('button', { name: 'Canvas', exact: true }).click();
  await expect(page.locator('nav').getByRole('button', { name: /^people/ })).toBeVisible();
});

test('a problem with a file is marked on its line in the YAML view', async ({ page }) => {
  const mapping = readFileSync(mappingFile(), 'utf8');
  writeFileSync(mappingFile(), mapping.replace('    key: member_number\n', '    key: membership_number\n'));
  const blocked: string[] = [];
  page.on('console', message => { if (message.text().includes('Content Security Policy')) blocked.push(message.text()); });
  try {
    await page.getByRole('button', { name: 'YAML', exact: true }).click();
    await expect(page.locator('nav').getByRole('button', { name: /^Mapping\s*1 problem$/ })).toBeVisible();
    await expect(page.getByText("Line 8: TARGET_KEY_UNKNOWN: 'membership_number' is not one of people's columns.")).toBeVisible();
    const mark = page.locator('wayfinder-definition-editor .cm-lint-marker-error');
    await expect(mark).toHaveCount(1);
    await mark.hover();
    await expect(page.locator('wayfinder-definition-editor .cm-tooltip-lint')).toContainText('TARGET_KEY_UNKNOWN');
    expect(blocked, 'the mark draws its icon, which the page must allow').toEqual([]);
  } finally {
    writeFileSync(mappingFile(), mapping);
  }
});


test('exceptions are grouped by code, and an override decided there is written into the onboarding', async ({ page }) => {
  const onboardingFile = path.join(workspace, 'onboardings', 'juggling-club', 'onboarding.yaml');
  const onboarding = readFileSync(onboardingFile, 'utf8');
  writeFileSync(onboardingFile, onboarding.slice(0, onboarding.indexOf('overrides:')) + onboarding.slice(onboarding.indexOf('controls:')));
  try {
    await page.getByRole('button', { name: 'Run again' }).click();
    await page.locator('nav').getByRole('button', { name: /^Exceptions/ }).click();
    const group = page.locator('details.group', { hasText: 'UNMAPPED_CODE' });
    const row = group.getByRole('row', { name: /JC0007/ });
    await row.getByRole('button', { name: 'Override' }).click();

    await page.getByRole('textbox', { name: 'New value of grade' }).fill('I');
    await page.getByRole('textbox', { name: 'Why' }).fill('The coaching lead assessed Gita as Intermediate.');
    await page.getByRole('textbox', { name: 'Decided by' }).fill('data.officer');
    await page.getByRole('button', { name: 'Add the override' }).click();

    await expect(page.getByText(/^Overrode members JC0007 grade\. Saved to the onboarding and ran again: \d+ rows changed, \d+ checks moved\.$/)).toBeVisible();
    await expect(page.locator('details.group', { hasText: 'UNMAPPED_CODE' }).getByRole('row', { name: /JC0007/ })).toHaveCount(0);
    expect(readFileSync(onboardingFile, 'utf8')).toContain('    key: JC0007\n    column: grade\n    value: I\n');

    await page.locator('table.exceptions').getByRole('row', { name: /payments!R13/ }).first().getByRole('button', { name: 'Fix the rule' }).click();
    await expect(page.getByRole('button', { name: 'YAML', exact: true })).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByRole('heading', { name: 'incumbents/oldclub/source.yaml' })).toBeVisible();
    await expect(page.getByText(/^The rule is at line \d+: files\.payments\.columns\.amount\.$/)).toBeVisible();
    await expect(page.locator('wayfinder-definition-editor .cm-activeLine')).toContainText('amount:');
  } finally {
    writeFileSync(onboardingFile, onboarding);
  }
});

test('a member opens from an exception, shows their rows everywhere, and one who loads becomes a worked example', async ({ page }) => {
  const onboardingFile = path.join(workspace, 'onboardings', 'juggling-club', 'onboarding.yaml');
  const onboarding = readFileSync(onboardingFile, 'utf8');
  await page.locator('nav').getByRole('button', { name: /^Member/ }).click();
  await page.getByRole('searchbox', { name: 'Business key' }).fill('JC0004');
  await page.getByRole('button', { name: 'Find' }).click();
  await expect(page.locator('table.member td.overridden')).toHaveText(['1987-02-14']);

  writeFileSync(onboardingFile, onboarding.slice(0, onboarding.indexOf('overrides:')) + onboarding.slice(onboarding.indexOf('controls:')));
  try {
    await page.getByRole('button', { name: 'Run again' }).click();
    await page.locator('nav').getByRole('button', { name: /^Exceptions/ }).click();
    await page.locator('details.group', { hasText: 'AGGREGATE_HELD' }).getByRole('button', { name: 'JC0002' }).click();

    await expect(page.getByRole('heading', { name: /^JC0002/ })).toContainText('Held');
    await expect(page.getByText(/payments!R13: INVALID_DECIMAL/)).toBeVisible();
    await expect(page.getByText('The member does not load yet')).toBeVisible();

    await page.getByRole('searchbox', { name: 'Business key' }).fill('JC0003');
    await page.getByRole('button', { name: 'Find' }).click();
    await expect(page.locator('table.member').first()).toContainText('Cleo');
    await page.getByRole('textbox', { name: 'Name of the worked example' }).fill('Cleo loads as she is');
    await page.getByRole('button', { name: 'Make this a worked example' }).click();

    await expect(page.getByText('Added the worked example "Cleo loads as she is" to the onboarding, and ran again.')).toBeVisible();
    expect(readFileSync(onboardingFile, 'utf8')).toContain('  - name: Cleo loads as she is\n    source:\n      members: JC0003\n');
  } finally {
    writeFileSync(onboardingFile, onboarding);
  }
});

test('the overview lists what is left before a load, each item going to where it is fixed', async ({ page }) => {
  const onboardingFile = path.join(workspace, 'onboardings', 'juggling-club', 'onboarding.yaml');
  const onboarding = readFileSync(onboardingFile, 'utf8');
  writeFileSync(onboardingFile, onboarding.slice(0, onboarding.indexOf('overrides:')) + onboarding.slice(onboarding.indexOf('controls:')));
  try {
    await page.getByRole('button', { name: 'Run again' }).click();
    await page.locator('nav').getByRole('button', { name: /^Overview/ }).click();
    const left = page.locator('ol.left');
    await expect(left.getByRole('button', { name: /^UNMAPPED_CODE 1 row stops members loading\.$/ })).toBeVisible();
    await expect(left.getByRole('button', { name: /^Worked example .* does not hold\.$/ }).first()).toBeVisible();
    await expect(left.getByRole('button', { name: /approv/i }), 'only a run that passes can be approved').toHaveCount(0);

    await left.getByRole('button', { name: /^UNMAPPED_CODE/ }).click();
    await expect(page.getByRole('heading', { name: 'Exceptions' })).toBeVisible();
  } finally {
    writeFileSync(onboardingFile, onboarding);
  }
});

test('after a change, Changes lists every row it moved, from what to what', async ({ page }) => {
  const mapping = readFileSync(mappingFile(), 'utf8');
  try {
    await page.locator('nav').getByRole('button', { name: /^people/ }).click();
    const lastName = editor(page, 'What fills people.last_name');
    await lastName.click();
    await page.keyboard.press('ControlOrMeta+a');
    await page.keyboard.type('upper(trim(surname))');
    await page.getByRole('heading', { name: 'people' }).click();
    await expect(page.getByText(/and ran again: \d+ rows changed/)).toBeVisible();

    await page.locator('nav').getByRole('button', { name: /^Changes\s*moved/ }).click();
    await expect(page.locator('table.changes').first().getByRole('rowheader', { name: 'mapping' })).toBeVisible();
    await expect(page.locator('table.changes.rows').getByRole('row', { name: /JC0001/ })).toContainText('last_name: Fenwick → FENWICK');
  } finally {
    writeFileSync(mappingFile(), mapping);
  }
});

test('each worked example shows every value it expects beside what the run gave, and marks what differs', async ({ page }) => {
  const mapping = readFileSync(mappingFile(), 'utf8');
  try {
    await page.locator('nav').getByRole('button', { name: /^people/ }).click();
    await editor(page, 'What fills people.last_name').click();
    await page.keyboard.press('ControlOrMeta+a');
    await page.keyboard.type('upper(trim(surname))');
    await page.getByRole('heading', { name: 'people' }).click();
    await expect(page.getByText(/Changed people\.last_name/)).toBeVisible();

    await page.locator('nav').getByRole('button', { name: /^Checks/ }).click();
    const dev = page.locator('.box.example', { hasText: "Dev's corrected date of birth" });
    await expect(dev.locator('tr.off')).toHaveCount(1);
    await expect(dev.locator('tr.off')).toContainText('people.last_nameRamanRAMAN');
    await expect(dev.getByRole('row', { name: /people\.date_of_birth/ })).toContainText('1987-02-141987-02-14');

    await dev.getByRole('button', { name: 'JC0004' }).click();
    await expect(page.getByRole('heading', { name: /^JC0004/ })).toBeVisible();
  } finally {
    writeFileSync(mappingFile(), mapping);
  }
});

test('removing a column asks first, and leaves the mapping alone when the answer is no', async ({ page }) => {
  const before = readFileSync(mappingFile(), 'utf8');
  let asked = '';
  page.once('dialog', dialog => {
    asked = dialog.message();
    void dialog.dismiss();
  });
  await page.getByRole('button', { name: 'Remove addresses.town' }).click();
  expect(asked).toBe('Remove addresses.town from the mapping?');
  await expect(page.getByRole('button', { name: 'Remove addresses.town' })).toBeVisible();
  expect(readFileSync(mappingFile(), 'utf8')).toBe(before);
});

test('a change made on disk shows without Run again', async ({ page }) => {
  const mapping = readFileSync(mappingFile(), 'utf8');
  try {
    await expect(page.getByRole('heading', { name: 'addresses' })).toBeVisible();
    writeFileSync(mappingFile(), mapping.replace('      line1:     line1\n', '      line1:     upper(line1)\n'));

    await expect(page.getByText('The files changed on disk, so this shows them as they are now.')).toBeVisible();
    await expect(editor(page, 'What fills addresses.line1')).toContainText('upper(line1)');
  } finally {
    writeFileSync(mappingFile(), mapping);
  }
});

test('nothing is redrawn while a person is typing, and the change on disk shows once they stop', async ({ page }) => {
  const mapping = readFileSync(mappingFile(), 'utf8');
  try {
    const postcode = editor(page, 'What fills addresses.postcode');
    await postcode.click();
    await page.keyboard.press('End');
    await page.keyboard.type(' ');
    writeFileSync(mappingFile(), mapping.replace('      line1:     line1\n', '      line1:     upper(line1)\n'));

    await page.waitForTimeout(4500);
    await expect(page.getByText('The files changed on disk')).toHaveCount(0);
    await expect(postcode).toBeFocused();

    await page.keyboard.press('Backspace');
    await page.getByRole('heading', { name: 'addresses' }).click();
    await expect(page.getByText('The files changed on disk, so this shows them as they are now.')).toBeVisible();
  } finally {
    writeFileSync(mappingFile(), mapping);
  }
});

test('the extract view shows each file as the extract holds it, values as they are, and how the files join', async ({ page }) => {
  await page.locator('nav').getByRole('button', { name: /^Extract/ }).click();

  const join = page.locator('ul.joins li', { hasText: 'addresses.Member No → members.Member No' });
  await expect(join).toContainText('10 of 10 values found. The source profile says so.');
  const members = page.locator('.box', { hasText: 'members · 10 rows' });
  await expect(members.locator('table.profile').getByRole('row', { name: /^Surname/ })).toContainText('Fenwick');
});

test('how a source column is read can be changed from the extract view, and is written to its line', async ({ page }) => {
  const sourceFile = path.join(workspace, 'incumbents', 'oldclub', 'source.yaml');
  const source = readFileSync(sourceFile, 'utf8');
  try {
    await page.locator('nav').getByRole('button', { name: /^Extract/ }).click();
    await page.getByRole('button', { name: 'Edit members.email' }).click();
    const form = page.getByRole('form', { name: 'How members.email is read' });
    await form.getByRole('checkbox', { name: 'A value is required' }).check();
    await form.getByRole('textbox', { name: 'Pattern' }).fill('^[^@]+@[^@]+$');
    await form.getByRole('button', { name: 'Save' }).click();

    await expect(page.getByText(/^Changed how members\.email is read\. Saved to the source profile and ran again:/)).toBeVisible();
    expect(readFileSync(sourceFile, 'utf8')).toBe(source.replace('email:       { header: Email, required: false }', 'email:       { header: Email, pattern: "^[^@]+@[^@]+$" }'));
    await expect(page.locator('table.reads').getByRole('row', { name: /^email/ })).toContainText('matching ^[^@]+@[^@]+$');

    await page.getByRole('button', { name: 'Edit members.grade' }).click();
    await page.getByRole('form', { name: 'How members.grade is read' }).getByRole('textbox', { name: 'Lookup' }).fill('nosuch');
    await page.getByRole('form', { name: 'How members.grade is read' }).getByRole('button', { name: 'Save' }).click();
    await expect(page.getByText(/^Not saved:.*nosuch/)).toBeVisible();
  } finally {
    writeFileSync(sourceFile, source);
  }
});

test('a column or a table on the canvas opens at its line in the YAML view', async ({ page }) => {
  await page.locator('nav').getByRole('button', { name: /^people/ }).click();
  await page.getByRole('button', { name: 'Show people.last_name in the mapping in the YAML' }).click();

  await expect(page.getByRole('button', { name: 'YAML', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByRole('heading', { name: 'incumbents/oldclub/mapping.yaml' })).toBeVisible();
  await expect(page.locator('wayfinder-definition-editor .cm-activeLine')).toHaveText(/^\s*last_name:\s+trim\(surname\)$/);
  await expect(page.getByRole('textbox', { name: 'incumbents/oldclub/mapping.yaml' })).toBeFocused();

  await page.getByRole('button', { name: 'Canvas', exact: true }).click();
  await page.locator('nav').getByRole('button', { name: /^Extract/ }).click();
  await page.getByRole('button', { name: 'Show payments.amount in the source profile in the YAML' }).click();
  await expect(page.getByRole('heading', { name: 'incumbents/oldclub/source.yaml' })).toBeVisible();
  await expect(page.locator('wayfinder-definition-editor .cm-activeLine')).toContainText('amount:    { header: Amount, type: Decimal }');
});

test('a row that belongs to no member is left as one that will not load, not one holding a member back', async ({ page }) => {
  const payments = path.join(workspace, 'onboardings', 'juggling-club', 'extract', 'payments.csv');
  const extract = readFileSync(payments, 'utf8');
  writeFileSync(payments, `${extract.trimEnd()}\nR9999,JC9999,2026-02-01,10.00,C\n`);
  try {
    await page.getByRole('button', { name: 'Run again' }).click();
    await page.locator('nav').getByRole('button', { name: /^Overview/ }).click();

    await expect(page.locator('ol.left').getByRole('button', { name: /^ORPHAN_ROW 1 row will not load, belonging to no member\.$/ })).toBeVisible();
  } finally {
    writeFileSync(payments, extract);
  }
});
