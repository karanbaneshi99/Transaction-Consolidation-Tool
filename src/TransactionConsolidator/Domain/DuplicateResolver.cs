namespace TransactionConsolidator.Domain;

public static class DuplicateResolver
{
    public static Resolution Resolve(TransactionGroup group)
    {
        var rows = group.Occurrences;
        if (rows.Count == 0)
            throw new ArgumentException("An identity group cannot be empty.", nameof(group));

        // Decide the whole group before assigning a single duplicate or accepting a payment.
        var winner = 0;
        for (var i = 1; i < rows.Count; i++)
        {
            if (rows[i].Value != rows[0].Value)
                return new(null, [], rows.Select(r => r.Source).ToArray());

            if (ComesBefore(rows[i].Source, rows[winner].Source))
                winner = i;
        }

        if (rows.Count == 1)
            return new(rows[0], [], []);

        var repeats = rows.Where((_, index) => index != winner).Select(r => r.Source).ToArray();
        return new(rows[winner], repeats, []);
    }

    private static bool ComesBefore(SourceLocation a, SourceLocation b)
    {
        var order = string.CompareOrdinal(a.RelativePath, b.RelativePath);
        return order < 0 || (order == 0 && a.RecordNumber < b.RecordNumber);
    }
}
