using System.Globalization;
using System.Text;
using ExcelDataReader;

namespace DirectDebitTool.Core;

/// <summary>One invoice row from the Xero Aged Receivables Detail export.</summary>
public sealed record InvoiceLine(
    int RowNumber,
    string Contact,
    string InvoiceNumber,
    string Reference,
    DateOnly? InvoiceDate,
    DateOnly? DueDate,
    long AmountCents);

public sealed class XeroImport
{
    public string SourceName { get; init; } = "";
    public List<InvoiceLine> Lines { get; } = [];
    /// <summary>Rows that looked like data but couldn't be read.</summary>
    public List<string> Warnings { get; } = [];
    public bool HasReferenceColumn { get; set; }
    public bool HasDueDateColumn { get; set; }
}

public sealed class XeroReportException(string message) : Exception(message);

/// <summary>
/// Reads a Xero Aged Receivables Detail export (.csv or .xlsx). Finds the header row by column
/// names, skips titles, blank rows and totals, and copies contact group headings down when the
/// report has no Contact column.
/// </summary>
public static class XeroReportReader
{
    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    private static readonly string[] DateFormats =
    [
        "d MMM yyyy", "dd MMM yyyy", "d MMMM yyyy", "dd MMMM yyyy", "d-MMM-yyyy", "d-MMM-yy",
        "d/MM/yyyy", "dd/MM/yyyy", "d/M/yyyy", "d/MM/yy", "yyyy-MM-dd",
    ];

    public static XeroImport Read(string path)
    {
        var name = Path.GetFileName(path);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ext switch
        {
            ".csv" or ".txt" => ReadCsv(stream, name),
            ".xlsx" or ".xls" => ReadExcel(stream, name),
            _ => throw new XeroReportException("Choose a .csv or .xlsx export from Xero."),
        };
    }

