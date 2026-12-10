# Proposal: a target-shaped onboarding package and a mapping workbench

Status: agreed design, built. Every step of [the plan](#how-we-get-there-from-today) is done and documented in [onboarding](../onboarding.md); the calculation language is the `Wayfinder.Calculations` package (Wayfinder 0.30). Decisions are in [Decisions](#decisions).

Since then, the optional Wayfinder adapter this proposal kept (`Wayfinder.Exchange.SupportSystem` and the
reference app), and the single-file mapping blueprints before it, have been removed: Exchange onboards a
customer into a new system once, and is not a recurring data feed. That also answers open question 2.

## The story

The old club sends a pile of files. We know the new system's database tables, and not much else. We
want to get from one to the other as easily as possible: a mapping and its transformations that we
can **see and change**, **checks** that prove it worked (reconciliation, validations, examples), and
a way of working that suits **humans and agents alike**. The result must be reproducible: the same
extract and package always load the same data.

Today's package is shaped around the *files*: one record set per file, columns named by file
header, and where each value lands in the new system is in C# host code. So the question you actually
ask, "how does `people.date_of_birth` get filled?", has no one place to read the answer, one file can
only feed one table, and nothing says which of the new system's required columns nobody fills.

## Three layers, split by reuse

The mapping has three layers: **sources** (the extract as it is), **targets** (the new system's
tables, column by column) and **checks** (what proves it worked). They are kept in three files, split
by what each is reused for rather than by layer, because the parts have different lifetimes:

| File | Says | Reused across |
|---|---|---|
| **Source profile** | The incumbent's export format: files, columns, types, date formats, codes, business keys, how files join | Every customer leaving that incumbent; their exports look the same |
| **Mapping** | The incumbent's format onto the new system: target tables column by column, transforms, ids, and the rules about what valid data is | Every onboarding from that incumbent into the new system |
| **Onboarding** | One customer: its extract files, constants, overrides, control totals, reconciliation, examples and after-load checks | Nothing; it is the job itself |

The second club leaving OldClub starts with a tested source profile and mapping, and writes only its
own onboarding. Each file has a key and version and names the file it builds on; validation checks
across all three, and the CLI and workbench show them as one.

```text
workspace/                         a git repository; every path stays inside it
  workspace.yaml
  incumbents/oldclub/
    source.yaml                    OldClub's export format
    mapping.yaml                   OldClub onto the new system
  onboardings/juggling-club/
    onboarding.yaml                this club
    extract/                       its files (kept out of git when they hold personal data)
    runs/                          run records
```

## The juggling club

The new system's tables, as read from its database:

```text
people       (id uniqueidentifier, club_id, member_number, first_name, last_name, date_of_birth, email, source_system, source_key)
memberships  (id int identity, person_id -> people.id, grade, joined_on, status)
addresses    (id int identity, person_id -> people.id, line1, town, postcode)
payments     (id int identity, person_id -> people.id, receipt_number, paid_on, amount, method)
```

### `incumbents/oldclub/source.yaml`

```yaml
key: oldclub
version: 1
title: OldClub's membership export
files:
  members:
    key: memberNo
    columns:
      memberNo:    { header: Member No, pattern: '^JC[0-9]{4}$' }
      firstName:   { header: First Name }
      surname:     { header: Surname }
      dateOfBirth: { header: Date of Birth, type: Date, formats: [dd/MM/yyyy] }
      joined:      { header: Joined, type: Date, formats: [dd/MM/yyyy] }
      grade:       { header: Grade, lookup: grades }
      email:       { header: Email, required: false }
  addresses:
    belongsTo: { members: memberNo }       # every address row joins one member
    columns:
      memberNo: { header: Member No }
      line1:    { header: Address Line 1 }
      town:     { header: Town }
      postcode: { header: Postcode }
  payments:
    key: receiptNo
    belongsTo: { members: memberNo }
    columns:
      receiptNo: { header: Receipt No }
      memberNo:  { header: Member No }
      paidOn:    { header: Paid On, type: Date, formats: [yyyy-MM-dd] }
      amount:    { header: Amount, type: Decimal }
      method:    { header: Method, lookup: methods }
lookups:
  grades:  { B: Beginner, I: Intermediate, A: Advanced }
  methods: { C: Cash, B: Bank transfer, S: Standing order }
```

### `incumbents/oldclub/mapping.yaml`

```yaml
key: oldclub-to-new-system
version: 1
source: oldclub                       # the source profile it maps from
targets:
  people:
    from: members                     # one people row per members row
    key: member_number                # how a re-run finds the row again
    id: { column: id, allocate: guid } # the package allocates it, the same on every run
    columns:
      club_id:       clubId           # a constant each onboarding supplies
      member_number: memberNo
      first_name:    trim(firstName)
      last_name:     trim(surname)
      date_of_birth: dateOfBirth
      email:         lower(trim(email))
      source_system: "'OldClub'"
      source_key:    memberNo
  memberships:
    from: members                     # a second table from the same file
    key: person_id
    id: { column: id, generated: true } # the database's identity column
    columns:
      person_id: people(memberNo)     # the id of the people row this member became
      grade:     grade
      joined_on: joined
      status:    "'Active'"
  addresses:
    from: addresses
    key: person_id
    id: { column: id, generated: true }
    columns:
      person_id: people(memberNo)
      line1:     line1
      town:      town
      postcode:  upper(trim(postcode))
  payments:
    from: payments
    key: receipt_number
    id: { column: id, generated: true }
    columns:
      person_id:      people(memberNo)
      receipt_number: receiptNo
      paid_on:        paidOn
      amount:         amount
      method:         method
rules:
  - { on: people, code: BORN_BEFORE_1900, assert: "date_of_birth >= date(1900, 1, 1)",
      message: A date of birth before 1900 is almost certainly a mistyped year. }
  - { on: memberships, code: JOINED_BEFORE_BORN, assert: "joined_on > people.date_of_birth" }
  - { on: payments, code: AMOUNT_NOT_POSITIVE, assert: "amount > 0" }
```

### `onboardings/juggling-club/onboarding.yaml`

```yaml
key: juggling-club
version: 1
title: Onboarding the juggling club from OldClub
mapping: ../../incumbents/oldclub/mapping.yaml
files:
  members:   extract/members.csv
  addresses: extract/addresses.csv
  payments:  extract/payments.csv
constants:
  clubId: 42
overrides:
  - { file: members, key: JC0004, column: dateOfBirth, value: 14/02/1987, by: data.officer, on: 2026-11-30,
      reason: OldClub holds the year as 1887. The membership form says 1987; confirmed by the club secretary. }
controls:
  - { name: Members in OldClub, rows: people, expect: 10 }
  - { name: Payments in OldClub, rows: payments, expect: 12 }
  - { name: Subscriptions received, sum: payments.amount, expect: 495.00 }
reconcile:
  - name: Subscriptions by month
    target: payments
    groupBy: "text(year(paid_on)) & '-' & text(month(paid_on))"
    sum: amount
    expect: { 2026-1: 375.00, 2026-2: 120.00 }
examples:
  - name: Dev's corrected date of birth
    source: { members: JC0004 }
    expect:
      people:      { first_name: Dev, date_of_birth: 1987-02-14 }
      memberships: { grade: Advanced, status: Active }
afterLoad:
  - name: Every person has an address
    sql: SELECT COUNT(*) FROM people p WHERE NOT EXISTS (SELECT 1 FROM addresses a WHERE a.person_id = p.id)
    expect: 0
```

## Ids

The package makes no assumption about how the new system identifies rows. Each target table states its
id strategy, and the schema check suggests one from the column (an identity, a default, a
`uniqueidentifier` with no default):

| Strategy | For | References to it |
|---|---|---|
| `generated: true` | Identity columns, sequences, database defaults | The engine inserts, reads the generated ids back, and fills child tables' foreign keys |
| `allocate: guid` | GUID ids the new system expects to be given | Deterministic: derived from the package, the table and the business key, so the same member has the same id on every run (a random GUID would make every rehearsal different). References are filled directly |
| `expression: ...` | Ids built from the data, such as `'JC-' & memberNo` | Computed like any column |
| none | Tables keyed by a natural key | References use the key |

`person_id: people(memberNo)` reads the same whichever strategy `people` uses; the engine resolves it.

## What the engine does with it

1. **Read and type the sources**, exactly as today: cell coordinates, types, formats and lookups, with
   no silent coercion and every problem tied to its cell. Overrides are applied by business key first.
2. **Fill each target row** from its `from` source row (and the rows it belongs to), evaluating each
   column's expression in Wayfinder's calculation language. `people(memberNo)` is a reference to
   another target's row: the engine orders the tables (people before memberships, addresses and
   payments) and resolves the id by the table's id strategy (see [Ids](#ids)).
