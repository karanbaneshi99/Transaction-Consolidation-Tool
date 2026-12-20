using System.Globalization;
using System.Text;
using TransactionConsolidator.Application;
using TransactionConsolidator.Domain;

namespace TransactionConsolidator.Infrastructure;

public sealed class CsvReportWriter : IReportWriter
{
    public async Task PublishAsync(IReadOnlyList<MonthlySummary> rows, string destination,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".monthly-summary-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var writer = new StreamWriter(temporary, false, new UTF8Encoding(false)) { NewLine = "\n" })
            {
                await writer.WriteLineAsync("month,currency,transaction_count,inflow,outflow,net");
                foreach (var row in rows)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // Only dates, validated currency codes and numbers reach the CSV.
                    var key = row.Key;
                    var line = FormattableString.Invariant(
                        $"{key.Year:D4}-{key.Month:D2},{key.Currency},{row.TransactionCount},{Amount(row.Inflow)},{Amount(row.Outflow)},{Amount(row.Net)}");
                    await writer.WriteLineAsync(line);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static string Amount(decimal value) =>
        value.ToString("0.00##########################", CultureInfo.InvariantCulture);
}
