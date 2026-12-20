# Transaction Consolidation Tool · Low-level design

One .NET 10 console application processes a complete set of exports per run. It keeps valid records in memory, resolves transaction identities across all files, and publishes one CSV after reconciliation. The design separates three questions.

| Question | Answer in the model |
| --- | --- |
| Where did this row come from? | `SourceLocation` identifies the file and record number. |
| Have we already seen this transaction? | `TransactionKey` identifies a provider and transaction ID. Comparing the normalized transactions distinguishes repeats from conflicts. |
| Which report row receives the amount? | `MonthlySummaryKey` identifies a year, month and currency across providers. |

## 1. Data model

The following C# excerpts describe the public data contracts. The source exports remain the raw data. The normalized transaction represents one business event. Each monthly summary represents one reporting group.

```csharp
public readonly record struct SourceLocation(string RelativePath, long RecordNumber);
public readonly record struct TransactionKey(string ProviderId, string TransactionId);

public sealed record Transaction(
    TransactionKey Key, DateOnly Date, decimal Amount,
    string Currency, string Description);

public sealed record TransactionOccurrence(
    Transaction Value, SourceLocation Source);

public sealed record TransactionGroup(
    TransactionKey Key, IReadOnlyList<TransactionOccurrence> Occurrences);

public readonly record struct MonthlySummaryKey(
    int Year, int Month, string Currency);

public sealed record MonthlySummary(
    MonthlySummaryKey Key, long TransactionCount,
    decimal Inflow, decimal Outflow)
{
    public decimal Net => Money.AddExact(Inflow, -Outflow);
}
```

**Equality matters.** Two files can contain the same transaction at different positions. Compare `occurrence.Value` with the other normalized `Transaction` using record value equality. Comparing the entire occurrence would include its location and incorrectly treat the repeat as a conflict.

```mermaid
classDiagram
    TransactionGroup "1" *-- "1..*" TransactionOccurrence
    TransactionOccurrence *-- Transaction
    TransactionOccurrence *-- SourceLocation
    Transaction *-- TransactionKey
    MonthlyAggregator ..> Transaction : accepts
    MonthlyAggregator ..> MonthlySummary : produces
    MonthlySummary *-- MonthlySummaryKey
```

### Worked example from the baseline

| Source and data record | Key | Normalized amount | Decision |
| --- | --- | ---: | --- |
| alpha/overlap.csv · 1 | alpha, 101 | USD 100.00 | Accept once |
| alpha/payments.csv · 1 | alpha, 101 | USD 100.00 | Duplicate |
| beta/payments.json · 1 | beta, 101 | USD 200.00 | Accept separately |
| alpha/payments.csv · 2 | alpha, 102 | USD -50.00 | Accept as an outflow |

Alpha's two descriptions and dates also match. The first source in ordinal path order receives credit for the accepted row, regardless of discovery order. These four occurrences produce three accepted transactions in November 2026 USD. Inflow is 300.00, outflow is 50.00 and net is 250.00.

## 2. Provider mapping and validation

The folder selects a profile in `config/providers.json`. The profile key supplies the provider ID. Validate each profile before opening files. Check that a reader exists for the format, all five logical fields have distinct source names and each CSV profile specifies a delimiter.

```csharp
public sealed record ProviderProfile(
    string Format, string DateFormat, string DecimalSeparator,
    IReadOnlyDictionary<string, string> Fields, string? Delimiter = null);

public sealed record RawTransaction(
    string? Id, string? Date, string? Amount, string? Currency,
    string? Description, SourceLocation Source);
```

| Provider | Reader | Example | Normalized value |
| --- | --- | --- | --- |
| Alpha | `CsvTransactionReader` | `100.0` and `usd` | USD 100.00 |
| Beta | `JsonTransactionReader` | `03/11/2026` | 3 November 2026 |
| Gamma | `CsvTransactionReader` | `80,50` | 80.50 |

The CSV reader handles quoted delimiters and embedded line breaks. The JSON reader processes a top-level array of objects. Each reader yields a `RawTransaction` containing the five field values as nullable text plus a source location. Count logical records from 1, excluding CSV headers. Preserve numeric text without converting through floating point.

`TransactionNormalizer` trims surrounding whitespace and requires all five values. It retains case and leading zeros in IDs, parses the specified calendar date, uppercases currency codes and checks for three ASCII letters. It reads signed decimal values with the configured decimal separator and no thousands separators. Accept zero. Reject unsupported precision or range instead of rounding.

A failed row produces a diagnostic with file, record, field and reason. Count the row once even if it has several invalid fields. An unknown provider, missing CSV header field, empty export or unreadable file is a file-level failure. For malformed input, mark incomplete counts explicitly. An empty input directory also fails.

## 3. Class responsibilities and contracts

| Class | Main operation | Responsibility |
| --- | --- | --- |
| `ConsolidationService` | `RunAsync` | Coordinate a single run and return a result with status, counts and diagnostics. |
| `ProviderCatalog` | `Resolve` | Select a profile by provider directory and a reader by format. |
| `TransactionNormalizer` | `Normalize` | Produce a validated occurrence or row errors. |
| `InMemoryTransactionStore` | `AppendBatchAsync`, `ReadGroupsAsync` | Group occurrences by identity across files and append batches. |
| `DuplicateResolver` | `Resolve` | Return either a representative plus repeat locations, or every conflicting location. |
| `MonthlyAggregator` | `Add`, `Build` | Accumulate accepted amounts and return sorted, immutable report rows. |
| `RunDiagnostics` | `Record` | Track outcomes by source, error details and independent signed control totals. Optionally trace accepted records and repeats with `--explain`. |
| `Reconciler` | `Check` | Verify counts, group keys and amounts before publication. |
| `CsvReportWriter` | `PublishAsync` | Write a temporary file and replace the destination on success. |