3. **Check** rules on target rows. A failure is reported in the new system's terms ("people
   date_of_birth before 1900") with lineage back to the old system's cell (`members!D5`).
4. **Commit whole**: a member, their membership, address and payments load together or not at all,
   as aggregates do today.
5. **Load** through the target named by the workspace (SQL Server today), with no C# bindings: the
   mapping's targets are the binding.

## Checks the package gets for free, from the new system's schema

Before anything runs, the mapping is checked against the database's own schema:

- a required target column that nothing fills, or a target column that does not exist;
- a value whose type cannot go in its column (a Date into an `int`), or text longer than the column;
- a reference (`people(memberNo)`) whose foreign key does not match;
- a source column nothing uses: not an error, but shown, because it is often a missed mapping.

## The mapping workbench

Exchange's own app, served locally by the CLI (`wayfinder-exchange workbench onboarding.yaml`), so the
extract, which holds personal data, never leaves the machine and git stays the way people share
work. A shared, hosted version can follow if teams need one. It shows the same three files as one.
It reads and writes the YAML, so git still records every change, and every change re-runs the
package over the extract so its effect is immediate.

```text
┌ juggling-club v2 ───────────────────────── run 14: passed · 10 people · 4 checks ✓ ─┐
│ Sources            Targets               Checks               Issues (0)               │
│ members   10 ──┬─► people        10      ✓ Members in OldClub          10 / 10        │
│ addresses 10 ──┼─► memberships   10      ✓ Subscriptions received  495.00 / 495.00    │
│ payments  12 ──┴─► addresses     10      ✓ Subscriptions by month    2 of 2 months    │
│                    payments      12      ✓ Dev's corrected date of birth              │
├ people ──────────────────────────────────────────────────────────────────────────────┤
│ column          filled by              from members      sample: JC0001 → people      │
│ club_id *       clubId                 (constant)        42                           │
│ member_number * memberNo               Member No         JC0001                       │
│ first_name *    trim(firstName)        First Name        "Ada" → Ada                  │
│ date_of_birth * dateOfBirth            Date of Birth     03/05/1990 → 1990-05-03      │
│ email           lower(trim(email))     Email             ada.fenwick@example.org      │
│ ⚠ phone         (nothing)                                not required                 │
│ unused source columns: none                                                           │
└───────────────────────────────────────────────────────────────────────────────────────┘
```

