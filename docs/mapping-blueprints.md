# Mapping blueprints

A mapping blueprint says how one kind of source file maps into a target: which sheets hold which
record sets, what each column means, how values are checked, and how rows relate. This is the
reference for writing one, by hand or with an agent. There are two worked examples, and the test
suite checks that each gives exactly its committed result:

- [examples/contributions](examples/contributions/contributions.yaml): one CSV record set, with a
  code lookup, derived values and rules ([result](examples/contributions/expected-result.json)).
- [examples/membership](examples/membership/membership.yaml): a two-sheet workbook of members and
  their salary history, linked as parent and child, so a member and their salaries commit together
  or not at all ([result](examples/membership/expected-result.json)). The workbook is built by the
  test suite from [Members.csv](examples/membership/Members.csv) and
  [Salaries.csv](examples/membership/Salaries.csv), one file per sheet, so the example stays
  readable text.

## Running one

```bash
wayfinder-exchange validate blueprint.yaml
wayfinder-exchange simulate source.xlsx blueprint.yaml --out result.json
```

`simulate` reads `.csv`, `.tsv` and `.xlsx`, decides every row and writes nothing anywhere except
the result. It exits 0 when the batch completed (rows needing attention are a normal outcome),
1 when the blueprint is invalid, the file cannot be read or the batch is rejected, and 2 for a
usage mistake.

## Shape

```yaml
key: member-onboarding       # stable identifier
version: 3                   # whole number, 1 or more; bump it when the rules change
title: Member onboarding     # optional
lookups:
  genderCode:
    values: { M: Male, F: Female }
requires:                    # optional: function packs the expressions call
  - { pack: uk, version: 1 }
recordSets:
  - key: members
    source: { sheet: Members, headerRow: 2 }
    rowKey: memberRef
    minRows: 1
    maxRows: 50000
    columns: [...]
    derived: [...]
    rules: [...]
  - key: salaries
    source: { sheet: Salary history }
    parent: { recordSet: members, on: memberRef }
    columns: [...]
```

### Record sets

| Field | Meaning |
|---|---|
| `key` | The record set's name in results and messages. |
| `source.sheet` | The worksheet to read. Omit it for a CSV file. Each sheet is read by one record set. |
| `source.headerRow` | The 1-based row holding the headers (default 1). Rows above it, such as title banners, are ignored, and data starts on the next row. Fully blank rows are skipped. |
| `rowKey` | The column holding the business key. Blank or duplicate keys are errors. Required on a record set that is a parent. |
| `parent` | Makes this a child record set: `recordSet` names the parent (declared earlier) and `on` the column here that matches the parent's `rowKey`. |
| `minRows`, `maxRows` | Batch bounds. A count outside them rejects the batch. |

### Columns

| Field | Meaning |
|---|---|
| `key` | The name expressions, rules and the result use. |
| `header` | The exact source header. Matching is ordinal after trimming surrounding spaces. A missing or repeated header rejects the batch. |
| `type` | `Text` (default), `Integer`, `Decimal`, `Boolean` or `Date`. |
| `required` | A blank value (empty or only spaces) is an error. A blank optional value is null. |
| `formats` | For `Date`: the exact formats accepted, in .NET custom format syntax with the invariant culture, such as `dd/MM/yyyy`. `excel-serial` accepts a workbook's stored day number. |
| `pattern` | A regular expression the raw value must match, checked before anything else. Anchor it (`^...$`) to match the whole value. |
| `lookup` | Translates the raw value through a named lookup before typing. |
| `onUnmapped` | What an unknown code does: `Quarantine` (default) makes the row an error, `Default` uses `default` and adds a warning, `Fail` rejects the batch. |
| `default` | The value `onUnmapped: Default` uses. |

Typing never guesses. Integers are digits with an optional minus sign. Decimals use a full stop
and no separators or symbols (`1,000` and `£12` are errors). Booleans are `true` or `false` in any
case (map `Y`/`N` with a lookup). A date that reads differently under two declared formats, such
as `03/04/2026` under `dd/MM/yyyy` and `MM/dd/yyyy`, is `AMBIGUOUS_DATE`. Surrounding spaces are
ignored for every type except `Text`, which is kept exactly.

A workbook number is read as stored. A value Excel stored as `4.2000000000000002` types as exactly
that, so round it in a derived value if the target needs fewer places.

### Derived values and rules

```yaml
derived:
  - key: annualSalary
    expression: monthlySalary * 12
rules:
  - code: SALARY_TOO_LOW
    assert: annualSalary >= 1000
    message: The annual salary is below the scheme minimum.
    severity: Error          # or Warning
```

