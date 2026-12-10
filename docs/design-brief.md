# Design brief: Wayfinder Exchange

Wayfinder Exchange onboards a club, service or customer from an incumbent system into a new system. It
takes the flat files the incumbent exports, reads them through a **source profile**, fills the new
system's tables through a **mapping**, checks every row, and loads the result. An AI agent proposes the
profile and the mapping; a deterministic engine runs them; people decide what to change. Each run is
recorded, and the work converges on an **onboarding package**: the files that turn the incumbent's
extract into the new system's data the same way every time, proved by control totals, reconciliations
and worked examples.

It follows the rule of the Wayfinder family: **AI authors the files, a deterministic engine executes
them, and people only see the exceptions.**

Exchange onboards once. It is not a recurring data feed: there is no monthly or periodic load, and no
review queue for one.

## 1. Who it is for and how we will know it worked

**Who:** the people who move a customer from an incumbent system onto a new one: onboarding analysts
and data stewards. Its examples come from the juggling world of the GOV.UK Design System's own examples:
a juggling club moving its members, addresses and subscription history off an old membership system (the
worked example), and a juggling licence office moving its licence holders onto a new licensing service (the
agent run). Nothing in the engine is specific to either; the examples are illustrations, not a claim that
Exchange is proven in any particular industry.

**The problem:** a migration is a pile of extract files in the incumbent's shape, a new system's schema
in another shape, and weeks of hand-written import scripts in between. Bad rows are fixed by hand in
spreadsheets, so a fresh extract undoes the fixes. Each rehearsal is a little different from the last,
and nobody can say afterwards which incumbent value produced which new value, or why it was changed.

**How we will know it worked:**

- An agent, given the extract and the new system's schema, proposes a source profile and mapping that
  run, and a person reviews and improves them rather than writing import code.
- Every fix is part of the package, as a rule, a transform or an override keyed by the incumbent's
  business key, so a fresh extract runs with every fix still applied.
- Each run is recorded, with control totals reconciled against the incumbent's own figures, and two
  runs can be compared to see what changed and why.
- The final load is one command against the package and the extract, and gives the same result every
  time.
- Every new value traces back to an extract file, a cell, the files' versions, and the override that
  changed it, if one did.

## 2. The onboarding package and the loop

A workspace is a folder kept in version control, so its history is the audit of how the mapping evolved
and why (commit messages, pull requests, reviewers). Its three files are split by what each is reused
for ([onboarding](onboarding.md)):

```text
juggling-club/
  workspace.yaml                         marks the workspace and pins the Exchange version
  incumbents/oldclub/source.yaml         the incumbent's export format, reused for every customer leaving it
  incumbents/oldclub/mapping.yaml        the new system's tables, column by column, reused for every onboarding from it
  onboardings/juggling-club/
    onboarding.yaml                      one customer: files, constants, overrides, controls, reconciliations, examples
    extract/                             its files, unless the run names a folder outside the workspace
```

The loop:

1. **Profile** the extract: every file's columns, the kinds of value in each, and the columns that very
   likely join one file to another. Values are masked before an agent sees them.
2. **Propose** a source profile and a mapping against the new system's schema, using the profile and the
   MCP tools, or in the mapping workbench.
3. **Run** the onboarding. Nothing is written; the run gives every row's outcome, every exception with its
   source cell, and whether every control, reconciliation and worked example holds.
4. **Decide** what to do about each exception: change the source profile or mapping (a type, a format, a
   lookup, a rule, a transform), or, for a single bad value the incumbent holds, add an **override** keyed
   by business key with a reason and who decided it. Commit the change.
5. **Re-run** and **compare** with the last run, until the exceptions left are ones the business accepts
   and the checks hold.
6. **Load**: the same command, given the new system's database, checks the mapping against its schema
   and writes its tables in one transaction, with lineage on every row. Rehearse against a scratch
   database; run it for real at cutover.

## 3. Architecture

```text
 extract files ──► CSV reader ──► source profile ──► overrides ──► mapping ──► target rows ──► checks
 (csv, tsv)        (cell coords,   (types, keys,      (by business  (expressions, (keys, ids,     (controls,
                    raw values)     aggregates)        key)          references)   lineage)        examples)
                                                                                      │
                                                                                      ▼
                                                                         SQL Server ──► new system's tables
                                                                                         + audit, lineage
```

### 3.1 Source profile

