# Wayfinder Exchange

Onboards a club, service or customer from an incumbent system into a new system, as part of the
[Wayfinder](https://github.com/jonnymuir/Wayfinder) family. It takes the flat files the incumbent
exports, maps them onto the new system's tables, checks every row and loads the result. An AI agent
proposes the mapping; a deterministic engine runs it; people decide what to change. Every run is
recorded, and the work converges on an onboarding package: three files and a fixed extract that give
the new system's data the same way every time, proved by control totals, reconciliations and worked
examples.

Built so far: [onboarding](docs/onboarding.md) workspaces (a source profile for the incumbent's export
format, a mapping onto the new system's tables, and an onboarding with overrides, controls,
reconciliations and worked examples), run from one command over extracts of any size, checked against
and loaded into SQL Server, compared run to run, shown in a local [mapping workbench](docs/workbench.md),
and authored by an agent through [MCP tools](docs/mcp-authoring.md).

```bash
dotnet run --project src/Wayfinder.Exchange.Cli -- run \
  docs/examples/juggling-club/onboardings/juggling-club/onboarding.yaml
dotnet run --project src/Wayfinder.Exchange.Cli -- workbench \
  docs/examples/juggling-club/onboardings/juggling-club/onboarding.yaml
```

The first prints the run: each table's rows and how many would load, issues by code, and whether every
control, reconciliation and worked example holds. The second opens the workbench on the same onboarding.
[Installing](docs/installing.md) covers the released forms: a self-contained binary, a container image
and a dotnet tool.
The [design brief](docs/design-brief.md) says what Exchange is for and how it is built.

Built to the estate's [engineering standards](https://github.com/jonnymuir/engineering-standards/blob/main/STANDARDS.md).
