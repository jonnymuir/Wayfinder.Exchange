import { test, expect, type Page } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import path from 'node:path';
import { beat, showSlate, clearSlate, startNarrationTimeline, getNarrationTimeline, humanClick, humanMoveTo, humanType } from 'wayfinder-demo-recording-kit';
import { showAgentCard, revealCalls, showHandback, phaseOf } from './support/agent-card';
import { outputDir, startAgentRunStack, stopAgentRunStack, type AgentRun } from './support/agent-run-stack';

/**
 * A narrated, single-take walkthrough of a real agent run: Claude moves a juggling licence office's licence holders using only
 * Exchange's MCP tools (run off camera, before recording), shown as what we asked, the calls it made and what
 * it handed back, read from its transcript; then a person reviews its work in the mapping workbench, against
 * the new system's real database, and approves it. Every beat narrates something just checked, against the
 * run or the page. Not a CI test: run with `npm run demo:record:agent`.
 */
let page: Page;
let run: AgentRun;
let workbenchUrl: string;
const videoFile = path.join(outputDir, 'exchange-agent-run-walkthrough.webm');

async function open(section: RegExp): Promise<void> {
  await humanClick(page, page.locator('nav').getByRole('button', { name: section }));
}

async function showMember(key: string): Promise<void> {
  await open(/^Member/);
  await humanType(page, page.getByRole('searchbox', { name: 'Business key' }), key);
  await humanClick(page, page.getByRole('button', { name: 'Find' }));
  await expect(page.getByRole('heading', { name: new RegExp(`^${key}`) })).toBeVisible();
}

/** Brings a row to the middle of the screen, marks it, and points at it, so the viewer sees what the caption is about. */
async function showRow(row: ReturnType<Page['locator']>): Promise<void> {
  await row.evaluate(element => {
    element.scrollIntoView({ block: 'center', behavior: 'smooth' });
    (element as HTMLElement).style.outline = '3px solid #ffdd00';
  });
  await page.waitForTimeout(700);
  const box = (await row.boundingBox())!;
  await humanMoveTo(page, box.x + Math.min(box.width - 20, 260), box.y + box.height / 2);
}

/** The new-system row of a member's page for one column: each value with the source values it was made from. */
const memberValue = (table: string, column: string) =>
  page.locator('.box', { has: page.locator('strong', { hasText: new RegExp(`^${table}$`) }) }).getByRole('row', { name: new RegExp(`^${column}\\b`) });

