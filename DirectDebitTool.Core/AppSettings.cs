using System.Text.Json;
using System.Text.Json.Serialization;

namespace DirectDebitTool.Core;

/// <summary>How a new run's processing (debit) date is chosen.</summary>
public enum ProcessingDateMode
{
    /// <summary>The next weekday after the run is created (Friday–Sunday → Monday). Public holidays aren't known.</summary>
    NextBusinessDay,
    /// <summary>The due date chosen for the run.</summary>
    DueDate,
    /// <summary>A date picked by hand.</summary>
    Custom,
}

public enum BalancingMode
{
    /// <summary>Debit lines only (no offsetting credit record).</summary>
    Unbalanced,
    /// <summary>Adds a credit line to the trace account for the total so the file nets to zero.</summary>
    Balanced,
}

/// <summary>
/// Business and bank settings. Every default is blank on purpose: real values are entered
/// in the app and saved to settings.json next to the exe, never in source code.
/// </summary>
public sealed class AppSettings
{
    public const int UserNameWidth = 26;
    public const int DescriptionWidth = 12;
    public const int RemitterWidth = 16;
    public const int AccountTitleWidth = 32;

    /// <summary>Display name (window title, summaries). Not written to the ABA file.</summary>
    public string BusinessName { get; set; } = "";
    public string Abn { get; set; } = "";

    /// <summary>3-letter bank code for the header record, e.g. "BEN", "CBA", "WBC".</summary>
    public string FinancialInstitution { get; set; } = "";
    /// <summary>Name of the direct entry user, as registered with the bank (max 26).</summary>
    public string UserName { get; set; } = "";
    /// <summary>6-digit APCA / direct entry user ID.</summary>
    public string ApcaUserId { get; set; } = "";
    /// <summary>Header description (max 12), e.g. "DIRECT DEBIT".</summary>
    public string Description { get; set; } = "";
    /// <summary>Remitter name on each detail line (max 16) — what the client sees on their statement.</summary>
    public string RemitterName { get; set; } = "";
    /// <summary>Your account that receives the money (also used for traces/returns).</summary>
    public string TraceBsb { get; set; } = "";
    public string TraceAccount { get; set; } = "";

    public BalancingMode BalancingMode { get; set; } = BalancingMode.Unbalanced;
    /// <summary>Account title on the balancing credit line. Blank = use <see cref="UserName"/>.</summary>
    public string BalancingAccountTitle { get; set; } = "";

    /// <summary>Folder for generated runs. Relative paths are relative to the app folder.</summary>
    public string OutputFolder { get; set; } = "ABA Files";
    /// <summary>Only invoices whose Xero "Invoice Reference" equals this are included. Blank = all.</summary>
    public string DirectDebitReference { get; set; } = "Direct Debit";
    /// <summary>Processing date a new run starts with. Can be changed per run.</summary>
    public ProcessingDateMode DefaultProcessingDate { get; set; } = ProcessingDateMode.NextBusinessDay;
    /// <summary>Lock the client store after this many idle minutes (0 = never).</summary>
    public int AutoLockMinutes { get; set; } = 15;
    /// <summary>Version of the disclaimer the user has accepted (0 = not yet).</summary>
    public int DisclaimerVersion { get; set; }

    /// <summary>Address of the user's saved Aged Receivables Detail report in Xero (opened by "Open report in Xero").</summary>
    public string XeroReportUrl { get; set; } = "";

    /// <summary>Look for a newer release on GitHub when the app opens (and about once a day while it stays open).</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>A release the user chose to skip, e.g. "1.2.0".</summary>
    public string SkippedUpdateVersion { get; set; } = "";

    /// <summary>True when <paramref name="url"/> is blank or an https address on xero.com.</summary>
    public static bool IsValidXeroUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)
            && u.Scheme == Uri.UriSchemeHttps
            && (u.Host.Equals("xero.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".xero.com", StringComparison.OrdinalIgnoreCase));
    }

    public string EffectiveBalancingTitle =>
        string.IsNullOrWhiteSpace(BalancingAccountTitle) ? UserName : BalancingAccountTitle;

    /// <summary>Problems that would stop a valid ABA file being produced (plus a few sanity checks).</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();

        var fi = AbaText.Clean(FinancialInstitution);
        if (fi.Length != 3 || !fi.All(char.IsAsciiLetterUpper))
            errors.Add("Bank code must be 3 letters (e.g. BEN).");

        CheckText(errors, "Direct entry user name", UserName, UserNameWidth);
        CheckText(errors, "Header description", Description, DescriptionWidth);
        CheckText(errors, "Remitter name", RemitterName, RemitterWidth);

        if (BankDetails.DigitsOnly(ApcaUserId).Length != 6 || ApcaUserId.Trim().Length != 6)
            errors.Add("APCA user ID must be exactly 6 digits.");
        if (!BankDetails.IsValidBsb(TraceBsb))
            errors.Add("Your BSB must be 6 digits (xxx-xxx).");
        if (!BankDetails.IsValidAccountNumber(TraceAccount))
            errors.Add($"Your account number must be 1–{BankDetails.MaxAccountDigits} digits.");
        if (AbaText.Clean(BalancingAccountTitle).Length > AccountTitleWidth)
            errors.Add($"Balancing account title is longer than {AccountTitleWidth} characters.");

        if (!string.IsNullOrWhiteSpace(Abn) && BankDetails.DigitsOnly(Abn).Length != 11)
            errors.Add("ABN must be 11 digits (or left blank).");
        if (string.IsNullOrWhiteSpace(OutputFolder))
            errors.Add("Output folder is required.");
        if (!IsValidXeroUrl(XeroReportUrl))
            errors.Add("Xero report link must be an https:// address on xero.com (or left blank).");
        if (AutoLockMinutes is < 0 or > 480)
            errors.Add("Auto-lock must be between 0 and 480 minutes.");

        return errors;
    }

    private static void CheckText(List<string> errors, string label, string value, int width)
    {
        var c = AbaText.Clean(value);
        if (c.Length == 0) errors.Add($"{label} is required.");
        else if (c.Length > width) errors.Add($"{label} is longer than {width} characters.");
    }

    public bool IsComplete => Validate().Count == 0;

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}

public static class SettingsStore
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        // Lenient enums: a value written by an older or newer version that this one doesn't know
        // falls back to the default instead of making the whole file unreadable.
        Converters = { new LenientEnumConverterFactory() },
    };

    public static AppSettings Load(string path)
    {
        if (!File.Exists(path)) return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"settings.json couldn't be read ({ex.Message}). Fix or delete the file.", ex);
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        FileUtil.WriteAtomic(path, System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(settings, Json)), backups: 0);
    }
}

/// <summary>
/// Writes enums as their names. Reads names (any case) or numbers; anything unrecognised becomes the
/// enum's default value, so settings and vault files stay readable across app versions.
/// </summary>
public sealed class LenientEnumConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(LenientEnumConverter<>).MakeGenericType(typeToConvert))!;

    private sealed class LenientEnumConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    var s = reader.GetString();
                    return Enum.TryParse<T>(s, ignoreCase: true, out var named) && Enum.IsDefined(named) ? named : default;
                case JsonTokenType.Number when reader.TryGetInt32(out var n):
                    var value = (T)Enum.ToObject(typeof(T), n);
                    return Enum.IsDefined(value) ? value : default;
                default:
                    reader.Skip();
                    return default;
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
