using DirectDebitTool.Core;

namespace DirectDebitTool.Tests;

/// <summary>Made-up business and bank details. Never put real details in committed tests.</summary>
internal static class TestData
{
    public static AppSettings Settings(BalancingMode mode = BalancingMode.Unbalanced) => new()
    {
        BusinessName = "Test Business",
        FinancialInstitution = "XYZ",
        UserName = "TEST BUSINESS",
        ApcaUserId = "123456",
        Description = "DIRECT DEBIT",
        RemitterName = "TEST BUSINESS",
        TraceBsb = "111-222",
        TraceAccount = "333444555",
        BalancingMode = mode,
    };

    public static Client Client(string name = "Example Client Pty Ltd", string title = "Example Client P.L.") => new()
    {
        XeroContactName = name,
        AccountTitle = title,
        Bsb = "000-111",
        AccountNumber = "12345678",
        DdrSignedDate = new DateOnly(2026, 11, 1),
        DdrSignatory = "A Person",
    };

    public static InvoiceLine Invoice(string contact, string number, long cents, DateOnly? due = null, string reference = "Direct Debit") =>
        new(2, contact, number, reference, new DateOnly(2026, 12, 1), due ?? new DateOnly(2026, 12, 15), cents);

    public static string Spaces(int n) => new(' ', n);

    public static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ddtool-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