    public static XeroImport ReadCsv(Stream stream, string name)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var rows = Csv.Parse(reader).Select(r => r.Cast<object?>().ToArray()).ToList();
        return Interpret(rows, name);
    }

    public static XeroImport ReadExcel(Stream stream, string name)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var reader = ExcelReaderFactory.CreateReader(stream);
        XeroReportException? first = null;
        do
        {
            var rows = new List<object?[]>();
            while (reader.Read())
            {
                var row = new object?[reader.FieldCount];
                for (int i = 0; i < row.Length; i++) row[i] = reader.GetValue(i);
                rows.Add(row);
            }
            try { return Interpret(rows, name); }
            catch (XeroReportException ex) { first ??= ex; }
        } while (reader.NextResult());
        throw first ?? new XeroReportException("The workbook is empty.");
    }

    internal static XeroImport Interpret(List<object?[]> rows, string name)
    {
        int headerIndex = -1;
        Dictionary<string, int> cols = [];
        for (int i = 0; i < rows.Count && headerIndex < 0; i++)
        {
            var names = rows[i].Select(c => Norm(Text(c))).ToList();
            if (names.Contains("invoice number") && names.Contains("total"))
            {
                headerIndex = i;
                for (int c = 0; c < names.Count; c++)
                    if (names[c].Length > 0) cols.TryAdd(names[c], c);
            }
        }
        if (headerIndex < 0)
            throw new XeroReportException("Couldn't find the header row. The export needs \"Invoice Number\" and \"Total\" columns.");

        int Col(params string[] options) => options.Select(o => cols.TryGetValue(o, out var c) ? c : -1).FirstOrDefault(c => c >= 0, -1);
        int cContact = Col("contact", "contact name", "customer");
        int cInvoice = Col("invoice number");
        int cReference = Col("invoice reference", "reference");
        int cInvDate = Col("invoice date", "date");
        int cDue = Col("due date");
        int cTotal = Col("total");

        var result = new XeroImport { SourceName = name, HasReferenceColumn = cReference >= 0, HasDueDateColumn = cDue >= 0 };
        string? group = null;

        for (int i = headerIndex + 1; i < rows.Count; i++)
        {
            var row = rows[i];
            int rowNo = i + 1;
            string Cell(int c) => c >= 0 && c < row.Length ? Text(row[c]).Trim() : "";

            var nonEmpty = row.Select(c => Text(c).Trim()).Where(t => t.Length > 0).ToList();
            if (nonEmpty.Count == 0) continue;

            var invoice = Cell(cInvoice);
            var firstText = nonEmpty[0];
            bool isTotalRow = firstText.StartsWith("total", StringComparison.OrdinalIgnoreCase)
                || firstText.StartsWith("percentage", StringComparison.OrdinalIgnoreCase);

            if (invoice.Length == 0)
            {
                if (isTotalRow) continue;
                if (nonEmpty.Count == 1) { group = firstText; continue; } // contact group heading
                result.Warnings.Add($"Row {rowNo}: skipped (no invoice number).");
                continue;
            }
            if (invoice.StartsWith("total", StringComparison.OrdinalIgnoreCase)) continue;

            var contact = Cell(cContact);
            if (contact.Length == 0) contact = group ?? "";

            var amount = ParseAmount(cTotal >= 0 && cTotal < row.Length ? row[cTotal] : null);
            if (amount == null)
            {
                result.Warnings.Add($"Row {rowNo}: skipped {invoice} (couldn't read the Total).");
                continue;
            }

            DateOnly? due = null, invDate = null;
            if (cDue >= 0 && cDue < row.Length && Cell(cDue).Length > 0)
            {
                due = ParseDate(row[cDue]);
                if (due == null) result.Warnings.Add($"Row {rowNo}: couldn't read the due date \"{Cell(cDue)}\" for {invoice}.");
            }
            if (cInvDate >= 0 && cInvDate < row.Length && Cell(cInvDate).Length > 0)
                invDate = ParseDate(row[cInvDate]);

            result.Lines.Add(new InvoiceLine(rowNo, contact, invoice, Cell(cReference), invDate, due, amount.Value));
        }
        return result;
    }

    internal static string Text(object? o) => o switch
    {
        null => "",
        string s => s,
        DateTime d => d.ToString("d MMM yyyy", Au),
        double d => d.ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => o.ToString() ?? "",
    };

    private static string Norm(string s) => ClientMatcher.Key(s).ToLowerInvariant();

    public static DateOnly? ParseDate(object? o)
    {
        switch (o)
        {
            case null: return null;
            case DateTime dt: return DateOnly.FromDateTime(dt);
            case DateOnly d: return d;
            case double n when n is > 20_000 and < 80_000: return DateOnly.FromDateTime(DateTime.FromOADate(n));
        }
        var s = Text(o).Trim();
        if (s.Length == 0) return null;
        if (DateTime.TryParseExact(s, DateFormats, Au, DateTimeStyles.AllowWhiteSpaces, out var exact))
            return DateOnly.FromDateTime(exact);
        if (DateTime.TryParse(s, Au, DateTimeStyles.AllowWhiteSpaces, out var loose))
            return DateOnly.FromDateTime(loose);
        return null;
    }

    /// <summary>Parses "55.00", "$1,234.50", "(20.00)" / "-20.00" (negative) into cents.</summary>
    public static long? ParseAmount(object? o)
    {
        switch (o)
        {
            case null: return null;
            case double d: return Money.ToCents((decimal)d);
            case decimal m: return Money.ToCents(m);
            case int i: return i * 100L;
            case long l: return l * 100L;
        }
        var s = Text(o).Trim().Replace("$", "").Replace(",", "").Replace(" ", "").Replace("AUD", "", StringComparison.OrdinalIgnoreCase);
        if (s.Length == 0) return null;
        bool negative = false;
        if (s.StartsWith('(') && s.EndsWith(')')) { negative = true; s = s[1..^1]; }
        if (s.EndsWith('-')) { negative = true; s = s[..^1]; }
        if (!decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            return null;
        var cents = Money.ToCents(value);
        return negative ? -Math.Abs(cents) : cents;
    }
}

/// <summary>Minimal RFC 4180 CSV reader/writer.</summary>
public static class Csv
{
    public static List<string[]> Parse(TextReader r)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        int c;

        void EndField() { row.Add(field.ToString()); field.Clear(); }
        void EndRow() { EndField(); rows.Add([.. row]); row.Clear(); }

        while ((c = r.Read()) != -1)
        {
            char ch = (char)c;
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (r.Peek() == '"') { r.Read(); field.Append('"'); }
                    else inQuotes = false;
                }
                else field.Append(ch);
                continue;
            }
            switch (ch)
            {
                case '"': inQuotes = true; break;
                case ',': EndField(); break;
                case '\r': if (r.Peek() == '\n') r.Read(); EndRow(); break;
                case '\n': EndRow(); break;
                default: field.Append(ch); break;
            }
        }
        if (field.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }

    /// <summary>Quotes a field when needed and neutralises spreadsheet formula prefixes in text.</summary>
    public static string Field(string? value, bool isText = true)
    {
        var s = value ?? "";
        if (isText && s.Length > 0 && "=+@-".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny([',', '"', '\r', '\n']) >= 0 || s != s.Trim()
            ? "\"" + s.Replace("\"", "\"\"") + "\""
            : s;
    }

    public static string Line(params string[] fields) => string.Join(",", fields);
}
