# Onboarding

An onboarding moves a customer's data from an incumbent system into the new system. It is written as
three files in a **workspace**, a git repository, split by what each is reused for:

| File | Says | Reused across |
|---|---|---|
| **Source profile** | The incumbent's export format: files, columns, types, date formats, codes, business keys, which file belongs to which | Every customer leaving that incumbent |
| **Mapping** | The new system's tables, column by column: what fills each one, how rows are identified, and the rules about what valid data is | Every onboarding from that incumbent into the new system |
| **Onboarding** | One customer: its extract, constants, overrides, control totals, reconciliations, worked examples | Nothing; it is the job |

The worked example is [juggling-club](examples/juggling-club/): a club leaving a system called OldClub.

```text
juggling-club/
  workspace.yaml                         marks the workspace and pins the Exchange version; every path stays inside it
  incumbents/oldclub/source.yaml         OldClub's export format
  incumbents/oldclub/mapping.yaml        OldClub onto the new system
  onboardings/juggling-club/
    onboarding.yaml                      this club
    extract/                             its files, unless --extract names another folder
```

```bash
dotnet run --project src/Wayfinder.Exchange.Cli -- run \
  docs/examples/juggling-club/onboardings/juggling-club/onboarding.yaml --out runs/1
```

`workspace.yaml` pins the version of Wayfinder Exchange the workspace's onboardings are proved on:

```yaml
title: Onboarding clubs onto the new system
exchange: 0.1.0
```

Any other version refuses to read the workspace (`EXCHANGE_VERSION_MISMATCH`), and so does a workspace
that names none (`EXCHANGE_VERSION_MISSING`). The same files and extract give the same result only on the
same engine, so moving to a new version is a change to this file, reviewed like any other: run before and
after, and `compare` shows what the new version changed.

## Source profile

```yaml
key: oldclub
version: 1
files:
  members:
    key: memberNo                          # the business key overrides and references use
    columns:
      memberNo:    { header: Member No, pattern: '^JC[0-9]{4}$' }
      dateOfBirth: { header: Date of Birth, type: Date, formats: [dd/MM/yyyy] }
      grade:       { header: Grade, lookup: grades }
      email:       { header: Email, required: false }
  payments:
    key: receiptNo
    belongsTo: { members: memberNo }       # every payment row joins one member
    columns: ...
lookups:
  grades: { B: Beginner, I: Intermediate, A: Advanced }
```

| Field | Meaning |
|---|---|
| `key` | The column holding the file's business key. Blank or duplicate keys are errors. A file others belong to needs one. |
| `belongsTo` | The file these rows belong to, declared earlier, and the column here holding that file's key. |
| `headerRow` | The 1-based row holding the headers (default 1). Rows above it, such as title banners, are ignored, and fully blank rows are skipped. |
| `header` | A column's exact header. Matching is ordinal after trimming surrounding spaces. A missing or repeated header rejects the run. |
| `type` | `Text` (default), `Integer`, `Decimal`, `Boolean` or `Date`. |
| `required` | A blank value (empty or only spaces) is an error unless the column says `required: false`; then it is null. |
| `formats` | For `Date`: the exact formats accepted, in .NET custom format syntax with the invariant culture, such as `dd/MM/yyyy`. `excel-serial` accepts a spreadsheet's day number. |
| `pattern` | A regular expression the raw value must match, checked before anything else. Anchor it (`^...$`) to match the whole value. |
| `lookup` | Translates the raw value through a named lookup before typing. A code the lookup does not hold is an error on the row. |

Typing never guesses. Integers are digits with an optional minus sign. Decimals use a full stop and no
separators or symbols (`1,000` and `£12` are errors). Booleans are `true` or `false` in any case (map
`Y`/`N` with a lookup). A date that reads differently under two declared formats, such as `03/04/2026`
under `dd/MM/yyyy` and `MM/dd/yyyy`, is `AMBIGUOUS_DATE`. Surrounding spaces are ignored for every type
except `Text`, which is kept exactly. Every problem is tied to its cell (`members!D5`), and every
non-blank row after the header is data, so a total row at the bottom of a file is a row with errors.

