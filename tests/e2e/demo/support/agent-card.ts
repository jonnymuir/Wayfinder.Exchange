import type { Page } from '@playwright/test';
import type { AgentCall, AgentRun } from './agent-run-stack';

/**
 * A card standing in for the agent's terminal: what we asked Claude, each tool call it made as it made them,
 * and what it handed back. A terminal of streamed JSON is unreadable at the pace of a video; this shows the same
 * run, from its transcript, at a pace a viewer can follow. Every line comes from the run itself.
 */

/** The four things the agent did, in the order it did them: learn, look, write, prove. */
const phases: { name: string; colour: string; tools: string[] }[] = [
  { name: 'Learn', colour: '#1d70b8', tools: ['ListMcpResourcesTool', 'ReadMcpResourceTool', 'inspect_target_schema', 'describe_target_table'] },
  { name: 'Look', colour: '#4c2c92', tools: ['profile_extract', 'read_workspace_file'] },
  { name: 'Write', colour: '#b58800', tools: ['write_workspace_file', 'set_target_column', 'add_target_column', 'remove_target_column'] },
  { name: 'Prove', colour: '#00703c', tools: ['run_onboarding'] },
];

export const phaseOf = (call: AgentCall) => phases.find(p => p.tools.includes(call.tool)) ?? { name: 'Other', colour: '#505a5f', tools: [] };

/** What each tool is, in a few words a viewer reads at a glance. */
const meaning: Record<string, string> = {
  ListMcpResourcesTool: 'lists the guides the tools come with',
  ReadMcpResourceTool: 'reads a guide',
  inspect_target_schema: 'reads the new system’s tables',
  describe_target_table: 'asks what a table’s columns can use',
  profile_extract: 'profiles the extract (values masked)',
  read_workspace_file: 'reads a workspace file',
  write_workspace_file: 'writes a workspace file',
  set_target_column: 'changes one column',
  add_target_column: 'adds a column',
  remove_target_column: 'removes a column',
  run_onboarding: 'runs the onboarding, writing nothing',
};

const css = `
  * { box-sizing: border-box; }
  body { margin: 0; font: 20px/1.45 system-ui, -apple-system, "Segoe UI", sans-serif; color: #0b0c0c; background: #f3f2f1; }
  header { padding: 22px 48px 14px; border-bottom: 4px solid #1d70b8; background: #fff; display: flex; justify-content: space-between; align-items: baseline; }
  header h1 { margin: 0; font-size: 28px; }
  header .who { color: #505a5f; font-size: 18px; }
  main { display: grid; grid-template-columns: 520px 1fr; gap: 32px; padding: 26px 48px 170px; }
  .bubble { background: #fff; border: 1px solid #d8dde0; border-left: 6px solid #1d70b8; padding: 18px 22px; }
  .bubble h2, section h2 { margin: 0 0 10px; font-size: 16px; text-transform: uppercase; letter-spacing: .06em; color: #505a5f; }
  .bubble p { margin: 0 0 10px; }
  .bubble ul { margin: 6px 0 0; padding-left: 22px; font-size: 18px; }
  ol.calls { list-style: none; margin: 0; padding: 0; display: grid; gap: 6px; }
  ol.calls li { display: grid; grid-template-columns: 74px 250px 1fr; gap: 12px; align-items: baseline; background: #fff; padding: 5px 12px; border: 1px solid #d8dde0; animation: in .35s ease-out; }
  ol.calls .what { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  /* A long run: two columns of tool names, so every call stays on screen. */
  ol.calls.many { grid-template-columns: 1fr 1fr; column-gap: 10px; }
  ol.calls.many li { grid-template-columns: 70px 1fr; }
  ol.calls.many .what { display: none; }
  ol.calls .phase { font-size: 14px; font-weight: 700; color: #fff; padding: 1px 6px; text-align: center; }
  ol.calls code { font: 16px ui-monospace, SFMono-Regular, Menlo, monospace; }
  ol.calls .what { font-size: 16px; color: #505a5f; }
  .stats { display: flex; gap: 28px; margin: 0 0 12px; font-size: 18px; }
  .stats:empty { display: none; }
  .stats strong { font-size: 26px; display: block; }
  blockquote { margin: 0 0 14px; padding: 14px 20px; background: #fff; border-left: 6px solid #00703c; font-size: 19px; }
  ul.facts { margin: 0; padding-left: 22px; }
  ul.facts li { margin-bottom: 6px; }
  @keyframes in { from { opacity: 0; transform: translateY(6px); } to { opacity: 1; transform: none; } }
`;

