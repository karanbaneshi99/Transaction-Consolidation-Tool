using TransactionConsolidator.Application;
using TransactionConsolidator.Domain;
using TransactionConsolidator.Infrastructure;

namespace TransactionConsolidator.Tests;

// Derive from this suite for a database adapter when storage changes.
public abstract class StoreContractTests
{
    protected abstract ITransactionStore CreateStore();

    private static TransactionOccurrence Item(string provider, string id, long number, decimal amount = 10m) =>
        new(new(new(provider, id), new(2026, 11, 1), amount, "USD", "Sale"), new($"{provider}/in.csv", number));

    [Fact]
    public async Task Groups_keep_every_occurrence_after_the_caller_reuses_a_buffer()
    {
        await using var store = CreateStore();
        var buffer = new List<TransactionOccurrence> { Item("alpha", "A", 1), Item("alpha", "A", 2) };
        await store.AppendBatchAsync(buffer, default);
        buffer.Clear();
        buffer.Add(Item("alpha", "A", 3, 20m));
        await store.AppendBatchAsync(buffer, default);
        buffer.Clear();

        var group = Assert.Single(await store.ReadGroupsAsync(default).ToListAsync());
        Assert.Equal(3, group.Occurrences.Count);
        Assert.Equal(3, DuplicateResolver.Resolve(group).Conflicts.Count);
    }

    [Fact]
    public async Task Provider_case_and_leading_zeros_preserve_distinct_transaction_keys()
    {
        await using var store = CreateStore();
        await store.AppendBatchAsync([
            Item("alpha", "A", 1), Item("alpha", "a", 2), Item("beta", "A", 1),
            Item("alpha", "001", 3), Item("alpha", "1", 4)
        ], default);
        var groups = await store.ReadGroupsAsync(default).ToListAsync();
        Assert.Equal(5, groups.Count);
        Assert.All(groups, g => Assert.Equal(g.Key, Assert.Single(g.Occurrences).Value.Key));
    }

    [Fact]
    public async Task New_store_starts_empty()
    {
        await using var store = CreateStore();
        Assert.Empty(await store.ReadGroupsAsync(default).ToListAsync());
    }
}

public sealed class InMemoryStoreTests : StoreContractTests
{
    protected override ITransactionStore CreateStore() => new InMemoryTransactionStore();
}

public sealed class PublicationTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("writer-");

    [Fact]
    public async Task Cancellation_before_publication_preserves_existing_report()
    {
        var path = Path.Combine(_directory.FullName, "monthly-summary.csv");
        File.WriteAllText(path, "previous");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new CsvReportWriter().PublishAsync([], path, new CancellationToken(true)));
        Assert.Equal("previous", File.ReadAllText(path));
        Assert.Single(_directory.GetFiles());
    }

    [Fact]
    public async Task Failed_replace_removes_the_temporary_file()
    {
        var destination = Directory.CreateDirectory(Path.Combine(_directory.FullName, "occupied"));
        var exception = await Record.ExceptionAsync(() =>
            new CsvReportWriter().PublishAsync([], destination.FullName, default));
        Assert.True(exception is IOException or UnauthorizedAccessException);
        Assert.Empty(_directory.GetFiles());
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
