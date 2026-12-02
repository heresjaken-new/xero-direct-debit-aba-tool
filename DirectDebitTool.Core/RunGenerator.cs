using System.Globalization;
using System.Text;

namespace DirectDebitTool.Core;

public sealed class GeneratedRun
{
    public required RunRecord Record { get; init; }
    public required string FolderPath { get; init; }
    public required string AbaPath { get; init; }
    public required string SummaryPath { get; init; }
    public required string CsvPath { get; init; }
}

/// <summary>Writes a run folder: the .aba file, a summary and a CSV for the Xero batch deposit.</summary>
public static class RunGenerator
{
    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    public static GeneratedRun Generate(
        AppSettings settings,
        string outputRoot,
        DateOnly processingDate,
        IReadOnlyList<ReviewLine> lines,
        string sourceName,
        IReadOnlyList<RunRecord> existingRuns,
        DateTime now)
    {
        if (lines.Count == 0) throw new AbaException("No invoices are selected.");
        foreach (var l in lines)
            if (!l.CanInclude || l.Client == null)
                throw new AbaException($"{l.Invoice.InvoiceNumber} can't be included: {l.Status}.");

        var items = lines.Select(l => new DebitItem(
            l.Client!.Bsb, l.Client.AccountNumber, l.Client.AccountTitle, l.Invoice.AmountCents, l.Invoice.InvoiceNumber)).ToList();
        var aba = AbaWriter.ToBytes(DirectDebitFile.Build(settings, processingDate, items));

        // Pick "yyyy-MM-dd run N" that isn't used yet.
        Directory.CreateDirectory(outputRoot);
        int n = existingRuns.Count(r => r.ProcessingDate == processingDate) + 1;
        string name, folder;
        while (true)
        {
            name = $"{processingDate:yyyy-MM-dd} run {n}";
            folder = Path.Combine(outputRoot, name);
            if (!Directory.Exists(folder) && existingRuns.All(r => r.Name != name)) break;
            n++;
        }
        var baseName = $"DD_{processingDate:yyyyMMdd}_run{n}";

        var record = new RunRecord
        {
            CreatedAt = now,
            ProcessingDate = processingDate,
            Name = name,
            FolderPath = folder,
            AbaFileName = baseName + ".aba",
            SourceFileName = sourceName,
            BalancingMode = settings.BalancingMode,
            Count = items.Count,
            TotalCents = items.Sum(i => i.AmountCents),
            Items = lines.Select(l => new RunItem
            {
                InvoiceNumber = l.Invoice.InvoiceNumber.Trim(),
                ContactName = l.Invoice.Contact,
                AccountTitle = l.Client!.AccountTitle,
                DueDate = l.Invoice.DueDate,
                AmountCents = l.Invoice.AmountCents,
                Bsb = l.Client.Bsb,
                MaskedAccount = l.Client.MaskedAccount,
            }).ToList(),
        };

        var run = new GeneratedRun
        {
            Record = record,
            FolderPath = folder,
            AbaPath = Path.Combine(folder, baseName + ".aba"),
            SummaryPath = Path.Combine(folder, baseName + "_summary.txt"),
            CsvPath = Path.Combine(folder, baseName + "_xero_batch_deposit.csv"),
        };

        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllBytes(run.AbaPath, aba);
            File.WriteAllText(run.SummaryPath, Summary(settings, record), new UTF8Encoding(true));
            File.WriteAllText(run.CsvPath, BatchDepositCsv(record), new UTF8Encoding(true));
        }
        catch
        {
            Rollback(run);
            throw;
        }
        return run;
    }

    /// <summary>Removes a run folder written by <see cref="Generate"/> (used if saving the history fails).</summary>
    public static void Rollback(GeneratedRun run)
    {
        try { if (Directory.Exists(run.FolderPath)) Directory.Delete(run.FolderPath, recursive: true); }
        catch { /* best effort */ }
    }

    public static string Summary(AppSettings s, RunRecord r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("DIRECT DEBIT RUN" + (string.IsNullOrWhiteSpace(s.BusinessName) ? "" : $" — {s.BusinessName}"));
        sb.AppendLine(new string('=', 60));
        sb.AppendLine($"Run:              {r.Name}");
        sb.AppendLine($"Created:          {r.CreatedAt.ToString("d MMM yyyy h:mm tt", Au)}");
        sb.AppendLine($"Processing date:  {r.ProcessingDate.ToString("ddd d MMM yyyy", Au)}");
        sb.AppendLine($"ABA file:         {r.AbaFileName}");
        sb.AppendLine($"Mode:             {(r.BalancingMode == BalancingMode.Balanced ? "Balanced (with offsetting credit line)" : "Unbalanced (debits only)")}");
        sb.AppendLine($"Source report:    {r.SourceFileName}");
        sb.AppendLine($"Debits:           {r.Count}");
        sb.AppendLine($"Total:            {Money.Format(r.TotalCents)}");
        sb.AppendLine();

        string Row(string contact, string inv, string due, string amount, string title, string bsb, string acct) =>
            $"{Fit(contact, 34)} {Fit(inv, 14)} {Fit(due, 11)} {amount,12} {Fit(title, 32)} {bsb,-7} {acct}";

        sb.AppendLine(Row("Contact", "Invoice", "Due", "Amount", "Account title", "BSB", "Account"));
        sb.AppendLine(new string('-', 130));
        foreach (var i in r.Items)
            sb.AppendLine(Row(i.ContactName, i.InvoiceNumber, i.DueDate?.ToString("d MMM yyyy", Au) ?? "", Money.Format(i.AmountCents), i.AccountTitle, i.Bsb, i.MaskedAccount));
        sb.AppendLine(new string('-', 130));
        sb.AppendLine(Row("TOTAL", "", "", Money.Format(r.TotalCents), "", "", ""));
        sb.AppendLine();
        sb.AppendLine("Next steps: upload the .aba file to your bank's direct entry service, check the totals");
        sb.AppendLine("match this summary, and once the debits clear, record a batch deposit in Xero using");
        sb.AppendLine("the CSV in this folder. Don't mark invoices paid until dishonours have had time to come back.");
        return sb.ToString();
    }

    public static string BatchDepositCsv(RunRecord r)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Csv.Line("Contact", "Invoice Number", "Due Date", "Amount", "Processing Date", "Run"));
        foreach (var i in r.Items)
            sb.AppendLine(Csv.Line(
                Csv.Field(i.ContactName),
                Csv.Field(i.InvoiceNumber),
                i.DueDate?.ToString("yyyy-MM-dd") ?? "",
                Money.Plain(i.AmountCents),
                r.ProcessingDate.ToString("yyyy-MM-dd"),
                Csv.Field(r.Name)));
        sb.AppendLine(Csv.Line("TOTAL", "", "", Money.Plain(r.TotalCents), "", ""));
        return sb.ToString();
    }

    private static string Fit(string s, int width) => s.Length > width ? s[..(width - 1)] + "…" : s.PadRight(width);
}
