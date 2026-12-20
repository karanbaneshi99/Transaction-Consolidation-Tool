using System.Text;
using System.Text.Json;
using TransactionConsolidator.Domain;

namespace TransactionConsolidator.Application;

public sealed class ConsolidationService(
    ProviderCatalog catalog,
    ITransactionStore store,
    MonthlyAggregator aggregator,
    RunDiagnostics run,
    IReportWriter writer)
{
    private const int BatchSize = 512;

    public async Task<RunDiagnostics> RunAsync(string input, string destination, CancellationToken cancellationToken)
    {
        foreach (var path in Discover(input))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetRelativePath(input, path).Replace(Path.DirectorySeparatorChar, '/');
            run.Start(name);
            await StageFileAsync(path, name, cancellationToken);
        }
        if (!run.Files.Any())
            run.Fail("The input directory contains no exports.");

        await foreach (var group in store.ReadGroupsAsync(cancellationToken))
        {
            var decision = DuplicateResolver.Resolve(group);
            if (decision.Accepted is { } accepted)
            {
                run.Accept(accepted);
                aggregator.Add(accepted.Value);
                foreach (var copy in decision.Duplicates)
                    run.Duplicate(copy, accepted.Source);
            }
            foreach (var conflict in decision.Conflicts)
                run.Reject(conflict, $"Conflicting versions of ID '{group.Key.TransactionId}'.");
        }

        var report = aggregator.Build();
        Reconciler.Check(run, report);
        if (!run.Failed)
            await writer.PublishAsync(report, destination, cancellationToken);
        return run;
    }

    private static IEnumerable<string> Discover(string input)
    {
        // A snapshot contains one folder per provider. Do not silently skip unexpected entries.
        foreach (var entry in Directory.EnumerateFileSystemEntries(input).Order(StringComparer.Ordinal))
        {
            if (File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Linked provider inputs are unsupported.");
            if (!Directory.Exists(entry))
            {
                yield return entry;
                continue;
            }
            foreach (var path in Directory.EnumerateFileSystemEntries(entry).Order(StringComparer.Ordinal))
            {
                if (Directory.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException($"Expected a regular export file at '{path}'.");
                yield return path;
            }
        }
    }

    private async Task StageFileAsync(string path, string name, CancellationToken cancellationToken)
    {
        var batch = new List<TransactionOccurrence>(BatchSize);
        try
        {
            int slash = name.IndexOf('/');
            if (slash <= 0)
                throw new InvalidDataException("Place each export in its provider directory.");
            string provider = name[..slash];
            var (profile, reader) = catalog.Resolve(provider);
            await using var input = File.OpenRead(path);
            var hasRows = false;
            await foreach (var raw in reader.ReadAsync(input, name, profile, cancellationToken))
            {
                hasRows = true;
                run.Read(name);
                var (row, error) = TransactionNormalizer.Normalize(provider, profile, raw);
                if (row is null)
                {
                    run.Reject(raw.Source, error!);
                    continue;
                }
                batch.Add(row);
                if (batch.Count == BatchSize)
                {
                    await store.AppendBatchAsync(batch, cancellationToken);
                    batch.Clear();
                }
            }
            if (!hasRows)
                run.FileError(name, "No transaction records.");
        }
        catch (JsonException ex)
        {
            run.FileError(name, $"Malformed JSON near line {(ex.LineNumber ?? 0) + 1}.");
        }
        catch (DecoderFallbackException)
        {
            run.FileError(name, "Invalid text encoding.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            run.FileError(name, ex.Message);
        }

        if (batch.Count > 0)
            await store.AppendBatchAsync(batch, cancellationToken);
    }
}
