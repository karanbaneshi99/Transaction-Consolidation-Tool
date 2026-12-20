using System.Globalization;
using TransactionConsolidator.Domain;

namespace TransactionConsolidator.Application;

public static class TransactionNormalizer
{
    public static (TransactionOccurrence? Row, string? Error) Normalize(
        string provider, ProviderProfile profile, RawTransaction raw)
    {
        var id = raw.Id?.Trim();
        var description = raw.Description?.Trim();
        var currency = raw.Currency?.Trim();
        var errors = new List<string>();
        if (string.IsNullOrEmpty(id))
            errors.Add("missing ID");
        if (!DateOnly.TryParseExact(raw.Date?.Trim(), profile.DateFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
            errors.Add($"invalid date (expected {profile.DateFormat})");
        if (!TryAmount(raw.Amount?.Trim(), profile.DecimalSeparator[0], out var amount))
            errors.Add("invalid or unrepresentable amount");
        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetter))
            errors.Add("currency requires three letters");
        if (string.IsNullOrEmpty(description))
            errors.Add("missing description");

        if (errors.Count != 0)
            return (null, string.Join(", ", errors));

        var transaction = new Transaction(new(provider, id!), date, amount, currency!.ToUpperInvariant(), description!);
        return (new(transaction, raw.Source), null);
    }

    private static bool TryAmount(string? text, char separator, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrEmpty(text))
            return false;

        var unsigned = text[0] is '+' or '-' ? text[1..] : text;
        var parts = unsigned.Split(separator, 2);
        if (parts.Any(part => part.Length == 0 || !part.All(char.IsAsciiDigit)))
            return false;

        // TryParse alone can silently round a long fraction. Strip insignificant zeros,
        // then require the parsed value to reproduce every remaining fractional digit.
        var whole = parts[0].TrimStart('0');
        var fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : "";
        if (whole.Length > 29 || fraction.Length > 28)
            return false;
        var canonical = (whole.Length == 0 ? "0" : whole) + (fraction.Length == 0 ? "" : "." + fraction);
        if (!decimal.TryParse(canonical, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
            || value.ToString(CultureInfo.InvariantCulture) != canonical)
            return false;

        if (text[0] == '-')
            value = -value;
        return true;
    }
}
