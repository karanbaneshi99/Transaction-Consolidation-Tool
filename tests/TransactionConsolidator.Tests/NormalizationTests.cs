using TransactionConsolidator.Application;
using TransactionConsolidator.Domain;

namespace TransactionConsolidator.Tests;

public sealed class NormalizationTests
{
    private static readonly ProviderProfile Profile = new("csv", "dd/MM/yyyy", ".",
        new Dictionary<string, string>(), ",");
    private static readonly RawTransaction Row = new(" 00a ", "01/02/2026", " 020.00500 ",
        " usd ", " Plan ", new SourceLocation("alpha/a.csv", 3));

    [Fact]
    public void Uses_the_source_date_format_and_preserves_significant_characters()
    {
        var (row, error) = TransactionNormalizer.Normalize("alpha", Profile, Row);
        Assert.Null(error);
        Assert.Equal(new Transaction(new("alpha", "00a"), new(2026, 2, 1), 20.005m, "USD", "Plan"), row?.Value);
    }

    [Theory]
    [InlineData("1,000.00")]
    [InlineData("1,00")]
    [InlineData("1e5")]
    [InlineData("-")]
    [InlineData("0.00000000000000000000000000001")]
    [InlineData("79228162514264337593543950335.1")]
    public void Invalid_or_inexact_amounts_are_rejected(string text)
    {
        var result = TransactionNormalizer.Normalize("alpha", Profile, Row with { Amount = text });
        Assert.Null(result.Row);
        Assert.Contains("amount", result.Error);
    }

    [Fact]
    public void Reports_all_invalid_fields_in_a_single_rejected_row()
    {
        var raw = Row with { Date = "30/02/2026", Currency = "12!", Description = "  " };
        var result = TransactionNormalizer.Normalize("alpha", Profile, raw);
        Assert.Null(result.Row);
        Assert.Contains("date", result.Error);
        Assert.Contains("currency", result.Error);
        Assert.Contains("description", result.Error);
    }
}
