namespace TransactionConsolidator.Domain;

public sealed class MonthlyAggregator
{
    public void Add(Transaction transaction) => throw new NotImplementedException();
    public IReadOnlyList<MonthlySummary> Build() => throw new NotImplementedException();
}
