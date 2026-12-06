# Design brief: Wayfinder Exchange

Wayfinder Exchange is the data exchange and mapping engine of the Wayfinder family. It takes the
messy files other organisations send (CSV, Excel workbooks, fixed-width exports), maps them
through a versioned, declarative **mapping blueprint**, validates every row, and loads the clean
rows into a target system. Rows that fail go to a person, through Wayfinder's existing
[bulk data review](https://github.com/jonnymuir/Wayfinder/blob/main/docs/guides/bulk-data-review.md),
as an "only show me what needs attention" queue.

It follows the same rule as the rest of the family: **AI authors the blueprint, a deterministic
engine executes it, and people only see the exceptions.**

## 1. Who it is for and how we will know it worked

**Who:** data stewards and caseworkers in organisations that receive recurring files they cannot
change the shape of. The first domain is UK pensions administration on legacy SQL Server
databases: payroll contribution feeds, bulk scheme onboarding, migrations from an incumbent
administrator. Nothing in the engine is pensions-specific.

**The problem:** every new file layout means hand-written import code or a spreadsheet macro. Bad
rows either stop the whole load or get coerced silently. Fixing a row means editing the file in
Excel and uploading it again. Nobody can say afterwards which cell produced which database value.

**How we will know it worked:**

- A new file layout is onboarded by an agent drafting a mapping blueprint against a sample file,
  with a person reviewing a diff, not writing code.
- On a recurring feed, clean rows commit with no human touch, and a person sees only the rows
  that need attention.
- Every committed value traces back to a batch, a blueprint version, a file hash and a source
  cell.
- No value is ever changed without a rule in the blueprint or a named person's correction saying
  so.

## 2. Is it an extension of Wayfinder? Yes

Wayfinder already has every seam Exchange needs. Exchange should plug into those seams rather
than grow a second workflow, queue or review UI. The fit, checked against Wayfinder 0.28:

| Exchange needs | Wayfinder already has | How Exchange uses it |
|---|---|---|
| A place in the service model | The **Support Systems** lane of the NN/g service blueprint, and `ISupportSystemClient` | Exchange registers as an in-process support system with capabilities such as `simulate-batch` and `commit-batch`. A `support-system-call` action sends it the uploaded file. |
| A batch lifecycle | Stages, gateways, routes and queues in a YAML service blueprint | The lifecycle (uploaded, simulated, awaiting review, committed) is an ordinary service blueprint, not code. |
| An exception queue | `bulk-dataset-ingest`, `BulkDataReviewComponent`, `IBulkDatasetStore` | Exchange answers in the same whole-file-in, whole-file-out shape as the SafetyNet worked example: the source rows plus appended columns for a row key, errors and warnings. Ingest turns that into the paged review. |
| Human corrections with an audit trail | `BulkDatasetRowCorrection`: an overlay with who and when, never an in-place edit | The bridge reads corrections straight from the store. Lineage for a corrected value names the person as well as the cell. |
| Deterministic replay | A revalidate route back to the split | Exchange overlays the corrections on its immutable snapshot and re-runs the same blueprint version (see [3.3](#33-complex-datasets-record-sets-and-aggregates)). |
| Work allocation and caseworker queues | Worklist, team assignment, work allocation | Review stages sit in a caseworker queue like any other stage. |
| Row-level expressions | The calculation language: total, side-effect-free, `decimal` arithmetic, regex with a timeout | Derivations, conditional mappings and cross-field rules are calculation expressions, evaluated by `CalculationEvaluator` from the `Wayfinder` package. No second expression language. Its text and date functions, code tables and function packs were added upstream for Exchange, in Wayfinder 0.29 ([guide](https://github.com/jonnymuir/Wayfinder/blob/main/docs/guides/calculation-language.md)). |
| Mock before live | Mock support systems | The reference app runs end to end against a mock target before SQL Server exists. |
| AI authoring over MCP | `Wayfinder.Engine.Mcp` and guides served as MCP resources | `Wayfinder.Exchange.Mcp` follows the same pattern and serves its own guides the same way. |

Two Wayfinder changes were needed: the calculation language extensions (Wayfinder 0.29), and in
0.29.1 letting a support-system input be bound to a field an action writes, so a replay can send
Exchange the id of the review dataset whose corrections it applies.

### What "extension" means for dependencies

Exchange depends on Wayfinder; Wayfinder never depends on Exchange. The dependency is split so
the engine stays host-agnostic:

- The **core** (`Wayfinder.Exchange`) depends only on the `Wayfinder` package, which has no
  framework dependency, for the calculation language. It does not depend on `Wayfinder.Engine`.
  The CLI runs on the core alone, which proves the engine works with no Wayfinder host at all.
- The **bridge** (`Wayfinder.Exchange.SupportSystem`) depends on `Wayfinder.Engine` and is the only
  place the two engines meet.

### Should the reference version include Wayfinder? Yes, but not Prism

The reference app should host Wayfinder, because the review queue, corrections, work allocation
and lifecycle are the product's human half. Rebuilding them inside Exchange would duplicate a
package the estate already ships, which the standards forbid. A reference app without Wayfinder
would only demonstrate half the idea.

Prism stays out of the reference app. Prism is a consumer of Wayfinder (through
`Wayfinder.Umbraco`), and it will consume Exchange the same way. Tenancy enters Exchange through
a host-supplied seam, as it does in Wayfinder, so the reference app can run single-tenant and a
Prism host supplies its own tenant resolution. GOV.UK rendering and design tokens arrive through
`Wayfinder.Rendering.GovUk`, so Exchange needs no styling of its own.

## 3. Architecture

```text
 source file ──► Source reader ──► Raw batch snapshot ──► Row evaluator ──► Simulation result
 (csv, xlsx)     (cell coords,     (immutable, SHA-256)   (mapping          (clean rows, exceptions
                  raw values)                              blueprint)        with reason codes, diff)
                                                                │
                                                                ▼
                                                         Target adapter ──► target system
                                                         (mock, SQL Server)  + audit and lineage
```

### 3.1 Source readers

- Read CSV, TSV and `.xlsx` into an immutable **raw batch snapshot**: a batch id, the file's
  SHA-256, and every cell as `(sheet, row, column, raw value)`. Fixed-width follows when a real
  feed needs it.
- Keep the raw text exactly. Typing happens in the mapping step, where the blueprint says how.
- Detect headers and skip banner rows, footnotes and total rows, but only as an authoring aid.
  At run time the blueprint's source fingerprint says where the header is, so detection never
  changes a live load.
- Read cached values from Excel, never evaluate formulas, and flag formula cells and merged cells
  so the blueprint must say how to treat them.

### 3.2 Mapping blueprint

A mapping blueprint is YAML, like a Wayfinder service blueprint, with one C# model and one
serializer. It has four parts:

1. **Source fingerprint:** expected sheets, header row, header signature and structural
   assertions. A file that does not match is rejected as a whole, before any row is read.
2. **Column mappings:** source column to target column, with a declared type and format (for
   example `date` with formats `[dd/MM/yyyy]`), code lookups with an explicit fallback policy
   (`fail`, `default` or `quarantine`), and calculation expressions for derived values.
3. **Rules:** per-row rules (required, format, range, cross-field assertions as calculation
   expressions) and batch rules (row count bounds, duplicate keys). Each rule has a stable reason
   code and a severity: an error stops the row, a warning lets it through with a mark.
4. **Target plan:** target tables in write order, merge keys, effective dating and the audit
   columns to stamp.

Types, date formats and code lookups are declarative properties of a column. A blueprint's lookups
are also calculation code tables, so expressions can call `lookup()` on them, and derived values use
the calculation language (see [Mapping blueprints](mapping-blueprints.md#derived-values-and-rules)).

### 3.3 Complex datasets: record sets and aggregates

Real feeds are relational. An onboarding workbook might have a Members sheet, a Salary history
sheet keyed by member reference, and an Addresses sheet. A fixed-width payroll file might mix
header, detail and trailer records in one stream. Three ideas cover both.

**Record sets.** A blueprint declares one or more record sets. Each says where its rows come from
(a sheet, or the rows of a sheet whose record type column has a given value), its own columns and
rules, and its key. A simple CSV is a blueprint with one record set.

**Relationships.** A record set may name a parent and the column that links to it:

```yaml
recordSets:
  - key: members
    source: { sheet: Members }
    rowKey: memberRef
  - key: salaries
    source: { sheet: Salary history }
    parent: { recordSet: members, on: memberRef }
  - key: addresses
    source: { sheet: Addresses }
    parent: { recordSet: members, on: memberRef }
```

A child row whose parent does not exist is an exception (`ORPHAN_ROW`), never dropped. Cross-set
rules ("salary rows must not start before the member's joining date") are calculation expressions
that can see the parent's values.

**Aggregates are the unit of commit.** A root row and all its descendants form an aggregate, and
an aggregate commits whole or not at all. A member with one bad salary row is held entirely, so the
target never holds half a member. The root row carries a warning that names the held children
("held: 1 salary row needs attention"), so the reason is visible from either side. Batch rules (row
counts, a trailer's control total) apply across everything.

**How review works.** Wayfinder's bulk dataset is a single table, so each record set becomes its own
bulk dataset, with no Wayfinder change:

- The bridge registers a support system capability per published mapping blueprint, at host
  startup. Its outputs are one response file per record set plus error and warning counts, so the
  capability's shape follows the blueprint's record sets. See open question 1 for the limit this
  has today.
- The review stage has one `bulk-dataset-ingest` and one `BulkDataReviewComponent` per record set
  with something to fix. The route out is gated on every set's error count being zero. A blueprint
  with many record sets can put each review on its own stage instead.
- **Row keys are source coordinates** (`Salary history!R14`), appended as the `RowKey` column.
  They are stable because a replay never re-parses a corrected file.
- **Replay overlays, never re-parses.** On revalidate, the bridge (in process, in the same host)
  reads each dataset's corrections straight from `IBulkDatasetStore`, with who made each one and
  when, and overlays them on the immutable raw snapshot it kept by file hash. It then re-runs the
  same blueprint version. Lineage records the person behind every corrected value, and
  `bulk-dataset-materialize` is not needed.

If reviewing linked record sets side by side turns out to matter (seeing a member next to their
failing salary rows), that is a candidate Wayfinder feature, a linked-datasets review component.
It is not needed to start.

### 3.4 Deterministic runtime

- **No silent coercion.** A value that cannot be typed exactly, a date that matches more than one
  declared format, an unmapped code or a failed rule makes an exception with a reason code and the
  source cell.
- **No hidden inputs.** Invariant culture, no clock (time comes from an injected `TimeProvider`
  and is written only to audit columns), no randomness, stable output order. The same file and
  blueprint version give byte-identical results.
- **Simulation is the default.** `simulate` produces the full result and writes nothing. With a
  target bound (phase 2 onwards) it also gives the diff a commit would make. `commit` writes the
  same result through a target adapter.
- **Lineage on every committed row:** `batch_id`, `blueprint_version`, `source_file_hash`,
  `source_row_index`, and the correction overlay if a person changed a value.

### 3.5 Target adapters

A target adapter receives a simulation result and writes it. The first is a mock that records
what it would write. The SQL Server adapter stages rows, validates them, then merges or inserts in
one transaction and writes an audit log. Replaying a batch is idempotent.

### 3.6 MCP authoring

`Wayfinder.Exchange.Mcp` exposes `profile_file`, `inspect_target_schema`, `validate_blueprint`,
`simulate_blueprint` and `save_blueprint`, mapped by the host the way `Wayfinder.Engine.Mcp` is.
An agent drafts a blueprint against a sample, simulates it, reads the exceptions and iterates.
The guidance it follows is plain markdown served as MCP resources, so it works with any agent,
not only Claude Code.

## 4. Projects

| Project | Ships | Depends on | Purpose |
|---|---|---|---|
| `Wayfinder.Exchange` | NuGet | `Wayfinder`, YamlDotNet | Mapping blueprint model and serializer, validation, CSV reader, record sets and aggregates, row evaluator, simulator, target adapter interface |
| `Wayfinder.Exchange.Excel` | NuGet | Core, `DocumentFormat.OpenXml` | `.xlsx` source reader. Separate so the core carries no spreadsheet dependency |
| `Wayfinder.Exchange.Cli` | dotnet tool | Core, Excel | `profile`, `validate`, `simulate` from the command line |
| `Wayfinder.Exchange.SupportSystem` | NuGet | Core, `Wayfinder.Engine` | The bridge: Exchange as an in-process support system answering in the bulk data review shape |
| `Wayfinder.Exchange.Mcp` | NuGet | Core | MCP authoring tools |
| `Wayfinder.Exchange.SqlServer` | NuGet | Core | SQL Server target adapter |
| `Wayfinder.Exchange.ReferenceApp` + `AppHost` | never | Wayfinder packages, all of the above | Aspire host: a service blueprint for the batch lifecycle, review queue, mock target, then SQL Server in a container |
| `Wayfinder.Exchange.Tests` | never | | xUnit, real in-memory implementations, golden simulation fixtures |

Projects are added when the phase that needs them starts, not before.

## 5. Phases

The brief's original order put Wayfinder last. Because the extension needs no Wayfinder changes,
the end-to-end slice moves to phase 2: it tests the whole idea with a person in the loop as early
as possible, and every later phase plugs into a working product.

| Phase | Delivers | Done when |
|---|---|---|
| 1. Core and simulator | Blueprint model and YAML serializer, validation, CSV and `.xlsx` readers, record sets, relationships and aggregates, row evaluator using the calculation language, simulator, CLI | `exchange simulate sample.xlsx blueprint.yaml` on a multi-sheet workbook gives a deterministic result: committable aggregates, held aggregates, exceptions with source cells. Golden fixtures pin the output. |
| 2. Wayfinder extension and reference app | `Wayfinder.Exchange.SupportSystem`, the reference app with a batch service blueprint, bulk data review of exceptions, corrections and replay, mock target, and a diff summary of what a commit would insert or change in it | A person uploads a file, reviews only the failing rows, corrects them, and the replay commits to the mock target. A Playwright journey proves it. |
| 3. MCP authoring | `Wayfinder.Exchange.Mcp`, guides as MCP resources | An agent goes from a sample file and a target schema to a blueprint that passes its fixtures, using only the MCP tools. |
| 4. SQL Server target | `Wayfinder.Exchange.SqlServer`: staging, transactional merge, foreign-key lookups, effective dating, audit, idempotent replay | Integration tests against a real SQL Server container pass, including a replay of the same batch. |
| 5. Prism consumer | Prism hosts Exchange through `Wayfinder.Umbraco`, with per-tenant blueprints, lookups and target bindings | Two tenants submit the same logical dataset in different layouts and each lands in the canonical schema, isolated from the other. |

## 6. Guardrails

1. **No AI at run time.** Models edit versioned blueprints and may suggest corrections. They never
   transform or write a production record.
2. **Cell-level lineage** on every committed row, as in [3.4](#34-deterministic-runtime).
3. **Host-agnostic core.** `Wayfinder.Exchange` takes no dependency on ASP.NET Core, Umbraco,
   `Wayfinder.Engine` or any UI. Identity and tenancy enter through a seam the host supplies.
4. **One expression language.** Expressions are Wayfinder's calculation language. A general
   function is added upstream in Wayfinder with golden fixtures in both runtimes; a domain function
   ships as a function pack. Nothing is forked here.

## 7. Security

Files come from outside the organisation and carry personal data, so the threat surface is
named up front:

- **Availability:** limits on file size, rows, columns and cell length; `.xlsx` is a zip, so
  decompressed size and entry count are bounded. Regex rules inherit the calculation language's
  timeout.
- **Integrity:** formulas are never evaluated and external links never followed. A materialized
  file sent back to a person escapes cells that start with `=`, `+`, `-` or `@`, so it cannot
  carry a spreadsheet formula.
- **Confidentiality:** `profile_file` and `simulate_blueprint` send data to an AI agent, which is
  data leaving the system. By default they return structure, statistics and masked samples.
  Raw values need an explicit, per-call opt-in that the host's policy can refuse. Tenancy is
  enforced at every store and tool, with a regression test per boundary.
- **Fixtures** are synthetic. No real member data in the repo, ever.
- MCP tools and any REST routes ship with an explicit authorisation requirement at the call site.

## 8. Open questions

1. **Capabilities per blueprint.** Wayfinder's `SupportSystemRegistry` is static and
   process-wide, and it freezes the first time it is read. So the bridge can register a capability
   per mapping blueprint only at startup, a newly published blueprint needs a restart, and every
   tenant in a process sees the same catalog. The proposal: accept the restart for the phase 2
   reference app, and before Prism (phase 5) make a Wayfinder change so that a capability's
   outputs can follow a fixed input (here, the mapping blueprint key) through a resolver the host
   supplies, checked when the service blueprint is saved.
2. **Re-sorted re-uploads.** Row keys are source coordinates, which survive correction rounds but
   not a wholesale re-upload of a re-sorted file. A re-upload is treated as a new batch. Is that
   acceptable, or do some feeds need a business key to carry corrections across uploads?
3. **Legacy `.xls`.** Not supported. `DocumentFormat.OpenXml` reads `.xlsx` only, and `.xls` would
   need another dependency. It is added only if a real feed needs it.