The incumbent's export format: each file's columns, their types and exact formats, patterns, code
lookups, each file's business key, and which file belongs to which. It is compiled into the record sets
the engine reads. A file that does not match its profile (a missing or repeated header) rejects the run
before any row is read.

**Aggregates are the unit of load.** A file belongs to at most one other file, and a member row and every
row belonging to it form an aggregate, which loads whole or not at all. A member with one bad payment is
held entirely, so the new system never holds half a member, and the member's row says what is holding
it. A row whose parent is not in the extract is an exception (`ORPHAN_ROW`), never dropped.

### 3.2 Mapping

The new system's tables, column by column. Each table is filled from one file, and one file can fill
several tables. A column is filled by a calculation expression over the source row, the file it belongs
to, the onboarding's constants, and references to other tables' rows (`people(memberNo)`). Each table
says its key and how its ids are made: generated by the database, allocated as deterministic GUIDs, an
expression, or none. Rules are assertions over a table's columns, each with a stable code and a
severity.

### 3.3 Onboarding

One customer's job: which extract file is which, constants, **overrides** (a file, a business key, a
column, the value to use, a reason, who decided and when), **control totals** (the incumbent's own
figures, such as 4,212 members or subscriptions summing to £1,234.50), **reconciliations** (sums by
group, such as subscriptions by month), **worked examples** written like tests (this incumbent row
becomes these new rows), and **after-load checks** (queries over the loaded tables). An override whose key
is no longer in the extract, or matches more than one row, is reported, never ignored.

### 3.4 Runs and comparing them

A run writes its full result and a run record: the Exchange version, the three files' keys, versions and
hashes, each extract file's hash, the counts, issues by code, the overrides applied, and every check's
outcome. A run keeps its rows on disk, so an extract of any size runs in bounded memory
([performance](performance.md)). Comparing two runs shows what moved: inputs, counts, issue codes, checks,
and which rows changed.

### 3.5 Deterministic runtime

- **No silent coercion.** A value that cannot be typed exactly, a date that matches more than one
  declared format, an unmapped code or a failed rule makes an exception with a reason code and the
  source cell.
- **No hidden inputs.** Invariant culture, no clock (time comes from an injected `TimeProvider` and is
  written only to audit columns), no randomness, stable output order. The same three files and extract
  give byte-identical results.
- **A run writes nothing.** Only a load writes, and only when the run passed.
- **Lineage on every loaded row:** the batch, the mapping's version and hash, the extract's hash, the
  source row, and the overrides applied to it.

### 3.6 Loading into SQL Server

Given the new system's database, a run first checks the mapping against the database's schema and every
value against its column. A load then stages each table, looks up foreign keys, merges by key in one
serializable transaction, runs the after-load checks, and writes an audit of the load. The same inputs
always make the same batch, so loading again changes nothing
([the SQL Server target](sql-server-target.md)).

### 3.7 The mapping workbench

A local page the CLI serves: what is left before a load, the onboarding column by column, with sample rows before and after each
transform, its checks, its exceptions by code with an override or the rule to fix each, each member in
every file and table (made into a worked example in one step), and Wayfinder's own expression editor with
completions and a live preview. A changed column is written back to the mapping as one line, and a YAML view shows each file in
Wayfinder's YAML editor, saved as typed and never over a change made since. A large extract is shown as a
sample of its members. After each change it lists what moved since the run before and since the approved
run. The Approval view shows the run as a reviewer approves it, and saves it as the
approved run a load loads ([workbench](workbench.md)).

### 3.8 MCP authoring

`Wayfinder.Exchange.Mcp` gives an agent the same work in the host's workspace: inspect the new system's
schema, profile the extract and its joins, read and write the three files, describe what a column can
use, run, and change a column ([MCP](mcp-authoring.md)). Values are masked by default: data sent to an
agent is data leaving the system.

### 3.9 Wayfinder

Exchange is a sibling of Wayfinder, not an extension of it: onboarding is data work, not service design.
It shares the family's calculation language, as the `Wayfinder.Calculations` package (no framework), and
its expression editor, as `Wayfinder.Editor`. Wayfinder never depends on Exchange, and Exchange does not
depend on `Wayfinder` or `Wayfinder.Engine`.

## 4. Projects

