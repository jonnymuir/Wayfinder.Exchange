import { test, expect, type Page } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import path from 'node:path';
import {
  beat, showSlate, clearSlate, startNarrationTimeline, getNarrationTimeline, humanClick, humanMoveTo, humanType,
} from 'wayfinder-demo-recording-kit';
import { mappingDiff, outputDir, startDemoStack, stopDemoStack } from './support/demo-stack';

/**
 * A narrated, single-take walkthrough of onboarding a club from its old system with Wayfinder Exchange:
 * an agent's first-draft mapping opened in the mapping workbench against the new system's real database,
 * three mistakes found and fixed, the checks proving it, and the one-line-per-change diff. Every beat
 * narrates something an assertion just checked. Not a CI test: run with `npm run demo:record`.
 */
let page: Page;
let workbenchUrl: string;
const videoFile = path.join(outputDir, 'exchange-onboarding-walkthrough.webm');

async function open(page: Page, section: RegExp): Promise<void> {
  await humanClick(page, page.locator('nav').getByRole('button', { name: section }));
}

/** Types on where the cursor is, at a person's pace, without clearing what is there. */
async function keepTyping(page: Page, text: string): Promise<void> {
  for (const char of text) {
    await page.keyboard.type(char);
    await page.waitForTimeout(110);
  }
}

async function setExpression(page: Page, label: string, expression: string): Promise<void> {
  const input = page.getByLabel(label);
  await humanType(page, input, expression);
  // Leaving Wayfinder's expression editor saves the change.
  await input.press('Tab');
}

