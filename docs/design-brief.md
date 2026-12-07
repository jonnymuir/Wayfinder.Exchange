# Design brief: Wayfinder Exchange

Wayfinder Exchange onboards data from an incumbent system into a host system. It takes the flat
files the incumbent exports (usually CSV, sometimes SQL exports), maps them onto the host's schema
through declarative, versioned **mapping blueprints**, validates every row, and loads the result.
An AI agent proposes the mapping and the transforms; a deterministic engine runs them; people
decide what to change. Each run is audited, and the work converges on an **onboarding package**:
a reproducible script that turns the incumbent's extract into the host's data the same way every
time.

It follows the rule of the Wayfinder family: **AI authors the blueprint, a deterministic engine
executes it, and people only see the exceptions.**

## 1. Who it is for and how we will know it worked

**Who:** the people who move a customer from an incumbent system onto a host system: onboarding
analysts and data stewards. The first domain is UK pensions administration (bringing a scheme and
all its members' history across from an incumbent administrator), but nothing in the engine is
pensions specific: a juggling club moving its members, addresses and subscription history off an
old membership system is the same problem. Recurring feeds (a monthly contributions file) use the
same engine and are a second use.

**The problem:** a migration is a pile of extract files in the incumbent's shape, a host schema in
another shape, and weeks of hand-written import scripts in between. Bad rows are fixed by hand in
spreadsheets, so a fresh extract undoes the fixes. Each rehearsal is a little different from the
last, and nobody can say afterwards which incumbent value produced which host value, or why it
was changed.

**How we will know it worked:**

- An agent, given the extract and the host schema, proposes a mapping that runs, and a person
  reviews and improves it rather than writing import code.
- Every fix is part of the package, as a rule, a transform or an override keyed by the
  incumbent's business key, so a fresh extract replays with every fix still applied.
- Each run is recorded, with control totals reconciled against the incumbent's own figures, and
  two runs can be compared to see what changed and why.
- The final load is one command against the package and the extract, and gives the same result
  every time.
- Every host value traces back to an extract file, a cell, a blueprint version, and the rule or
  named person that changed it, if anything did.

## 2. The onboarding package and the loop

An onboarding package is a folder kept in version control, so its history is the audit of how the
mapping evolved and why (commit messages, pull requests, reviewers):

```text
juggling-club/
  onboarding.yaml     the package: which files, which blueprint, overrides, control totals, target
  mapping.yaml        the mapping blueprint: record sets, columns, types, lookups, rules, transforms
  extract/            the incumbent's files (kept out of git when they hold personal data)
  runs/               one record per run: what went in, what came out, how it reconciled
```

The loop:

1. **Profile** the extract: every file's columns, the kinds of value in each, and the likely keys
   that join one file to another. Values are masked before an agent sees them.
2. **Propose** a mapping: the agent drafts the blueprint against the host schema, using the
   profile and the MCP tools.
3. **Run** the package. Nothing is written; the run gives every row's outcome, every exception with
   its source cell, the control totals and what a load would change in the host.
4. **Decide** what to do about each exception: change the mapping (a type, a format, a lookup, a
   rule, a transform), or, for a single bad value the incumbent holds, add an **override** keyed by
   business key with a reason and who decided it. Commit the change to the package.
5. **Re-run** and **compare** with the last run, until the exceptions left are ones the business
   accepts and the controls reconcile.
6. **Load**: the same command, with the target bound, writes the host's tables in one transaction,
   with lineage on every row. Rehearse against a scratch host; run it for real at cutover.

## 3. Architecture

```text
 extract files ──► Source readers ──► Raw snapshot ──► Overrides ──► Simulator ──► Run result
 (csv, sql export) (cell coords,      (one named      (by business  (mapping       (rows, exceptions,
                    raw values)        source a file)  key)          blueprint)     controls, diff)
                                                                         │
                                                                         ▼
                                                                Target adapter ──► host database
                                                                (SQL Server)       + audit, lineage
```

### 3.1 Onboarding package

`onboarding.yaml` names the extract's files (each becomes a named source), the mapping blueprint,
the overrides, the control totals, and the target bindings. Its key and version, the blueprint's
hash and every file's hash go into each run's record, so a run can always be reproduced.

**Overrides** are the package's answer to a value the incumbent got wrong: a record set, a business
key, a column, the value to use, a reason, who decided and when. They are applied to the raw
snapshot before mapping, exactly like a person's correction, and the lineage names them. An
override whose key is no longer in the extract, or matches more than one row, is reported, never
ignored.

**Control totals** are the incumbent's own figures (4,212 members; subscriptions paid summing to
£1,234.50). A run reports each one as expected, actual and the difference.

