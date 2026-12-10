# Wayfinder.Exchange: Project Guide

## What this is

Wayfinder Exchange onboards a club, service or customer from an incumbent system into a new system,
once. It reads the incumbent's flat files (CSV or TSV) through a **source profile**, fills the new
system's tables through a **mapping**, checks every row, and loads the result into SQL Server. One
customer's job is an **onboarding**, with its overrides, control totals, reconciliations and worked
examples. An AI agent authors the three files at design time; the engine that runs them is
deterministic. Every run is recorded, and the work converges on an onboarding package that gives the
same load every time. It is not a recurring data feed: there is nothing here for monthly or periodic
loads. It is a sibling of [Wayfinder](https://github.com/jonnymuir/Wayfinder) in the same family and
uses Wayfinder's calculation language from the `Wayfinder.Calculations` package. It has no workflow,
queue, review UI, tenancy or auth of its own. The design is in [docs/design-brief.md](docs/design-brief.md).

Engineering standards (security, simplicity, testing, change flow, docs, writing style) are in
[jonnymuir/engineering-standards](https://github.com/jonnymuir/engineering-standards/blob/main/STANDARDS.md).
Follow them; this file adds only what is specific to this repo.

## Projects

| Project | Ships as | Purpose |
|---|---|---|
| `src/Wayfinder.Exchange` | NuGet | Onboarding: workspaces, source profiles (compiled to the record sets the simulator reads), mappings onto target tables, onboardings with overrides and checks, runs in memory or on disk, run records, comparing runs, sampling large extracts, the CSV reader, and the source profiler with value masking. Depends only on `Wayfinder.Calculations` and YamlDotNet. |
| `src/Wayfinder.Exchange.Excel` | NuGet | `.xlsx` reader on `DocumentFormat.OpenXml`, with archive limits checked before opening. Not yet read by an onboarding, which takes CSV and TSV. |
| `src/Wayfinder.Exchange.Mcp` | NuGet | MCP tools for an agent onboarding in a workspace: inspect the new system, profile the extract and its joins, read and write the files, describe what a table's columns can use, run, change a column. Values masked by default. |
| `src/Wayfinder.Exchange.SqlServer` | NuGet | Reads the new system's schema, and loads an onboarding: staging, foreign-key lookups, merge by key in one transaction, after-load checks, audit, and loading the same run again changes nothing. |
| `src/Wayfinder.Exchange.Workbench` | NuGet | The mapping workbench: a local page showing an onboarding column by column, editing the mapping's YAML in place, in Wayfinder's own expression editor (embedded from the `Wayfinder.Editor` package) with completions and a live preview, a YAML view of each file in Wayfinder's YAML editor, what is left before a load, the extract's profile and joins with how each source column is read, triaging exceptions with overrides, one member everywhere, what each change did, and approving a run. |
| `src/Wayfinder.Exchange.Cli` | dotnet tool `wayfinder-exchange` | `run` (with `--target-env` and `--load` against SQL Server, and `--extract` for an extract kept outside the workspace), `init` (a new workspace repository), `check` (a workspace without its extract, for CI), `compare`, `workbench`, and `mcp` (the MCP tools over standard input and output). |
| `tests/agent-run` | never | A real agent run: a synthetic scenario (brief, extract, the new system's schema) and its hidden grading, run by `scripts/agent-run/run.sh` with `claude -p` and only the MCP tools ([report](docs/agent-run.md)). The run needs Docker and a signed-in Claude Code CLI, so it is not in CI; `AgentRunScenarioTests` checks in CI that the scenario's reference solution still passes. |
| `tests/e2e` | never | Playwright tests of the workbench, and the recorded walkthrough (`npm run demo:record`). |
| `tests/Wayfinder.Exchange.Tests` | never | xUnit. SQL Server tests run against a real container, so the suite needs Docker. `Support/Onboard.cs` runs a source profile over CSV text as a small onboarding. Workbooks are built in memory by `Support/Workbooks.cs`, never committed as binaries. |

Later phases add projects as listed in the [design brief](docs/design-brief.md#4-projects). Add a
project only when its phase starts.

## Build and test

```bash
dotnet build Wayfinder.Exchange.slnx -c Release
dotnet test Wayfinder.Exchange.slnx -c Release --no-build
node scripts/check-policies.mjs
node scripts/check-doc-links.mjs

# Run the worked onboarding, and open it in the workbench
dotnet run --project src/Wayfinder.Exchange.Cli -- run docs/examples/juggling-club/onboardings/juggling-club/onboarding.yaml
dotnet run --project src/Wayfinder.Exchange.Cli -- workbench docs/examples/juggling-club/onboardings/juggling-club/onboarding.yaml

# The workbench's Playwright tests
cd tests/e2e && npm ci && npx playwright install chromium && npx playwright test
```

The worked example in `docs/examples/juggling-club` is a golden fixture: `OnboardingTests` checks its
`run` gives exactly its `expected-result.json` and `expected-run.json` (with `ranAt` from a fixed clock),
whatever the machine's culture. When a deliberate change alters a result, regenerate it with the CLI's
`--out` and review the diff in the PR.

## Releasing

Not released yet. A release is a tag, `v0.1.0`, matching `<Version>` in `Directory.Build.props`, made
after a release PR that bumps the version. `.github/workflows/release.yml` then tests, packs and publishes
from that commit, after the `release` environment's approval: the NuGet packages through Trusted
Publishing, self-contained binaries (built by `scripts/publish-binary.sh`) with `SHA256SUMS` and an SBOM
on the GitHub release, and the container image (`Dockerfile`) on ghcr.io, with build provenance for the
binaries and the image ([installing](docs/installing.md)). Running the workflow by hand builds everything
and publishes nothing. A release follows any `Wayfinder` package bump it depends on.

The version is `<Version>` in `Directory.Build.props`. A workspace pins it (`exchange:` in
`workspace.yaml`) and every run record names it, so bumping it also changes the worked example's
`workspace.yaml` and `expected-run.json` in the same PR.

## Rules specific to this repo

- **Onboarding only.** Exchange moves a customer from one system to another once. Don't add recurring
  feeds, periodic loads, review queues or anything shaped like a monthly data load.
- **No AI at run time.** Nothing in the runtime calls a model. Agents only edit the workspace's files.
- **Deterministic runtime.** Invariant culture, no `DateTime.Now` (use an injected `TimeProvider`,
  written only to audit columns), no randomness, stable ordering. The same three files and extract
  give byte-identical output; the golden fixture proves it.
- **No silent coercion.** A value that cannot be typed exactly, an ambiguous date, an unmapped
  code or a failed rule becomes an exception with a reason code and its source cell.
- **The workspace is YAML**: a source profile, a mapping and an onboarding, each with one C# model, read
  by `WorkspaceYaml`. No back-compat shapes.
- **One expression language.** Expressions are Wayfinder's calculation language, evaluated by
  `CalculationEvaluator`. A missing general function is added upstream in Wayfinder with golden
  fixtures; a domain function ships as a function pack
  ([function packs](https://github.com/jonnymuir/Wayfinder/blob/main/docs/guides/calculation-language.md#function-packs)).
  Never fork or wrap the language here.
- **The core is host-agnostic.** `Wayfinder.Exchange` depends on the `Wayfinder.Calculations` package
  only, not `Wayfinder`, `Wayfinder.Engine`, ASP.NET Core or Umbraco.
- **Fixtures are synthetic.** No real member data in the repo. National Insurance numbers in fixtures
  use the `QQ` prefix, which is never issued.
- **Every code is documented** in [docs/onboarding.md](docs/onboarding.md#codes), and the SQL Server
  target's in [docs/sql-server-target.md](docs/sql-server-target.md#problems). A new code updates that
  table in the same PR.
- **Data sent to an agent is data leaving the system.** MCP tools return masked samples by
  default; raw values need an explicit opt-in the host can refuse.
- Use the onboarding's vocabulary: incumbent, extract, source profile, mapping, onboarding, override,
  control, reconciliation, worked example, run, load, and for rows clean, warning, error and held.
