using System.Globalization;

namespace TransactionConsolidator.Tests;

public sealed class BatchTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("consolidator-");
    private string Output => Path.Combine(_workspace.FullName, "out");
    private string Report => Path.Combine(Output, "monthly-summary.csv");
    private string Input => Path.Combine(_workspace.FullName, "input");
    private const string Header = "transaction_id,transaction_date,amount,currency,description\n";
    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "samples", name);

    private async Task<(int Exit, string Log, string Error)> Run(string input, params string[] extra)
    {
        using var log = new StringWriter();
        using var errors = new StringWriter();
        int exit = await Cli.RunAsync(["--input", input, "--output", Output, .. extra], log, errors);
        return (exit, log.ToString(), errors.ToString());
    }

    private string CreateFile(string relative, string body)
    {
        var path = Path.Combine(Input, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, body);
        return path;
    }

    [Theory]
    [InlineData("01-baseline", "Read=9 Accepted=8 Duplicates=1 Rejected=0")]
    [InlineData("02-late-arrival", "Read=10 Accepted=9 Duplicates=1 Rejected=0")]
    [InlineData("06-zero-and-precision", "Read=4 Accepted=4 Duplicates=0 Rejected=0")]
    public async Task Valid_snapshots_match_expected_bytes_under_another_culture(string example, string counts)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        var result = await Run(Path.Combine(Sample(example), "input"));
        Assert.True(result.Exit == 0, result.Error);
        Assert.Contains(counts, result.Log);
        Assert.Equal(File.ReadAllBytes(Path.Combine(Sample(example), "expected", "monthly-summary.csv")),
            File.ReadAllBytes(Report));
    }

    [Theory]
    [InlineData("03-conflict", "Rejected=2", "second-export.csv")]
    [InlineData("04-invalid-values", "Rejected=5", "beta/payments.json")]
    [InlineData("05-missing-column", "incomplete", "details")]
    public async Task Invalid_snapshots_produce_diagnostics_without_a_report(
        string example, string expectedLog, string problem)
    {
        var result = await Run(Path.Combine(Sample(example), "input"));
        Assert.Equal(1, result.Exit);
        Assert.Contains(expectedLog, result.Log);
        Assert.Contains(problem, result.Error);
        Assert.False(File.Exists(Report));
    }

    [Fact]
    public async Task Reruns_replace_the_whole_snapshot_and_a_failed_run_preserves_the_last_good_file()
    {
        var baseline = Path.Combine(Sample("01-baseline"), "input");
        Assert.Equal(0, (await Run(Path.Combine(Sample("02-late-arrival"), "input"))).Exit);
        Assert.Contains(",275.00", File.ReadAllText(Report));
        Assert.Equal(0, (await Run(baseline)).Exit);
        var previous = File.ReadAllBytes(Report);
        Assert.Contains(",250.00", File.ReadAllText(Report));
        Assert.Equal(0, (await Run(baseline)).Exit);
        Assert.Equal(previous, File.ReadAllBytes(Report));
        Assert.Equal(1, (await Run(Path.Combine(Sample("03-conflict"), "input"))).Exit);
        Assert.Equal(previous, File.ReadAllBytes(Report));
        Assert.Single(Directory.GetFiles(Output));
    }

    [Fact]
    public async Task One_configured_profile_can_onboard_a_new_csv_provider()
    {
        const string profile = """
            {"providers":{"delta":{"format":"csv","dateFormat":"yyyyMMdd","delimiter":"|",
            "decimalSeparator":".","fields":{"id":"k","date":"d","currency":"c","amount":"a","description":"m"}}}}
            """;
        string path = Path.Combine(_workspace.FullName, "profiles.json");
        File.WriteAllText(path, profile);
        CreateFile("delta/charges.csv", "k|c|a|m|d\na|gbp|9.600|\"line 1\nline | 2\"|20240229\n");
        var result = await Run(Input, "--config", path);
        Assert.True(result.Exit == 0, result.Error);
        Assert.Contains("2024-02,GBP,1,9.60,0.00,9.60", File.ReadAllText(Report));
    }

    [Theory]
    [InlineData("alpha/empty.csv", "")]
    [InlineData("alpha/header.csv", Header)]
    [InlineData("beta/bad.json", "[{")]
    [InlineData("beta/empty.json", "[]")]
    [InlineData("unknown/payments.csv", Header)]
    [InlineData("alpha/missing.csv", Header + "a,2026-01-01,1.00,USD\n")]
    [InlineData("alpha/extra.csv", Header + "a,2026-01-01,1.00,USD,item,extra\n")]
    [InlineData("alpha/bad.csv", Header + "a,2026-01-01,1.00,USD,\"bad\n")]
    public async Task Unreadable_empty_or_malformed_input_fails_safely(string path, string content)
    {
        CreateFile(path, content);
        var result = await Run(Input);
        Assert.Equal(1, result.Exit);
        Assert.Contains(Path.GetFileName(path), result.Error);
        Assert.False(File.Exists(Report));
    }

    [Fact]
    public async Task Empty_input_fails_instead_of_publishing_an_empty_file()
    {
        Directory.CreateDirectory(Input);
        Assert.Equal(1, (await Run(Input)).Exit);
        Assert.False(File.Exists(Report));
    }

    [Fact]
    public async Task A_conflict_after_a_repeat_rejects_every_version_but_preserves_other_provider_counts()
    {
        CreateFile("alpha/a.csv", Header + "101,2026-01-01,10,USD,Private memo\n");
        CreateFile("alpha/b.csv", Header + "101,2026-01-01,10.00,usd,Private memo\n");
        CreateFile("alpha/c.csv", Header + "101,2026-01-01,15,USD,Private memo\n");
        CreateFile("beta/log.json", """
            [{"ref":"101","bookedOn":"01/01/2026","value":10.125,"ccy":"USD","memo":"Private memo"}]
            """);
        var result = await Run(Input);
        Assert.Equal(1, result.Exit);
        Assert.Contains("Read=4 Accepted=1 Duplicates=0 Rejected=3", result.Log);
        foreach (var name in new[] { "a.csv", "b.csv", "c.csv" })
            Assert.Contains(name, result.Error);
        Assert.DoesNotContain("Private memo", result.Error + result.Log);
    }

    [Fact]
    public async Task Output_inside_the_input_directory_is_rejected()
    {
        CreateFile("alpha/one.csv", Header + "1,2026-01-01,10,USD,Sale\n");
        int code = await Cli.RunAsync(["--input", Input, "--output", Path.Combine(Input, "out")],
            TextWriter.Null, TextWriter.Null);
        Assert.Equal(2, code);
        Assert.False(Directory.Exists(Path.Combine(Input, "out")));
    }

    [Fact]
    public async Task A_duplicate_across_the_batch_boundary_is_counted_once()
    {
        string data = string.Concat(Enumerable.Range(1, 512)
            .Select(i => $"{i},2026-10-31,1.01,USD,Sale\n"));
        CreateFile("alpha/data.csv", Header + data + "1,2026-10-31,1.01,USD,Sale\n");
        var result = await Run(Input);
        Assert.True(result.Exit == 0, result.Error);
        Assert.Contains("Read=513 Accepted=512 Duplicates=1 Rejected=0", result.Log);
        Assert.Contains("2026-10,USD,512,517.12,0.00,517.12", File.ReadAllText(Report));
    }

    [Fact]
    public async Task Malformed_config_fails_before_reading_records()
    {
        var config = Path.Combine(_workspace.FullName, "invalid.json");
        File.WriteAllText(config, """{"providers":{"alpha":{"format":"csv","fields":{}}}}""");
        CreateFile("alpha/payments.csv", Header);
        var result = await Run(Input, "--config", config);
        Assert.Equal(1, result.Exit);
        Assert.Contains("field mappings", result.Error);
        Assert.False(File.Exists(Report));
    }

    [Fact]
    public async Task Amount_with_all_twenty_eight_decimal_places_survives_publication()
    {
        const string amount = "0.0000000000000000000000000001";
        CreateFile("alpha/payments.csv", Header + $"a,2026-10-01,{amount},USD,Sale\n");
        var result = await Run(Input);
        Assert.True(result.Exit == 0, result.Error);
        Assert.Contains($"2026-10,USD,1,{amount},0.00,{amount}", File.ReadAllText(Report));
    }

    [Fact]
    public async Task Explain_identifies_the_retained_source_without_logging_descriptions_or_changing_the_report()
    {
        var baseline = Path.Combine(Sample("01-baseline"), "input");
        var normal = await Run(baseline);
        Assert.DoesNotContain("matches", normal.Log);
        var original = File.ReadAllBytes(Report);

        var explained = await Run(baseline, "--explain");
        Assert.True(explained.Exit == 0, explained.Error);
        Assert.Contains("Accepted 2026-11 USD 100.00", explained.Log);
        Assert.Contains("alpha/payments.csv [record 1] matches alpha/overlap.csv [record 1]", explained.Log);
        Assert.DoesNotContain("Annual plan", explained.Log);
        Assert.Equal(original, File.ReadAllBytes(Report));
    }

    [Fact]
    public async Task Duplicate_options_are_usage_errors()
    {
        var result = await Run(Input, "--explain", "--explain");
        Assert.Equal(2, result.Exit);
        Assert.False(File.Exists(Report));
    }

    public void Dispose() => _workspace.Delete(recursive: true);
}