### 3.2 Runs and comparing them

A run writes its full result and a run record: the package version and hashes, the overrides
applied, the summary, issues by code, the controls, and the diff a load would make. Comparing two
runs shows what moved: counts, issue codes, controls, and which rows changed outcome.

### 3.3 Source readers

- Read CSV, TSV and `.xlsx` into an immutable **raw batch snapshot**: a batch id, the file's
  SHA-256, and every cell as `(sheet, row, column, raw value)`. Fixed-width follows when a real
  feed needs it.
- Keep the raw text exactly. Typing happens in the mapping step, where the blueprint says how.
- Detect headers and skip banner rows, footnotes and total rows, but only as an authoring aid.
  At run time the blueprint's source fingerprint says where the header is, so detection never
  changes a live load.
- Read cached values from Excel, never evaluate formulas, and flag formula cells and merged cells
  so the blueprint must say how to treat them.

### 3.4 Mapping blueprint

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

### 3.5 Record sets, relationships and aggregates

Real extracts are relational. An incumbent's export might have a members file, a salary history
file keyed by member reference, and an addresses file. In an onboarding package each file is a
named source, used exactly like a workbook's sheet, so the same record sets work across files. A fixed-width payroll file might mix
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

**How review works in Wayfinder.** When a batch runs through Wayfinder (section 3.9), Wayfinder's bulk dataset is a single table, so each record set becomes its own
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

### 3.6 Deterministic runtime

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

### 3.7 Target adapters

A target adapter receives a run's commit plan and writes it. The SQL Server adapter, bound by the
package to the host's tables, stages rows, looks up foreign keys, merges in one transaction with
effective dating, and writes an audit of every batch. Replaying a batch changes nothing. An
in-memory target stands in for tests and the reference app.

### 3.8 MCP authoring

`Wayfinder.Exchange.Mcp` gives an agent the tools for the loop: profile files, inspect the host
schema, validate, simulate, and save. The guidance it follows is plain markdown served as MCP
resources, so it works with any agent. Values are masked by default: data sent to an agent is data
leaving the system.

### 3.9 Wayfinder

Exchange is part of the Wayfinder family and reuses Wayfinder rather than growing its own workflow.
The calculation language is Wayfinder's, and Wayfinder 0.29 gained text and date functions, code
tables and function packs for it. Exchange can also run as a Wayfinder support system, so a batch
moves through an ordinary service blueprint and the rows needing attention go to people in
Wayfinder's bulk data review, with their corrections overlaid on a replay
([guide](wayfinder-support-system.md)). That suits a recurring feed handled by caseworkers. For an
onboarding, where the fixes belong in the package, it is optional: a way to hand the stubborn
residue of bad data to the business.

Exchange is a sibling of Wayfinder, not an extension of it: onboarding is data work, not service
design. It depends on Wayfinder's packages; Wayfinder never depends on Exchange. The core depends only
on `Wayfinder.Calculations`, the calculation language as a package of its own (no framework);
`Wayfinder.Exchange.SupportSystem` is the only project that references `Wayfinder` and
`Wayfinder.Engine`.

## 4. Projects

