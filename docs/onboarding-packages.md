# Onboarding packages

An onboarding package is the script that turns an incumbent system's extract into the host's data.
It is a folder kept in version control, so its history is the audit of how the mapping evolved and
why. The worked example is [juggling-club](examples/juggling-club/): a club moving its members,
addresses and subscription payments off an old system called OldClub.

```text
juggling-club/
  onboarding.yaml     which files, which blueprint, the overrides, the control totals
  mapping.yaml        the mapping blueprint
  extract/            the incumbent's files
  runs/               run records, written by `run --out`
```

```bash
dotnet run --project src/Wayfinder.Exchange.Cli -- run docs/examples/juggling-club/onboarding.yaml --out runs/1
```

## `onboarding.yaml`

```yaml
key: juggling-club
version: 1
files:                          # source name: file, relative to this folder
  members: extract/members.csv
  addresses: extract/addresses.csv
  payments: extract/payments.csv
blueprint: mapping.yaml
overrides:
  - recordSet: members
    key: JC0004                 # the row's business key: its record set's rowKey, as the extract has it
    column: dateOfBirth
    value: 14/02/1987           # the raw value to use, as the extract would write it
    reason: OldClub holds the year as 1887. The membership form says 1987; confirmed by the club secretary.
    by: data.officer
    on: 2026-11-30
controls:
  - name: Members in OldClub
    recordSet: members
    rows: 10
  - name: Subscriptions received
    recordSet: payments
    sum: amount
    total: 495.00
```

- **Files** are the extract, CSV or TSV, one flat table each. A record set reads a file by naming it as
  its `source.sheet`, so relationships between files work as they do between a workbook's sheets, and
  a cell reads `members!C5`. Every path stays inside the package's folder.
- **Overrides** fix a value the incumbent holds wrongly, by decision rather than by rule. Each is
  keyed by business key, not row position, so it still applies to a fresh or re-sorted extract. It is
  applied to the raw value before mapping, like a person's correction, and the row's lineage names who
  decided it and when. Prefer a rule or transform in the blueprint when the same mistake recurs.
- **Controls** are the incumbent's own figures: a count of rows, or the sum of a column or derived
  value. They are reconciled against the records a load would write.

## The loop

1. Run the package. The first run of the example, without overrides, holds three members and reports
   why (`BORN_BEFORE_1900`, `UNMAPPED_CODE`, `INVALID_DECIMAL`), and every control shows how far off it is.
2. For each problem, change the blueprint (a format, a lookup, a rule, a transform) or add an override
   with its reason. Commit the change.
3. Run again until the run passes: the batch completed, every override applied, every control
   reconciled. Rows needing attention do not fail a run on their own; the controls show whether what
   would load is what the incumbent holds.

## Run records

`run --out <folder>` writes `result.json`, every row with its values, issues and lineage, and
`run.json`, the run record:

- what went in: the package's key, version and hash, the blueprint's key, version and hash, each
  file's hash, and the extract's hash;
- when it ran;
- what came out: the status, the counts, rows per record set and how many would load, issues by code,
  how many overrides applied, any that could not, and each control's expected, actual and difference;
- `passed`.

The same package, blueprint and extract always give the same `result.json` and, apart from `ranAt`,
the same `run.json`. The CLI exits 0 only when the run passed.

## Codes

| Code | When | Meaning |
|---|---|---|
| `PACKAGE_KEY_MISSING`, `PACKAGE_VERSION_INVALID`, `PACKAGE_FILES_MISSING` | Before running | The package needs a key, a version from 1 and at least one file. |
| `PACKAGE_SOURCE_UNKNOWN` | Before running | A record set reads a source that is not one of the package's files. |
| `OVERRIDE_RECORD_SET_UNKNOWN`, `OVERRIDE_COLUMN_UNKNOWN` | Before running | An override names a record set or column the blueprint does not have. |
| `OVERRIDE_RECORD_SET_UNKEYED` | Before running | The record set has no `rowKey`, so an override cannot find its row. |
| `OVERRIDE_KEY_MISSING`, `OVERRIDE_REASON_MISSING`, `OVERRIDE_DATE_INVALID` | Before running | An override needs a key, a reason, who decided it, and the date as `yyyy-MM-dd`. |
| `CONTROL_RECORD_SET_UNKNOWN`, `CONTROL_INVALID`, `CONTROL_COLUMN_UNKNOWN` | Before running | A control needs a record set the blueprint has, a name, and either `rows`, or `sum` (a Decimal or Integer column, or a derived value) and `total`. |
| `OVERRIDE_KEY_NOT_FOUND`, `OVERRIDE_KEY_AMBIGUOUS` | In the run record | No row, or more than one, has the override's business key. The run does not pass. |
| `PACKAGE_PATH_OUTSIDE` | Reading | A path in the package points outside its folder. |
| `EXTRACT_FILE_NOT_FLAT`, `UNSUPPORTED_FILE_TYPE` | Reading | An extract file is one flat CSV or TSV table. |