const escape = (text: string) => text.replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]!);

/** The card with what we asked on the left and an empty list of calls on the right, ready to fill. */
export async function showAgentCard(page: Page, run: AgentRun): Promise<void> {
  await page.setContent(`<!doctype html><html><head><meta charset="utf-8"><style>${css}</style></head><body>
    <header><h1>Moving juggling licences with Claude</h1><span class="who">Claude Code, ${escape(run.model)}, with only the Exchange MCP server</span></header>
    <main>
      <div class="bubble" id="asked">
        <h2>What we asked</h2>
        <p>“Move the Juggling Licence Office’s licence holders from JuggleBase into the new licensing service, using only the Wayfinder Exchange tools.
        Write the source profile, the mapping and the onboarding. You’re done when it runs, its control totals hold, and every row that should load does.
        Then tell us what you decided and why.”</p>
        <p>With it, the office’s handover note: the counts and fee totals, what the codes mean, two corrected dates of birth, and how the new service wants values written.</p>
        <h2>What it could use</h2>
        <ul><li>Exchange’s MCP tools and their guides</li><li>No files, no shell, no database of its own</li><li>Values masked: shapes, never the licence holders’ data</li></ul>
      </div>
      <section id="did"><h2>What it did</h2><div class="stats" id="stats"></div><ol class="calls" id="calls"></ol></section>
    </main></body></html>`);
}

/** Adds the run's tool calls one by one, at a pace a viewer can follow, then how long it took and what it cost. */
export async function revealCalls(page: Page, run: AgentRun): Promise<void> {
  if (run.calls.length > 11) {
    // Down the first column, then the second, so the calls read in the order they were made.
    await page.locator('#calls').evaluate((list, rows) => {
      list.classList.add('many');
      (list as HTMLElement).style.gridAutoFlow = 'column';
      (list as HTMLElement).style.gridTemplateRows = `repeat(${rows}, auto)`;
    }, Math.ceil(run.calls.length / 2));
  }
  for (const call of run.calls) {
    const phase = phaseOf(call);
    await page.evaluate(({ tool, detail, phase, colour, what }) => {
      const li = document.createElement('li');
      li.innerHTML = `<span class="phase"></span><code></code><span class="what"></span>`;
      (li.children[0] as HTMLElement).textContent = phase;
      (li.children[0] as HTMLElement).style.background = colour;
      li.children[1].textContent = tool;
      li.children[2].textContent = detail ? `${what}: ${detail}` : what;
      document.getElementById('calls')!.append(li);
    }, { tool: call.tool, detail: call.detail.replace(/^exchange-docs:\/\//, ''), phase: phase.name, colour: phase.colour, what: meaning[call.tool] ?? '' });
    await page.waitForTimeout(650);
  }

  await page.evaluate(stats => {
    document.getElementById('stats')!.innerHTML = stats.map(([n, label]) => `<span><strong>${n}</strong>${label}</span>`).join('');
  }, [[`${run.calls.length}`, 'tool calls'], [`${run.seconds} s`, 'start to finish'], [`$${run.costUsd.toFixed(2)}`, 'model cost']]);
}

/** Swaps the list of calls for what the agent handed back: its own opening words, and what the run proves. */
export async function showHandback(page: Page, run: AgentRun): Promise<void> {
  const r = run.record;
  const facts = [
    `${r.targets.map(t => `${t.wouldLoad.toLocaleString('en-GB')} ${t.table}`).join(', ')} would load`,
    `${r.checks.controls.filter(c => c.reconciled).length} of ${r.checks.controls.length} control totals hold`,
    `${r.overridesApplied} overrides, each with its reason and who confirmed it`,
    `${r.checks.examples.length} worked examples it added unasked, ${r.checks.examples.every(e => e.passed) ? 'every one holding' : 'not all holding'}`,
    ...Object.entries(r.issuesByCode).map(([code, n]) => `${n} row held back: ${code}`),
  ];
  await page.evaluate(({ opening, facts }) => {
    const did = document.getElementById('did')!;
    did.innerHTML = '<h2>What it handed back</h2><blockquote></blockquote><h2>What the run proves</h2><ul class="facts"></ul>';
    did.querySelector('blockquote')!.textContent = `“${opening}”`;
    for (const fact of facts) {
      const li = document.createElement('li');
      li.textContent = fact;
      did.querySelector('ul')!.append(li);
    }
  }, { opening: run.opening.replace(/\*\*/g, ''), facts });
}
