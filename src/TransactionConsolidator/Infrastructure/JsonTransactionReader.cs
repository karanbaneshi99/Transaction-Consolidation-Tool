using System.Runtime.CompilerServices;
using System.Text.Json;
using TransactionConsolidator.Application;

namespace TransactionConsolidator.Infrastructure;

public sealed class JsonTransactionReader : ITransactionReader
{
    private static readonly JsonSerializerOptions Options = new() { AllowDuplicateProperties = false };
    public string Format => "json";

    public async IAsyncEnumerable<RawTransaction> ReadAsync(
        Stream input, string relativePath, ProviderProfile profile,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        long number = 0;
        await foreach (var item in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(
            input, Options, cancellationToken))
        {
            number++;
            if (item.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"JSON record {number} must be an object.");

            string? Field(string name)
            {
                if (!item.TryGetProperty(name, out var value))
                    return null;
                return value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString(),
                    JsonValueKind.Number when name == profile.Fields["amount"] || name == profile.Fields["id"]
                        => value.GetRawText(),
                    _ => null
                };
            }

            yield return RawTransaction.Map(profile, new(relativePath, number), Field);
        }
    }
}
