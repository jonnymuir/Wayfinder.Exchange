# Performance

How long a run takes and how much memory it needs, how to measure it, and the limits that apply to
an extract.

## Measuring a run

`scripts/generate-scale-extract.mjs` writes a synthetic onboarding workspace, with every value made
up. It has members, an address for each member, payments, and any number of history tables that
belong to each member:

```bash
node scripts/generate-scale-extract.mjs /tmp/scale --members 40000 --payments 12 --tables 5 --rows 2
/usr/bin/time -l dotnet run --project src/Wayfinder.Exchange.Cli -c Release -- run /tmp/scale/onboarding/onboarding.yaml
```

`--error-every 10` gives every tenth member an unknown grade code, so that member's whole aggregate
is held. This exercises the paths taken by failing rows.

## Current figures

These were measured on an Apple M4 Pro with the CLI's `run` and no target database. They cover
reading every file, typing and checking every row, filling every target table, and running the
checks.

| Extract | Rows | Time | Peak memory |
|---|---|---|---|
| 40,000 members, 8 files | 960,000 | 6.7s | 2.5GB |
| 20,000 members, every tenth held | 480,000 | 3.7s | 1.3GB |

The time a run takes grows in step with its rows, whether they pass or fail. That is about 7
microseconds a row on one core. The work that depends on other rows is done through indexes
rather than by scanning every row:
- A child row finds its parent.
- An aggregate is held when it has an error.
- An override finds its row by business key.
- A correction finds its cell.
- A target column is resolved as a reference or as an expression.

Memory also grows in step with the rows, at about 2.6KB a row, because a run holds every source and
target row until it finishes.

## Limits

An onboarding's extract files are the operator's own, not uploads, so a file may have any number of
rows and be any size. Each file is read a row at a time, and read again whenever a run needs its rows,
so the file's text is never held. Its SHA-256 is taken when the workspace is loaded. A file that
changes before a run finishes reading it is refused with `EXTRACT_CHANGED`, so a run record's hashes
always name the bytes it ran on. A cell may be up to 32,767 characters, and a row may have up to 1,000
columns.

A single file read whole, such as a file uploaded to the Wayfinder support system or given to the
single-file MCP tools, may have up to 1,000,000 rows and be up to 100MB. A file over either limit is refused with
`TOO_MANY_ROWS` or `FILE_TOO_LARGE`.

When it loads into SQL Server, a load has no command timeout, so a large staged merge is never
abandoned partway. It is still one transaction, all or nothing.
