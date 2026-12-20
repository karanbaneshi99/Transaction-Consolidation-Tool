# Transaction Consolidation Tool

Combine transaction exports from several payment providers into **one monthly CSV**. A run reads a complete input directory for one business. It reconciles all rows and amounts before publishing the report. The application runs locally with in-memory storage.

## Run the sample

Use a .NET 10 SDK and run these commands from the repository root. The first restore downloads the locked NuGet dependencies.

```sh
dotnet restore --locked-mode
dotnet test --configuration Release --no-restore
dotnet run --project src/TransactionConsolidator -c Release --no-build -- --input samples/01-baseline/input --output out --explain
```

The last command writes `out/monthly-summary.csv`. The baseline has nine records. One is a repeat, so eight contribute to the report.

| Month | Currency | Transactions | Inflow | Outflow | Net |
| --- | --- | ---: | ---: | ---: | ---: |
| 2025-11 | USD | 1 | 0.00 | 12.30 | -12.30 |
| 2026-11 | EUR | 2 | 80.50 | 10.25 | 70.25 |
| 2026-11 | USD | 3 | 300.00 | 50.00 | 250.00 |
| 2026-12 | USD | 2 | 0.30 | 0.00 | 0.30 |

### Where does USD 250.00 come from?

Alpha reports a USD 100.00 payment in two files. Its ID, date, amount, currency and description match after normalization, so it counts once. Beta uses the same ID for USD 200.00. IDs are local to each provider, so both payments count. Alpha also reports an outflow of USD 50.00.

With `--explain`, the console shows the source positions behind the calculation. Here are the relevant lines.

```text
Accepted 2026-11 USD 100.00  alpha/overlap.csv [record 1]
Duplicate alpha/payments.csv [record 1] matches alpha/overlap.csv [record 1]
Accepted 2026-11 USD -50.00  alpha/payments.csv [record 2]
Accepted 2026-11 USD 200.00  beta/payments.json [record 1]
```

### Try a late payment and a conflict

Run these in order, using the same output directory.

```sh
dotnet run --project src/TransactionConsolidator -c Release --no-build -- --input samples/02-late-arrival/input --output out
dotnet run --project src/TransactionConsolidator -c Release --no-build -- --input samples/03-conflict/input --output out
```

The first command adds a November payment delivered in December. November USD rises to **275.00**. The second command deliberately exits with code 1. Alpha supplies two different amounts for the same ID without a revision field. Both source positions appear in the error output. The published report still shows **275.00**. A caller must check the exit code before using an existing file.

## Use your own exports

Place files directly inside their provider directories under a common input folder. Use plain directories, with no links, nested folders or unrelated files. The bundled profiles are in [config/providers.json](config/providers.json).

| Example input path | Format | Date | Amount |
| --- | --- | --- | --- |
| `input/alpha/payments.csv` | CSV with comma delimiter | `2026-11-01` | `100.00` |
| `input/beta/payments.json` | Array of JSON objects | `03/11/2026` | `200.00` |
| `input/gamma/statement.csv` | CSV with semicolon delimiter | `30.11.2026` | `80,50` |

```sh
dotnet run --project src/TransactionConsolidator -- --input input --output out --config config/providers.json
```

| Option | Meaning |
| --- | --- |
| `--input` | Required directory containing all exports for the desired snapshot. |
| `--output` | Required directory outside the input tree. A successful run replaces `monthly-summary.csv` here. |
| `--config` | Optional path to an alternative profile file. By default the application uses the copy beside the executable in `config/`. |
| `--explain` | Optional per-record decisions, signed amounts and source locations. Omit it for counts only. Descriptions stay out of the log. |
| `--help` | Print usage and exit. |

Exit codes are `0` for success, `1` for a failed batch or configuration, `2` for invalid arguments and `130` for cancellation. Counts go to standard output. Errors go to standard error. Allocation of a source record to an accepted group is provisional until the entire batch succeeds.

## Business decisions

- **One business and one account per provider.** Identity is the pair of provider and case-sensitive text ID. Leading zeros matter. For multiple businesses, include business and account in identity, split reporting by business and isolate access and failures.
- **One row per transaction year, month and currency.** Keep amounts in their source currencies. Converting them would require an agreed exchange-rate source and valuation date.
- **Exact amounts.** Positive amounts are inflows. Outflow is the magnitude of negative amounts. Zero counts as a transaction. Amounts use a sign if needed, digits and an optional fractional part. Grouping separators and scientific notation are unsupported. Reject amounts and totals that cannot be represented exactly by C# `decimal`.
- **Resolve every occurrence together.** Exact repeats count once. Different values under one key make the whole group ambiguous. No input file has implicit priority.
- **One publication per successful snapshot.** Any malformed file, bad record, conflict or reconciliation failure blocks replacement. Correct the source and rerun. For a correction, remove the superseded version from the input snapshot.

## Design and limits

The readers stream CSV and JSON into a run-scoped `ITransactionStore` in batches of 512. `InMemoryTransactionStore` retains all valid occurrences so later files can expose conflicts. Memory grows with input size. The service compares accepted counts and signed amounts with the final report, then writes a temporary file beside the destination and renames it into place. Use a stable input set, a single writer and a local filesystem supporting atomic replacement.

To onboard another provider using the existing shapes, add a profile with its field mapping and parsing conventions. An additional file format needs an `ITransactionReader`. A future database store can stage occurrences under a run ID and read complete identity groups through the same interface. Reliable incremental loading also requires a policy for corrections, deletions and missing deliveries. This version cannot detect a wholly missing export without an expected-file list.

## Repository guide

| Resource | What to review |
| --- | --- |
| [Requirements](REQUIREMENTS.md) | Assumptions, failure policy and acceptance criteria |
| [High-level design](HIGH-LEVEL-DESIGN.md) | Data flow, storage trade-offs and database migration |
| [Low-level design](LOW-LEVEL-DESIGN.md) | C# types, contracts and responsibilities |
| [Sample cases](samples/README.md) | Six independent snapshots, expected counts and output files |
| [Application](src/TransactionConsolidator) | Console entry point, business logic and file adapters |
| [Tests](tests/TransactionConsolidator.Tests) | xUnit coverage including a reusable storage contract suite |
| [AI transcript](AI-TRANSCRIPT.md) | Prompts, assistant responses and the scope of AI assistance |
