using DirectDebitTool.Core;
using static DirectDebitTool.Tests.TestData;

namespace DirectDebitTool.Tests;

public class AbaWriterTests
{
    private static readonly DateOnly Processing = new(2026, 12, 15);
    private static readonly DebitItem Item = new("000-111", "12345678", "Example Client P.L.", 5500, "INV-0001");

    // Expected records, written out field by field from the BECS layout (independently of AbaWriter).
    private static readonly string Header =
        "0" + Spaces(17) + "01" + "XYZ" + Spaces(7) + "TEST BUSINESS".PadRight(26) + "123456" + "DIRECT DEBIT" + "151226" + Spaces(40);

    private static readonly string Debit =
        "1" + "000-111" + " 12345678" + " " + "13" + "0000005500" + "EXAMPLE CLIENT P.L.".PadRight(32)
        + "INV-0001".PadRight(18) + "111-222" + "333444555" + "TEST BUSINESS".PadRight(16) + "00000000";

    [Fact]
    public void Unbalanced_file_matches_expected_layout()
    {
        var expected = Header + "\r\n"
            + Debit + "\r\n"
            + "7" + "999-999" + Spaces(12) + "0000005500" + "0000000000" + "0000005500" + Spaces(24) + "000001" + Spaces(40) + "\r\n";

        Assert.Equal(expected, DirectDebitFile.Build(Settings(), Processing, [Item]));
    }

    [Fact]
    public void Balanced_file_adds_credit_to_trace_account_and_nets_to_zero()
    {
        var credit = "1" + "111-222" + "333444555" + " " + "50" + "0000005500" + "TEST BUSINESS".PadRight(32)
            + "DIRECT DEBIT".PadRight(18) + "111-222" + "333444555" + "TEST BUSINESS".PadRight(16) + "00000000";
        var expected = Header + "\r\n" + Debit + "\r\n" + credit + "\r\n"
            + "7" + "999-999" + Spaces(12) + "0000000000" + "0000005500" + "0000005500" + Spaces(24) + "000002" + Spaces(40) + "\r\n";

        Assert.Equal(expected, DirectDebitFile.Build(Settings(BalancingMode.Balanced), Processing, [Item]));
    }

    [Fact]
    public void Every_line_is_120_characters_with_crlf()
    {
        var items = Enumerable.Range(1, 25)
            .Select(i => new DebitItem("000-111", (1000 + i).ToString(), $"Client number {i} with a very long account title indeed", i * 1234L, $"INV-{i:0000}-EXTRA-LONG-REFERENCE"))
            .ToList();
        var text = DirectDebitFile.Build(Settings(BalancingMode.Balanced), Processing, items);

        Assert.EndsWith("\r\n", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        var lines = text.Split("\r\n")[..^1];
        Assert.Equal(1 + 25 + 1 + 1, lines.Length);
        Assert.All(lines, l => Assert.Equal(120, l.Length));
        Assert.All(AbaWriter.ToBytes(text), b => Assert.True(b < 128));
    }

    [Fact]
    public void Trailer_totals_and_count_are_correct()
    {
        var items = new[] { 100L, 2550L, 99_999L }.Select((c, i) => Item with { AmountCents = c, Reference = $"I{i}" }).ToList();
        var trailer = DirectDebitFile.Build(Settings(), Processing, items).Split("\r\n")[^2];

        Assert.Equal("0000102649", trailer[20..30]); // net
        Assert.Equal("0000000000", trailer[30..40]); // credits
        Assert.Equal("0000102649", trailer[40..50]); // debits
        Assert.Equal("000003", trailer[74..80]);     // count
    }

    [Theory]
    [InlineData("Café Owner's Ptñ Ltd", "CAFE OWNER'S PTN LTD")]
    [InlineData("  smith & co. (no. 2)  ", "SMITH & CO. (NO. 2)")]
    [InlineData("Bad|chars~here\"!", "BADCHARSHERE")]
    [InlineData("Line\nbreak\ttab", "LINE BREAK TAB")]
    public void Text_is_cleaned_to_the_allowed_set(string input, string expected) =>
        Assert.Equal(expected, AbaText.Clean(input));

    [Fact]
    public void Long_text_is_truncated_to_field_width()
    {
        var line = AbaWriter.DetailLine(new AbaDetail("000-111", "1", AbaTransactionCode.Debit, 1,
            new string('A', 40), new string('R', 30), "111-222", "9", new string('N', 20)));
        Assert.Equal(120, line.Length);
        Assert.Equal(new string('A', 32), line[30..62]);
        Assert.Equal(new string('R', 18), line[62..80]);
        Assert.Equal("        9", line[87..96]);
        Assert.Equal(new string('N', 16), line[96..112]);
    }

    [Theory]
    [InlineData("12-345", "1", 100)]
    [InlineData("000-111", "1234567890", 100)]
    [InlineData("000-111", "12a", 100)]
    [InlineData("000-111", "1", 0)]
    [InlineData("000-111", "1", -5)]
    [InlineData("000-111", "1", 10_000_000_000)]
    public void Invalid_details_are_rejected(string bsb, string account, long cents) =>
        Assert.Throws<AbaException>(() => AbaWriter.DetailLine(new AbaDetail(bsb, account, AbaTransactionCode.Debit, cents,
            "TITLE", "REF", "111-222", "9", "REMITTER")));

    [Fact]
    public void Incomplete_settings_are_rejected()
    {
        var ex = Assert.Throws<AbaException>(() => DirectDebitFile.Build(new AppSettings(), Processing, [Item]));
        Assert.Contains("APCA", ex.Message);
    }

    [Fact]
    public void Empty_file_is_rejected() =>
        Assert.Throws<AbaException>(() => DirectDebitFile.Build(Settings(), Processing, []));
}
