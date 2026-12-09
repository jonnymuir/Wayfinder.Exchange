# The SQL Server target

`Wayfinder.Exchange.SqlServer` loads an onboarding run into the new system's SQL Server database. It is
bound by the mapping alone, with no C# configuration: each target table is the database table of the same
name, found again by its key. `run --target-env <VARIABLE> [--load]` uses it, as
[onboarding](onboarding.md#checking-against-the-new-system-and-loading) describes, and a host can call
`OnboardingLoad.Apply(run, connectionString, load, at)` itself.

## How a load is written

Everything happens in one serializable transaction, so a load is all or nothing.

1. **Staging.** Each table's rows are bulk copied, 50,000 at a time, into a temporary table with the
   database table's own column types, so a value that does not fit fails here, not halfway through a
   merge. The rows are read as they are copied, so a table of any size is never held in memory.
2. **Foreign keys.** A reference to a table whose ids the database generates is looked up in the
   database, by joining the staged rows to the referenced table: the referenced row's key must match
   exactly, character for character, and its id is written instead. A value with no match is a problem,
   and its row is left out; it is never written as a null. An allocated or computed id is written as it
   is.
3. **Merge.** Each staged row is found by its table's key. New rows are inserted, changed rows updated,
   and unchanged rows left alone.
4. **After-load checks** run against the tables as the load left them, each inside a savepoint that is
   always rolled back.
5. **Audit.** `exchange.batch` gets one row per load: its lineage (the mapping's key, version and hash,
   and the extract's hash), a hash of what it wrote, its receipt, and the run record of the run that
   loaded it (`run_record`), which names the Exchange version and the workspace's commit. `exchange.row_lineage` gets one row
   per record inserted (`I`) or updated (`U`), with its source row and the overrides applied to it,
   written from the staged rows. Both tables are created the first time a load runs.

No statement or bulk copy has a timeout, so a large load is never abandoned partway. A dry run does all
of this and rolls it back, so what it reports, including any problem, is exactly what a load would do.

## Loading again

The same onboarding, mapping, source profile and extract always make the same batch, and a batch is
loaded once: loading it again writes nothing and returns the first receipt. Loading different records
under a batch already loaded is refused.

## Problems

A problem stops the whole load.

| Code | Meaning |
|---|---|
| `TARGET_FOREIGN_KEY_NOT_FOUND` | A reference's key matches no row in the referenced table. |
| `TARGET_RECORD_SET_UNBOUND` | The load has rows for a table the mapping does not bind. |
| `TARGET_BATCH_ALREADY_COMMITTED` | The batch was already loaded with different records. |

## Testing

The integration tests run against a real SQL Server in a container (Testcontainers), so running the test
suite needs Docker.
