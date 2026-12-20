using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using TransactionConsolidator.Application;

namespace TransactionConsolidator.Infrastructure;

public sealed class CsvTransactionReader : ITransactionReader
{
    public string Format => "csv";

    public async IAsyncEnumerable<RawTransaction> ReadAsync(
        Stream input, string relativePath, ProviderProfile profile,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var settings = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = profile.Delimiter!,
            ExceptionMessagesContainRawData = false,
            IgnoreBlankLines = false
        };
        using var text = new StreamReader(input, new UTF8Encoding(false, true), leaveOpen: true);
        using var csv = new CsvParser(text, settings);

        var header = await NextAsync(csv, 0, cancellationToken)
            ?? throw new InvalidDataException("The CSV is empty.");
        var indexes = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < header.Length; i++)
        {
            if (!indexes.TryAdd(header[i].Trim(), i))
                throw new InvalidDataException("Duplicate column name in the CSV header.");
        }
        foreach (var column in profile.Fields.Values)
        {
            if (!indexes.ContainsKey(column))
                throw new InvalidDataException($"Missing required CSV column '{column}'.");
        }

        long number = 1;
        while (await NextAsync(csv, number, cancellationToken) is { } fields)
        {
            if (fields.Length != header.Length)
                throw new InvalidDataException($"Record {number} has an unexpected field count.");
            yield return RawTransaction.Map(profile, new(relativePath, number), name => fields[indexes[name]]);
            number++;
        }
    }

    private static async Task<string[]?> NextAsync(CsvParser parser, long number, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return await parser.ReadAsync() ? parser.Record : null;
        }
        catch (CsvHelperException)
        {
            // Library messages can contain the original record.
            throw new InvalidDataException(number == 0 ? "Malformed CSV header." : $"Malformed CSV record {number}.");
        }
    }
}
