using System.Globalization;
using System.Text;

namespace DirectDebitTool.Core;

/// <summary>Cleans and pads text for fixed-width ABA (BECS direct entry) fields.</summary>
public static class AbaText
{
    /// <summary>Characters kept in ABA text fields (after upper-casing). Everything else is dropped.</summary>
    public const string AllowedCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 &'()*+,-./:;?@#_=";

    /// <summary>Upper-cases, folds accents and typographic punctuation, and strips characters outside the allowed set.</summary>
    public static string Clean(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = ch switch
            {
                '\t' or '\r' or '\n' or ' ' => ' ',
                '‘' or '’' => '\'',
                '–' or '—' => '-',
                _ => char.ToUpperInvariant(ch),
            };
            if (AllowedCharacters.Contains(c)) sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    /// <summary>Cleaned text, truncated to <paramref name="width"/> and left-justified with spaces.</summary>
    public static string Left(string? s, int width)
    {
        var c = Clean(s);
        return c.Length > width ? c[..width] : c.PadRight(width);
    }

    /// <summary>Right-justifies an already-valid value (no cleaning).</summary>
    public static string Right(string s, int width, char pad = ' ')
    {
        if (s.Length > width) throw new AbaException($"Value is longer than {width} characters.");
        return s.PadLeft(width, pad);
    }

    /// <summary>A non-negative number, zero-filled to <paramref name="width"/>.</summary>
    public static string Number(long value, int width)
    {
        if (value < 0) throw new AbaException("Negative amounts can't be written to an ABA file.");
        var t = value.ToString(CultureInfo.InvariantCulture);
        if (t.Length > width) throw new AbaException($"Amount {Money.Format(value)} is too large for the ABA file.");
        return t.PadLeft(width, '0');
    }

    public static string Blanks(int n) => new(' ', n);
}

public sealed class AbaException(string message) : Exception(message);
