# The SQL Server target

`Wayfinder.Exchange.SqlServer` writes committed records to SQL Server tables the host already has.
The host binds each record set to a table; nothing about the target goes in a mapping blueprint.

```csharp
var options = new SqlServerTargetOptions
{
    ConnectionString = connectionString,
    Bindings =
    [
        new SqlTableBinding
        {
            RecordSet = "members",
            Table = "dbo.members",
            KeyColumn = "member_ref",
            Columns = new Dictionary<string, string> { ["memberRef"] = "member_ref", ["nino"] = "nino", ["status"] = "status" },
        },
        new SqlTableBinding
        {
            RecordSet = "salaries",
            Table = "dbo.salaries",
            ParentRecordSet = "members",
            ParentColumn = "member_id",
            SequenceColumn = "seq",
            Columns = new Dictionary<string, string> { ["effectiveFrom"] = "effective_from", ["salary"] = "salary" },
            ForeignKeys = new Dictionary<string, SqlForeignKey> { ["member_id"] = new("dbo.members", "member_ref", "id") },
        },
    ],
};
services.AddExchangeSupportSystem(..., target: new SqlServerExchangeTarget(options));
services.AddSingleton<ITargetSchemaProvider>(new SqlServerTargetSchema(options));
```

## How a commit is written

Everything happens in one serializable transaction, so a commit is all or nothing.

1. **Staging.** Each record set's rows are bulk copied, 50,000 at a time, into a temporary table with
   the bound table's own column types, so a value that does not fit fails here, not halfway through a
   merge. The records are read as they are copied, so a record set of any size is never held in
   memory.
2. **Foreign keys.** A column in `ForeignKeys` is looked up in the database, by joining the staged
   rows to the referenced table: the value from the file must match the referenced table's
   `MatchColumn` exactly, character for character, and its `IdColumn` is written instead. A value with
   no match is a problem, and its row is left out; it is never written as a null.
3. **Merge.** Each staged row is found by its `KeyColumn`, or for a child record set by its parent
   and position. New rows are inserted, changed rows updated, and unchanged rows left alone. A
   parent's children are replaced as a set: a child the file no longer has is removed.
4. **Effective dating.** For a table with `EffectiveFromColumn` and `EffectiveToColumn`, a changed
   row is not updated. The current version (the one whose effective-to is null) is closed on the
   new version's date, and the new version is inserted. The same values from a later date are not a
   new version, and a change dated on or before the current version is refused.
5. **Audit.** `exchange.batch` gets one row per batch: its lineage, a hash of what it wrote, and
   its receipt. `exchange.row_lineage` gets one row per record inserted (`I`) or updated (`U`), with
   its source row and any people's corrections, written from the staged rows. The target creates both
   tables the first time it runs; `AuditSchema` names their schema.

No statement or bulk copy has a timeout, so a large load is never abandoned partway.

`Diff` does all of this and rolls it back, so what a person sees before committing, including any
problem, is exactly what the commit would do.

## Replaying a batch

A batch id is committed once. Committing the same batch again returns the first receipt and writes
nothing. Committing different records under a batch id already used is refused.

## Problems

A problem stops the whole commit. A simulation shows it as a batch issue on the review page; a
commit with one is rejected with the reason.

| Code | Meaning |
|---|---|
| `TARGET_FOREIGN_KEY_NOT_FOUND` | A foreign key's value matches no row in the referenced table. |
| `TARGET_BACKDATED_CHANGE` | A change to an effective-dated row is dated on or before its current version. |
| `TARGET_RECORD_SET_UNBOUND` | The target has no table bound for a record set it was sent. |
| `TARGET_BATCH_ALREADY_COMMITTED` | The batch id was already committed with different records. |

A binding that cannot find its rows again (no key, or a parent without a position) is refused when
the target is created.

## Testing

The integration tests run against a real SQL Server in a container (Testcontainers), so running
the test suite needs Docker.
