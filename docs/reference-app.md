# The reference app

`samples/Wayfinder.Exchange.ReferenceApp` is a small Wayfinder host with Exchange as a support
system: the whole phase 2 journey in a browser. A data officer uploads a monthly contributions file,
Wayfinder Exchange checks it, they correct only the rows that need attention in Wayfinder's bulk data
review, check the file again, and commit the clean records to an in-memory target.

```bash
dotnet run --project samples/Wayfinder.Exchange.ReferenceApp
```

Then open <http://127.0.0.1:5180> and choose **Submit a contributions file**. Upload
[contributions.csv](examples/contributions/contributions.csv): four rows need fixing. **What has been
committed** shows the target's records, with who corrected what.

## What it is made of

- [contributions-batch.yaml](examples/contributions/contributions-batch.yaml), the service blueprint,
  and [contributions.yaml](examples/contributions/contributions.yaml), the mapping blueprint, used as
  they are from the worked example.
- Wayfinder's own worklist and bulk data review routes, under `/data-team/queue`.
- `AddExchangeSupportSystem`, with in-memory file storage, bulk datasets and target. Nothing is kept
  when the app stops.
- One signed-in data officer and no sign-in page. The app is a local reference, never deployed; a
  real host authenticates people and gives each their own access profile.

## The journey test

`tests/e2e` drives the journey in Chromium with Playwright, against a freshly started app each run.
CI runs it as the `reference-app-e2e` job.

```bash
cd tests/e2e && npm ci && npx playwright install chromium && npx playwright test
```