A file belongs to at most one other file, and a member and everything belonging to it is an
**aggregate**: it loads whole or not at all. Any error in an aggregate holds every row in it: rows with
no problem of their own are `Held`, and the member's row gets an `AGGREGATE_HELD` warning naming what is
holding it. A row whose parent is not in the extract is `ORPHAN_ROW`, and belongs to no aggregate.

Every row of a file is the same kind of record, with the same columns. One file can still fill
several target tables (the worked example fills `people` and `memberships` from `members`). An
extract that mixes kinds of record in one file, with a code on each row saying what it is (`M` for a
member, `P` for a payment), is not read as it is: pre-process it first into one file per kind of
record, then profile those. Keep that step as a script beside the onboarding, so the extract as
received still gives the same load every time.

## Mapping

```yaml
key: oldclub-to-new-system
version: 1
source: source.yaml
targets:
  people:
    from: members                          # one people row per members row
    key: member_number                     # how a re-run finds the row again
    id: { column: id, allocate: guid }
    columns:
      club_id:       clubId                # a constant the onboarding supplies
      member_number: memberNo
      first_name:    trim(firstName)
      source_system: "'OldClub'"
  memberships:
    from: members                          # a second table from the same file
    key: person_id
    id: { column: id, generated: true }
    columns:
      person_id: people(memberNo)          # the people row this member became
      grade:     grade
rules:
  - { on: memberships, code: JOINED_BEFORE_BORN, assert: "joined_on > people.date_of_birth" }
```

