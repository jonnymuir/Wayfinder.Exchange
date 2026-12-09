import { execFileSync, spawn, type ChildProcess } from 'node:child_process';
import { cpSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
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
  await expect(page.getByText('Changed addresses.town. Saved to incumbents/oldclub/mapping.yaml and ran again.')).toBeVisible();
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
