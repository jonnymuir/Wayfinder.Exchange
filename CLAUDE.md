# Wayfinder.Exchange: Project Guide

## What this is

Wayfinder Exchange onboards data from an incumbent system into a host system. It maps the
incumbent's flat files (CSV, `.xlsx`) onto the host's schema through versioned YAML **mapping
blueprints**, validates every row, and loads the result. AI agents author blueprints at design
time; the engine that runs them is deterministic. The work converges on an **onboarding package**,
a reproducible script for the whole load. It is a sibling of
[Wayfinder](https://github.com/jonnymuir/Wayfinder) in the same family: it uses the calculation
language from the `Wayfinder.Calculations` package and can optionally run as a Wayfinder support system, with failing rows reviewed in Wayfinder's bulk
data review. It deliberately has no workflow, queue, review UI, tenancy or auth of its own. The
design is in [docs/design-brief.md](docs/design-brief.md).

Engineering standards (security, simplicity, testing, change flow, docs, writing style) are in
[jonnymuir/engineering-standards](https://github.com/jonnymuir/engineering-standards/blob/main/STANDARDS.md).
Follow them; this file adds only what is specific to this repo.

## Projects

| Project | Ships as | Purpose |
|---|---|---|
| `src/Wayfinder.Exchange` | NuGet | Onboarding (source profiles, mappings onto target tables, onboardings with overrides and checks, runs), mapping blueprint model, YAML serializer and validator, CSV reader, record sets and aggregates, the deterministic simulator, corrections overlay, commit plans, the target and target schema interfaces, a blueprint store, and the source profiler with value masking. Depends only on `Wayfinder.Calculations` and YamlDotNet. |
| `src/Wayfinder.Exchange.Excel` | NuGet | `.xlsx` reader on `DocumentFormat.OpenXml`, with archive limits checked before opening. |
| `src/Wayfinder.Exchange.SupportSystem` | NuGet | The bridge: Exchange as an in-process Wayfinder support system. Simulates, answers in the bulk data review shape, replays with people's corrections and commits. The only project that references `Wayfinder.Engine`. |
| `src/Wayfinder.Exchange.Mcp` | NuGet | MCP tools: onboarding in a workspace (profile the extract and its joins, read and write the files, describe what a table's columns can use, run, change a column) and single-file blueprints. Values masked by default. |
| `src/Wayfinder.Exchange.SqlServer` | NuGet | SQL Server target: staging, foreign-key lookups, transactional merge, effective dating, audit, idempotent replay; reads the new system's schema and loads an onboarding with its after-load checks. |
| `src/Wayfinder.Exchange.Workbench` | NuGet | The mapping workbench: a local page showing an onboarding column by column, editing the mapping's YAML in place, in Wayfinder's own expression editor (embedded from the `Wayfinder.Editor` package) with completions and a live preview. |
| `src/Wayfinder.Exchange.Cli` | dotnet tool `wayfinder-exchange` | `validate`, `simulate`, `run` (with `--target-env` and `--load` against SQL Server), `compare` and `workbench`. |
| `samples/Wayfinder.Exchange.ReferenceApp` | never | A local Wayfinder host with Exchange as a support system, everything in memory. See [docs/reference-app.md](docs/reference-app.md). |
| `tests/e2e` | never | Playwright journey against the reference app. |
| `tests/Wayfinder.Exchange.Tests` | never | xUnit. SQL Server tests run against a real container, so the suite needs Docker. Workbooks are built in memory by `Support/Workbooks.cs`, never committed as binaries. |

Later phases add projects as listed in the [design brief](docs/design-brief.md#4-projects). Add a
project only when its phase starts.

## Build and test

```bash
dotnet build Wayfinder.Exchange.slnx -c Release
dotnet test Wayfinder.Exchange.slnx -c Release --no-build
node scripts/check-policies.mjs
node scripts/check-doc-links.mjs

# The reference app, and its Playwright journey
dotnet run --project samples/Wayfinder.Exchange.ReferenceApp
cd tests/e2e && npm ci && npx playwright install chromium && npx playwright test

# Run the worked onboarding
dotnet run --project src/Wayfinder.Exchange.Cli -- run docs/examples/juggling-club/onboardings/juggling-club/onboarding.yaml

# The CLI against the worked example
dotnet run --project src/Wayfinder.Exchange.Cli -- simulate docs/examples/contributions/contributions.csv docs/examples/contributions/contributions.yaml
```

The worked examples in `docs/examples/` are golden fixtures: `DeterminismTests` checks the
simulator gives exactly each one's `expected-result.json`, and `OnboardingTests` checks the
juggling club onboarding's `run` gives exactly its `expected-result.json` and `expected-run.json`
(with `ranAt` from a fixed clock). When a deliberate change alters a
result, regenerate it with the CLI's `--out` and review the diff in the PR. The membership example
is a workbook built from one CSV per sheet; a test run writes it to
`tests/Wayfinder.Exchange.Tests/bin/Release/net10.0/examples/membership/membership.xlsx`, which is
the file to run the CLI against. `Support/Workbooks.cs` fixes zip entry times and relationship ids,
so the same sheets always give the same bytes and file hash.

## Releasing

Not released yet. When it is, packages publish to nuget.org through Trusted Publishing, and a
release follows any `Wayfinder` package bump it depends on.

## Rules specific to this repo

- **No AI at run time.** Nothing in the runtime calls a model. Agents only edit blueprints.
- **Deterministic runtime.** Invariant culture, no `DateTime.Now` (use an injected `TimeProvider`,
  written only to audit columns), no randomness, stable ordering. The same file and blueprint
  version give byte-identical output; golden simulation fixtures prove it.
- **No silent coercion.** A value that cannot be typed exactly, an ambiguous date, an unmapped
  code or a failed rule becomes an exception with a reason code and its source cell.
- **A mapping blueprint is YAML**, with one C# model and one serializer, the same as Wayfinder's
  service blueprints. No back-compat shapes.
- **One expression language.** Expressions are Wayfinder's calculation language, evaluated by
  `CalculationEvaluator`. A missing general function is added upstream in Wayfinder with golden
  fixtures; a domain function ships as a function pack
  ([function packs](https://github.com/jonnymuir/Wayfinder/blob/main/docs/guides/calculation-language.md#function-packs)).
  Never fork or wrap the language here.
- **The core is host-agnostic.** `Wayfinder.Exchange` depends on the `Wayfinder.Calculations` package
  only, not `Wayfinder`, `Wayfinder.Engine`, ASP.NET Core or Umbraco. `Wayfinder.Exchange.SupportSystem` is the only
  project that references `Wayfinder.Engine`.
- **Don't rebuild Wayfinder.** Lifecycle, queues, review UI and corrections come from Wayfinder.
  If Exchange seems to need its own, raise it as a Wayfinder change instead.
- **Fixtures are synthetic.** No real member or payroll data in the repo. National Insurance numbers
  in fixtures use the `QQ` prefix, which is never issued.
- **Every issue code is documented** in [docs/mapping-blueprints.md](docs/mapping-blueprints.md#issue-codes).
  A new code updates that table in the same PR.
- **Data sent to an agent is data leaving the system.** MCP tools return masked samples by
  default; raw values need an explicit opt-in the host can refuse.
- Use Wayfinder's vocabulary (support system, service blueprint, stage, gateway, queue) and its
  bulk data terms (needs attention, error, warning, correction).
