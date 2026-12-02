namespace DirectDebitTool.Core;

public enum DueDateMode
{
    /// <summary>Due exactly on the chosen date.</summary>
    OnDate,
    /// <summary>Due on or before the chosen date (catches overdue ones).</summary>
    OnOrBefore,
    /// <summary>Ignore due dates.</summary>
    AnyDate,
}

public enum ReviewState
{
    Ready,
    /// <summary>Can be included, but needs a look (e.g. already in an earlier run). Unticked by default.</summary>
    Warning,
    /// <summary>Can't be included.</summary>
    Blocked,
}

public sealed class ReviewLine
{
    public required InvoiceLine Invoice { get; init; }
    public Client? Client { get; init; }
    public ReviewState State { get; init; }
    public string Status { get; init; } = "";
    public RunRecord? PreviousRun { get; init; }
    public bool Included { get; set; }
    public bool CanInclude => State != ReviewState.Blocked;
}

public sealed class ReviewResult
{
    public List<ReviewLine> Lines { get; } = [];
    /// <summary>Rows dropped because the reference isn't the direct debit one.</summary>
    public int NotDirectDebit { get; set; }
    /// <summary>Direct debit rows dropped by the due date filter.</summary>
    public int OutsideDate { get; set; }
    public IEnumerable<ReviewLine> IncludedLines => Lines.Where(l => l.Included && l.CanInclude);
    public long IncludedTotal => IncludedLines.Sum(l => l.Invoice.AmountCents);
}

/// <summary>Filters an import to direct debit invoices and checks each against the stored clients and run history.</summary>
public static class RunBuilder
{
    public static ReviewResult Build(
        XeroImport import,
        IReadOnlyList<Client> clients,
        IReadOnlyList<RunRecord> runs,
        string reference,
        DueDateMode mode,
        DateOnly date)
    {
        var result = new ReviewResult();
        var refKey = ClientMatcher.Key(reference);

        // Invoice number → most recent active run that already debited it.
        var debited = new Dictionary<string, RunRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var run in runs.Where(r => r.Status == RunStatus.Generated).OrderBy(r => r.CreatedAt))
            foreach (var item in run.Items)
                debited[item.InvoiceNumber.Trim()] = run;

        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var inv in import.Lines.OrderBy(l => l.Contact, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.InvoiceNumber))
        {
            if (refKey.Length > 0 && ClientMatcher.Key(inv.Reference) != refKey) { result.NotDirectDebit++; continue; }

            bool inRange = mode switch
            {
                DueDateMode.OnDate => inv.DueDate == date,
                DueDateMode.OnOrBefore => inv.DueDate.HasValue && inv.DueDate.Value <= date,
                _ => true,
            };
            if (!inRange) { result.OutsideDate++; continue; }

            var client = ClientMatcher.Find(clients, inv.Contact);
            var invoiceKey = inv.InvoiceNumber.Trim();
            debited.TryGetValue(invoiceKey, out var previous);

            (ReviewState state, string status) = true switch
            {
                _ when seen.TryGetValue(invoiceKey, out var row) => (ReviewState.Blocked, $"Duplicate of row {row} in this report"),
                _ when client == null => (ReviewState.Blocked, "No stored client for this contact"),
                _ when !client.Active => (ReviewState.Blocked, "Client is suspended"),
                _ when !client.HasDdr => (ReviewState.Blocked, "No DDR on file"),
                _ when client.Validate().Count > 0 => (ReviewState.Blocked, "Client bank details are incomplete"),
                _ when inv.AmountCents <= 0 => (ReviewState.Blocked, "Amount is zero or negative"),
                _ when inv.AmountCents > AbaWriter.MaxAmountCents => (ReviewState.Blocked, "Amount is too large"),
                _ when previous != null => (ReviewState.Warning, $"Already debited in {previous.Name}"),
                _ => (ReviewState.Ready, "Ready"),
            };
            seen.TryAdd(invoiceKey, inv.RowNumber);

            result.Lines.Add(new ReviewLine
            {
                Invoice = inv,
                Client = client,
                State = state,
                Status = status,
                PreviousRun = previous,
                Included = state == ReviewState.Ready,
            });
        }
        return result;
    }

    /// <summary>The next weekday after <paramref name="today"/>, skipping Saturday and Sunday.</summary>
    public static DateOnly NextBusinessDay(DateOnly today)
    {
        var d = today.AddDays(1);
        while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(1);
        return d;
    }

    /// <summary>The processing date for a run under the given mode.</summary>
    public static DateOnly ProcessingDate(ProcessingDateMode mode, DateOnly today, DateOnly dueDate, DateOnly customDate) => mode switch
    {
        ProcessingDateMode.NextBusinessDay => NextBusinessDay(today),
        ProcessingDateMode.DueDate => dueDate,
        _ => customDate,
    };

    /// <summary>
    /// The date to pre-select after an import: the earliest direct debit due date that's today or later,
    /// otherwise the latest one.
    /// </summary>
    public static DateOnly? SuggestDueDate(XeroImport import, string reference, DateOnly today)
    {
        var refKey = ClientMatcher.Key(reference);
        var dates = import.Lines
            .Where(l => refKey.Length == 0 || ClientMatcher.Key(l.Reference) == refKey)
            .Where(l => l.DueDate.HasValue)
            .Select(l => l.DueDate!.Value)
            .Distinct().OrderBy(d => d).ToList();
        if (dates.Count == 0) return null;
        return dates.FirstOrDefault(d => d >= today, dates[^1]);
    }
}
