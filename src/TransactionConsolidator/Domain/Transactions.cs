namespace TransactionConsolidator.Domain;

public readonly record struct SourceLocation(string RelativePath, long RecordNumber)
{
    public override string ToString() => $"{RelativePath} [record {RecordNumber}]";
}

public readonly record struct TransactionKey(string ProviderId, string TransactionId);
public sealed record Transaction(
    TransactionKey Key, DateOnly Date, decimal Amount, string Currency, string Description);
public sealed record TransactionOccurrence(Transaction Value, SourceLocation Source);
public sealed record TransactionGroup(TransactionKey Key, IReadOnlyList<TransactionOccurrence> Occurrences);
public sealed record Resolution(
    TransactionOccurrence? Accepted,
    IReadOnlyList<SourceLocation> Duplicates,
    IReadOnlyList<SourceLocation> Conflicts);
public readonly record struct MonthlySummaryKey(int Year, int Month, string Currency);
public sealed record MonthlySummary(MonthlySummaryKey Key, long TransactionCount, decimal Inflow, decimal Outflow)
{
    public decimal Net => Money.AddExact(Inflow, -Outflow);
}
