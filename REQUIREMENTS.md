# Transaction Consolidation Tool

A finance analyst needs one monthly report across payment providers. For any total, the analyst should be able to identify the contributing transactions and explain why a repeated record was counted once.

## What the brief establishes

Read exports with different structures, each containing an ID, date, amount, currency and description. Produce one consolidated monthly summary. The examples use synthetic data. The following business rules are design choices for version 1.

## Reporting decisions

| Decision | Reason |
| --- | --- |
| One business, one account per provider | This matches the single company in the brief. The provider identifies the source of each transaction. |
| One row per calendar year-month and currency across all providers | A single file can cover multiple months. Keeping currencies separate avoids inventing an exchange rate. |
| Use the transaction date supplied by the provider | A November transaction delivered in December belongs to November. The sample dates have no time component. |
| Rebuild from the complete input folder on each run | A corrected or late file can be processed by rerunning the batch. Runtime grows with the size of the input. |
| Hold the entire report if any input is invalid or contradictory | A partial sum could look complete. The operator must resolve the issue before publishing a new report. |

## Functional requirements

1. **Identify the source.** Read each export under its provider folder. Use the folder name to identify the provider, even when two providers use CSV. Keep the output outside the input folder.
2. **Normalize the five fields.** Use the provider's field mapping, date format and decimal separator. Trim surrounding whitespace. Preserve leading zeros and case in IDs. Uppercase the currency. Require all five values, a valid calendar date, an exact decimal amount and a three-letter currency code. Zero is valid.
3. **Resolve duplicates.** Use the pair `(provider, transaction ID)` as the key. Compare the normalized date, numeric amount, currency and description. Exclude filenames, record positions and run metadata from this comparison.
4. **Aggregate accepted transactions.** Group by year-month and currency. Count every accepted transaction, including zero amounts. Inflow is the sum of positive amounts. Outflow is the positive magnitude of negative amounts. Net equals inflow minus outflow. Negative values can represent refunds or other debits.
5. **Reconcile and publish.** Check the counts and totals below. On success, replace `monthly-summary.csv` in one operation and return success. On failure, return a nonzero exit code, explain the failure and preserve the last successful report. Do not publish a partial replacement.

### Identity and corrections

| Input | Decision |
| --- | --- |
| Same ID from different providers | Count both transactions. |
| Same provider and ID with identical normalized values | Count one and record the remaining occurrences as duplicates. |
| Same provider and ID with different values | Reject all occurrences of that key. Report each source location. The exports supply no revision order to establish which value is authoritative. |
| Same date, amount and description with different IDs | Count both. Similar purchases can be legitimate. |

## Output contract

Write one UTF-8 CSV sorted by month and then currency, both ascending. Use `YYYY-MM` for the month and a period for decimal values. Show at least two fractional digits and preserve additional significant digits. Include only groups present in the accepted data.

The baseline sample contains nine input rows. Eight are unique and one is an exact repeat after normalization.

| month | currency | transaction_count | inflow | outflow | net |
| --- | --- | ---: | ---: | ---: | ---: |
| 2025-11 | USD | 1 | 0.00 | 12.30 | -12.30 |
| 2026-11 | EUR | 2 | 80.50 | 10.25 | 70.25 |
| 2026-11 | USD | 3 | 300.00 | 50.00 | 250.00 |
| 2026-12 | USD | 2 | 0.30 | 0.00 | 0.30 |

**Why November 2026 has USD 250.00.** Alpha's transaction 101 contributes 100.00 once, even though it appears in two exports. Beta's transaction 101 contributes another 200.00 because it belongs to a different provider. Alpha's transaction 102 subtracts 50.00.

## Non-functional requirements

- **Accuracy.** Use exact decimal arithmetic. For every month and currency, the reported net must equal the sum of signed, accepted amounts. Never add different currencies together.
- **Completeness.** For readable batches, input rows must equal accepted rows plus duplicate occurrences plus rejected rows. The sum of all report counts must equal the accepted count. If a file cannot be parsed, mark the batch failed and any incomplete counts as such.
- **Repeatability.** Rerunning the same snapshot or changing file discovery order must produce the same report. Run IDs and timestamps stay outside the report.
- **Traceability.** Keep provider, source file and record position with each transaction during processing. Report per-file counts and errors with locations and reasons. Avoid logging full descriptions.
- **Extensibility.** A new provider with different field names or date conventions should require changes only to its input mapping or reader. The reporting rules stay the same.

## Acceptance checks

The companion `samples/` folder contains six independent scenarios. Its README lists the provider mappings, row counts and validation errors. Each successful scenario includes the exact expected CSV.

| Scenario | Pass condition |
| --- | --- |
| Baseline and rerun | Each run produces the four rows above. The report is identical after a rerun. |
| Late arrival | A USD 25.00 payment delivered in December changes only November 2026 USD to 4 transactions and 275.00 net. |
| Conflicting ID | Detect both versions of Alpha's ID 101 and preserve the last successful report. |
| Invalid values | Identify all five bad records in a batch of six and publish no new report. |
| Missing column | Name the missing description field and the affected file. |
| Zero and fractional amounts | Count four transactions, including one zero, and preserve a net of BHD 0.245. |

## Boundaries and trade-offs

An empty input folder, an empty export, an unknown provider, a missing column or a malformed record fails the run. A provider may legitimately have no export. If a whole file is missing, the tool cannot infer that from the files present. To guarantee delivery completeness, the business would need to supply a list of expected files for each period.

If several businesses share the tool, determine the business and account from a trusted source before importing. Scope identity by business, provider, account and transaction ID. Group reports by business as well as month and currency, and isolate failures and report access by business.

Version 1 assumes the input fits a local batch. It needs no exchange-rate service, historical database or cloud account. A persistent transaction history would become useful for incremental loads or audit queries after the input files are removed.
