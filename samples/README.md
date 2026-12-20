# Sample exports and acceptance checks

Each numbered directory is a separate input snapshot for the same fictional business. Point the tool at one case's `input/` folder and write to a separate temporary output folder. The `expected/` folders contain reference results. Failure cases intentionally have no reference report.

## Provider formats

All files are UTF-8. Each CSV includes a header, and Beta exports a JSON array of objects. IDs are text. Numeric strings have no thousands separators. The source directory supplies the provider name.

| Field | Alpha | Beta | Gamma |
| --- | --- | --- | --- |
| Format | Comma-delimited CSV | JSON | Semicolon-delimited CSV |
| ID | transaction_id | ref | reference |
| Date | transaction_date | bookedOn | date |
| Date pattern | yyyy-MM-dd | dd/MM/yyyy | dd.MM.yyyy |
| Amount | amount | value | total |
| Decimal separator | Period | Period | Comma |
| Currency | currency | ccy | currency |
| Description | description | memo | details |

## Expected results

Counts refer to input records before aggregation. CSV headers are excluded. An accepted record in a failed batch still counts toward diagnostics, even though the tool publishes no report.

| Case | Read | Accepted | Duplicates | Rejected | Outcome |
| --- | ---: | ---: | ---: | ---: | --- |
| 01-baseline | 9 | 8 | 1 | 0 | Publish four summary rows. |
| 02-late-arrival | 10 | 9 | 1 | 0 | Update only November 2026 USD. |
| 03-conflict | 3 | 1 | 0 | 2 | Fail and identify both conflicting records. |
| 04-invalid-values | 6 | 1 | 0 | 5 | Fail and list five row errors. |
| 05-missing-column | — | — | — | — | Fail at header validation. |
| 06-zero-and-precision | 4 | 4 | 0 | 0 | Publish one row with net BHD 0.245. |

### What each case proves

1. **Baseline.** Alpha and Beta both use ID `101`. Count each provider once. Alpha's second occurrence differs only in currency casing and numeric formatting. Its description contains a quoted comma. Alpha's IDs `001` and `1` are distinct. Keep November 2025 separate from November 2026.
2. **Late arrival.** Gamma delivers an additional USD 25.00 in December dated 29 November. The November USD count rises from 3 to 4 and net rises from 250.00 to 275.00. Every other row stays the same.
3. **Conflict.** Alpha reports ID `101` as USD 100.00 in `payments.csv` and USD 150.00 in `second-export.csv`. Both are data record 1 in their files. Reject both, regardless of file order.
4. **Invalid values.** Beta's array positions 2 through 6, counted from 1, contain an impossible date, a nonnumeric amount, a short currency code, a blank ID and a blank description, respectively.
5. **Missing column.** Gamma's header lacks `details`. Identify the file and missing column before attempting to aggregate its data.
6. **Precision.** Count the zero-value record and both identical charges with distinct IDs. The two inflows of 0.125 total 0.25. Subtracting 0.005 leaves 0.245.

## Checks across runs

- Run case 01 twice and compare the reports byte for byte. Reverse file discovery order in a test and check the same result.
- Run case 02 into the same output folder. The report should be replaced, with only the November 2026 USD row changed.
- Next run case 03 using that output folder. Expect a nonzero exit code and an unchanged case 02 report. Repeat in a fresh output folder and expect no report.
- In separate temporary copies, try an empty input folder, an empty export, malformed JSON and an unknown provider directory. Each should fail with a useful reason and no new report.