Use interfaces at the boundaries where formats, storage and output can vary. The domain rules can be tested directly as concrete classes.

```csharp
public interface ITransactionReader
{
    string Format { get; }
    IAsyncEnumerable<RawTransaction> ReadAsync(
        Stream input, string relativePath, ProviderProfile profile,
        CancellationToken cancellationToken);
}

public interface ITransactionStore : IAsyncDisposable
{
    ValueTask AppendBatchAsync(
        IReadOnlyList<TransactionOccurrence> batch,
        CancellationToken cancellationToken);

    IAsyncEnumerable<TransactionGroup> ReadGroupsAsync(
        CancellationToken cancellationToken);
}

public interface IReportWriter
{
    Task PublishAsync(
        IReadOnlyList<MonthlySummary> rows, string destination,
        CancellationToken cancellationToken);
}
```

The catalog receives both readers through `IEnumerable<ITransactionReader>` and indexes them by `Format`. A new CSV provider with different headers only needs a profile. A new file format needs a reader and its registration. The coordinator uses a fresh store, aggregator and diagnostics object for each run.

## 4. Processing a complete snapshot

1. **Open a fresh scope.** Validate paths and profiles. Discover files in a stable input directory. Keep output outside the input directory. The coordinator owns input streams and passes cancellation through each asynchronous call.
2. **Stage valid rows.** Append bounded batches to the store. The store retains each occurrence before returning, so the caller can reuse its batch buffer. Finish every append, including the final partial batch, before reading groups.
3. **Resolve one complete group at a time.** Compare each transaction with the first value. If any differ, reject every occurrence for that key. Otherwise accept the occurrence with the lowest ordinal relative path and then lowest record number. Count the others as duplicates.
4. **Aggregate and reconcile.** Add every accepted amount to the signed control total for its month and currency. Separately accumulate count, positive inflow and absolute outflow. Zero increases the count. Check that every group and count matches and that net equals its signed control total. Verify that records read equal accepted plus duplicate plus rejected records for complete inputs.
5. **Publish once.** If any error remains, return failure and preserve the prior CSV. Otherwise sort by year, month and ordinal currency. Write UTF-8 with a fixed header, invariant decimals, at least two fractional digits and any further significant digits. Close the temporary file before replacing the destination in the same directory. A failed write or cancellation before replacement leaves the prior report intact.
6. **End the scope.** Release all staged data and counters. The next invocation starts empty, even when it runs in the same process.

### Why a complete group matters

Alpha might supply values of 100, 100 and 150 for ID 101 across three files. All three occurrences conflict because the exports contain no revision order. Resolving the group before aggregation avoids reversing a previously counted payment and duplicate. The result is independent of file order and batch size.

## 5. Storage today and later

| Component | In-memory version | Database-backed version |
| --- | --- | --- |
| Run isolation | New scoped store and aggregator per invocation | Filter every staged read by run ID |
| Occurrence identity | One list entry per source record | Unique key on run ID, source path and record number |
| Business identity | `Dictionary<TransactionKey, List<TransactionOccurrence>>` | Non-unique index on run ID, provider ID and transaction ID |
| Group enumeration | Yield each dictionary entry once | Stream an ordered scan, emitting one complete group per key |
| Monthly aggregation | `Dictionary<MonthlySummaryKey, MonthlySummary>` | Reuse the same application aggregator initially |

The in-memory version retains valid occurrences and their source locations. Memory grows with row count, even when ingestion uses small batches. For a database, preserve ordinal ID comparisons, exact amounts and the existing snapshot rules. A unique constraint on the business key in staging would discard the very duplicates the resolver must examine.

## 6. Repository layout

Use one production project and one test project. Folders separate responsibilities within the application.

| Path | Contents |
| --- | --- |
| `src/TransactionConsolidator/Program.cs` | CLI arguments, dependency registration, one asynchronous scope per run and process exit code |
| `src/TransactionConsolidator/Domain/` | Transaction types, monthly summary types, duplicate resolution and amount calculations |
| `src/TransactionConsolidator/Application/` | Coordinator, provider catalog, normalization, interfaces, diagnostics and reconciliation |
| `src/TransactionConsolidator/Infrastructure/` | CSV and JSON readers, in-memory store, file discovery and CSV publication |
| `config/providers.json` | The three supplied provider profiles |
| `tests/TransactionConsolidator.Tests/` | Unit tests, shared store tests and end-to-end sample checks |
| `samples/` | Six independent input snapshots and expected successful CSVs |

## 7. Verification

| Test | Expected result |
| --- | --- |
| Compare the same transaction at different source positions | One accepted occurrence, remaining copies counted as repeats. |
| Give Alpha and Beta the same ID | Both count. Alpha's `001` and `1` also stay distinct. |
| Append the same key in separate batches, then add a different amount | One complete group. Every occurrence in that group is rejected. |
| Reuse the input buffer after each append | Earlier occurrences remain intact. |
| Execute the six sample scenarios | Match the reference CSVs or the documented errors in `samples/README.md`. |
| Run late arrival, baseline, then conflict into the same output folder | November USD changes from 275.00 to 250.00. The failed run preserves 250.00. |
| Run the same input with a different file order and batch size | Identical CSV and per-file outcome counts. |
| Cancel before replacement or simulate a write failure | Preserve the previous output, clean up the temporary file and report failure. |

Run the same storage contract tests against both implementations when database support is added.