| Project | Ships | Purpose |
|---|---|---|
| `Wayfinder.Exchange` | NuGet | Workspaces, source profiles, mappings, onboardings, runs, comparing runs, the CSV reader, the profiler |
| `Wayfinder.Exchange.Excel` | NuGet | `.xlsx` reader, separate so the core carries no spreadsheet dependency; not yet read by an onboarding |
| `Wayfinder.Exchange.SqlServer` | NuGet | The new system's schema, and loading an onboarding into SQL Server |
| `Wayfinder.Exchange.Workbench` | NuGet | The mapping workbench |
| `Wayfinder.Exchange.Mcp` | NuGet | MCP authoring tools |
| `Wayfinder.Exchange.Cli` | dotnet tool | `init`, `run`, `check`, `compare`, `workbench` and `mcp` |

Projects are added when the phase that needs them starts.

## 5. Phases

| Phase | Delivers | State |
|---|---|---|
| 1. Engine | CSV reader, record sets and aggregates, deterministic typing, lookups and keys | Done |
| 2. Onboarding package | Source profile, mapping and onboarding in a workspace: several files as named sources, overrides by business key, controls, reconciliations, worked examples; `run` writes a run record; the juggling club worked example | Done |
| 3. Load and compare | Checking against the new system's schema, loading into SQL Server with after-load checks, `compare` two runs | Done |
| 4. Workbench and agent | The mapping workbench, and MCP tools for an agent to go from an extract and a schema to an onboarding that runs | Done |
| 5. Large extracts | Runs, loads and comparisons of extracts of any size in bounded memory, and samples in the workbench and MCP tools | Done |
| 6. Running it for real | The tool apart from the data, the workspace as a git repository with checks that need no data, and loads of exactly the approved run from a runner inside the target's network, and approving a run in the workbench ([proposal](proposals/running-it-for-real.md)) | Done |
| 7. A real agent run | An agent onboarding a realistic synthetic extract end to end, using only the tools, graded against what a correct onboarding gives ([report](agent-run.md)) | Done |
| 8. Prism | Onboarding a new Prism tenant from an incumbent's extract | Next; shaped by a real incumbent extract |

## 6. Guardrails

1. **No AI at run time.** Models edit versioned files and may suggest overrides. They never transform or
   write a production record.
2. **Cell-level lineage** on every loaded row, as in [3.5](#35-deterministic-runtime).
3. **Host-agnostic core.** `Wayfinder.Exchange` takes no dependency on ASP.NET Core, Umbraco,
   `Wayfinder.Engine` or any UI.
4. **One expression language.** Expressions are Wayfinder's calculation language. A general function is
   added upstream in Wayfinder with golden fixtures in both runtimes; a domain function ships as a
   function pack. Nothing is forked here.

## 7. Security

Files come from outside the organisation and carry personal data, so the threat surface is named up
front:

- **Availability:** limits on cell length and columns per row; `.xlsx` is a zip, so decompressed size
  and entry count are bounded. Regex patterns inherit the calculation language's timeout.
- **Integrity:** an extract is never changed; overrides are overlaid as it is read. A file that changes
  while a run reads it is refused, so a run record's hashes always name the bytes it ran on.
- **Confidentiality:** `profile_extract` and `run_onboarding` send data to an AI agent, which is data
  leaving the system. By default they return structure, statistics and masked samples. Raw values need
  an explicit, per-call opt-in that the host's policy can refuse.
- **Connection strings** are read only from the environment variable `--target-env` names, never from a
  workspace file. Exchange is not hosted: it runs where the data is, and a production load runs on a
  runner inside the target's network ([running it for real](proposals/running-it-for-real.md)).
- **Fixtures** are synthetic. No real member data in the repo, ever.
- **Rows on disk:** a large run keeps the extract's rows in a temporary folder readable only by the user
  running it, on the same machine, removed when the run ends.
- **The workbench** listens only on this machine and needs the token it prints. MCP tools ship with an
  explicit authorisation requirement at the call site.

## 8. Open questions

1. **Host rules.** Writing straight to the new system's tables is fast and fully audited, but bypasses
   any rules the new system enforces in code. For Prism, should a load go through Prism's own domain or
   API instead, as a different target?
2. **Mixed record files: decided, not supported.** One file can fill several tables, but every row of a
   file is one kind of record. An extract that mixes kinds of record in one file is pre-processed first
   into one file per kind, by a script kept beside the onboarding.
3. **Other extract formats.** Which shapes do incumbents send: CSV from `bcp` or a query tool (read
   today), `.xlsx` (a reader exists, not yet wired into an onboarding), a `.bak`, or `INSERT` scripts?
   Build the reader for the first real one.
4. **Function packs.** A mapping cannot yet name the function packs its expressions call. Add it to the
   mapping when the first domain function is needed.
