import { type Page, expect, test } from '@playwright/test';
import path from 'node:path';

// Phase 2's "done when": a person uploads a file, reviews only the failing rows, corrects them, and
// the replay commits to the mock target.
const contributionsFile = path.resolve(__dirname, '../../../docs/examples/contributions/contributions.csv');

const card = (page: Page, rowKey: string) =>
  page.locator('.wayfinder-bulk-review__card').filter({ has: page.getByRole('heading', { name: rowKey, exact: true }) });

test('a person reviews only the failing rows, corrects them, and commits the clean file', async ({ page }) => {
  test.setTimeout(120_000);
  await page.goto('/data-team/contributions/new');
  await expect(page.getByRole('heading', { name: 'Submit a contributions file' })).toBeVisible();
  await page.getByLabel('Contributions file').setInputFiles(contributionsFile);
  await page.getByRole('button', { name: 'Check the file' }).click();

  await expect(page.getByRole('heading', { name: 'Review the contributions file' })).toBeVisible({ timeout: 20_000 });
  await expect(card(page, 'R6')).toBeVisible({ timeout: 10_000 });
  await expect(card(page, 'R6').getByText(/NI Number: Does not match the pattern/)).toBeVisible();
  await expect(card(page, 'R4')).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Commit the file' })).toHaveCount(0);

  await card(page, 'R6').getByLabel('NI number').fill('QQ123458C');
  await card(page, 'R7').getByLabel('Pay date').fill('28/02/2026');
  await card(page, 'R8').getByLabel('Pensionable pay').fill('2750.00');
  await card(page, 'R9').getByLabel('Basis').fill('F');
  for (const rowKey of ['R6', 'R7', 'R8', 'R9']) {
    await expect(card(page, rowKey).getByText('Changed, check the file again')).toBeVisible();
  }

  // Every correction has saved once the dataset's own status counts all four.
  const status = page.locator('.wayfinder-bulk-review__sync-status');
  await expect(status).toContainText('4 rows changed since the file was last checked');

  await page.getByRole('button', { name: 'Check the file again' }).click();
  // The new round has no changes outstanding, and the corrected rows no longer need attention.
  await expect(status).toContainText('Synced', { timeout: 30_000 });
  await expect(card(page, 'R6')).toHaveCount(0);
  await expect(card(page, 'R10')).toBeVisible();
  await page.getByRole('button', { name: 'Commit the file' }).click();

  // Once committed the request is finished, and the worklist returns to the queue.
  await expect(page.getByRole('heading', { name: 'Data team queue' })).toBeVisible({ timeout: 20_000 });
  await page.goto('/target');
  await expect(page.getByText('7 records')).toBeVisible();
  await expect(page.getByRole('row', { name: /M000003/ })).toContainText('nino set to QQ123458C by data.officer');
});
