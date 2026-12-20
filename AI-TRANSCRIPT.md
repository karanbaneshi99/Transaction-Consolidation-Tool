# Transaction Consolidation Tool — Condensed AI transcript

**Karan**

I want to design and build a small transaction consolidation tool. Our company receives transaction files from different payment providers. The export layout can vary, but each transaction includes an ID, date, amount, currency and description.

The tool should read these files and produce one consolidated monthly summary across all providers.

I can choose the format and the implementation. Where the requirements are open, I need to make reasonable assumptions and explain my design decisions and trade-offs. I’ll submit the solution in a Git repository and include a transcript of any AI conversations I use for the task.

How would you approach the high-level design?

**ChatGPT**

I’d use a small .NET console app. Read each provider’s format, map the five fields to a common transaction model and build the monthly CSV from there.

My first thought is to keep one transaction per provider and ID in a dictionary. One phrase in the brief is worth clarifying first. Does “for each company” mean each payment provider or each business receiving payments? If several businesses use the same provider, that key could merge unrelated payments.

**Karan** (paraphrased)

I had three questions in mind, including the one about what they mean by “company”.

1. Do you have sample exports from different providers, or should I create my own?
2. Does “company” refer to the payment provider, or are we consolidating transactions for multiple businesses?
3. Are there specific figures or breakdowns you expect in the monthly report?

Is there anything else worth asking them before we settle on the design? I’m happy to make reasonable assumptions about the rest.

**ChatGPT** (paraphrased)

I’d give currency handling its own question alongside your third one. If they want one total across currencies, we’ll need to agree on an exchange rate and which date to use.

I’d also ask how to identify a payment across files. Two providers might use the same ID for different payments, and a single provider might include the same payment in two exports.

4. Should I report each currency separately or convert everything into a common reporting currency?
5. Are transaction IDs unique across providers or only within a provider? Can exports overlap or contain corrections to earlier transactions?

**Karan**

I sent them all five questions. Here’s the reply I got.

> 1) You should create samples based on assumptions.
>
> 2) Your choice (although it would be interesting to discuss during the interview how that would impact things)
>
> 3) No. You are welcome to come up with your own.
>
> 4) There is no requirement one way or the other.
>
> 5) You should use common sense on this one.
>
> In short – it is really open to your interpretation

**ChatGPT**

So we’ll create the samples. The rest is our call. I’d write down the assumptions, especially the one about company scope.

I’d go with one business using several providers, with one account per provider. I’d treat IDs as unique within a provider. If Alpha and Beta both send transaction `101`, both payments count. If we add another business later, we’ll need the business and account when identifying a payment. We’ll also need separate totals for each business.

I’d put the transaction count, inflow, outflow and net in one CSV. November 2026 would have separate rows for USD and EUR. Combining them would mean picking an exchange rate and a valuation date, and neither is specified.

**Karan**

Let’s start with the requirements and sample files, then work through the high-level design.

**ChatGPT**

I’ve put together six sample cases. Alpha and Gamma both send CSV, but Gamma uses a semicolon between fields and a comma in amounts like `80,50`. Beta sends JSON.

One design choice is whether we need to keep an import history. SQLite would give us that. If we have the complete set of files on each run, we can also rebuild the report in memory.

**Karan**

I was thinking we’d keep the first version in memory. We’ll move to a database later, so I’d like to leave that option open in the design.

**ChatGPT**

I’d put storage behind `ITransactionStore`. Its job is to keep the rows and return them in groups. The duplicate resolver decides which payments count.

I’d also revisit my first suggestion of keeping one transaction per provider and ID. Say Alpha sends three files for ID `101`. The first two show USD 100 and the third shows USD 150.

After two files, we’d have counted one payment and marked one duplicate. Now both decisions have to change. We can’t tell which amount is correct because there’s no revision number or update timestamp.

If we keep each row with its file and record number, we can flag all three locations. The cost is that every valid row has to fit in memory until we’ve read all the files.

**Karan · High-level design recap**

I kept the in-memory approach and incorporated the suggestion to separate storage from duplicate handling. When we move to a database, the same rules should still decide which transactions count.

The three-file example settled when to calculate the totals. We’d read and validate the exports first, keep every occurrence of a provider and transaction ID together, then resolve the group. Only accepted transactions would go into the monthly summary. That avoids having to undo a payment and a duplicate count if the last file disagrees.

**ChatGPT**

I’ve captured that in the [high-level design](HIGH-LEVEL-DESIGN.md). For now, the store holds a list of rows for each provider and ID. Later, a database can index those fields within each run. The staging table still needs to allow repeated IDs so the resolver can compare them.

The aggregator combines payments across providers by year, month and currency. Before replacing the CSV, we’ll check that the accepted counts and signed amounts match the report. A conflict or failed check leaves the last successful report in place.

I’d start with tests for duplicate handling and monthly totals. We can test both rules without reading a file or connecting to a database.

**Karan · Development approach**

I chose to follow the test-driven development (TDD) approach we discussed. I’d like each business rule to start with a failing test. Once it passes, we can refactor and run it again.

For the three-file example, I’d expect three conflicts, zero duplicates and no accepted payment for that ID. That should still hold when we switch to a database.

**Codex**

I wrote five xUnit tests and confirmed that all five failed before I implemented the rules. The same five passed afterwards, including the three-file case.

I then built the rest of the .NET 10 console app and added `--explain` so you can trace a total back to the input rows. The full suite passed all 42 tests.

**Karan**

Can you walk me through how that works?

**Codex**

Take November 2026 in USD. Here’s the relevant part of the output from `--explain`.

```text
Accepted 2026-11 USD 100.00  alpha/overlap.csv [record 1]
Duplicate alpha/payments.csv [record 1] matches alpha/overlap.csv [record 1]
Accepted 2026-11 USD -50.00  alpha/payments.csv [record 2]
Accepted 2026-11 USD 200.00  beta/payments.json [record 1]
```

Alpha’s two copies count once. Beta’s payment has the same ID but belongs to a different provider. After the USD 50 refund, that leaves **USD 250** across three transactions.

The next sample adds a USD 25 payment delivered in December. It was booked on 29 November, so November changes to **USD 275**.

I then ran the conflicting export against the same output folder. The app returned exit code `1`. The CSV still showed USD 275 because it was the previous successful report. A downstream job needs to check the exit code before using that file.

I also tried leaving Beta’s file out altogether. The run succeeded and November dropped to USD 50. All the rows we received balanced. To catch a missing delivery, we’d need a list of expected files or a control total from the provider.
