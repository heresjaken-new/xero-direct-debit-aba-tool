using DirectDebitTool.Core;
using static DirectDebitTool.Tests.TestData;

namespace DirectDebitTool.Tests;

public class RunBuilderTests
{
    private static readonly DateOnly Due = new(2026, 12, 15);

    private static XeroImport Import(params InvoiceLine[] lines)
    {
        var i = new XeroImport { SourceName = "test.csv", HasReferenceColumn = true, HasDueDateColumn = true };
        i.Lines.AddRange(lines);
        return i;
    }

    private static ReviewResult Build(XeroImport import, List<Client> clients, List<RunRecord>? runs = null, DueDateMode mode = DueDateMode.OnDate) =>
        RunBuilder.Build(import, clients, runs ?? [], "Direct Debit", mode, Due);

    [Fact]
    public void Matches_clients_and_blocks_problem_lines()
    {
        var ok = Client("Good Client");
        var suspended = Client("Suspended Client"); suspended.Active = false;
        var noDdr = Client("No DDR Client"); noDdr.DdrSignedDate = null;
        var badBank = Client("Bad Bank Client"); badBank.Bsb = "12";

        var r = Build(Import(
            Invoice("Good Client", "INV-1", 5500),
            Invoice("Suspended Client", "INV-2", 5500),
            Invoice("No DDR Client", "INV-3", 5500),
            Invoice("Bad Bank Client", "INV-4", 5500),
            Invoice("Unknown Client", "INV-5", 5500),
            Invoice("Good Client", "INV-6", -100),
            Invoice("Good Client", "INV-1", 5500)), [ok, suspended, noDdr, badBank]);

        Assert.Equal(7, r.Lines.Count);
        Assert.Equal(1, r.Lines.Count(l => l.Included));
        Assert.Equal(5500, r.IncludedTotal);
        Assert.Equal("Client is suspended", r.Lines.Single(l => l.Invoice.InvoiceNumber == "INV-2").Status);
        Assert.Equal("No DDR on file", r.Lines.Single(l => l.Invoice.InvoiceNumber == "INV-3").Status);
        Assert.Equal("Client bank details are incomplete", r.Lines.Single(l => l.Invoice.InvoiceNumber == "INV-4").Status);
        Assert.Equal("No stored client for this contact", r.Lines.Single(l => l.Invoice.InvoiceNumber == "INV-5").Status);
        Assert.Equal("Amount is zero or negative", r.Lines.Single(l => l.Invoice.InvoiceNumber == "INV-6").Status);
        Assert.Single(r.Lines, l => l.Invoice.InvoiceNumber == "INV-1" && l.Status.StartsWith("Duplicate of row"));
        Assert.All(r.Lines.Where(l => l.State == ReviewState.Blocked), l => Assert.False(l.CanInclude));
    }

    [Fact]
    public void Matches_by_alias_and_ignores_case_and_spacing()
    {
        var c = Client("Harbour Example PTY LTD");
        c.Aliases.Add("Harbour Example (Old Name)");
        var r = Build(Import(
            Invoice("harbour  example pty ltd", "INV-1", 100),
            Invoice("Harbour Example (Old Name)", "INV-2", 100)), [c]);
        Assert.All(r.Lines, l => Assert.Same(c, l.Client));
        Assert.All(r.Lines, l => Assert.True(l.Included));
    }

    [Fact]
    public void Filters_by_reference_and_due_date()
    {
        var c = Client();
        var import = Import(
            Invoice(c.XeroContactName, "INV-1", 100, Due),
            Invoice(c.XeroContactName, "INV-2", 100, Due.AddDays(-14)),
            Invoice(c.XeroContactName, "INV-3", 100, Due.AddDays(14)),
            Invoice(c.XeroContactName, "INV-4", 100, Due, reference: "Something else"));

        var onDate = Build(import, [c]);
        Assert.Equal(["INV-1"], onDate.Lines.Select(l => l.Invoice.InvoiceNumber));
        Assert.Equal(1, onDate.NotDirectDebit);
        Assert.Equal(2, onDate.OutsideDate);

        Assert.Equal(["INV-1", "INV-2"], Build(import, [c], mode: DueDateMode.OnOrBefore).Lines.Select(l => l.Invoice.InvoiceNumber));
        Assert.Equal(3, Build(import, [c], mode: DueDateMode.AnyDate).Lines.Count);
    }

