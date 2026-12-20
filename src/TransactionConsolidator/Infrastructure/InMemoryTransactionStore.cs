using TransactionConsolidator.Application;
using TransactionConsolidator.Domain;

namespace TransactionConsolidator.Infrastructure;

public sealed class InMemoryTransactionStore : ITransactionStore
{
    private readonly Dictionary<TransactionKey, List<TransactionOccurrence>> _groups = [];

    public ValueTask AppendBatchAsync(IReadOnlyList<TransactionOccurrence> batch, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var item in batch)
        {
            var key = item.Value.Key;
            if (!_groups.TryGetValue(key, out var group))
                _groups.Add(key, group = []);
            group.Add(item);
        }
        return ValueTask.CompletedTask;
    }

    public IAsyncEnumerable<TransactionGroup> ReadGroupsAsync(CancellationToken cancellationToken) =>
        _groups.Select(pair =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new TransactionGroup(pair.Key, pair.Value);
        }).ToAsyncEnumerable();

    public ValueTask DisposeAsync()
    {
        _groups.Clear();
        return ValueTask.CompletedTask;
    }
}
