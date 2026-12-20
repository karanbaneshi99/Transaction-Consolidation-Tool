# Transaction Consolidation Tool

## High-level design

**Decision.** Run one .NET 10 console process per input snapshot. Keep transaction data in memory for the duration of the run. Rebuild the summary from the complete input directory each time. The original exports and the last successful CSV remain on disk.

This keeps the first version easy to run locally. A reviewer can reproduce a report from the same inputs without preparing a database. The trade-off is that all staged records must fit in memory and a restart repeats the entire run.

## Processing flow

```mermaid
flowchart TD
    A["Alpha and Gamma CSV"] --> C["CSV reader"]
    B["Beta JSON"] --> D["JSON reader"]
    C --> E["Map fields and validate"]
    D --> E
    E -->|Valid rows| F["In-memory transaction store"]
    E -->|Errors| J["Run diagnostics"]
    F --> G["Resolve each provider and ID"]
    G -->|Conflicts| J
    G -->|Unique transactions| H["Aggregate by month and currency"]
    G -->|Repeated rows| I["Count duplicates"]
    H --> K{"Counts and totals match, no errors?"}
    I --> K
    J --> K
    K -->|Yes| L["Replace monthly-summary.csv"]
    K -->|No| M["Keep previous report and return failure"]
```

The diagram shows responsibilities inside one application. A single coordinator runs the steps in sequence. File and row diagnostics accumulate throughout the run. A duplicate count of zero and an empty error list are valid inputs to reconciliation.

## What each component owns

| Component | Responsibility |
| --- | --- |
| Input readers | Select a provider profile from the directory name. Read records incrementally and attach the relative path and record number. Alpha and Gamma share a CSV reader with different mappings, delimiters and date formats. |
| Normalizer and validator | Convert each provider's fields to the common transaction model. Reject invalid values with a location and reason. Preserve ID case and leading zeros. |
| Transaction store | Retain each valid occurrence. Return all occurrences of a given provider and ID together after ingestion finishes. |
| Duplicate resolver | Decide which occurrences are repeats and which keys conflict. Pass at most one accepted transaction per key to the aggregator. |
| Monthly aggregator | Track count, inflow, outflow and net for each year-month and currency. Use the transaction date and exact decimal amounts. |
| Reconciler and CSV writer | Verify counts and signed totals, sort the rows and publish the file only when the batch passes all checks. |

## Two keys serve different purposes

| Purpose | Key | Value kept in memory |
| --- | --- | --- |
| Transaction identity | `(ProviderId, TransactionId)` | All normalized occurrences of the transaction, including source locations |
| Reporting | `(Year, Month, Currency)` | Count, inflow and outflow across all providers. Net is inflow minus outflow. |

Each occurrence carries a date, amount, currency and description plus its source. Compare the four business values after normalization. Exclude source locations from equality. For identical copies, choose the lowest relative path in ordinal order, then the lowest record number, for consistent per-file counts.

**Why wait until ingestion finishes?** Suppose Alpha sends ID `101` three times with amounts of USD 100, 100 and 150. No field establishes which revision is authoritative. All three occurrences are rejected. Counting the first transaction immediately would require reversing the earlier total and duplicate count. Resolving a complete group avoids both corrections.

Beta's ID `101` belongs to a separate group. It can be accepted for diagnostics even when the conflict in Alpha prevents publication of the batch.

## Storage boundary

The CLI creates one `ITransactionStore` per run. The following interface illustrates the two operations needed by the pipeline.

```csharp
public interface ITransactionStore : IAsyncDisposable
{
    ValueTask AppendBatchAsync(
        IReadOnlyList<TransactionOccurrence> batch,
        CancellationToken cancellationToken);

    IAsyncEnumerable<TransactionGroup> ReadGroupsAsync(
        CancellationToken cancellationToken);
}
```

An occurrence pairs a normalized transaction with its source location. A group contains a single identity and all its occurrences. The coordinator finishes every append before reading groups. A store must return each key once, in any order. The resolver owns the equality and conflict rules.

**In memory today.** The implementation uses a `Dictionary<TransactionKey, List<TransactionOccurrence>>` inside `InMemoryTransactionStore`. The monthly aggregator keeps a second, smaller dictionary. A new run starts with both dictionaries empty. The application releases the store on success, failure or cancellation.

**Resource use.** For N rows and G reporting groups, expected processing time is O(N + G log G), including the final sort. Memory is O(N + G) for bounded row sizes, since source locations and repeats are retained. Streaming the files avoids a second full copy of the input. It does not eliminate the cost of staging.

## Publication and recovery

1. For readable input, verify that rows read equal accepted rows plus duplicate occurrences plus rejected rows. A file that cannot be parsed fails the run and makes its counts incomplete.
2. Compare the report count with the accepted count. For each month and currency, independently sum signed accepted amounts and compare with inflow minus outflow. A zero amount contributes to the count.
3. If there is any input error, conflicting key or failed check, return a nonzero exit code. Report file locations and reasons without logging descriptions.
4. On success, write a temporary CSV in the output directory, close it, then atomically replace the destination on a filesystem supporting that operation. Remove a leftover temporary file on a handled failure. Keep output outside the input tree.

Assume a stable set of input files and one writer per output path. The caller must check the exit status because an older report may still exist after a failed run. Recovery consists of correcting the input and rerunning the full snapshot.

## Moving to a database

The first database-backed version can keep the same full-snapshot behavior. Register a database implementation of the store and run the same acceptance checks. Readers, comparison rules, monthly calculations and CSV formatting stay independent of the storage choice.

| Concern | Database implementation |
| --- | --- |
| Run isolation | Assign a run ID. Read only rows belonging to that run, including during retries. |
| Staging | Batch inserts. Identify a source occurrence by run ID, relative file path and record number. Keep the provider and transaction ID index non-unique so conflicts remain visible. |
| Group reads | Index by run ID, provider and transaction ID. Stream one ordered scan and yield one identity group at a time. Match case-sensitive ID comparisons and preserve leading zeros. |
| Amounts | Select exact numeric precision and scale for the accepted input range. Reject values that would silently round. |
| Failure recovery | Keep incomplete runs isolated. Define cleanup and retention for staged data. Track publication separately if a database commit and a file replacement can fail independently. |

Incremental loads would change the business rules. Before enabling them, define how corrections are identified, how deletions are signalled and which months to rebuild. A database alone cannot determine whether the latest file contains the authoritative amount.

## Acceptance checks for either store

Use the six cases under `samples/` and their reference CSVs. In addition, exercise these sequences.

| Check | Expected result |
| --- | --- |
| Run the baseline twice with reversed file order | Both reports match. Nine input rows give eight accepted transactions and one duplicate. November 2026 USD nets to 250.00. |
| Run the late-arrival snapshot, then rerun the baseline | November 2026 USD changes from 275.00 back to 250.00. No data leaks between runs. |
| Add case 03's `alpha/second-export.csv` to a copy of the baseline Alpha folder | Ten rows give seven accepted, zero duplicates and three rejected occurrences. Preserve the last successful report. |
| Run the precision sample after the baseline | Publish only the December 2026 BHD group. Four transactions net to 0.245. |
