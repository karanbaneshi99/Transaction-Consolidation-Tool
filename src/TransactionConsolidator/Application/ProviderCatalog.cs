using System.Globalization;
using System.Text.Json;

namespace TransactionConsolidator.Application;

public sealed class ProviderCatalog
{
    private static readonly string[] RequiredFields = ["id", "date", "amount", "currency", "description"];
    private readonly Dictionary<string, (ProviderProfile Profile, ITransactionReader Reader)> _providers = new();
    private sealed record Configuration(Dictionary<string, ProviderProfile> Providers);

    public ProviderCatalog(string configPath, IEnumerable<ITransactionReader> readers)
    {
        var byFormat = readers.ToDictionary(r => r.Format, StringComparer.Ordinal);
        using var file = File.OpenRead(configPath);
        var configuration = JsonSerializer.Deserialize<Configuration>(file,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { AllowDuplicateProperties = false });

        if (configuration?.Providers is not { Count: > 0 })
            throw new InvalidDataException("At least one provider profile is required.");

        foreach (var (id, profile) in configuration.Providers)
        {
            if (string.IsNullOrWhiteSpace(id) || profile?.Format is null ||
                !byFormat.TryGetValue(profile.Format, out var reader))
                throw new InvalidDataException($"Invalid provider or unsupported format for '{id}'.");

            if (profile.Fields is null || RequiredFields.Any(key =>
                    !profile.Fields.TryGetValue(key, out var field) || string.IsNullOrWhiteSpace(field)) ||
                RequiredFields.Select(key => profile.Fields[key]).Distinct(StringComparer.Ordinal).Count() != 5)
                throw new InvalidDataException($"Provider '{id}' needs five distinct, nonempty field mappings.");

            if (profile.DecimalSeparator is not ("." or ","))
                throw new InvalidDataException($"Invalid decimal separator for '{id}'.");
            if (profile.Format == "csv" && (profile.Delimiter is not { Length: 1 } ||
                profile.Delimiter[0] is '\r' or '\n' or '"' or '\0'))
                throw new InvalidDataException($"Invalid CSV delimiter for '{id}'.");

            ValidateDateFormat(id, profile.DateFormat);
            _providers.Add(id, (profile, reader));
        }
    }

    private static void ValidateDateFormat(string id, string format)
    {
        var sample = new DateOnly(2026, 11, 23);
        var culture = CultureInfo.InvariantCulture;
        if (string.IsNullOrWhiteSpace(format) || !format.Contains("yyyy", StringComparison.Ordinal) ||
            !DateOnly.TryParseExact(sample.ToString(format, culture), format, culture, DateTimeStyles.None, out var result)
            || result != sample)
            throw new InvalidDataException($"Invalid date format for '{id}'. Include the four-digit year.");
    }

    public (ProviderProfile Profile, ITransactionReader Reader) Resolve(string providerId) =>
        _providers.TryGetValue(providerId, out var entry)
            ? entry
            : throw new InvalidDataException($"Unknown provider folder '{providerId}'.");
}