| Project | Ships | Purpose |
|---|---|---|
| `Wayfinder.Exchange` | NuGet | Mapping blueprints, onboarding packages, CSV reader, record sets and aggregates, simulator, overrides and corrections, commit plans, target interfaces, profiler |
| `Wayfinder.Exchange.Excel` | NuGet | `.xlsx` reader, separate so the core carries no spreadsheet dependency |
| `Wayfinder.Exchange.Cli` | dotnet tool | `validate`, `simulate`, `run` and `compare` |
| `Wayfinder.Exchange.SqlServer` | NuGet | SQL Server target |
| `Wayfinder.Exchange.Mcp` | NuGet | MCP authoring tools |
| `Wayfinder.Exchange.SupportSystem` | NuGet | Exchange as a Wayfinder support system |
| `Wayfinder.Exchange.ReferenceApp` | never | A local Wayfinder host running a batch through review |

Projects are added when the phase that needs them starts.

## 5. Phases

| Phase | Delivers | State |
|---|---|---|
| 1. Core and simulator | Blueprints, CSV and `.xlsx` readers, record sets and aggregates, deterministic simulator, CLI | Done |
| 2. Wayfinder support system | Batch review, corrections and replay through a service blueprint; reference app and Playwright journey | Done |
| 3. MCP authoring | Profile, target schema, validate, simulate, save; masking | Done |
| 4. SQL Server target | Staging, foreign keys, transactional merge, effective dating, audit, idempotent replay | Done |
| 5. Onboarding package | `onboarding.yaml`: several files as named sources, overrides by business key, control totals; `run` writes a run record; a worked migration example | Next. Done when the example's extract runs from one command, its overrides apply, and its controls reconcile, byte-identically each time |
| 6. Load and compare | Target bindings in the package, `run --commit` against SQL Server, `compare` two runs | Done when a rehearsal loads a scratch database and a second run of a fixed extract shows exactly the rows that changed |
| 7. Agent across an extract | MCP: profile a whole extract, suggest joins between files, simulate a package, propose overrides | Done when an agent goes from an extract and a host schema to a package that runs, using only the tools |
| 8. Prism | Onboarding a new Prism tenant from an incumbent's extract | Shaped once phases 5 to 7 have run against a real extract |

## 6. Guardrails

1. **No AI at run time.** Models edit versioned blueprints and may suggest corrections. They never
   transform or write a production record.
2. **Cell-level lineage** on every committed row, as in [3.6](#36-deterministic-runtime).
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
- **Rows on disk:** a large run keeps the extract's rows in a temporary folder readable only by the
  user running it, on the same machine, removed when the run ends.
- MCP tools and any REST routes ship with an explicit authorisation requirement at the call site.

## 8. Open questions

1. **Host rules.** Writing straight to the host's tables is fast and fully audited, but bypasses
   any rules the host enforces in code. For Prism, should a load go through Prism's own domain or
   API instead, as a different target adapter?
2. **Mixed record files: decided, not supported.** One file can fill several target tables, but
   every row of a source file is one kind of record. An extract that mixes kinds of record in one
   file (a code on each row saying member, address or payment) is pre-processed first into one
   file per kind, by a script kept beside the onboarding. Exchange does not read such files itself.
3. **SQL exports.** Which shape do incumbents send: CSV from `bcp` or a query tool (already read),
   a `.bak`, or `INSERT` scripts? Build the reader for the first real one.
4. **Scale.** The CLI's `run` reads an extract a row at a time and keeps its rows on disk, holding in
   memory only the keys and rows that other rows look up. It loads SQL Server a batch at a time, and
   `compare` reads results a row at a time. The workbench and MCP tools run a large extract as a
   sample of its members ([performance](performance.md)).
5. **Wayfinder's support-system catalog** is process-wide and fixed at startup, with a capability
   per mapping blueprint. That suits a reference app and a recurring feed; it is revisited only if
   onboarding through Wayfinder needs blueprints published at run time.
