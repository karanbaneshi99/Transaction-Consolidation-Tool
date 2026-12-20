using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TransactionConsolidator.Application;
using TransactionConsolidator.Domain;
using TransactionConsolidator.Infrastructure;

namespace TransactionConsolidator;

public static class Cli
{
    private const string Usage = """
        TransactionConsolidator --input <directory> --output <directory> [--config <providers.json>] [--explain]
        Input contains a folder per provider. Output must be outside the input tree.
        --explain prints accepted amounts and source positions for duplicate decisions.
        A successful run replaces monthly-summary.csv. A failed run leaves any previous report intact.
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter log, TextWriter error,
        CancellationToken cancellationToken = default)
    {
        if (args is ["--help"] or ["-h"])
        {
            log.WriteLine(Usage);
            return 0;
        }

        try
        {
            var (input, output, config, explain) = Parse(args);
            cancellationToken.ThrowIfCancellationRequested();
            var services = new ServiceCollection();
            services.AddSingleton<ITransactionReader, CsvTransactionReader>();
            services.AddSingleton<ITransactionReader, JsonTransactionReader>();
            services.AddSingleton(sp => new ProviderCatalog(config, sp.GetServices<ITransactionReader>()));
            services.AddScoped<ITransactionStore, InMemoryTransactionStore>();
            services.AddScoped<MonthlyAggregator>();
            services.AddScoped(_ => new RunDiagnostics(explain ? log : null));
            services.AddScoped<ConsolidationService>();
            services.AddSingleton<IReportWriter, CsvReportWriter>();

            await using var container = services.BuildServiceProvider(validateScopes: true);
            await using var scope = container.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<ConsolidationService>();
            var destination = Path.Combine(output, "monthly-summary.csv");
            var result = await service.RunAsync(input, destination, cancellationToken);
            result.WriteTo(log, error);
            if (result.Failed)
            {
                error.WriteLine("Batch failed. No new report was published.");
                return 1;
            }

            log.WriteLine($"Published {destination}");
            return 0;
        }
        catch (OperationCanceledException)
        {
            error.WriteLine("Cancelled.");
            return 130;
        }
        catch (ArgumentException ex)
        {
            error.WriteLine(ex.Message);
            error.WriteLine(Usage);
            return 2;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or FormatException or OverflowException)
        {
            error.WriteLine($"Batch failed. {ex.Message}");
            return 1;
        }
    }

    private static (string Input, string Output, string Config, bool Explain) Parse(string[] args)
    {
        var options = new Dictionary<string, string>();
        var explain = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--explain" && !explain)
            {
                explain = true;
                continue;
            }

            if (args[i] is not ("--input" or "--output" or "--config") || i + 1 == args.Length ||
                string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal)
                || !options.TryAdd(args[i], Path.GetFullPath(args[i + 1])))
                throw new ArgumentException($"Invalid or repeated option '{args[i]}'.");
            i++;
        }
        if (!options.TryGetValue("--input", out var input) || !options.TryGetValue("--output", out var output))
            throw new ArgumentException("Specify both --input and --output.");

        var relative = Path.GetRelativePath(input, output);
        if (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Choose an output directory outside the input tree.");

        var config = options.GetValueOrDefault("--config",
            Path.Combine(AppContext.BaseDirectory, "config", "providers.json"));
        return (input, output, config, explain);
    }
}
