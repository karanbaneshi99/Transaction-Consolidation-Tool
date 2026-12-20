using TransactionConsolidator.Domain;

namespace TransactionConsolidator.Tests;

public class DomainTests
{
    private static readonly Transaction Payment = new(
        new TransactionKey("alpha", "101"), new DateOnly(2026, 11, 1), 100m, "USD", "Plan");

    [Fact]
    public void Repeated_payment_has_one_stable_source_even_when_files_are_reversed()
    {
        var later = new TransactionOccurrence(Payment, new("alpha/z.csv", 1));
        var first = new TransactionOccurrence(Payment with { Amount = 100.00m }, new("alpha/a.csv", 2));
        var sameFile = new TransactionOccurrence(Payment, new("alpha/a.csv", 10));
        foreach (var order in new[] { new[] { later, first, sameFile }, new[] { sameFile, first, later } })
        {
            var result = DuplicateResolver.Resolve(new(Payment.Key, order));
            Assert.Equal(first, result.Accepted);
            Assert.Empty(result.Conflicts);
            Assert.Equal(2, result.Duplicates.Count);
            Assert.Contains(later.Source, result.Duplicates);
            Assert.Contains(sameFile.Source, result.Duplicates);
        }
    }

    [Fact]
    public void One_conflicting_value_invalidates_every_occurrence_including_prior_repeats()
    {
        foreach (var changed in new[]
        {
            Payment with { Amount = 150m },
            Payment with { Date = Payment.Date.AddDays(1) },
            Payment with { Currency = "EUR" },
            Payment with { Description = "Adjusted plan" }
        })
        {
            TransactionOccurrence[] copies =
            [
                new(Payment, new("a", 1)), new(Payment, new("b", 2)), new(changed, new("c", 3))
            ];
            var result = DuplicateResolver.Resolve(new(Payment.Key, copies));
            Assert.Null(result.Accepted);
            Assert.Empty(result.Duplicates);
            Assert.Equal(copies.Select(c => c.Source), result.Conflicts);
        }
    }

    [Fact]
    public void Summary_combines_providers_separates_year_month_and_currency_and_sorts()
    {
        var totals = new MonthlyAggregator();
        totals.Add(Payment with { Date = new(2026, 12, 1), Amount = 0m });
        totals.Add(Payment);
        totals.Add(Payment with { Key = new("beta", "101"), Amount = 200m });
        totals.Add(Payment with { Key = new("alpha", "102"), Amount = -50m });
        totals.Add(Payment with { Date = new(2025, 11, 1), Amount = -12.30m });
        totals.Add(Payment with { Currency = "EUR", Amount = 80.50m });

        Assert.Collection(totals.Build(),
            r => Assert.Equal(new MonthlySummary(new(2025, 11, "USD"), 1, 0m, 12.30m), r),
            r => Assert.Equal(new MonthlySummary(new(2026, 11, "EUR"), 1, 80.50m, 0m), r),
            r =>
            {
                Assert.Equal(new MonthlySummary(new(2026, 11, "USD"), 3, 300m, 50m), r);
                Assert.Equal(250m, r.Net);
            },
            r => Assert.Equal(new MonthlySummary(new(2026, 12, "USD"), 1, 0m, 0m), r));
    }

    [Fact]
    public void Zero_counts_and_fractional_amounts_are_not_rounded_to_cents()
    {
        var totals = new MonthlyAggregator();
        foreach (var amount in new[] { 0m, .125m, .125m, -.005m })
            totals.Add(Payment with { Currency = "BHD", Amount = amount });

        var row = Assert.Single(totals.Build());
        Assert.Equal(4, row.TransactionCount);
        Assert.Equal(.245m, row.Net);
    }

    [Fact]
    public void Inexact_totals_are_rejected_even_when_decimal_would_silently_round()
    {
        var totals = new MonthlyAggregator();
        totals.Add(Payment with { Amount = decimal.MaxValue });
        Assert.Throws<OverflowException>(() => totals.Add(Payment with { Amount = .01m }));
    }
}
