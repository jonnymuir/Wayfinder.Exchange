# Proposal: a target-shaped onboarding package and a mapping workbench

Status: proposal, for discussion. Nothing here is built yet.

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

## Three layers, one package

| Layer | What it says | Who reads it |
|---|---|---|
| **Sources** | The extract as it is: each file's columns, how to read them (types, formats, codes), each file's business key, and how files join | Whoever is working out the old system's data |
| **Targets** | The new system's tables, column by column: what fills each one (a source column, an expression, a lookup, a constant). A table can draw on several files; a file can feed several tables | Everyone: this is the mapping |
| **Checks** | What proves it worked: validations, control totals, grouped reconciliation, worked examples, checks against the loaded database | Whoever signs it off |

Plus, as today, **overrides**: a value the old system holds wrongly, fixed by decision, keyed by
business key, with who and why.

## The juggling club, target shaped

The new system's tables, as read from its database:

```text
people       (id identity, club_id, member_number, first_name, last_name, date_of_birth, email, source_system, source_key)
memberships  (id identity, person_id -> people.id, grade, joined_on, status)
addresses    (id identity, person_id -> people.id, line1, town, postcode)
payments     (id identity, person_id -> people.id, receipt_number, paid_on, amount, method)
```

The package:

```yaml
key: juggling-club
version: 2
title: Onboarding the juggling club from OldClub

constants:
  clubId: 42
  sourceSystem: OldClub

# ---- Sources: the extract as it is -------------------------------------------------
sources:
  members:
    file: extract/members.csv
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
    file: extract/addresses.csv
    belongsTo: { members: memberNo }        # every address row joins one member
    columns:
      memberNo: { header: Member No }
      line1:    { header: Address Line 1 }
      town:     { header: Town }
      postcode: { header: Postcode }
  payments:
    file: extract/payments.csv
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

# ---- Targets: the new system, column by column ---------------------------------------
targets:
  people:
    from: members                     # one people row per members row
    key: member_number                # how a re-run finds the row again
    columns:
      club_id:       clubId
      member_number: memberNo
      first_name:    trim(firstName)
      last_name:     trim(surname)
      date_of_birth: dateOfBirth
      email:         lower(trim(email))
      source_system: sourceSystem
      source_key:    memberNo
  memberships:
    from: members                     # a second table from the same file
    key: person_id
    columns:
      person_id: people(memberNo)     # the id of the people row this member became
      grade:     grade
      joined_on: joined
      status:    "'Active'"
  addresses:
    from: addresses
    key: person_id
    columns:
      person_id: people(memberNo)
      line1:     line1
      town:      town
      postcode:  upper(trim(postcode))
  payments:
    from: payments
    key: receipt_number
    columns:
      person_id:      people(memberNo)
      receipt_number: receiptNo
      paid_on:        paidOn
      amount:         amount
      method:         method

# ---- Checks: what proves it worked ----------------------------------------------------
checks:
  rules:
    - { on: people, code: BORN_BEFORE_1900, assert: "date_of_birth >= date(1900, 1, 1)",
        message: A date of birth before 1900 is almost certainly a mistyped year. }
    - { on: memberships, code: JOINED_BEFORE_BORN, assert: "joined_on > people.date_of_birth" }
    - { on: payments, code: AMOUNT_NOT_POSITIVE, assert: "amount > 0" }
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

overrides:
  - { source: members, key: JC0004, column: dateOfBirth, value: 14/02/1987, by: data.officer, on: 2026-11-30,
      reason: OldClub holds the year as 1887. The membership form says 1987; confirmed by the club secretary. }
```

### What the engine does with it

1. **Read and type the sources**, exactly as today: cell coordinates, types, formats and lookups, with
   no silent coercion and every problem tied to its cell. Overrides are applied by business key first.
2. **Fill each target row** from its `from` source row (and the rows it belongs to), evaluating each
   column's expression in Wayfinder's calculation language. `people(memberNo)` is a reference to
   another target's row: the engine orders the tables (people before memberships, addresses and
   payments) and the database supplies the id at load.
3. **Check** rules on target rows. A failure is reported in the new system's terms ("people
   date_of_birth before 1900") with lineage back to the old system's cell (`members!D5`).
4. **Commit whole**: a member, their membership, address and payments load together or not at all,
   as aggregates do today.
5. **Load** through the target named by the package (SQL Server today), with no C# bindings: the
   targets section is the binding.

### Checks the package gets for free, from the new system's schema

Before anything runs, the package is checked against the database's own schema:

- a required target column that nothing fills, or a target column that does not exist;
- a value whose type cannot go in its column (a Date into an `int`), or text longer than the column;
- a reference (`people(memberNo)`) whose foreign key does not match;
- a source column nothing uses: not an error, but shown, because it is often a missed mapping.

## The mapping workbench

A local page, started with `wayfinder-exchange workbench onboarding.yaml`, that shows the same package.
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

## How we get there from today

Most of the engine stays: readers, types and formats, lookups, the calculation language, overrides,
row lineage, aggregates, deterministic runs, run records, the SQL Server target.

1. **Package format.** Sources, targets and checks in `onboarding.yaml`. Today's mapping blueprint
   is roughly the sources layer; its derived values move into target expressions.
2. **Target projection** in the runner: fill target rows from source rows, order tables by their
   references, check rules on target rows, and build the commit plan per target table.
3. **Schema checks** against the database, and the SQL target bound from the package.
4. **Checks:** grouped reconciliation, examples, after-load checks, and comparing runs.
5. **Workbench**, reading and writing the package.
6. **MCP tools** at package level.

Steps 1 to 3 rebuild the juggling club in this shape and load it into a scratch database, which is
the first point where it can be judged against a real extract.

## Questions

1. **One file or several?** One `onboarding.yaml` reads top to bottom, but a large migration might
   be easier as `sources.yaml`, `targets.yaml` and `checks.yaml` in the package folder.
2. **Where the workbench lives.** A local page the CLI serves (simplest, works offline, no data
   leaves the machine), or part of a Wayfinder host so a team shares it?
3. **Ids.** Does the new system generate its own ids (identity columns), as assumed here, or does
   the package need to allocate them?
4. **After-load SQL.** Is raw SQL in the package acceptable for after-load checks, or should those be
   expressed some other way?
5. **Wayfinder's bulk review** stays available for handing the stubborn residue of bad rows to the
   business. Is that still wanted for onboarding, or only for recurring feeds?