- Each column is a [calculation expression](https://github.com/jonnymuir/Wayfinder/blob/main/docs/guides/calculation-language.md)
  over the source row, the row it belongs to (as `members.firstName`) and the onboarding's constants.
  A blank value it reads makes the column blank, unless the expression calls `isBlank` or `coalesce`.
- A column written as `table(column)` is a **reference**: the id of the row `table` made from the
  source row whose key is this row's `column`. Tables are filled in the order references need, and
  references may not go round in a circle.
- **Ids** are stated per table, because the new system may identify rows either way:

  | `id` | For | A reference to it holds |
  |---|---|---|
  | `generated: true` | Identity columns, sequences, database defaults | The referenced row's key, resolved to the generated id at load |
  | `allocate: guid` | GUIDs the new system expects to be given | The GUID, derived from the onboarding, the table and the row's key, so it is the same on every run |
  | `expression: ...` | Ids built from the data | The computed id |
  | none | Tables keyed by a natural key | The referenced row's key |

- **Rules** check target rows in the new system's terms, and may read a referenced row (`people.date_of_birth`).
  An error holds the row's whole aggregate in every table.

## Onboarding

```yaml
key: juggling-club
version: 1
mapping: ../../incumbents/oldclub/mapping.yaml
files: { members: members.csv, addresses: addresses.csv, payments: payments.csv }
constants: { clubId: 42 }
overrides:
  - { file: members, key: JC0004, column: dateOfBirth, value: 14/02/1987, by: data.officer, on: 2026-11-30,
      reason: OldClub holds the year as 1887. The membership form says 1987; confirmed by the club secretary. }
controls:
  - { name: Members in OldClub, rows: people, expect: 10 }
  - { name: Subscriptions received, sum: payments.amount, expect: 495.00 }
reconcile:
  - name: Subscriptions by month
    target: payments
    groupBy: "concat(text(year(paid_on), 0), '-', padLeft(text(month(paid_on), 0), 2, '0'))"
    sum: amount
    expect: { 2026-01: 375.00, 2026-02: 120.00 }
examples:
  - name: Dev's corrected date of birth
    source: { members: JC0004 }
    expect:
      people:      { first_name: Dev, date_of_birth: 1987-02-14 }
      memberships: { grade: Advanced, status: Active }
afterLoad:
  - { name: Every person has an address, sql: "SELECT COUNT(*) FROM people p WHERE NOT EXISTS (...)", expect: 0 }
```

**Where the extract is.** `files` names each file relative to the extract folder: the `extract` folder
beside the onboarding, or the folder `--extract` gives. Keeping the extract outside the workspace keeps
personal data out of the workspace's repository, and lets each place it runs keep it where it belongs:

```bash
wayfinder-exchange run onboarding.yaml --extract /secure/juggling-club/extract-2026-12-01
```

A file must stay inside the extract folder (`EXTRACT_PATH_OUTSIDE`). The run record names the extract by
each file's name and hash, not its location, so the same files give the same record wherever they are.

- **Constants** are values the mapping reads by name. One that reads as a number is a number.
- **Overrides** fix a value the incumbent holds wrongly, by decision. Keyed by business key, so they
  survive a fresh or re-sorted extract; applied to the raw value before reading, and the row's lineage
  names who decided and when. Prefer a rule or transform in the mapping when a mistake recurs.
- **Controls**, **reconciliations** and **examples** are checked against the target rows a load
  would write. An example is a unit test of the mapping: one source row, and the values each table
  should load from it.
- **After-load checks** are queries run against the new system's database as the load leaves it (see
  [checking and loading](#checking-against-the-new-system-and-loading)).

## Seeing and changing it

The [mapping workbench](workbench.md) shows an onboarding column by column, with sample rows before and
after each transform, its checks and its issues, and writes a changed column back to the mapping.

## Starting a workspace

`init` starts a workspace repository:

```bash
wayfinder-exchange init juggling-club --title "Onboarding clubs onto the new system"
```

| It writes | So that |
|---|---|
| `workspace.yaml` | the workspace pins this version of Exchange |
| `.gitignore` | an `extract` folder beside an onboarding, and run results in `runs/`, are never committed |
| `README.md` | the repository says how it is classified: like the extract, because onboardings quote real rows |
| `.github/CODEOWNERS` | each folder names who approves a change to it, so nobody approves their own overrides. Fill it in |
| `.github/workflows/check.yml` | every pull request runs `check` (below) in the Exchange container image, without data |
| `.github/workflows/load.yml` | a load runs by hand on a self-hosted runner inside the new system's network, after the `production` environment's approval, and loads exactly the approved run ([loading what was approved](#loading-what-was-approved)) |

It never writes over a file: a folder that already holds any of them is refused, and nothing is written.

## Checking a workspace

`check` checks a workspace without its extract, so it can run on every pull request to the workspace's
repository:

```bash
wayfinder-exchange check docs/examples/juggling-club
```

It checks that:

- `workspace.yaml` pins this version of Exchange;
- every onboarding (a file named `onboarding.yaml`) fits with the mapping and source profile it uses, as a
  run checks them before it reads a row;
- every source profile (a file named `source.yaml`) compiles;
- no data file is kept in the workspace (`DATA_FILE_IN_WORKSPACE`): a `.csv`, `.tsv`, `.txt`, `.xlsx`,
  `.xls`, `.bak`, `.mdf`, `.ldf`, `.dat` or a run's `result.json`. Keep the extract outside the workspace
  and run with `--extract`. A worked example whose extract is made up says so with `data: synthetic` in
  `workspace.yaml`;
- no source profile or mapping holds a value shaped like a real National Insurance number
  (`PERSONAL_DATA_IN_SHARED_FILE`). Those two are reused for every customer leaving an incumbent, so they
  hold no one's data. An onboarding may: its overrides and worked examples quote real rows, so its
  repository is classified like the extract.

In a git repository it checks the files the repository holds or would hold, leaving out ignored ones, such
as an extract kept beside an onboarding and listed in `.gitignore`. It prints each problem with its code
and file, and exits 0 only when there are none.

## Runs

A run writes nothing to the new system. `run --out <folder>` writes:

- `result.json`: every source row as read, with its issues and lineage, and every target row as a load
  would write it, with its key, id, values, source row and status;
- `run.json`: the run record. The version of Exchange that ran it, the onboarding, mapping and source
  profile used (key, version, hash), each extract file's hash, when it ran, the source rows' counts, each
  table's rows and how many would load, issues by code, overrides applied and any that could not be, and
  every control, reconciliation and example, with `passed`. When the workspace is a git repository and the
  files the run read (`workspace.yaml`, the onboarding, the mapping and the source profile) are committed,
  `commit` names the commit and says whether they were exactly as committed (`clean`).

A run passes when the extract was read, every override applied and every check held. The same three
files and extract always give the same `result.json`, and the same `run.json` apart from `ranAt`. The CLI
exits 0 only when the run passed. It keeps a run's rows on disk while it works, so an extract of any
size runs in bounded memory ([performance](performance.md)).

## Comparing runs

Each rehearsal is a run folder; `compare` shows what moved between two of them, and only that:

```bash
wayfinder-exchange run onboarding.yaml --out runs/6
wayfinder-exchange run onboarding.yaml --out runs/7
wayfinder-exchange compare runs/6 runs/7 [--out comparison.json]
```

```text
  onboarding: juggling-club v1 (5639eabf7483) → juggling-club v1 (2effb4a0957a)
  people would load: 7 → 10
  issue BORN_BEFORE_1900: 1 → 0
  control Members in OldClub: 7, off by -3 → 10, reconciled
  reconcile Subscriptions by month: 2026-01 off by -135.00, 2026-02 off by -45.00 → reconciled
  example Dev's corrected date of birth: does not hold → holds
  people from members!R5 (JC0004): Error to Clean; date_of_birth 1887-02-14 → 1987-02-14
  payments from payments!R13 (R1012): added (Clean)
```

It lists the inputs that changed (the Exchange version, each file's version and hash, each extract file), each table's counts,
issues by code, every control, reconciliation and example whose outcome changed, and each target row,
matched by table and key, that was added, removed, or changed in status or value. The first 200 rows are
listed; `--out` writes them all.

## Checking against the new system and loading

Give a run the new system's database and it checks the mapping against the database's own schema, then
stages the load there:

```bash
export CLUB_TARGET='Server=...;Database=...;...'
wayfinder-exchange run onboarding.yaml --target-env CLUB_TARGET            # dry run
wayfinder-exchange run onboarding.yaml --target-env CLUB_TARGET --load     # load
```

The connection string is read from the environment variable `--target-env` names, so it never appears in
a workspace or a shell history. The [worked example's tables](examples/juggling-club/new-system/schema.sql)
show the shape: `people` keyed by a GUID, the rest by identity columns with foreign keys to `people`.

1. **The schema, before anything runs.** Every target table and column must exist, every column the
   database needs a value for (not null, no default, not an identity) must be filled, and each table's id
   strategy must agree with its id column: an identity needs `generated: true`, and an allocated GUID needs
   a `uniqueidentifier`.
2. **Every value, on its row.** A blank where a value is needed, text longer than its column, or a value
   of the wrong kind (text into a number, a number into a date) is an error on that row, holding its
   aggregate, instead of a database error or a silent truncation at load.
3. **The load, staged.** Each table is the database table of the same name, found again by its key: new
   rows are inserted, changed rows updated, unchanged rows left alone, all in one transaction, with the
   audit described in [the SQL Server target](sql-server-target.md#how-a-load-is-written). A reference to
   a table whose ids the database generates is looked up by that table's key; an allocated GUID is written
   as it is.
4. **After-load checks** run against the tables as the load left them, inside its transaction. Each must
   be one query that starts with `SELECT` or `WITH`, and each runs inside a savepoint that is always rolled
   back, so a check can read what the load wrote but never change it.

A dry run then rolls everything back and reports what a load would insert, update and leave unchanged in
each table. `--load` commits instead, but only when the whole run passed: every override applied, every
check held, the database found no problem and every after-load check held. Otherwise nothing is written.
The same onboarding, mapping, source profile and extract always make the same batch, so loading it again
changes nothing. The run record gains a `target` section with the batch, the changes, any problems, the
after-load checks and whether it loaded.

### Loading what was approved

A load loads only what was reviewed:

- **Committed files.** `--load` refuses unless `workspace.yaml`, the onboarding, the mapping and the
  source profile are committed files of the workspace's repository, exactly as committed
  (`LOAD_NOT_COMMITTED`). The run record names the commit, and the load keeps the run record.
- **The approved run.** `--expect <run.json>` names the run record people approved: the run the business
  accepted, committed beside the onboarding as `approved-run.json` in the same pull request as the files it
  ran. A run whose inputs are not exactly those it names, by full hash, is refused before anything is
  written (`RUN_NOT_AS_EXPECTED`): the Exchange version, the onboarding, mapping and source profile, and
  each extract file. The commit itself may differ, because a merge makes a new one from the same files.

```bash
wayfinder-exchange run onboarding.yaml --extract /secure/juggling-club/extract --out runs/7
cp runs/7/run.json approved-run.json                      # reviewed and merged with the files it ran
wayfinder-exchange run onboarding.yaml --extract /secure/juggling-club/extract \
  --target-env CLUB_TARGET --load --expect approved-run.json
```

The workspace `init` creates has a workflow that does this on a runner inside the new system's network,
after an environment's approval, with a release of Exchange whose provenance it checks first.

## Codes

Reading the extract:

| Code | Level | Meaning |
|---|---|---|
| `SHEET_MISSING`, `HEADER_NOT_FOUND`, `HEADER_REPEATED` | Run | A file is missing, or its headers do not match its source profile. Nothing is read. |
| `REQUIRED_MISSING` | Row | A required value is blank. |
| `PATTERN_MISMATCH` | Row | The raw value does not match the column's pattern. |
| `UNMAPPED_CODE` | Row | The raw value is not in the column's lookup. |
| `INVALID_INTEGER`, `INVALID_DECIMAL`, `INVALID_BOOLEAN`, `INVALID_DATE` | Row | The value does not fit its type exactly. |
| `AMBIGUOUS_DATE` | Row | The value reads as different dates under the declared formats. |
| `ROW_KEY_MISSING`, `DUPLICATE_KEY` | Row | The business key is blank, or shared with another row. |
| `ORPHAN_ROW`, `AMBIGUOUS_PARENT` | Row | A row's parent is not in the extract, or more than one row has its key. |
| `AGGREGATE_HELD` | Row, warning | Another row in this aggregate has an error. |

Reading a file can also fail outright: `FILE_TOO_LARGE`, `TOO_MANY_ROWS`, `TOO_MANY_COLUMNS`,
`CELL_TOO_LONG`, `INVALID_ENCODING`, `UNTERMINATED_QUOTE` and `TEXT_AFTER_QUOTE`.

The source profile, checked before anything is read, each with the path to the part it concerns:

| Code | Meaning |
|---|---|
| `KEY_MISSING`, `VERSION_INVALID`, `NO_RECORD_SETS` | A source profile needs a key, a version from 1, and a file. |
| `RECORD_SET_KEY_MISSING`, `DUPLICATE_RECORD_SET`, `DUPLICATE_SOURCE_SHEET` | Each file needs its own name. |
| `HEADER_ROW_INVALID` | `headerRow` must be 1 or more. |
| `UNKNOWN_ROW_KEY` | A file's `key` names no column. |
| `NO_COLUMNS`, `COLUMN_KEY_MISSING`, `DUPLICATE_COLUMN_KEY`, `COLUMN_HEADER_MISSING`, `DUPLICATE_COLUMN_HEADER` | Each column needs its own name and its own header. |
| `DATE_FORMATS_MISSING` | A date column must list the formats it accepts. |
| `INVALID_PATTERN` | A column's pattern is not a valid regular expression. |
| `UNKNOWN_LOOKUP` | A column names no lookup. |
| `UNKNOWN_PARENT`, `PARENT_DECLARED_LATER`, `PARENT_WITHOUT_ROW_KEY`, `UNKNOWN_PARENT_COLUMN` | `belongsTo` must name an earlier file with a `key`, and a column of this file. |

The mapping, the onboarding and a run:

| Code | Meaning |
|---|---|
| `MAPPING_KEY_MISSING`, `MAPPING_VERSION_INVALID`, `MAPPING_TARGETS_MISSING` | A mapping needs a key, a version from 1 and at least one target table. |
| `SOURCE_BELONGS_TO_INVALID` | A file belongs to more than one other file. |
| `TARGET_FROM_UNKNOWN` | A table is filled from a file the source profile does not have. |
| `TARGET_KEY_UNKNOWN` | A table's key is not one of its columns. |
| `TARGET_ID_INVALID` | An id needs its own column and exactly one of `generated: true`, `allocate: guid` or `expression`. |
| `TARGET_EXPRESSION_INVALID`, `TARGET_NAME_UNKNOWN` | A column's expression does not parse, or reads a name it cannot see. |
| `TARGET_REFERENCE_UNKEYED`, `TARGET_REFERENCE_COLUMN_UNKNOWN` | A reference names a table filled from a file with no key, or a column this table's file does not have. |
| `TARGET_REFERENCE_CYCLE` | Tables reference each other in a circle. |
| `RULE_TARGET_UNKNOWN`, `RULE_CODE_MISSING`, `RULE_EXPRESSION_INVALID`, `RULE_NAME_UNKNOWN` | A rule names a table the mapping does not have, has no code, or its assertion does not parse or reads a name it cannot see. |
| `ONBOARDING_KEY_MISSING`, `ONBOARDING_VERSION_INVALID` | An onboarding needs a key and a version from 1. |
| `ONBOARDING_FILE_MISSING`, `ONBOARDING_FILE_UNKNOWN` | The onboarding names no extract file for one of the profile's files, or names a file the profile does not have. |
| `OVERRIDE_FILE_UNKNOWN`, `OVERRIDE_FILE_UNKEYED`, `OVERRIDE_COLUMN_UNKNOWN` | An override names a file the profile does not have, a file with no key, or a column it does not have. |
| `OVERRIDE_KEY_MISSING`, `OVERRIDE_REASON_MISSING`, `OVERRIDE_DATE_INVALID` | An override needs a key, a reason, who decided it, and the date as `yyyy-MM-dd`. |
| `CONTROL_INVALID`, `CONTROL_TARGET_UNKNOWN` | A control needs a name and either `rows` (a table) or `sum` (`table.column`) that exists. |
| `RECONCILE_INVALID` | A reconciliation needs a name, a table, a `groupBy` over its columns, a column to sum, and expected sums. |
| `EXAMPLE_INVALID`, `EXAMPLE_TARGET_UNKNOWN` | An example needs a name, one row of a keyed file and what to expect, from tables filled from that file. |
| `AFTER_LOAD_INVALID` | An after-load check needs a name and one query that starts with `SELECT` or `WITH`. |
| `TARGET_TABLE_NOT_IN_SCHEMA`, `TARGET_COLUMN_NOT_IN_SCHEMA` | With a database: a target table or column does not exist in it. |
| `TARGET_REQUIRED_COLUMN_UNFILLED` | With a database: a column it needs a value for, and nothing fills. |
| `TARGET_ID_MISMATCH` | With a database: an id strategy contradicts its column (an identity not marked `generated`, a generated id with no identity or default, an allocated GUID into a column that is not a `uniqueidentifier`). |
| `TARGET_VALUE_REQUIRED`, `TARGET_VALUE_TOO_LONG`, `TARGET_VALUE_WRONG_TYPE` | In a run with a database: a value is blank where needed, too long for its column, or the wrong kind for it. |
| `OVERRIDE_KEY_NOT_FOUND`, `OVERRIDE_KEY_AMBIGUOUS` | In a run: no row, or more than one, has the override's business key. The run does not pass. |
| `TARGET_REFERENCE_NOT_FOUND` | In a run: the referenced table made no row from that key. |
| `TARGET_EXPRESSION_FAILED`, `TARGET_KEY_BLANK`, `TARGET_KEY_DUPLICATE` | In a run: an expression failed on this row, the row's key is blank, or another row of the same table has the same key. A load merges by key, so rows sharing one could overwrite each other: each of them is an error, and holds its member. |
| `WORKSPACE_NOT_FOUND`, `WORKSPACE_PATH_OUTSIDE` | Reading: no `workspace.yaml` above the onboarding, or a path leads outside the workspace. |
| `LOAD_NOT_COMMITTED`, `RUN_NOT_AS_EXPECTED` | `run`: a load's files are not exactly as committed, or a run's inputs are not those of the approved run record `--expect` names. Nothing is written. |
| `DATA_FILE_IN_WORKSPACE`, `PERSONAL_DATA_IN_SHARED_FILE` | `check`: a data file is kept in a workspace that does not say its data is synthetic, or a source profile or mapping holds a value shaped like a real National Insurance number. |
| `OVERRIDE_EXISTS`, `OVERRIDE_REFUSED` | The workbench: the cell already has an override, so change it in the YAML view; or the onboarding's `overrides` is written in a way the workbench cannot add to. |
| `MEMBER_NOT_FOUND`, `EXAMPLE_NAME_MISSING`, `EXAMPLE_EXISTS`, `EXAMPLE_REFUSED` | The workbench: no member has the key (or none in the sample of a large extract); a worked example needs a name, one the onboarding does not already use, and a member who loads. |
| `SOURCE_COLUMN_REFUSED`, `SOURCE_COLUMN_NOT_FOUND` | The workbench's Extract view: a change to how a source column is read needs a header and a type the source profile knows, and a column the source profile has. Nothing is written. |
| `NO_EXTRACT_FOLDER`, `NO_EXTRACT` | The MCP tool `profile_extract`: with no onboarding named, the server was started without `--extract`; or the onboarding named is not written yet and there is no extract folder beside it. |
| `EXTRACT_UNREADABLE` | The workbench's Extract view: the extract or the workspace's files could not be read, so there is nothing to profile. A code the extract reader gives, such as a missing file's, is shown as it is. |
| `APPROVAL_REFUSED` | The workbench: a run that did not pass, or a sample of a large extract, cannot be saved as the approved run. |
| `YAML_INVALID`, `FILE_CHANGED`, `FILE_NOT_EDITABLE` | The workbench's YAML view: a save is not well-formed as its file, the file changed since it was opened, or it is not a file the onboarding reads. Nothing is written. |
| `WORKSPACE_YAML_INVALID`, `FILE_UNREADABLE` | `check`: `workspace.yaml` is not well-formed YAML, or a file could not be read. |
| `EXCHANGE_VERSION_MISSING`, `EXCHANGE_VERSION_MISMATCH` | Reading: `workspace.yaml` names no Exchange version, or names one other than the version running. |
| `EXTRACT_PATH_OUTSIDE` | Reading: an extract file's path leads outside the extract folder. |
| `EXTRACT_FILE_NOT_FLAT`, `UNSUPPORTED_FILE_TYPE` | Reading: an extract file is one flat CSV or TSV table. |
| `EXTRACT_CHANGED` | Reading: an extract file changed while the onboarding was running, so it no longer has the hash the run records. |
