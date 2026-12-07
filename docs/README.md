# Documentation

| Document | What it covers |
|---|---|
| [Onboarding](onboarding.md) | Workspaces: a source profile, a mapping onto the new system's tables, and an onboarding with its overrides, controls, reconciliations and examples; runs and run records |
| [The mapping workbench](workbench.md) | A local page for seeing an onboarding column by column with sample rows, checks and issues, and changing what fills a column |
| [Mapping blueprints](mapping-blueprints.md) | Reference: writing a blueprint, running it, the result, every issue code, and what is not yet supported |
| [The SQL Server target](sql-server-target.md) | Binding record sets to tables, how a commit is staged, merged, effective dated and audited, and replaying a batch |
| [Authoring with an agent (MCP)](mcp-authoring.md) | The MCP tools for onboarding and for single files, how values are masked, and how a host serves them |
| [The reference app](reference-app.md) | Running the phase 2 journey in a browser, what the host is made of, and its Playwright test |
| [Exchange as a Wayfinder support system](wayfinder-support-system.md) | Registering the bridge, its capabilities and review files, how replays keep corrections, and writing the service blueprint |
| [Performance](performance.md) | How long a run takes and the memory it needs, measuring it with a synthetic extract, and the limits on an extract file |
| [Design brief](design-brief.md) | What Exchange is, how it extends Wayfinder, architecture, projects, phases, guardrails, security and open questions |

The worked examples in [examples/contributions](examples/contributions/contributions.yaml) (CSV) and
[examples/membership](examples/membership/membership.yaml) (a two-sheet workbook) are executed by the
test suite.

Proposals, not yet built: [a target-shaped onboarding package and a mapping workbench](proposals/target-shaped-mapping.md).
