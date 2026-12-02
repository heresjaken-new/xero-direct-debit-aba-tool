using System.Text;

namespace DirectDebitTool.Core;

public enum AbaTransactionCode
{
    /// <summary>Externally initiated debit.</summary>
    Debit = 13,
    /// <summary>Externally initiated credit.</summary>
    Credit = 50,
}

/// <summary>Type 0 descriptive record.</summary>
public sealed record AbaHeader(
    string FinancialInstitution,
    string UserName,
    string ApcaUserId,
    string Description,
    DateOnly ProcessingDate,
    int ReelSequence = 1);

/// <summary>Type 1 detail record.</summary>
public sealed record AbaDetail(
    string Bsb,
    string AccountNumber,
    AbaTransactionCode Code,
    long AmountCents,
    string AccountTitle,
    string LodgementReference,
    string TraceBsb,
    string TraceAccount,
    string RemitterName,
    long WithholdingCents = 0);

/// <summary>Writes BECS direct entry ("ABA") files: fixed-width 120-character lines, CRLF line endings.</summary>
public static class AbaWriter
{
    public const int LineLength = 120;
    public const string LineEnding = "\r\n";
    public const long MaxAmountCents = 9_999_999_999;

    public static string HeaderLine(AbaHeader h)
    {
        var fi = AbaText.Clean(h.FinancialInstitution);
        if (fi.Length != 3) throw new AbaException("Bank code must be 3 letters.");
        var apca = h.ApcaUserId.Trim();
        if (apca.Length != 6 || !apca.All(char.IsAsciiDigit)) throw new AbaException("APCA user ID must be 6 digits.");
        if (AbaText.Clean(h.UserName).Length == 0) throw new AbaException("Direct entry user name is required.");
        if (h.ReelSequence is < 1 or > 99) throw new AbaException("Reel sequence must be 1–99.");

        var line = "0"
            + AbaText.Blanks(17)
            + AbaText.Number(h.ReelSequence, 2)
            + fi
            + AbaText.Blanks(7)
            + AbaText.Left(h.UserName, 26)
            + apca
            + AbaText.Left(h.Description, 12)
            + h.ProcessingDate.ToString("ddMMyy", System.Globalization.CultureInfo.InvariantCulture)
            + AbaText.Blanks(40);
        return Check(line, "header");
    }

    public static string DetailLine(AbaDetail d)
    {
        var bsb = BankDetails.NormalizeBsb(d.Bsb) ?? throw new AbaException($"Invalid BSB for {Describe(d)}.");
        var acct = BankDetails.NormalizeAccountNumber(d.AccountNumber) ?? throw new AbaException($"Invalid account number for {Describe(d)}.");
        var traceBsb = BankDetails.NormalizeBsb(d.TraceBsb) ?? throw new AbaException("Invalid trace BSB in settings.");
        var traceAcct = BankDetails.NormalizeAccountNumber(d.TraceAccount) ?? throw new AbaException("Invalid trace account number in settings.");
        if (d.AmountCents is <= 0 or > MaxAmountCents) throw new AbaException($"Invalid amount for {Describe(d)}.");
        if (AbaText.Clean(d.AccountTitle).Length == 0) throw new AbaException($"Account title is missing for {Describe(d)}.");

        var line = "1"
            + bsb
            + AbaText.Right(acct, 9)
            + " "
            + ((int)d.Code).ToString("00")
            + AbaText.Number(d.AmountCents, 10)
            + AbaText.Left(d.AccountTitle, 32)
            + AbaText.Left(d.LodgementReference, 18)
            + traceBsb
            + AbaText.Right(traceAcct, 9)
            + AbaText.Left(d.RemitterName, 16)
            + AbaText.Number(d.WithholdingCents, 8);
        return Check(line, "detail");
    }

    public static string TrailerLine(IReadOnlyList<AbaDetail> details)
    {
        long credits = details.Where(d => d.Code == AbaTransactionCode.Credit).Sum(d => d.AmountCents);
        long debits = details.Where(d => d.Code == AbaTransactionCode.Debit).Sum(d => d.AmountCents);
        var line = "7"
            + "999-999"
            + AbaText.Blanks(12)
            + AbaText.Number(Math.Abs(credits - debits), 10)
            + AbaText.Number(credits, 10)
            + AbaText.Number(debits, 10)
            + AbaText.Blanks(24)
            + AbaText.Number(details.Count, 6)
            + AbaText.Blanks(40);
        return Check(line, "total");
    }

    /// <summary>Whole file as text; every line (including the last) ends in CRLF.</summary>
    public static string Build(AbaHeader header, IReadOnlyList<AbaDetail> details)
    {
        if (details.Count == 0) throw new AbaException("There are no transactions to write.");
        var sb = new StringBuilder();
        sb.Append(HeaderLine(header)).Append(LineEnding);
        foreach (var d in details) sb.Append(DetailLine(d)).Append(LineEnding);
        sb.Append(TrailerLine(details)).Append(LineEnding);
        return sb.ToString();
    }

    /// <summary>ASCII bytes, no BOM.</summary>
    public static byte[] ToBytes(string content)
    {
        if (content.Any(c => c > 127)) throw new AbaException("ABA content contains non-ASCII characters.");
        return Encoding.ASCII.GetBytes(content);
    }

    private static string Check(string line, string kind)
    {
        if (line.Length != LineLength)
            throw new AbaException($"Internal error: ABA {kind} record is {line.Length} characters, expected {LineLength}.");
        return line;
    }

    private static string Describe(AbaDetail d) =>
        string.IsNullOrWhiteSpace(d.LodgementReference) ? AbaText.Clean(d.AccountTitle) : d.LodgementReference.Trim();
}

/// <summary>One debit to collect.</summary>
public sealed record DebitItem(string Bsb, string AccountNumber, string AccountTitle, long AmountCents, string Reference);

/// <summary>Builds a direct debit ABA file from the app settings.</summary>
public static class DirectDebitFile
{
    public static List<AbaDetail> Details(AppSettings s, IReadOnlyList<DebitItem> items)
    {
        var details = items.Select(i => new AbaDetail(
            i.Bsb, i.AccountNumber, AbaTransactionCode.Debit, i.AmountCents, i.AccountTitle, i.Reference,
            s.TraceBsb, s.TraceAccount, s.RemitterName)).ToList();

        if (s.BalancingMode == BalancingMode.Balanced && details.Count > 0)
        {
            long total = details.Sum(d => d.AmountCents);
            details.Add(new AbaDetail(
                s.TraceBsb, s.TraceAccount, AbaTransactionCode.Credit, total, s.EffectiveBalancingTitle, s.Description,
                s.TraceBsb, s.TraceAccount, s.RemitterName));
        }
        return details;
    }

    public static string Build(AppSettings s, DateOnly processingDate, IReadOnlyList<DebitItem> items)
    {
        var errors = s.Validate();
        if (errors.Count > 0) throw new AbaException("Settings are incomplete:\n• " + string.Join("\n• ", errors));
        var header = new AbaHeader(s.FinancialInstitution, s.UserName, s.ApcaUserId, s.Description, processingDate);
        return AbaWriter.Build(header, Details(s, items));
    }
}
