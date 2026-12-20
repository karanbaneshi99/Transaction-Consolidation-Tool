using TransactionConsolidator.Domain;

namespace TransactionConsolidator.Application;

public sealed record ProviderProfile(
    string Format, string DateFormat, string DecimalSeparator,
    IReadOnlyDictionary<string, string> Fields, string? Delimiter = null);

public sealed record RawTransaction(
    string? Id, string? Date, string? Amount, string? Currency, string? Description, SourceLocation Source)
{
    public static RawTransaction Map(ProviderProfile profile, SourceLocation source, Func<string, string?> field)
    {
        var keys = profile.Fields;
        return new(field(keys["id"]), field(keys["date"]), field(keys["amount"]),
            field(keys["currency"]), field(keys["description"]), source);
    }
}

public interface ITransactionReader
{
    string Format { get; }
    IAsyncEnumerable<RawTransaction> ReadAsync(
        Stream input, string relativePath, ProviderProfile profile, CancellationToken cancellationToken);
}

// Each instance belongs to one run. Append copies the batch before the caller reuses the buffer.
// Once all writes finish, enumerate each identity exactly once with all of its source locations.
public interface ITransactionStore : IAsyncDisposable
{
    ValueTask AppendBatchAsync(IReadOnlyList<TransactionOccurrence> batch, CancellationToken cancellationToken);
    IAsyncEnumerable<TransactionGroup> ReadGroupsAsync(CancellationToken cancellationToken);
}

public interface IReportWriter
{
    Task PublishAsync(IReadOnlyList<MonthlySummary> rows, string destination, CancellationToken cancellationToken);
}
