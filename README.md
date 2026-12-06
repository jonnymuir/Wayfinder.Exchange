# Wayfinder Exchange

The data exchange and mapping engine of the [Wayfinder](https://github.com/jonnymuir/Wayfinder)
family. It reads the messy files other organisations send, maps and validates every row through a
versioned mapping blueprint, and loads the clean rows into a target system. AI authors the
blueprint; a deterministic engine runs it; people only see the rows that need attention, in
Wayfinder's bulk data review.

Status: phases 1 to 4 of the [design brief](docs/design-brief.md): mapping blueprints, CSV and
`.xlsx` readers, record sets and aggregates, a deterministic simulator with a command line, and
Exchange running inside Wayfinder as a support system, with review, corrections and commit, MCP
authoring tools for agents, and a SQL Server target. Try the
whole journey in the [reference app](docs/reference-app.md).

```bash
dotnet run --project src/Wayfinder.Exchange.Cli -- simulate \
  docs/examples/contributions/contributions.csv \
  docs/examples/contributions/contributions.yaml
```

That prints a [result](docs/examples/contributions/expected-result.json) in which every row is
`Clean`, `Warning`, `Error` or `Held`, and every problem names its exact source cell. See
[Mapping blueprints](docs/mapping-blueprints.md) for how to write one.

Built to the estate's [engineering standards](https://github.com/jonnymuir/engineering-standards/blob/main/STANDARDS.md).
