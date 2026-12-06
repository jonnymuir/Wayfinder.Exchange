# Wayfinder Exchange

Onboards data from an incumbent system into a host system, as part of the
[Wayfinder](https://github.com/jonnymuir/Wayfinder) family. It takes the flat files an incumbent
exports, maps them onto the host's schema through versioned mapping blueprints, validates every
row and loads the result. An AI agent proposes the mapping; a deterministic engine runs it; people
decide what to change. The work converges on an onboarding package: a reproducible script that
turns the extract into the host's data the same way every time.

Status: phases 1 to 4 of the [design brief](docs/design-brief.md) are built: mapping blueprints,
CSV and `.xlsx` readers, record sets and aggregates, a deterministic simulator with a command line,
MCP authoring tools for agents, a SQL Server target, and Exchange running inside Wayfinder as a
support system (try it in the [reference app](docs/reference-app.md)), and
[onboarding](docs/onboarding.md): a source profile, a mapping onto the new system's tables, and an
onboarding with overrides, controls, reconciliations and worked examples, run from one command, loaded
into SQL Server, compared run to run, and shown in a local [mapping workbench](docs/workbench.md).

```bash
dotnet run --project src/Wayfinder.Exchange.Cli -- run \
  docs/examples/juggling-club/onboardings/juggling-club/onboarding.yaml
```

That prints a [result](docs/examples/contributions/expected-result.json) in which every row is
`Clean`, `Warning`, `Error` or `Held`, and every problem names its exact source cell. See
[Mapping blueprints](docs/mapping-blueprints.md) for how to write one.

Built to the estate's [engineering standards](https://github.com/jonnymuir/engineering-standards/blob/main/STANDARDS.md).
