using System.Text.RegularExpressions;

namespace DirectDebitTool.Core;

/// <summary>A direct debit client and their DDR (Direct Debit Request) details.</summary>
public sealed class Client
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Contact name exactly as it appears in Xero.</summary>
    public string XeroContactName { get; set; } = "";
    /// <summary>Other Xero names that should match this client (manual mapping fallback).</summary>
    public List<string> Aliases { get; set; } = [];
    /// <summary>Bank account title as written on the DDR (max 32 in the ABA file).</summary>
    public string AccountTitle { get; set; } = "";
    /// <summary>"xxx-xxx".</summary>
    public string Bsb { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public DateOnly? DdrSignedDate { get; set; }
    public string DdrSignatory { get; set; } = "";
    public string DdrReference { get; set; } = "";
    public bool Active { get; set; } = true;
    public string Notes { get; set; } = "";

    public bool HasDdr => DdrSignedDate.HasValue;
    public string MaskedAccount => BankDetails.Mask(AccountNumber);

    public List<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(XeroContactName)) errors.Add("Xero contact name is required.");
        var title = AbaText.Clean(AccountTitle);
        if (title.Length == 0) errors.Add("Account title is required.");
        else if (title.Length > AppSettings.AccountTitleWidth)
            errors.Add($"Account title is longer than {AppSettings.AccountTitleWidth} characters (after removing unsupported characters).");
        if (!BankDetails.IsValidBsb(Bsb)) errors.Add("BSB must be 6 digits (xxx-xxx).");
        if (!BankDetails.IsValidAccountNumber(AccountNumber))
            errors.Add($"Account number must be 1–{BankDetails.MaxAccountDigits} digits.");
        return errors;
    }

    public Client Clone()
    {
        var c = (Client)MemberwiseClone();
        c.Aliases = [.. Aliases];
        return c;
    }

    public void CopyFrom(Client other)
    {
        XeroContactName = other.XeroContactName;
        Aliases = [.. other.Aliases];
        AccountTitle = other.AccountTitle;
        Bsb = other.Bsb;
        AccountNumber = other.AccountNumber;
        DdrSignedDate = other.DdrSignedDate;
        DdrSignatory = other.DdrSignatory;
        DdrReference = other.DdrReference;
        Active = other.Active;
        Notes = other.Notes;
    }

    // Deliberately doesn't include bank details.
    public override string ToString() => XeroContactName;
}

public static partial class ClientMatcher
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>Comparison key: trimmed, single-spaced, upper case.</summary>
    public static string Key(string? s) => Whitespace().Replace((s ?? "").Trim(), " ").ToUpperInvariant();

    /// <summary>Exact contact name first, then the same name ignoring case/spacing, then aliases.</summary>
    public static Client? Find(IEnumerable<Client> clients, string? contact)
    {
        if (string.IsNullOrWhiteSpace(contact)) return null;
        var list = clients as IReadOnlyCollection<Client> ?? clients.ToList();
        var exact = list.FirstOrDefault(c => c.XeroContactName == contact);
        if (exact != null) return exact;
        var key = Key(contact);
        return list.FirstOrDefault(c => Key(c.XeroContactName) == key)
            ?? list.FirstOrDefault(c => c.Aliases.Any(a => Key(a) == key));
    }

    /// <summary>Names/aliases of <paramref name="candidate"/> already used by a different client.</summary>
    public static List<string> FindConflicts(IEnumerable<Client> clients, Client candidate)
    {
        var mine = new[] { candidate.XeroContactName }.Concat(candidate.Aliases)
            .Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        var conflicts = new List<string>();
        foreach (var other in clients.Where(c => c.Id != candidate.Id))
        {
            var theirs = new[] { other.XeroContactName }.Concat(other.Aliases).Select(Key).ToHashSet();
            conflicts.AddRange(mine.Where(n => theirs.Contains(Key(n))).Select(n => $"\"{n}\" is already used by {other.XeroContactName}"));
        }
        return conflicts;
    }
}

public enum RunStatus { Generated, Voided }

/// <summary>One generated ABA file.</summary>
public sealed class RunRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime CreatedAt { get; set; }
    public DateOnly ProcessingDate { get; set; }
    /// <summary>Folder name, e.g. "2026-12-15 run 1".</summary>
    public string Name { get; set; } = "";
    public string FolderPath { get; set; } = "";
    public string AbaFileName { get; set; } = "";
    public string SourceFileName { get; set; } = "";
    public BalancingMode BalancingMode { get; set; }
    public int Count { get; set; }
    public long TotalCents { get; set; }
    public RunStatus Status { get; set; } = RunStatus.Generated;
    public DateTime? VoidedAt { get; set; }
    public string VoidReason { get; set; } = "";
    public List<RunItem> Items { get; set; } = [];
}

/// <summary>One debited invoice. Only the masked account number is kept in history.</summary>
public sealed class RunItem
{
    public string InvoiceNumber { get; set; } = "";
    public string ContactName { get; set; } = "";
    public string AccountTitle { get; set; } = "";
    public DateOnly? DueDate { get; set; }
    public long AmountCents { get; set; }
    public string Bsb { get; set; } = "";
    public string MaskedAccount { get; set; } = "";
}

/// <summary>Everything inside the encrypted vault file.</summary>
public sealed class VaultData
{
    public int Version { get; set; } = 1;
    public List<Client> Clients { get; set; } = [];
    public List<RunRecord> Runs { get; set; } = [];
}
