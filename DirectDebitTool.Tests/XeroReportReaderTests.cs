using System.IO.Compression;
using System.Security;
using System.Text;
using DirectDebitTool.Core;

namespace DirectDebitTool.Tests;

public class XeroReportReaderTests
{
    private static XeroImport Csv(string text) =>
        XeroReportReader.ReadCsv(new MemoryStream(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray()), "test.csv");

    private const string Standard = """
        Aged Receivables Detail
        Demo Company (AU)
        As at 2 December 2026

        Contact,Invoice Date,Due Date,Invoice Number,Invoice Reference,< 1 Month,1 Month,2 Months,3 Months,Older,Total
        Example Client Pty Ltd,1 Dec 2026,15 Dec 2026,INV-0001,Direct Debit,55.00,,,,,55.00
        "Smith & Co, Builders",1 Dec 2026,15 Dec 2026,INV-0002,direct debit,"1,210.50",,,,,"1,210.50"
        Other Client,1 Nov 2026,15 Nov 2026,INV-0003,PO 123,,99.00,,,,99.00
        Credit Client,1 Dec 2026,15 Dec 2026,CN-0001,Direct Debit,(20.00),,,,,(20.00)

        Total,,,,,"1,245.50",99.00,,,,"1,344.50"
        """;

    [Fact]
    public void Reads_standard_export_skipping_titles_blanks_and_totals()
    {
        var r = Csv(Standard);
        Assert.Empty(r.Warnings);
        Assert.True(r.HasReferenceColumn);
        Assert.Equal(4, r.Lines.Count);

        var first = r.Lines[0];
        Assert.Equal("Example Client Pty Ltd", first.Contact);
        Assert.Equal("INV-0001", first.InvoiceNumber);
        Assert.Equal("Direct Debit", first.Reference);
        Assert.Equal(new DateOnly(2026, 12, 1), first.InvoiceDate);
        Assert.Equal(new DateOnly(2026, 12, 15), first.DueDate);
        Assert.Equal(5500, first.AmountCents);

        Assert.Equal("Smith & Co, Builders", r.Lines[1].Contact);
        Assert.Equal(121050, r.Lines[1].AmountCents);
        Assert.Equal(-2000, r.Lines[3].AmountCents);
    }

    [Fact]
    public void Carries_contact_group_headings_down_when_there_is_no_contact_column()
    {
        var r = Csv("""
            Invoice Date,Due Date,Invoice Number,Invoice Reference,Total
            Example Client Pty Ltd
            1 Dec 2026,15 Dec 2026,INV-0001,Direct Debit,55.00
            1 Dec 2026,15 Jan 2027,INV-0004,Direct Debit,55.00
            Total Example Client Pty Ltd,,,,110.00
            Second Client
            1 Dec 2026,15 Dec 2026,INV-0005,Direct Debit,$80.00
            Total Second Client,,,,80.00
            """);
        Assert.Equal(["Example Client Pty Ltd", "Example Client Pty Ltd", "Second Client"], r.Lines.Select(l => l.Contact));
        Assert.Equal(8000, r.Lines[2].AmountCents);
    }

    [Fact]
    public void Reports_unreadable_rows_as_warnings()
    {
        var r = Csv("""
            Contact,Due Date,Invoice Number,Invoice Reference,Total
            A,15 Dec 2026,INV-1,Direct Debit,abc
            B,not a date,INV-2,Direct Debit,10.00
            """);
        Assert.Equal(2, r.Warnings.Count);
        var line = Assert.Single(r.Lines);
        Assert.Null(line.DueDate);
    }

    [Fact]
    public void Missing_header_row_is_an_error() =>
        Assert.Throws<XeroReportException>(() => Csv("Just,some,columns\n1,2,3\n"));

    [Theory]
    [InlineData("1 Dec 2026", 2026, 12, 1)]
    [InlineData("01 Dec 2026", 2026, 12, 1)]
    [InlineData("15/12/2026", 2026, 12, 15)]
    [InlineData("2026-12-15", 2026, 12, 15)]
    [InlineData("5 January 2027", 2027, 1, 5)]
    public void Parses_date_formats(string text, int y, int m, int d) =>
        Assert.Equal(new DateOnly(y, m, d), XeroReportReader.ParseDate(text));

    [Fact]
    public void Reads_xlsx_with_numeric_dates()
    {
        // Row 1 title, row 3 header, row 4 data with an Excel serial date and a numeric total.
        var dueSerial = new DateTime(2026, 12, 15).ToOADate();
        var xlsx = MakeXlsx(
        [
            ["Aged Receivables Detail"],
            [],
            ["Contact", "Invoice Date", "Due Date", "Invoice Number", "Invoice Reference", "Total"],
            ["Example Client Pty Ltd", "1 Dec 2026", dueSerial, "INV-0001", "Direct Debit", 55.0],
            ["Total", null, null, null, null, 55.0],
        ]);
        var r = XeroReportReader.ReadExcel(new MemoryStream(xlsx), "test.xlsx");
        var line = Assert.Single(r.Lines);
        Assert.Equal(new DateOnly(2026, 12, 15), line.DueDate);
        Assert.Equal(new DateOnly(2026, 12, 1), line.InvoiceDate);
        Assert.Equal(5500, line.AmountCents);
    }

    /// <summary>Builds a minimal one-sheet .xlsx (inline strings and numbers).</summary>
    private static byte[] MakeXlsx(object?[][] rows)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            Add("[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                <Default Extension="xml" ContentType="application/xml"/>
                <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                </Types>
                """);
            Add("_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Add("xl/workbook.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                <sheets><sheet name="Report" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);
            Add("xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                </Relationships>
                """);

            var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");
            for (int r = 0; r < rows.Length; r++)
            {
                sb.Append($"<row r=\"{r + 1}\">");
                for (int c = 0; c < rows[r].Length; c++)
                {
                    var cellRef = $"{(char)('A' + c)}{r + 1}";
                    switch (rows[r][c])
                    {
                        case string s: sb.Append($"<c r=\"{cellRef}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(s)}</t></is></c>"); break;
                        case double d: sb.Append($"<c r=\"{cellRef}\"><v>{d.ToString(System.Globalization.CultureInfo.InvariantCulture)}</v></c>"); break;
                    }
                }
                sb.Append("</row>");
            }
            sb.Append("</sheetData></worksheet>");
            Add("xl/worksheets/sheet1.xml", sb.ToString());
        }
        return ms.ToArray();
    }
}
