# Recording the walkthrough

`onboarding-workbench-demo.spec.ts` records a narrated, single-take walkthrough of onboarding a club
with Wayfinder Exchange: an agent's first-draft mapping opened in the
[mapping workbench](../../../docs/workbench.md) against the new system's real database, three mistakes
fixed on camera, the checks proving it, and the real diff of the mapping. It follows the
narrated-single-take-demo-recording method (one shared Playwright page, so one continuous video with no
stitching) and uses the shared [wayfinder-demo-recording-kit](https://github.com/jonnymuir/wayfinder-demo-recording-kit)
for captions, slates and a visible cursor.

`agent-run-demo.spec.ts` records the [agent run](../../../docs/agent-run.md): Claude moving a juggling
licence office's licence holders using only Exchange's MCP tools, then a person reviewing its work in the workbench and
approving it. The agent runs off camera first (`scripts/agent-run/run.sh`, model pinned, graded). Rather than
film its terminal, which streams JSON too fast to read, the walkthrough shows a card built from the run's
transcript: what we asked, each tool call in order (learn, look, write, prove), the time and cost, and the
agent's own opening words beside what its run proves. Then the workbench, opened on the files the agent wrote,
against the new system's real database. Its checks use only names the new system fixes (tables, columns,
member references), so any good run records. A take stops before recording if the run does not hold every
grading check.

These are recording tools, not tests: no CI job runs them.

```bash
cd tests/e2e
npm ci && npx playwright install chromium
npm run demo:record          # both walkthroughs
npm run demo:record:club     # the club's draft mapping fixed in the workbench
npm run demo:record:agent    # a real agent run, then its review
```

To rehearse the agent walkthrough without running (and paying for) the agent again, point it at an earlier
run's folder, which it copies so the rehearsal's approval never reaches the next take:

```bash
AGENT_RUN_DIR=/path/to/earlier/run npm run demo:record:agent
```

The agent walkthrough also needs the Claude Code CLI, signed in.

Both need Docker (each starts a throwaway SQL Server with a password generated for the run, and removes it
afterwards) and the .NET SDK. Everything they write goes to `demo-output/`, which git ignores: the club's
draft workspace and the agent's run, `exchange-onboarding-walkthrough.webm` and
`exchange-agent-run-walkthrough.webm`, and `.mp4` copies when `ffmpeg` is installed. Each run prints its
narration timeline.

Every caption narrates something an assertion has just checked, so a take that finishes is a take that
tells the truth. Check a finished take for frozen frames before sharing it, by extracting frames at a few
timestamps and confirming they differ:

```bash
for t in 10 30 50 70; do ffmpeg -v error -y -ss $t -i demo-output/exchange-onboarding-walkthrough.mp4 -frames:v 1 f$t.png; done
```
