using System.Globalization;

namespace TransactionConsolidator.Domain;

public sealed class MonthlyAggregator
{
    private readonly Dictionary<MonthlySummaryKey, MonthlySummary> _groups = [];

    public void Add(Transaction transaction)
    {
        var key = new MonthlySummaryKey(transaction.Date.Year, transaction.Date.Month, transaction.Currency);
        if (!_groups.TryGetValue(key, out var summary))
            summary = new(key, 0, 0m, 0m);

        var amount = transaction.Amount;
        _groups[key] = summary with
        {
            TransactionCount = checked(summary.TransactionCount + 1),
            Inflow = amount > 0 ? Money.AddExact(summary.Inflow, amount) : summary.Inflow,
            Outflow = amount < 0 ? Money.AddExact(summary.Outflow, -amount) : summary.Outflow
        };
    }

    public IReadOnlyList<MonthlySummary> Build() => _groups.Values
        .OrderBy(row => row.Key.Year)
        .ThenBy(row => row.Key.Month)
        .ThenBy(row => row.Key.Currency, StringComparer.Ordinal)
        .ToArray();
}

internal static class Money
{
    public static string Format(decimal value) =>
        value.ToString("0.00##########################", CultureInfo.InvariantCulture);

    public static decimal AddExact(decimal left, decimal right)
    {
        // Decimal can reduce its scale to fit a very large sum, even in a checked block.
        var sum = left + right;
        if (sum - left != right || sum - right != left)
            throw new OverflowException("A monetary total would lose precision.");
        return sum;
    }
}