    [Fact]
    public void Warns_about_invoices_already_in_an_active_run()
    {
        var c = Client();
        var previous = new RunRecord { Name = "2026-11-15 run 1", Items = [new RunItem { InvoiceNumber = "INV-1" }] };
        var import = Import(Invoice(c.XeroContactName, "INV-1", 100));

        var line = Assert.Single(Build(import, [c], [previous]).Lines);
        Assert.Equal(ReviewState.Warning, line.State);
        Assert.False(line.Included);
        Assert.True(line.CanInclude);
        Assert.Same(previous, line.PreviousRun);

        previous.Status = RunStatus.Voided;
        Assert.Equal(ReviewState.Ready, Assert.Single(Build(import, [c], [previous]).Lines).State);
    }

    [Theory]
    [InlineData(ProcessingDateMode.NextBusinessDay, 2026, 12, 3)] // Wed 2 Dec → Thu 3 Dec
    [InlineData(ProcessingDateMode.DueDate, 2026, 12, 15)]
    [InlineData(ProcessingDateMode.Custom, 2026, 12, 20)]
    public void Works_out_processing_date(ProcessingDateMode mode, int y, int m, int d) =>
        Assert.Equal(new DateOnly(y, m, d),
            RunBuilder.ProcessingDate(mode, today: new DateOnly(2026, 12, 2), dueDate: new DateOnly(2026, 12, 15), customDate: new DateOnly(2026, 12, 20)));

    [Theory]
    [InlineData(2026, 12, 2, 2026, 12, 3)]  // Wed → Thu
    [InlineData(2026, 12, 3, 2026, 12, 4)]  // Thu → Fri
    [InlineData(2026, 12, 4, 2026, 12, 7)]  // Fri → Mon
    [InlineData(2026, 12, 5, 2026, 12, 7)]  // Sat → Mon
    [InlineData(2026, 12, 6, 2026, 12, 7)]  // Sun → Mon
    public void Next_business_day_skips_weekends(int y, int m, int d, int ey, int em, int ed) =>
        Assert.Equal(new DateOnly(ey, em, ed), RunBuilder.NextBusinessDay(new DateOnly(y, m, d)));

    [Fact]
    public void Processing_date_defaults_to_next_business_day() =>
        Assert.Equal(ProcessingDateMode.NextBusinessDay, new AppSettings().DefaultProcessingDate);

    [Fact]
    public void Suggests_next_due_date()
    {
        var import = Import(
            Invoice("A", "1", 1, new DateOnly(2026, 11, 15)),
            Invoice("A", "2", 1, new DateOnly(2026, 12, 15)),
            Invoice("A", "3", 1, new DateOnly(2027, 1, 15)),
            Invoice("A", "4", 1, new DateOnly(2026, 12, 3), reference: "Other"));
        Assert.Equal(new DateOnly(2026, 12, 15), RunBuilder.SuggestDueDate(import, "Direct Debit", new DateOnly(2026, 12, 2)));
        Assert.Equal(new DateOnly(2027, 1, 15), RunBuilder.SuggestDueDate(import, "Direct Debit", new DateOnly(2027, 6, 1)));
    }
}

