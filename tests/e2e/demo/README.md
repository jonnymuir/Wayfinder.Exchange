# Recording the walkthrough

`onboarding-workbench-demo.spec.ts` records a narrated, single-take walkthrough of onboarding a club
with Wayfinder Exchange: an agent's first-draft mapping opened in the
[mapping workbench](../../../docs/workbench.md) against the new system's real database, three mistakes
fixed on camera, the checks proving it, and the real diff of the mapping. It follows the
narrated-single-take-demo-recording method (one shared Playwright page, so one continuous video with no
stitching) and uses the shared [wayfinder-demo-recording-kit](https://github.com/jonnymuir/wayfinder-demo-recording-kit)
for captions, slates and a visible cursor.

It is a recording tool, not a test: no CI job runs it.

```bash
cd tests/e2e
npm ci && npx playwright install chromium
npm run demo:record
```

It needs Docker (it starts a throwaway SQL Server with a password generated for the run, and removes it
afterwards) and the .NET SDK. Everything it writes goes to `demo-output/`, which git ignores: the draft
workspace, `exchange-onboarding-walkthrough.webm`, and an `.mp4` copy when `ffmpeg` is installed. The
run prints the narration timeline.

Every caption narrates something an assertion has just checked, so a take that finishes is a take that
tells the truth. Check a finished take for frozen frames before sharing it, by extracting frames at a few
timestamps and confirming they differ:

```bash
for t in 10 30 50 70; do ffmpeg -v error -y -ss $t -i demo-output/exchange-onboarding-walkthrough.mp4 -frames:v 1 f$t.png; done
```