test.describe('A real agent run, narrated walkthrough', () => {
  test.describe.configure({ mode: 'serial' });

  test.beforeAll(async ({ browser }) => {
    test.setTimeout(20 * 60_000);
    ({ run, url: workbenchUrl } = await startAgentRunStack());
    expect(run.grade.held, 'only a run that held every check is recorded').toBe(run.grade.of);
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
    stopAgentRunStack();
  });

  test('Act 1: a licence office moving to a new service', async () => {
    await page.goto('about:blank');
    await showSlate(page, {
      eyebrow: 'WAYFINDER EXCHANGE',
      title: 'Can an agent move a service’s records, and can we trust it?',
      body: 'The Juggling Licence Office is moving its licence holders off its old case system, JuggleBase. It has sent four files: ' +
        '300 licence holders, their addresses, skill assessments and fees, as messy as real extracts are. The new licensing service has ' +
        'four tables of its own. We asked Claude to do the onboarding, using only Wayfinder Exchange’s tools. Then a person checks its work.',
    });
    await clearSlate(page);
  });

  test('Act 2: what we asked, and what it did', async () => {
    await showAgentCard(page, run);
    await expect(page.getByText('What we asked')).toBeVisible();
    await beat(page, 'setup', 'This is what we asked, with the office’s handover note: the totals, what the codes mean, and two corrections from the licensing team.');
    await beat(page, 'note', 'Claude could use Exchange’s tools and nothing else: no files, no shell, no database. The tools show it the data’s shapes, never the licence holders’ values.');

    await revealCalls(page, run);
    await expect(page.locator('ol.calls li')).toHaveCount(run.calls.length);
    const phases = [...new Set(run.calls.map(c => phaseOf(c).name))];
    expect(phases).toEqual(expect.arrayContaining(['Learn', 'Look', 'Write', 'Prove']));
    await beat(page, 'recap', `Every tool call, as it made them. It learned the tools and the new system’s tables, looked at the extract, wrote three files, and ran them until they passed.`);
    await beat(page, 'note', `${run.calls.length} tool calls in ${run.seconds} seconds, for $${run.costUsd.toFixed(2)} of model time.`);
  });

  test('Act 3: what it handed back', async () => {
    await showHandback(page, run);
    await expect(page.getByText('What the run proves')).toBeVisible();
    expect(run.record.passed).toBe(true);
    await beat(page, 'setup', 'Its report, in its own words. The run behind it passed: every control total from the handover note holds.');
    await beat(page, 'note', 'An agent saying so is not the same as it being so. So a person opens its work in the workbench.');
  });

  test('Act 4: a person reviews it in the workbench', async () => {
    await page.goto(workbenchUrl);
    await expect(page.getByRole('heading', { name: 'What is left' })).toBeVisible();
    await expect(page.locator('ol.left li')).toHaveCount(2);
    await expect(page.locator('ol.left li').first()).toContainText('ORPHAN_ROW 1 row will not load, belonging to no member.');
    await expect(page.locator('ol.left li').last()).toContainText('Approve this run');
    await beat(page, 'setup', 'The same files, in the mapping workbench, against the new service’s real database. Two things are left: one row that will not load, and a person’s approval.');

    await open(/^Extract/);
    await expect(page.locator('ul.joins li').first()).toBeVisible();
    await expect(page.locator('ul.joins li', { hasText: 'does not say so' })).toHaveCount(0);
    await beat(page, 'note', 'Every way the files join is one the agent declared. Here, on our own machine, the values are shown as they are.');

    await showMember('H00005');
    const licence = memberValue('licence_holder', 'licence_number');
    await expect(licence).toContainText('jg 31 55 65 a');
    await expect(licence).toContainText('JG315565A');
    await showRow(licence);
    await beat(page, 'note', 'One licence holder, everywhere. JuggleBase held this licence number in lower case with spaces; the new service gets it as the note asked.', { position: 'top' });

    await showMember('H00007');
    const postcode = memberValue('holder_address', 'postcode');
    await expect(postcode).toContainText('yo78df');
    await expect(postcode).toContainText('YO7 8DF');
    await showRow(postcode);
    await beat(page, 'note', 'And this postcode, which had no space at all.', { position: 'top' });

    await showMember('H00031');
    await expect(page.locator('table.member td.overridden')).toHaveCount(1);
    await expect(page.getByText(/overridden, .*decided by/)).toBeVisible();
    await expect(memberValue('licence_holder', 'date_of_birth')).toContainText('1971-02-13');
    await page.evaluate(() => window.scrollTo({ top: 0, behavior: 'smooth' }));
    await beat(page, 'note', 'JuggleBase holds 31 February. The agent overrode it with the licensing team’s correction, and the workbench shows who decided.');

    await open(/^Exceptions/);
    const held = page.locator('details.group', { hasText: 'ORPHAN_ROW' });
    await expect(held).toContainText('1 row');
    await expect(page.locator('details.group')).toHaveCount(1);
    await beat(page, 'note', 'One row will not load: the suspense-account fee the handover note said to leave behind. It belongs to no licence holder.');

    await open(/^Checks/);
    await expect(page.locator('.pill.bad')).toHaveCount(0);
    await expect(page.locator('.box.example')).toHaveCount(run.record.checks.examples.length);
    await beat(page, 'recap', 'Control totals, and the worked examples the agent wrote to pin its corrections: every one holds.');

    await humanClick(page, page.getByRole('button', { name: 'YAML', exact: true }));
    await humanClick(page, page.locator('nav').getByRole('button', { name: /^Onboarding/ }));
    const yaml = page.getByRole('textbox', { name: 'onboardings/juggling-licences/onboarding.yaml' });
    await expect(yaml).toContainText('overrides:');
    await expect(yaml).toContainText('H00031');
    await beat(page, 'note', 'Everything it decided is in three YAML files: its overrides with their reasons, its controls and examples. A pull request reviews them like code.');

    await humanClick(page, page.getByRole('button', { name: 'Canvas', exact: true }));
    await open(/^Approval/);
    await humanClick(page, page.getByRole('button', { name: 'Save this run as the approved run' }));
    await expect(page.getByText('This run reads exactly what approved-run.json approved.')).toBeVisible();
    await beat(page, 'recap', 'Approved. The run is saved with every input by hash: a load will load exactly this, or nothing.');
  });

  test('Act 5: checked independently, and what happens next', async () => {
    await showSlate(page, {
      eyebrow: 'CHECKED INDEPENDENTLY',
      title: `${run.grade.held} of ${run.grade.of} checks hold`,
      body: 'Afterwards, the agent’s onboarding was run and compared with what a correct one gives, written beforehand and never shown to it: ' +
        'how many rows each table loads, the row that must stay out, and the cleaned values of chosen licence holders.',
    });
    await showSlate(page, {
      eyebrow: 'NEXT',
      title: 'From approval to the new system',
      body: 'The files and the approved run go into a pull request. CI checks them without any data. Then a runner inside the new service’s network loads ' +
        'exactly the approved run, after a dry run whose after-load checks must hold. No AI runs at load time: the agent only wrote the files.',
    });
  });
});