public class RunGeneratorTests : IDisposable
{
    private readonly string _dir = TestData.TempDir();
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Writes_run_folder_with_aba_summary_and_csv()
    {
        var s = Settings();
        var c = Client();
        var import = new XeroImport { SourceName = "report.csv", HasReferenceColumn = true, HasDueDateColumn = true };
        import.Lines.Add(Invoice(c.XeroContactName, "INV-0001", 5500));
        import.Lines.Add(Invoice(c.XeroContactName, "INV-0002", 1234));
        var review = RunBuilder.Build(import, [c], [], "Direct Debit", DueDateMode.OnDate, new DateOnly(2026, 12, 15));
        var processing = new DateOnly(2026, 12, 15);

        var run = RunGenerator.Generate(s, _dir, processing, review.IncludedLines.ToList(), "report.csv", [], new DateTime(2026, 12, 2, 10, 0, 0));

        Assert.Equal("2026-12-15 run 1", run.Record.Name);
        Assert.Equal(Path.Combine(_dir, "2026-12-15 run 1", "DD_20261215_run1.aba"), run.AbaPath);
        Assert.Equal(6734, run.Record.TotalCents);
        Assert.Equal(2, run.Record.Count);
        Assert.All(run.Record.Items, i => Assert.Equal("•••••5678", i.MaskedAccount));

        var expected = DirectDebitFile.Build(s, processing, [
            new DebitItem(c.Bsb, c.AccountNumber, c.AccountTitle, 5500, "INV-0001"),
            new DebitItem(c.Bsb, c.AccountNumber, c.AccountTitle, 1234, "INV-0002")]);
        Assert.Equal(expected, File.ReadAllText(run.AbaPath));

        var csv = File.ReadAllLines(run.CsvPath);
        Assert.Equal("Contact,Invoice Number,Due Date,Amount,Processing Date,Run", csv[0].TrimStart('﻿'));
        Assert.Equal("Example Client Pty Ltd,INV-0001,2026-12-15,55.00,2026-12-15,2026-12-15 run 1", csv[1]);
        Assert.Equal("TOTAL,,,67.34,,", csv[^1]);

        var summary = File.ReadAllText(run.SummaryPath);
        Assert.Contains("$67.34", summary);
        Assert.DoesNotContain("12345678", summary); // only masked account numbers outside the .aba

        // A second run for the same date gets the next number.
        var second = RunGenerator.Generate(s, _dir, processing, review.IncludedLines.ToList(), "report.csv", [run.Record], DateTime.Now);
        Assert.Equal("2026-12-15 run 2", second.Record.Name);
    }

    [Fact]
    public void Refuses_blocked_lines()
    {
        var blocked = new ReviewLine { Invoice = Invoice("X", "INV-9", 100), State = ReviewState.Blocked, Status = "No DDR on file", Included = true };
        Assert.Throws<AbaException>(() => RunGenerator.Generate(Settings(), _dir, new DateOnly(2026, 12, 15), [blocked], "x", [], DateTime.Now));
        Assert.Empty(Directory.GetDirectories(_dir));
    }
}

public class ClientAndSettingsTests
{
    [Theory]
    [InlineData("123456", "123-456")]
    [InlineData("123-456", "123-456")]
    [InlineData(" 123 456 ", "123-456")]
    [InlineData("12345", null)]
    [InlineData("123-4567", null)]
    [InlineData("abc-def", null)]
    public void Normalizes_bsb(string input, string? expected) =>
        Assert.Equal(expected, BankDetails.NormalizeBsb(input));

    [Theory]
    [InlineData("987654321", "•••••4321")]
    [InlineData("123456", "•••••456")]
    [InlineData("123", "•••••")]
    [InlineData("", "")]
    public void Masks_account_numbers(string input, string expected) =>
        Assert.Equal(expected, BankDetails.Mask(input));

    [Fact]
    public void Client_ToString_does_not_leak_bank_details()
    {
        var c = TestData.Client();
        Assert.DoesNotContain(c.AccountNumber, c.ToString());
    }

    [Fact]
    public void Detects_name_conflicts_between_clients()
    {
        var a = TestData.Client("Alpha Pty Ltd");
        var b = TestData.Client("Beta Pty Ltd");
        b.Aliases.Add("alpha pty ltd");
        Assert.Single(ClientMatcher.FindConflicts([a], b));
        Assert.Empty(ClientMatcher.FindConflicts([a], TestData.Client("Gamma Pty Ltd")));
        Assert.Empty(ClientMatcher.FindConflicts([a], a)); // a client doesn't conflict with itself
    }

    [Fact]
    public void Default_settings_contain_no_business_details()
    {
        // Real business details must only ever come from settings.json, never from code.
        var s = new AppSettings();
        Assert.All(new[] { s.BusinessName, s.Abn, s.FinancialInstitution, s.UserName, s.ApcaUserId, s.Description, s.RemitterName, s.TraceBsb, s.TraceAccount },
            Assert.Empty);
        Assert.False(s.IsComplete);
    }

    [Fact]
    public void Test_settings_are_valid() => Assert.Empty(TestData.Settings().Validate());

    [Fact]
    public void Settings_round_trip_through_json()
    {
        var path = Path.Combine(TestData.TempDir(), "settings.json");
        SettingsStore.Save(path, TestData.Settings(BalancingMode.Balanced));
        var loaded = SettingsStore.Load(path);
        Assert.Equal("123456", loaded.ApcaUserId);
        Assert.Equal(BalancingMode.Balanced, loaded.BalancingMode);
        Assert.Contains("\"Balanced\"", File.ReadAllText(path));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
