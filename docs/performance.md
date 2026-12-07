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
| 20,000 members, every tenth held | 480,000 | 3.5s | 230MB |
| 40,000 members, 8 files | 960,000 | 5.6s | 420MB |
| 100,000 members, 13 files, 60 payments each | 10,200,000 | 47s | 1.0GB |
| 300,000 members, 13 files, 24 payments each | 13,800,000 | 68s | 1.0GB |

The time a run takes grows in step with its rows, whether they pass or fail. That is about 5
microseconds a row on one core. The work that depends on other rows is done through indexes
rather than by scanning every row:
- A child row finds its parent.
- An aggregate is held when it has an error.
- An override finds its row by business key.
- A correction finds its cell.
- A target column is resolved as a reference or as an expression.

## How a large run is held

The CLI's `run` keeps its rows on disk, not in memory. Each file is read a row at a time, and each
row is decided and written to a file, then let go. A run holds in memory only what other rows look
up:
- **Parent rows:** for each file that others belong to, each key with what a child row reads from its
  parent row. In practice that is the member rows.
- **Referenced target rows:** for each table that others reference, each target row it made, such as
  `people` for `people(memberNo)`.
- **Business keys:** the keys of each keyed file, to find rows that share one. Past 2,000,000 keys
  in a file, they move to bucket files on disk, so even a keyed file of any length is checked in
  bounded memory.
- **Held aggregates:** the aggregates held, and for each, how many rows hold it.

Some things are only known once every file has been read: a key that a later row shares, and an
aggregate held by an error in a later file. They are applied as the rows are read back. The result
and run record are exactly those of a run held in memory, byte for byte, and a test checks this on
an extract with duplicate keys, orphans, ambiguous parents and held aggregates. `result.json` is
written a row at a time too: 480,000 rows make a 440MB file.

So memory grows with the members and the rows other rows look up, not with the history rows: the
last two runs above both peak at 1.0GB.

The rows are kept in a new folder in the system's temporary folder, readable only by the user
running the CLI. They are the extract's own data, so they stay on that machine, and the folder is
removed when the run ends.

A load into SQL Server reads the rows a run would write table by table, staging them 50,000 at a time
and looking up foreign keys in the database ([SQL Server target](sql-server-target.md#how-a-commit-is-written)).
Loading the 1,000,000 target rows of the 960,000-row extract peaked at 410MB in the CLI.

`compare` reads both runs' `result.json` a row at a time. Each target row goes to one of a number of
bucket files by its table and key, and the buckets are compared one at a time. Comparing two 220MB
results with 322 changed rows peaked at 155MB, where reading them whole took 6.2GB.

The [workbench](workbench.md#a-large-extract) and the [MCP tools](mcp-authoring.md) run in memory,
so an extract over 20MB runs there as a sample of its members, taken once and kept until the files
change.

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