- **Overview:** sources flowing into targets with row counts, and the last run's checks.
- **A target table:** each column, what fills it, from which source column, and a few sample rows
  before and after (masked when the extract holds personal data). Required columns nothing fills are
  flagged.
- **Checks:** every control, reconciliation and example, passed or not, and how it moved since the
  last run.
- **Issues:** rows that would not load, grouped by code, each with its source cell. From an issue you
  can change the mapping, add an override (with its reason), or turn the row into an example.
- **History:** the runs, and the difference between any two.

## Humans and agents alike

Every workbench action is also an MCP tool, working on the same package, with values masked by
default:

| Workbench | MCP tool |
|---|---|
| See the extract | `profile_extract`: every file's columns and value kinds, and the joins between files |
| See the new system | `inspect_target_schema`: tables, columns, types, required, foreign keys |
| Propose a mapping | `suggest_target_mapping`: candidate source columns and transforms for each target column, from names, types and sample values |
| Change a mapping | `set_target_column`, `set_source_column`, `add_lookup` |
| Add a check | `add_check` (rule, control, reconciliation, example, after-load) |
| Fix a value | `add_override`, with its reason |
| Run and read the result | `run_package`, `explain_row` (lineage of one value), `compare_runs` |

An agent's first draft is a complete package: the people at the workbench review it the way they
would review a colleague's, and their changes and the agent's land in the same YAML.

## Exchange and Wayfinder

Onboarding is data work, not service design: an analyst and an agent iterating on a mapping until it
is reproducible. It needs none of Wayfinder's service runtime. So Exchange becomes a **sibling** of
Wayfinder rather than an extension of it:

- **Exchange stands alone:** workspaces and packages, the engine, the CLI, the workbench, MCP tools and
  targets. It keeps the family's name and engineering standards.
- **The calculation language moves into its own package** (for example `Wayfinder.Calculations`),
  which both Wayfinder and Exchange depend on. It is already self-contained (its own namespace, no
  framework dependency, golden fixtures shared with the JavaScript runtime). Exchange's core already
  depends only on the light `Wayfinder` package, so this waits until the package format settles.
- **Wayfinder becomes an optional adapter.** `Wayfinder.Exchange.SupportSystem` and the reference app
  stay, for recurring feeds and for handing the stubborn residue of bad rows to the business through
  Wayfinder's bulk data review.

## Decisions

1. **Three files, split by reuse:** source profile, mapping, onboarding, in a workspace.
2. **Exchange is a sibling of Wayfinder:** standalone, with the calculation language in its own package
   later and Wayfinder as an optional adapter.
3. **The workbench is Exchange's own local app**, served by the CLI.
4. **Ids are stated per target table:** generated, allocated (deterministic GUID), expression, or none.

## How we get there from today

Most of the engine stays: readers, types and formats, lookups, the calculation language, overrides,
row lineage, aggregates, deterministic runs, run records, the SQL Server target.

1. **Workspace and file formats:** source profile, mapping and onboarding. Today's mapping blueprint
   is roughly the source profile; its derived values move into target expressions.
2. **Target projection** in the runner: fill target rows from source rows, resolve ids and references,
   order tables by their references, check rules on target rows, and build the commit plan per table.
3. **Schema checks** against the database, and the SQL Server target bound from the mapping.
4. **Load** the juggling club into a scratch database: the first point where it can be judged against
   a real extract.
5. **Checks:** grouped reconciliation, examples, after-load checks, comparing runs.
6. **Workbench.**
7. **MCP tools** at workspace level.
8. **Split out the calculation language** and reshape the docs, projects and brief around Exchange as
   a sibling.

## Open questions

1. **After-load SQL.** Is raw SQL in an onboarding acceptable for after-load checks, or should those be
   expressed some other way?
2. **Wayfinder's bulk review** for onboarding: still wanted for the residue of bad rows, or only for
   recurring feeds?
