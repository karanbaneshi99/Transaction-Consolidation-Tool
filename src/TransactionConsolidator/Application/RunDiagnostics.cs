using TransactionConsolidator.Domain;

namespace TransactionConsolidator.Application;

public sealed class RunDiagnostics(TextWriter? trace)
{
    internal sealed class Counts
    {
        public long Read;
        public long Accepted;
        public long Duplicates;
        public long Rejected;
        public bool Incomplete;
        public override string ToString() =>
            $"Read={Read} Accepted={Accepted} Duplicates={Duplicates} Rejected={Rejected}" +
            (Incomplete ? " (incomplete)" : "");
    }

    private readonly List<string> _errors = [];
    private readonly SortedDictionary<string, Counts> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<MonthlySummaryKey, (long Count, decimal Signed)> _controls = [];

    public bool Failed => _errors.Count != 0;
    internal IReadOnlyDictionary<MonthlySummaryKey, (long Count, decimal Signed)> Controls => _controls;
    internal IEnumerable<Counts> Files => _files.Values;

    internal void Start(string file) => _files.Add(file, new());
    internal void Read(string file) => _files[file].Read++;
    internal void Duplicate(SourceLocation source, SourceLocation original)
    {
        _files[source.RelativePath].Duplicates++;
        trace?.WriteLine($"Duplicate {source} matches {original}");
    }

    internal void Accept(TransactionOccurrence occurrence)
    {
        _files[occurrence.Source.RelativePath].Accepted++;
        var row = occurrence.Value;
        var key = new MonthlySummaryKey(row.Date.Year, row.Date.Month, row.Currency);
        trace?.WriteLine(FormattableString.Invariant(
            $"Accepted {key.Year:D4}-{key.Month:D2} {key.Currency} {Money.Format(row.Amount)}  {occurrence.Source}"));
        var current = _controls.GetValueOrDefault(key);
        _controls[key] = (current.Count + 1, Money.AddExact(current.Signed, row.Amount));
    }

    internal void Reject(SourceLocation source, string reason)
    {
        _files[source.RelativePath].Rejected++;
        _errors.Add($"{source} {reason}");
    }

    internal void FileError(string path, string reason)
    {
        _files[path].Incomplete = true;
        _errors.Add($"{path} — {reason}");
    }

    internal void Fail(string reason) => _errors.Add(reason);

    public void WriteTo(TextWriter log, TextWriter errors)
    {
        var totals = new Counts();
        foreach (var (path, counts) in _files)
        {
            log.WriteLine($"{path}  {counts}");
            totals.Read += counts.Read;
            totals.Accepted += counts.Accepted;
            totals.Duplicates += counts.Duplicates;
            totals.Rejected += counts.Rejected;
            totals.Incomplete |= counts.Incomplete;
        }
        log.WriteLine($"Total  {totals}");
        foreach (var issue in _errors)
            errors.WriteLine(issue);
    }
}

internal static class Reconciler
{
    public static void Check(RunDiagnostics run, IReadOnlyList<MonthlySummary> report)
    {
        foreach (var file in run.Files)
            if (!file.Incomplete && file.Read != file.Accepted + file.Duplicates + file.Rejected)
                run.Fail("Input row counts do not reconcile.");

        var remaining = run.Controls.Keys.ToHashSet();
        foreach (var row in report)
        {
            if (!remaining.Remove(row.Key) || run.Controls[row.Key] != (row.TransactionCount, row.Net))
                run.Fail($"Count or amount mismatch for {row.Key}.");
        }
        if (remaining.Count > 0 || report.Sum(r => r.TransactionCount) != run.Files.Sum(f => f.Accepted))
            run.Fail("The report omits or double-counts accepted transactions.");
    }
}
