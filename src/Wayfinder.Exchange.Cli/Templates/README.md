# {{title}}

A [Wayfinder Exchange](https://github.com/jonnymuir/Wayfinder.Exchange) workspace: the files that onboard
customers from an incumbent system into a new one, once, the same way every time.

```text
workspace.yaml                              pins the Exchange version, {{version}}
incumbents/<incumbent>/source.yaml          the incumbent's export format, reused for every customer leaving it
incumbents/<incumbent>/mapping.yaml         the new system's tables, column by column
onboardings/<customer>/onboarding.yaml      one customer: files, constants, overrides, controls, examples
```

## How this repository is classified

The source profiles and mappings hold no one's data. An onboarding does: its overrides carry corrected real
values and its worked examples quote real rows. So this repository is classified like the extract itself:
private, and readable only by the people working on these onboardings.

The extract is never committed. Keep it outside the workspace and run with `--extract`, or in a folder named
`extract` beside an onboarding, which `.gitignore` leaves out.

## Working on an onboarding

```bash
wayfinder-exchange check .
wayfinder-exchange run onboardings/<customer>/onboarding.yaml --extract <folder> --out runs/1
wayfinder-exchange workbench onboardings/<customer>/onboarding.yaml --extract <folder>
```

Every change, an override included, is a pull request, and `.github/workflows/check.yml` checks it without
data. Name who approves each folder in `.github/CODEOWNERS`.

## Loading

A load loads exactly the run that was approved. Commit the run record of the run the business accepts as
`onboardings/<customer>/approved-run.json`, in the same pull request as the files it ran, so the reviewers
approve the numbers and the rules together. Then run `.github/workflows/load.yml` by hand. It runs on a
runner inside the new system's network, after the `production` environment's approval, and refuses a run
whose files or extract are not exactly those the approved run record names.
