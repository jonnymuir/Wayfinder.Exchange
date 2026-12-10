# Documentation

| Document | What it covers |
|---|---|
| [Onboarding](onboarding.md) | Workspaces: a source profile, a mapping onto the new system's tables, and an onboarding with its overrides, controls, reconciliations and examples; runs, comparing runs, loading, and every code |
| [The mapping workbench](workbench.md) | A local page for seeing an onboarding column by column with sample rows, checks and exceptions, overriding a value or changing what fills a column |
| [Authoring with an agent (MCP)](mcp-authoring.md) | The MCP tools an agent onboards with, how values are masked, and how a host serves them |
| [The SQL Server target](sql-server-target.md) | How a load is staged, merged and audited, and loading the same run again |
| [Installing](installing.md) | The tool as a self-contained binary, a container image or a dotnet tool, checking a download, and running the image read-only |
| [Performance](performance.md) | How long a run takes and the memory it needs, measuring it with a synthetic extract, and the limits on an extract file |
| [A real agent run](agent-run.md) | An agent onboarding a synthetic juggling licence office's extract using only the MCP tools: how it was graded, what it did, and what changed because of it |
| [Design brief](design-brief.md) | What Exchange is, how it relates to Wayfinder, architecture, projects, phases, guardrails, security and open questions |

The worked example, [juggling-club](examples/juggling-club/), is executed by the test suite, which checks
it gives exactly its committed result and run record.

Proposals:

- [A target-shaped onboarding package and a mapping workbench](proposals/target-shaped-mapping.md): what the onboarding was built from.
- [Running an onboarding for real](proposals/running-it-for-real.md): where the workspace, the tooling and the data each live, and how a production load is approved. Built.
