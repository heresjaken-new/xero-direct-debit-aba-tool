using DirectDebitTool.Core;

namespace DirectDebitTool.App;

/// <summary>Past runs and the invoices in each. Voiding a run stops its invoices triggering duplicate warnings.</summary>
internal sealed class HistoryView : UserControl
{
    private Workspace? _ws;
    private readonly DataGridView _runs = Ui.Grid();
    private readonly DataGridView _items = Ui.Grid();
    private readonly Button _open, _void, _restore;
    private readonly Label _detail = new() { AutoSize = true, ForeColor = Ui.MutedFore, Margin = new Padding(3, 6, 3, 6) };

    public HistoryView()
    {
        _runs.Columns.AddRange(
            Ui.TextCol("Run", 150),
            Ui.TextCol("Created", 150),
            Ui.TextCol("Processing date", 130),
            Ui.TextCol("Debits", 60, right: true),
            Ui.TextCol("Total", 100, right: true),
            Ui.TextCol("Mode", 90),
            Ui.TextCol("Status", 90),
            Ui.TextCol("Source report", 200, fill: true));
        _items.Columns.AddRange(
            Ui.TextCol("Xero contact", 220, fill: true),
            Ui.TextCol("Invoice", 100),
            Ui.TextCol("Due", 100),
            Ui.TextCol("Amount", 100, right: true),
            Ui.TextCol("Account title", 200),
            Ui.TextCol("BSB", 70),
            Ui.TextCol("Account", 90));
        _runs.SelectionChanged += (_, _) => ShowItems();

        BackColor = Ui.Back;
        _open = Ui.Button("Open folder", (_, _) => OpenFolder(), Ui.Kind.Primary);
        _void = Ui.Button("Void run…", (_, _) => VoidRun());
        _restore = Ui.Button("Un-void run", (_, _) => Restore());
        _detail.Font = Ui.SubheadingFont;
        _detail.ForeColor = Ui.TextColor;
        _detail.Margin = new Padding(2, 0, 3, 8);

        var top = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, BackColor = Ui.Surface };
        top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        top.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        top.Controls.Add(Ui.Heading("Past runs", Ui.SubheadingFont));
        top.Controls.Add(_runs);
        var buttons = new FlowLayoutPanel { AutoSize = true, Controls = { _open, _void, _restore }, Margin = new Padding(0, 10, 0, 0) };
        var hint = Ui.Hint("Void a run if the file was never processed (e.g. cancelled or declined), so its invoices can be debited again without a warning.");
        hint.Margin = new Padding(8, 9, 3, 3);
        buttons.Controls.Add(hint);
        top.Controls.Add(buttons);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, BackColor = Ui.Surface };
        bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        bottom.Controls.Add(_detail);
        bottom.Controls.Add(_items);

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 14, BackColor = Ui.Back };
        split.Panel1.Controls.Add(Ui.Card(top));
        split.Panel2.Controls.Add(Ui.Card(bottom));
        Controls.Add(split);
        bool splitSet = false;
        split.SizeChanged += (_, _) =>
        {
            if (splitSet || split.Height < 300) return;
            splitSet = true;
            split.SplitterDistance = (int)(split.Height * 0.48);
        };
        UpdateButtons();
    }

    private RunRecord? Selected => _runs.CurrentRow?.Tag as RunRecord;

    public void Bind(Workspace ws)
    {
        _ws = ws;
        ws.RunsChanged += RefreshRuns;
        RefreshRuns();
    }

    public void Unbind()
    {
        if (_ws != null) _ws.RunsChanged -= RefreshRuns;
        _ws = null;
        _runs.Rows.Clear();
        _items.Rows.Clear();
        _detail.Text = "";
        UpdateButtons();
    }

    private void RefreshRuns()
    {
        if (_ws == null) return;
        var keep = Selected?.Id;
        _runs.Rows.Clear();
        foreach (var r in _ws.Runs.OrderByDescending(r => r.CreatedAt))
        {
            int i = _runs.Rows.Add(r.Name, r.CreatedAt.ToString("d MMM yyyy h:mm tt"), r.ProcessingDate.ToString("ddd d MMM yyyy"),
                r.Count, Money.Format(r.TotalCents), r.BalancingMode.ToString(), r.Status.ToString(), r.SourceFileName);
            var row = _runs.Rows[i];
            row.Tag = r;
            var status = row.Cells[6];
            status.Style.Font = Ui.SemiboldFont;
            status.Style.ForeColor = r.Status == RunStatus.Voided ? Ui.BlockedFore : Ui.Success;
            if (r.Status == RunStatus.Voided) row.DefaultCellStyle.ForeColor = Ui.MutedFore;
            if (r.Id == keep) _runs.CurrentCell = row.Cells[0];
        }
        // Default to the newest run so its invoices and buttons are ready straight away.
        if (keep == null && _runs.Rows.Count > 0) _runs.CurrentCell = _runs.Rows[0].Cells[0];
        ShowItems();
    }

    private void ShowItems()
    {
        _items.Rows.Clear();
        var r = Selected;
        if (r == null)
        {
            _detail.Text = _ws?.Runs.Count == 0 ? "No runs yet — generated ABA files will appear here." : "Select a run to see its invoices";
        }
        else
        {
            foreach (var i in r.Items)
                _items.Rows.Add(i.ContactName, i.InvoiceNumber, Ui.DateText(i.DueDate), Money.Format(i.AmountCents), i.AccountTitle, i.Bsb, i.MaskedAccount);
            _detail.Text = $"{r.AbaFileName} · {r.Count} debit(s) · {Money.Format(r.TotalCents)}"
                + (r.Status == RunStatus.Voided ? $" · VOIDED {r.VoidedAt:d MMM yyyy}" + (r.VoidReason.Length > 0 ? $": {r.VoidReason}" : "") : "");
        }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var r = Selected;
        _open.Enabled = r != null;
        _void.Enabled = r is { Status: RunStatus.Generated };
        _restore.Enabled = r is { Status: RunStatus.Voided };
    }

    private void OpenFolder()
    {
        if (_ws == null || Selected is not { } r) return;
        // Prefer the current output folder so this still works on another PC with a different OneDrive path.
        var here = Path.Combine(_ws.Paths.ResolveOutputDir(_ws.Settings), r.Name);
        var folder = Directory.Exists(here) ? here : r.FolderPath;
        if (!Directory.Exists(folder)) { Ui.Warn(this, $"The folder for {r.Name} can't be found. It may have been moved or deleted."); return; }
        Ui.OpenFolder(folder);
    }

    private void VoidRun()
    {
        if (_ws == null || Selected is not { Status: RunStatus.Generated } r) return;
        var reason = InputForm.Ask(this, "Void run", $"Why is {r.Name} being voided? (e.g. \"Upload cancelled\", \"Declined by bank\")");
        if (reason == null) return;
        r.Status = RunStatus.Voided;
        r.VoidedAt = DateTime.Now;
        r.VoidReason = reason.Trim();
        if (!TrySave(() => { r.Status = RunStatus.Generated; r.VoidedAt = null; r.VoidReason = ""; })) return;
        _ws.NotifyRuns();
    }

    private void Restore()
    {
        if (_ws == null || Selected is not { Status: RunStatus.Voided } r) return;
        var (at, reason) = (r.VoidedAt, r.VoidReason);
        r.Status = RunStatus.Generated;
        r.VoidedAt = null;
        r.VoidReason = "";
        if (!TrySave(() => { r.Status = RunStatus.Voided; r.VoidedAt = at; r.VoidReason = reason; })) return;
        _ws.NotifyRuns();
    }

    private bool TrySave(Action undo)
    {
        try { _ws!.SaveVault(); return true; }
        catch (Exception ex) { undo(); Ui.Error(this, ex, "The change couldn't be saved"); return false; }
    }
}