Expressions are [Wayfinder's calculation language](https://github.com/jonnymuir/Wayfinder/blob/main/docs/guides/calculation-language.md):
decimal arithmetic, comparisons, `and`/`or`/`not`, and functions for numbers (`round`, `min`,
`if`), text (`trim`, `upper`, `padLeft`, `concat`, `number`, `text`), dates (`date`, `addMonths`,
`wholeYearsBetween`) and blanks (`isBlank`, `coalesce`). Quote an expression that contains a comma,
because YAML reads an unquoted comma inside `{ }` as a separator: `expression: 'round(pay / 12, 2)'`.

- An expression reads the row's columns, earlier derived values, and in a child record set the
  parent row's values as `parent.<key>`.
- A derived value is computed in declaration order. A rule must evaluate to `true`; otherwise the
  row gets the rule's `code` and `message` at its `severity`.
- **Blank values propagate.** If anything an expression reads is blank, a derived value is blank and
  a rule is not applied. Use `required` to insist on a value. An expression that calls `isBlank` or
  `coalesce` handles blanks itself, so it runs with a blank value as nothing:
  `coalesce(preferredName, firstName)`, or a rule `not isBlank(reference)`.
- An expression that fails, such as a division by zero, gives `EXPRESSION_FAILED` on the row.
- A date column is a date in expressions, so rules can compare dates and derive new ones:
  `joined >= date(2000, 1, 1)`, `addMonths(joined, 6)`.
- The blueprint's `lookups` are code tables too: `lookup(genderCode, code)` translates a code in an
  expression. A code not in the lookup fails the expression.
- **Function packs.** A host can install packs of domain functions, called by namespaced name,
  such as `uk.isNino(nino)`. List each pack the expressions call under `requires`. The host passes
  its packs to the simulator (`BatchSimulator.Simulate(yaml, snapshot, registry)`), and validation
  fails if it lacks a required pack. The command line has only the built-in functions.

## Aggregates

A root row and all its descendants form an aggregate, which commits whole or not at all. Any error
in an aggregate holds every row in it: rows with no problem of their own get the status `Held`, and
the root row gets an `AGGREGATE_HELD` warning naming what is holding it. A child whose parent does
not exist is `ORPHAN_ROW`, and belongs to no aggregate.

## The result

Each row in the result has:

| Field | Meaning |
|---|---|
| `rowKey` | The row's source coordinate, such as `Members!R12` (`R12` for CSV). Stable across correction rounds. |
| `status` | `Clean`, `Warning`, `Error` or `Held`. |
| `aggregateKey` | The `rowKey` of the root row it commits with. |
| `values` | Typed values in column order, then derived values. Dates are `yyyy-MM-dd`. |
| `issues` | Each with a `code`, `severity`, `message` and, where there is one, the `column`, `cell` (such as `Members!C12`) and `rawValue`. |

The result also carries the blueprint key, version and SHA-256, and the source file's SHA-256, so
it names exactly which rules ran over exactly which file. The same file and blueprint always give
a byte-identical result.

## Corrections and committing

A person fixes a failing row in review; the fix is a **correction** to one source cell, with who
made it and when (`SourceCorrection`). The source file is never changed. A replay overlays every
correction on the original cells and runs the same blueprint again
(`BatchSimulator.Simulate(yaml, snapshot, corrections: corrections)`), and each row lists the
corrections applied to it, so lineage names the person behind every corrected value.

A commit writes only whole aggregates that can commit. `CommitPlan.From(blueprint, result)` lists
the records to write, keyed for the target: a record set with a `rowKey` by that value, and a child
record set without one by its parent's key and its position (`M000001/2`), so a target replaces a
parent's children as a set. A target (`IExchangeTarget`) reports the **diff** a commit would make,
rows inserted, updated, unchanged and removed, without writing anything, and commits the plan with
the batch's lineage on every row. `InMemoryExchangeTarget` is the mock a reference app commits to
before a real database is bound.

## Issue codes

| Code | Level | Meaning |
|---|---|---|
| `SHEET_MISSING`, `HEADER_NOT_FOUND`, `HEADER_REPEATED` | Batch | The file does not match the blueprint's source fingerprint. |
| `ROW_COUNT_OUT_OF_RANGE` | Batch | A record set has fewer than `minRows` or more than `maxRows` rows. |
| `UNMAPPED_CODE` | Batch | A code was not in a lookup whose `onUnmapped` is `Fail`. |
| `CORRECTION_NOT_APPLIED` | Batch | A correction names a row or column the batch does not have, so it could not be applied. |
| `REQUIRED_MISSING` | Row | A required value is blank. |
| `PATTERN_MISMATCH` | Row | The raw value does not match the column's pattern. |
| `UNMAPPED_CODE` | Row | The raw value is not in the column's lookup. |
| `LOOKUP_DEFAULTED` | Row, warning | The lookup's default was used. |
| `INVALID_INTEGER`, `INVALID_DECIMAL`, `INVALID_BOOLEAN`, `INVALID_DATE` | Row | The value does not fit its type exactly. |
| `AMBIGUOUS_DATE` | Row | The value reads as different dates under the declared formats. |
| `FORMULA_VALUE` | Row, warning | A workbook formula's cached value was used. |
| `CELL_ERROR` | Row | A workbook cell holds an error such as `#N/A`. |
| `EXPRESSION_FAILED` | Row | A derived value or rule could not be evaluated. |
| `ROW_KEY_MISSING`, `DUPLICATE_KEY` | Row | The business key is blank, or shared with another row. |
| `ORPHAN_ROW`, `AMBIGUOUS_PARENT` | Row | A child has no parent, or more than one. |
| `AGGREGATE_HELD` | Row, warning | Another row in this aggregate has an error. |
| A rule's own `code` | Row | The rule's assertion was false. |

Reading the file can also fail outright, before any of this: `FILE_TOO_LARGE`, `TOO_MANY_ROWS`,
`TOO_MANY_COLUMNS`, `CELL_TOO_LONG`, `INVALID_ENCODING`, `UNTERMINATED_QUOTE`, `TEXT_AFTER_QUOTE`,
`NOT_A_WORKBOOK`, `ARCHIVE_TOO_LARGE`, `ARCHIVE_TOO_COMPLEX` and `BROKEN_SHARED_STRING`.

An onboarding package has its own codes, for its overrides and control totals; they are listed in
[onboarding packages](onboarding-packages.md#codes).

A target can also refuse records, such as a foreign key it cannot find. Those codes start with
`TARGET_`, show on the review page as batch issues, and stop a commit; the SQL Server target's are
listed in [the SQL Server target](sql-server-target.md#problems).

### Blueprint validation codes

`validate`, and `simulate` before it reads anything, report every problem with the blueprint itself
in one pass, each with the path to the part of the blueprint it concerns.

| Code | Meaning |
|---|---|
| `KEY_MISSING`, `VERSION_INVALID`, `NO_RECORD_SETS` | The blueprint needs a key, a version of 1 or more, and a record set. |
| `RECORD_SET_KEY_MISSING`, `DUPLICATE_RECORD_SET`, `DUPLICATE_SOURCE_SHEET` | Each record set needs its own key and its own sheet. |
| `HEADER_ROW_INVALID`, `ROW_BOUNDS_INVALID` | `headerRow` must be 1 or more; `minRows` and `maxRows` must make sense. |
| `UNKNOWN_ROW_KEY` | `rowKey` names no column. |
| `NO_COLUMNS`, `COLUMN_KEY_MISSING`, `DUPLICATE_COLUMN_KEY`, `COLUMN_HEADER_MISSING`, `DUPLICATE_COLUMN_HEADER` | Each column needs its own key and its own source header. |
| `DATE_FORMATS_MISSING` | A date column must list the formats it accepts. |
| `INVALID_PATTERN` | A column's pattern is not a valid regular expression. |
| `UNKNOWN_LOOKUP` | A column, or a `lookup()` in an expression, names no lookup. |
| `DEFAULT_MISSING` | `onUnmapped: Default` needs a `default`. |
| `UNKNOWN_PARENT`, `PARENT_DECLARED_LATER`, `PARENT_WITHOUT_ROW_KEY`, `UNKNOWN_PARENT_COLUMN` | A parent link must name an earlier record set with a `rowKey`, and a column of its own. |
| `DERIVED_KEY_MISSING`, `DUPLICATE_NAME` | Each derived value needs its own key, not a column's or `parent`. |
| `RULE_CODE_MISSING`, `DUPLICATE_RULE_CODE` | Each rule needs its own code. |
| `EXPRESSION_MISSING`, `INVALID_EXPRESSION` | An expression is blank, or does not parse. |
| `UNKNOWN_NAME` | An expression reads a name that is not a column, an earlier derived value or a parent value. |
| `UNKNOWN_FUNCTION` | An expression calls a function this host does not have. |
| `PACK_NOT_REQUIRED` | An expression calls a pack function whose pack is not listed under `requires`. |
| `PACK_UNAVAILABLE` | The blueprint requires a function pack this host does not have, or has at another version. |

## Not yet supported

- **Footer and total rows.** Every non-blank row after the header is data, so a "Total" row at the
  bottom of a sheet is reported as a row with errors.
- **Record types within one sheet** (header, detail and trailer records) and fixed-width files.
- **Merged cells.** A merged range's value is read from its top-left cell only.
- **Header detection.** `headerRow` is always declared. Profiling a file to suggest one arrives with
  the MCP authoring tools.
