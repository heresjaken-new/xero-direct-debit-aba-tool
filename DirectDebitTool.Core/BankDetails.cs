using System.Globalization;

namespace DirectDebitTool.Core;

/// <summary>BSB / account number validation, formatting and masking.</summary>
public static class BankDetails
{
    public const int MaxAccountDigits = 9;

    public static string DigitsOnly(string? s) =>
        new((s ?? "").Where(char.IsAsciiDigit).ToArray());

    /// <summary>Returns the BSB as "xxx-xxx", or null when it isn't 6 digits.</summary>
    public static string? NormalizeBsb(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var trimmed = input.Trim();
        if (trimmed.Any(c => !(char.IsAsciiDigit(c) || c == '-' || c == ' '))) return null;
        var d = DigitsOnly(trimmed);
        return d.Length == 6 ? $"{d[..3]}-{d[3..]}" : null;
    }

    public static bool IsValidBsb(string? input) => NormalizeBsb(input) != null;

    /// <summary>Returns the account number as 1–9 digits (spaces/hyphens removed), or null when invalid.</summary>
    public static string? NormalizeAccountNumber(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var t = input.Trim().Replace(" ", "").Replace("-", "");
        if (t.Length is < 1 or > MaxAccountDigits || !t.All(char.IsAsciiDigit)) return null;
        return t;
    }

    public static bool IsValidAccountNumber(string? input) => NormalizeAccountNumber(input) != null;

    /// <summary>Masks an account number, e.g. "•••••2162". Never shows more than the last 4 digits.</summary>
    public static string Mask(string? account)
    {
        if (string.IsNullOrEmpty(account)) return "";
        int show = Math.Min(4, Math.Max(0, account.Length - 3));
        return "•••••" + account[^show..];
    }
}

/// <summary>Money helpers. Amounts are held as whole cents.</summary>
public static class Money
{
    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    public static long ToCents(decimal amount) =>
        (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

    public static string Format(long cents) =>
        (cents / 100m).ToString("C2", Au);

    /// <summary>Plain "1234.56" (for CSV files).</summary>
    public static string Plain(long cents) =>
        (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture);
}