test.describe('Onboarding with Wayfinder Exchange, narrated walkthrough', () => {
  test.describe.configure({ mode: 'serial' });

  test.beforeAll(async ({ browser }) => {
    workbenchUrl = await startDemoStack();
    const context = await browser.newContext({
      viewport: { width: 1440, height: 900 },
      bypassCSP: true,
      recordVideo: { dir: path.join(outputDir, 'raw-video'), size: { width: 1440, height: 900 } },
    });
    page = await context.newPage();
    startNarrationTimeline();
  });

  test.afterAll(async () => {
    const video = page.video();
    const context = page.context();
    await page.close();
    if (video) {
      await video.saveAs(videoFile);
      await video.delete();
      try {
        execFileSync('ffmpeg', ['-y', '-i', videoFile, '-c:v', 'libx264', '-preset', 'medium', '-crf', '20', '-pix_fmt', 'yuv420p', videoFile.replace(/\.webm$/, '.mp4')], { stdio: 'ignore' });
      } catch {
        console.log('ffmpeg is not on the PATH, so only the .webm was written.');
      }

      console.log(`\nWalkthrough: ${videoFile}`);
      for (const entry of getNarrationTimeline()) {
        console.log(`  ${(entry.atMs / 1000).toFixed(1).padStart(6)}s  [${entry.kind}] ${entry.text}`);
      }
    }

    await context.close();
    stopDemoStack();
  });

  test('Act 1: the club, the old system and the new one', async () => {
    await page.goto('about:blank');
    await showSlate(page, {
      eyebrow: 'WAYFINDER EXCHANGE',
      title: 'Moving a club’s data off its old system',
      body: 'A juggling club is leaving a membership system called OldClub. It has sent three files. The new system ' +
        'has four tables, and we know little else about it. An agent has drafted a mapping from one to the other. ' +
        'This is the workbench where people check it, fix it and prove it before anything is loaded.',
    });
    await page.goto(workbenchUrl);
    await expect(page.getByRole('heading', { name: 'From the extract to the new system' })).toBeVisible();
    await clearSlate(page);

    await beat(page, 'setup', 'On the left, OldClub’s three files. On the right, the new system’s four tables, and how many rows of each would load.');
    await expect(page.getByText('The mapping does not fit the new system yet')).toBeVisible();
    await expect(page.getByText(/people\.source_system must have a value/)).toBeVisible();
    await beat(page, 'note', 'The workbench has read the new system’s real database. It requires people.source_system, and the draft fills nothing there.');

    await open(page, /Extract/);
    await expect(page.getByRole('heading', { name: 'Extract' })).toBeVisible();
    await beat(page, 'setup', 'The source profile says how each OldClub file is read: types, exact date formats, and code lookups such as grades.');
  });

  test('Act 2: the people table, column by column', async () => {
    await open(page, /^people/);
    await expect(page.getByRole('heading', { name: 'people' })).toBeVisible();
    await beat(page, 'setup', 'Each column of the new system, what fills it, and three real rows: the source values it read, and what it produced.');
    await beat(page, 'note', 'club_id is a constant this onboarding supplies. Each person gets an id derived from the club and member number, the same on every run.');

    await beat(page, 'intent', 'Add the missing column: every person came from OldClub.');
    await humanType(page, page.getByLabel('Name of a new column in people'), 'source_system');
    await humanType(page, page.getByLabel('What fills a new column in people'), "'OldClub'");
    await humanClick(page, page.getByRole('button', { name: 'Add', exact: true }));
    await expect(page.getByText(/Added people\.source_system\. Saved to incumbents\/oldclub\/mapping\.yaml/)).toBeVisible();
    // The new row is at the bottom of the table, so the caption moves up out of its way.
    await beat(page, 'recap', 'Written to the mapping file as one new line, and the whole onboarding ran again.', { position: 'top' });
  });

  test('Act 3: a worked example catches a mistake', async () => {
    await open(page, /Checks/);
    await expect(page.locator('table.expected tr.off', { hasText: 'memberships.status' }).first()).toContainText('Activeactive');
    await beat(page, 'setup', 'The checks are the proof: control totals, monthly reconciliation, and worked examples written like tests.');
    await beat(page, 'note', 'Two examples say a membership’s status should be Active. The draft writes it in lower case.');

    await open(page, /memberships/);
    await setExpression(page, 'What fills memberships.status', "'Active'");
    await expect(page.getByText(/Changed memberships\.status/)).toBeVisible();
    await expect(page.locator('header').getByText('Passed', { exact: true })).toBeVisible();
    await beat(page, 'recap', 'Fixed, and the onboarding now passes: every override applied, every check holds.');
  });

  test('Act 4: writing a transform in Wayfinder’s expression editor', async () => {
    await open(page, /addresses/);
    await expect(page.getByText('ls6 2ab').first()).toBeVisible();
    await beat(page, 'note', 'Nothing fails here, but the samples show OldClub holds some postcodes in lower case.');

    const postcode = page.getByRole('textbox', { name: 'What fills addresses.postcode' });
    const suggestions = page.locator('.cm-tooltip-autocomplete');
    await humanType(page, postcode, 'upp');
    // Move the pointer off the box, so it does not sit over what is being typed.
    const label = (await page.locator('table.mapping th', { hasText: 'postcode' }).boundingBox())!;
    await humanMoveTo(page, label.x + 20, label.y + label.height + 60);
    await expect(suggestions.getByText('Text in upper case, the same on every machine.')).toBeVisible();
    await beat(page, 'note', 'Every box is Wayfinder’s own expression editor. As you type, it suggests the language’s functions, with what each one does.', { position: 'top' });

    await keepTyping(page, 'er(trim(post');
    await expect(suggestions.getByText('addresses.csv: Postcode (Text)')).toBeVisible();
    await beat(page, 'note', 'And the fields this table can use, with the file’s own header and type.', { position: 'top' });

    await page.keyboard.press('Escape');
    await expect(page.locator('.cm-lintRange-error')).toBeVisible();
    await expect(page.getByRole('status').filter({ hasText: 'Not valid yet' })).toBeVisible();
    await beat(page, 'note', 'Until the expression makes sense, the editor marks where it goes wrong, and nothing is saved.', { position: 'top' });

    await keepTyping(page, 'code))');
    await expect(page.getByText('LS6 2AB').first()).toBeVisible();
    await beat(page, 'recap', 'The sample rows show what it gives as it is typed, before anything is saved.', { position: 'top' });

    await postcode.press('Tab');
    await expect(page.getByText(/Changed addresses\.postcode/)).toBeVisible();
    await beat(page, 'recap', 'Leaving the box saves it to the mapping, and the whole onboarding runs again.', { position: 'top' });

    await open(page, /Checks/);
    await expect(page.getByText('memberships.status: expected')).toHaveCount(0);
    await open(page, /Exceptions/);
    await expect(page.getByText('Every row would load, with nothing to look at.')).toBeVisible();
    await beat(page, 'recap', 'Every check holds and every row would load.');
  });

  test('Act 5: what changed, and what happens next', async () => {
    const diff = mappingDiff();
    expect(diff.split('\n')).toHaveLength(5);
    await showSlate(page, {
      eyebrow: 'THE MAPPING, IN GIT',
      title: 'Three fixes, a few lines of YAML',
      body: diff,
      bodyStyle: { textAlign: 'left', whiteSpace: 'pre', fontFamily: 'ui-monospace, Menlo, monospace', fontSize: '22px' },
    });
    await showSlate(page, {
      eyebrow: 'NEXT',
      title: 'Then one command loads it',
      body: 'wayfinder-exchange run onboarding.yaml --target-env CLUB_DB --load\n\n' +
        'A dry run first: everything staged in the new system’s database, after-load checks run, then rolled back. ' +
        'The load commits only when everything holds, with every value traced to its file, cell and the person who decided it. ' +
        'Agents do the same work through MCP tools, on the same files.',
      bodyStyle: { whiteSpace: 'pre-line' },
    });
  });
});
