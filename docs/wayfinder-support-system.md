# Exchange as a Wayfinder support system

`Wayfinder.Exchange.SupportSystem` runs Exchange inside a Wayfinder host, as a support system: the
Support Systems lane of the service blueprint. A service blueprint sends it an uploaded file; Exchange
checks every row, people review only the rows that need attention in Wayfinder's
[bulk data review](https://github.com/jonnymuir/Wayfinder/blob/main/docs/guides/bulk-data-review.md),
Exchange checks the file again with their corrections, and the clean records are committed to a
target. The worked example is [contributions-batch.yaml](examples/contributions/contributions-batch.yaml),
which uses the [monthly-contributions](examples/contributions/contributions.yaml) mapping blueprint,
and the test suite runs it end to end through the real Wayfinder engine.

## Registering it

```csharp
builder.Services.AddExchangeSupportSystem([File.ReadAllText("mapping-blueprints/contributions.yaml")]);
```

Call it at startup, before the engine reads any service blueprint, because Wayfinder's support system
registry freezes on first read. The host registers Wayfinder's `IServiceRequestFileStorage`, and an
`IBulkDatasetStore` so a replay can read people's corrections. Exchange commits to the host's
`IExchangeTarget`, an `InMemoryExchangeTarget` unless the host registers its own, and uses any
`CalculationFunctionRegistry` the host registered for function packs.

## Capabilities

Each published mapping blueprint gets two capabilities on the `wayfinder-exchange` support system:

| Capability | What it does | Outcomes |
|---|---|---|
| `simulate-{key}` | Checks the file, with any corrections, and returns each record set's rows for review | `simulated`, or `rejected` when the file as a whole cannot be checked |
| `commit-{key}` | Checks the file again with every correction and commits its whole aggregates to the target | `committed`, or `rejected` |

Both take the same inputs: `file`, the file-upload field, and for each record set
`{recordSet}Dataset`, the id of the bulk dataset its review produced. Bind that to the
`datasetIdField` of the record set's `bulk-dataset-ingest` action; it is blank on the first round.

`simulate-{key}` writes `{recordSet}ResponseFile` for each record set, plus `batchIssues`,
`committableAggregates`, `heldAggregates`, and the diff a commit would make: `pendingInserts`,
`pendingUpdates` and `pendingRemovals`. `commit-{key}` writes `committedBatchId`, `committedRecords`,
`insertedRecords`, `updatedRecords`, `removedRecords` and `heldAggregates`. A blueprint can show any of
them in a `stat-group`.

## The review file

Each `{recordSet}ResponseFile` is a CSV in the shape `bulk-dataset-ingest` reads. Declare these
columns on the ingest action:

| Column | Role | What it holds |
|---|---|---|
| `rowKey` | `RowKey` | The row's source coordinate (`R6`, or `Members!R6` in a workbook) |
| each blueprint column key | `Data`, `editable: true` | The cell's raw source text, with corrections applied |
| `errors` | `ResponseError` | The row's errors, each with its column's header |
| `warnings` | `ResponseWarning` | The row's warnings; a held row says it waits for other rows |
| `appliedCorrections` | `Ignored`, `visible: false` | The corrections already applied, with who made them |

A blueprint's own column keys may not use these names.

## Replays keep every correction and who made it

The source file is never changed. On each round Exchange reads the uploaded file again, overlays the
corrections, and runs the same mapping blueprint version. It reads the corrections from the latest
review dataset: those earlier rounds applied, carried in `appliedCorrections`, overridden by any cell a
person has changed since. Each committed row lists its corrections, with who made each one and when.

## Writing the service blueprint

Follow [contributions-batch.yaml](examples/contributions/contributions-batch.yaml):

- An upload stage, then a split gateway that sends the work both to a join and to an automation-queue
  stage carrying the `support-system-call`. The join releases on the call's outcome:
  `simulated` to the review stage, `rejected` to a stage that shows `batchIssues`.
- The review stage carries one `bulk-dataset-ingest` and one `bulk-data-review` per record set, a route
  back through the split to check again, and a commit route gated on every error count and dirty count
  being zero. Declare those counts as `source: service` calculation fields so `showWhen` can read them.
- Give the people's queue `assignmentPolicy: assign-to-initiator`, so the person who uploads the file
  owns it and can act on it straight away.
