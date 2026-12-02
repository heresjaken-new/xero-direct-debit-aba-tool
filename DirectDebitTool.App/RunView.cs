using DirectDebitTool.Core;

namespace DirectDebitTool.App;

/// <summary>Import a Xero export, review the matched invoices and generate the ABA file.</summary>
internal sealed class RunView : UserControl
{
    private Workspace? _ws;
    private XeroImport? _import;
    private ReviewResult? _review;
    private readonly Dictionary<string, bool> _manualTicks = new(StringComparer.OrdinalIgnoreCase);
    private bool _suppress;

    private readonly Label _file = new() { AutoSize = true, Font = Ui.SemiboldFont, ForeColor = Ui.TextColor, Margin = new Padding(10, 10, 3, 0), Text = "No report loaded yet" };
    private readonly Label _fileHint = new() { AutoSize = true, Font = Ui.SmallFont, ForeColor = Ui.MutedFore, Margin = new Padding(10, 0, 3, 4), Text = "Export your saved Aged Receivables Detail report from Xero as CSV or Excel." };
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Margin = new Padding(3, 5, 3, 3) };
    private readonly DateTimePicker _due = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "ddd d MMM yyyy", Width = 150, Margin = new Padding(3, 5, 3, 3) };
    private readonly ComboBox _processingMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Margin = new Padding(3, 5, 3, 3) };
    private readonly DateTimePicker _processing = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "ddd d MMM yyyy", Width = 150, Margin = new Padding(3, 5, 3, 3) };
    private readonly LinkLabel _info = new() { AutoSize = true, Margin = new Padding(2, 0, 3, 8), LinkArea = new LinkArea(0, 0), ForeColor = Ui.MutedFore, LinkColor = Ui.Accent, ActiveLinkColor = Ui.AccentHover };
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _count = new() { AutoSize = true, Font = Ui.SmallFont, ForeColor = Ui.MutedFore, Margin = new Padding(3, 2, 3, 0) };
    private readonly Label _totals = new() { AutoSize = true, Font = Ui.BigNumberFont, ForeColor = Ui.TextColor, Margin = new Padding(3, 0, 3, 0) };
    private readonly Button _map, _newClient, _generate;

    public event Action<string>? NewClientRequested;
    public event Action? SettingsRequested;

    public RunView()
    {
        _mode.AccessibleName = "Invoice due date filter";
        _due.AccessibleName = "Due date";
        _processing.AccessibleName = "Processing date";
        _processingMode.AccessibleName = "Processing date option";
        _grid.AccessibleName = "Invoices to debit";
        _mode.Items.AddRange(["Due on", "Due on or before", "Any due date"]);
        _mode.SelectedIndex = 0;
        _mode.SelectedIndexChanged += (_, _) => { _due.Enabled = _mode.SelectedIndex != 2; Rebuild(); };
        _due.ValueChanged += (_, _) =>
        {
            if (_suppress) return;
            UpdateProcessingDate();
            Rebuild();
        };
        // Order matches ProcessingDateMode.
        _processingMode.Items.AddRange(["Next business day", "Same as due date", "Custom date"]);
        _processingMode.SelectedIndex = 0;
        _processingMode.SelectedIndexChanged += (_, _) => UpdateProcessingDate();
        _info.LinkClicked += (_, _) => ShowWarnings();

        BackColor = Ui.Back;

        // Toolbar card: import on the left, dates on the right.
        var import = Ui.Button("Import Xero report…", async (_, _) => await ImportAsync(), Ui.Kind.Primary);
        import.MinimumSize = new Size(0, 36);
        var fileStack = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        fileStack.Controls.Add(_file);
        fileStack.Controls.Add(_fileHint);

        var dates = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        dates.Controls.Add(Ui.Label("Invoices"), 0, 0);
        dates.Controls.Add(new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Controls = { _mode, _due } }, 1, 0);
        dates.Controls.Add(Ui.Label("Debit on"), 0, 1);
        dates.Controls.Add(new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Controls = { _processingMode, _processing } }, 1, 1);
        var processingHint = Ui.Hint("The processing date in the file. Enter the same date as the effective date when you upload to your bank.");
        processingHint.MaximumSize = new Size(340, 0);
        dates.Controls.Add(processingHint, 1, 2);

        // Step 1 opens the report in Xero, step 2 imports the export.
        var openXero = Ui.Button("Open report in Xero ↗", (_, _) => OpenXeroReport());
        openXero.MinimumSize = new Size(0, 36);
        var startButtons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
        openXero.Margin = import.Margin = new Padding(3, 2, 6, 2);
        openXero.Dock = import.Dock = DockStyle.Fill;
        startButtons.Controls.Add(openXero);
        startButtons.Controls.Add(import);

        var top = Ui.CardTable(3);
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(startButtons);
        top.Controls.Add(fileStack);
        top.Controls.Add(dates);

        var include = new DataGridViewCheckBoxColumn { HeaderText = "Include", Width = 64, SortMode = DataGridViewColumnSortMode.Automatic };
        _grid.ReadOnly = false;
        _grid.Columns.Add(include);
        _grid.Columns.AddRange(
            Ui.TextCol("Xero contact", 200, fill: true),
            Ui.TextCol("Invoice", 95),
            Ui.TextCol("Due", 95),
            Ui.TextCol("Amount", 90, right: true),
            Ui.TextCol("Account title", 190),
            Ui.TextCol("BSB", 70),
            Ui.TextCol("Account", 85),
            Ui.TextCol("DDR", 45),
            Ui.TextCol("Status", 230));
        for (int i = 1; i < _grid.Columns.Count; i++) _grid.Columns[i].ReadOnly = true;
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += OnCellValueChanged;
        _grid.SelectionChanged += (_, _) => UpdateButtons();
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && Selected?.Client == null) MapToClient(); };

        _map = Ui.Button("Match to existing client…", (_, _) => MapToClient());
        _newClient = Ui.Button("Add as new client…", (_, _) => { if (Selected is { } l) NewClientRequested?.Invoke(l.Invoice.Contact); });
        _generate = Ui.Button("Generate ABA file", (_, _) => Generate(), Ui.Kind.Primary);
        _generate.MinimumSize = new Size(170, 40);
        _generate.Anchor = AnchorStyles.Right;

        // Summary card: actions on the left, total and the main button on the right.
        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty,
            Controls =
            {
                _map, _newClient,
                Ui.Button("Tick all ready", (_, _) => TickAll(true)),
                Ui.Button("Untick all", (_, _) => TickAll(false)),
            },
        };
        var totalStack = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new Padding(12, 0, 16, 0) };
        totalStack.Controls.Add(_totals);
        totalStack.Controls.Add(_count);
        var bottom = Ui.CardTable(3);
        bottom.Margin = new Padding(0, 10, 0, 0);
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(actions);
        bottom.Controls.Add(totalStack);
        bottom.Controls.Add(_generate);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Ui.Back, Padding = Padding.Empty };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(top);
        root.Controls.Add(_info);
        var gridCard = Ui.Card(_grid, new Padding(1));
        gridCard.Dock = DockStyle.Fill;
        gridCard.Margin = Padding.Empty;
        root.Controls.Add(gridCard);
        root.Controls.Add(bottom);
        Controls.Add(root);
        UpdateButtons();
        UpdateTotals();
    }

    private ReviewLine? Selected => _grid.CurrentRow?.Tag as ReviewLine;

    public void Bind(Workspace ws)
    {
        _ws = ws;
        ws.ClientsChanged += Rebuild;
        ws.RunsChanged += Rebuild;
        ws.SettingsChanged += OnSettingsChanged;
        ApplyDefaultProcessingDate();
        Rebuild();
    }

    private void OnSettingsChanged()
    {
        ApplyDefaultProcessingDate();
        Rebuild();
    }

    private void ApplyDefaultProcessingDate()
    {
        if (_ws == null) return;
        _processingMode.SelectedIndex = (int)_ws.Settings.DefaultProcessingDate;
        UpdateProcessingDate();
    }

    private ProcessingDateMode ProcessingMode => (ProcessingDateMode)Math.Max(0, _processingMode.SelectedIndex);

    /// <summary>The debit date for the run, worked out fresh (so "Next business day" stays right if the app is left open overnight).</summary>
    private DateOnly CurrentProcessingDate() => RunBuilder.ProcessingDate(
        ProcessingMode,
        DateOnly.FromDateTime(DateTime.Today),
        DateOnly.FromDateTime(_due.Value),
        DateOnly.FromDateTime(_processing.Value));

    /// <summary>Shows the date the chosen option gives; the picker can only be edited for a custom date.</summary>
    private void UpdateProcessingDate()
    {
        _processing.Enabled = ProcessingMode == ProcessingDateMode.Custom;
        if (ProcessingMode != ProcessingDateMode.Custom)
            _processing.Value = CurrentProcessingDate().ToDateTime(TimeOnly.MinValue);
    }

    public void Unbind()
    {
        if (_ws != null)
        {
            _ws.ClientsChanged -= Rebuild;
            _ws.RunsChanged -= Rebuild;
            _ws.SettingsChanged -= OnSettingsChanged;
        }
        _ws = null;
        _import = null;
        _review = null;
        _manualTicks.Clear();
        _file.Text = "No report loaded yet";
        _fileHint.Text = "Export your saved Aged Receivables Detail report from Xero as CSV or Excel.";
        _grid.Rows.Clear();
        _info.Text = "";
        UpdateTotals();
        UpdateButtons();
    }

    /// <summary>Opens the saved Xero report in the browser, or explains how to set its link up.</summary>
    private void OpenXeroReport()
    {
        if (_ws == null) return;
        var url = _ws.Settings.XeroReportUrl.Trim();
        if (url.Length > 0 && AppSettings.IsValidXeroUrl(url))
        {
            Ui.OpenUrl(url);
            return;
        }
        if (Ui.Confirm(this,
                "This button can open your saved Aged Receivables Detail report in Xero.\n\n"
                + "To set it up: open the report in Xero, copy the address from your browser, then paste it into "
                + "Settings → Business & bank settings → Xero report link.\n\nOpen Settings now?", MessageBoxIcon.Information))
            SettingsRequested?.Invoke();
    }

    private async Task ImportAsync()
    {
        if (_ws == null) return;
        using var dlg = new OpenFileDialog
        {
            Title = "Choose the Xero Aged Receivables export",
            Filter = "Xero export (*.csv, *.xlsx)|*.csv;*.xlsx;*.xls|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var path = dlg.FileName;

        XeroImport import;
        UseWaitCursor = true;
        try { import = await Task.Run(() => XeroReportReader.Read(path)); }
        catch (IOException ex) { Ui.Error(this, ex, "The file couldn't be opened (is it still open in Excel?)"); return; }
        catch (Exception ex) { Ui.Error(this, ex, "The report couldn't be read"); return; }
        finally { UseWaitCursor = false; }
        if (_ws == null) return;

        _import = import;
        _manualTicks.Clear();
        _file.Text = import.SourceName;
        _fileHint.Text = $"{import.Lines.Count} invoice rows read · imported {DateTime.Now:h:mm tt}";

        var reference = _ws.Settings.DirectDebitReference;
        if (!import.HasReferenceColumn && !string.IsNullOrWhiteSpace(reference))
            Ui.Warn(this, $"This export has no \"Invoice Reference\" column, so direct debit invoices (reference \"{reference}\") can't be picked out.\n\n"
                + "Add the Invoice Reference column to the saved report in Xero and export again.");

        _suppress = true;
        if (!import.HasDueDateColumn) _mode.SelectedIndex = 2;
        else if (RunBuilder.SuggestDueDate(import, reference, DateOnly.FromDateTime(DateTime.Today)) is { } due)
        {
            _due.Value = due.ToDateTime(TimeOnly.MinValue);
        }
        _suppress = false;
        UpdateProcessingDate();
        Rebuild();
    }

    private void Rebuild()
    {
        if (_ws == null) return;
        if (_import == null)
        {
            _grid.Rows.Clear();
            _info.Text = "Start a run by importing your Xero export. Direct debit invoices are matched to your stored clients for you to review.";
            _info.LinkArea = new LinkArea(0, 0);
            UpdateTotals();
            return;
        }

        var mode = (DueDateMode)_mode.SelectedIndex;
        _review = RunBuilder.Build(_import, _ws.Clients, _ws.Runs, _ws.Settings.DirectDebitReference, mode, DateOnly.FromDateTime(_due.Value));
        foreach (var l in _review.Lines)
            if (l.CanInclude && _manualTicks.TryGetValue(l.Invoice.InvoiceNumber.Trim(), out var tick))
                l.Included = tick;

        _suppress = true;
        var selectedInvoice = Selected?.Invoice.InvoiceNumber;
        _grid.Rows.Clear();
        foreach (var l in _review.Lines)
        {
            var c = l.Client;
            int i = _grid.Rows.Add(
                l.Included,
                l.Invoice.Contact,
                l.Invoice.InvoiceNumber,
                Ui.DateText(l.Invoice.DueDate),
                Money.Format(l.Invoice.AmountCents),
                c?.AccountTitle ?? "",
                c?.Bsb ?? "",
                c?.MaskedAccount ?? "",
                c == null ? "" : c.HasDdr ? "Yes" : "No",
                l.Status);
            var row = _grid.Rows[i];
            row.Tag = l;
            var status = row.Cells[^1];
            status.Style.Font = Ui.SemiboldFont;
            switch (l.State)
            {
                case ReviewState.Blocked:
                    row.Cells[0].ReadOnly = true;
                    row.DefaultCellStyle.BackColor = Ui.BlockedBack;
                    row.DefaultCellStyle.ForeColor = Ui.MutedFore;
                    status.Style.ForeColor = Ui.BlockedFore;
                    status.Value = "✕  " + l.Status;
                    break;
                case ReviewState.Warning:
                    row.DefaultCellStyle.BackColor = Ui.WarningBack;
                    status.Style.ForeColor = Ui.WarningFore;
                    status.Value = "!  " + l.Status;
                    break;
                default:
                    status.Style.ForeColor = Ui.Success;
                    status.Value = "✓  " + l.Status;
                    break;
            }
            if (l.Invoice.InvoiceNumber == selectedInvoice) _grid.CurrentCell = row.Cells[1];
        }
        _suppress = false;

        var parts = new List<string> { $"{_review.Lines.Count} direct debit invoice(s) shown" };
        if (_review.NotDirectDebit > 0) parts.Add($"{_review.NotDirectDebit} other invoice(s) ignored (reference isn't \"{_ws.Settings.DirectDebitReference}\")");
        if (_review.OutsideDate > 0) parts.Add($"{_review.OutsideDate} direct debit invoice(s) outside the due date");
        var text = string.Join("  ·  ", parts);
        if (_import.Warnings.Count > 0)
        {
            var link = $"{_import.Warnings.Count} row(s) couldn't be read — view";
            _info.Text = text + "  ·  " + link;
            _info.LinkArea = new LinkArea(_info.Text.Length - link.Length, link.Length);
        }
        else
        {
            _info.Text = text;
            _info.LinkArea = new LinkArea(0, 0);
        }
        UpdateTotals();
        UpdateButtons();
    }

    private void OnCellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (_suppress || e.RowIndex < 0 || e.ColumnIndex != 0) return;
        var row = _grid.Rows[e.RowIndex];
        if (row.Tag is not ReviewLine l) return;
        bool tick = row.Cells[0].Value is true;
        if (!l.CanInclude && tick)
        {
            _suppress = true;
            row.Cells[0].Value = false;
            _suppress = false;
            return;
        }
        l.Included = tick;
        _manualTicks[l.Invoice.InvoiceNumber.Trim()] = tick;
        UpdateTotals();
    }

    private void TickAll(bool tick)
    {
        if (_review == null) return;
        foreach (var l in _review.Lines.Where(l => l.CanInclude && (!tick || l.State == ReviewState.Ready)))
            _manualTicks[l.Invoice.InvoiceNumber.Trim()] = tick;
        Rebuild();
    }

    private void UpdateTotals()
    {
        var count = _review?.IncludedLines.Count() ?? 0;
        var total = _review?.IncludedTotal ?? 0;
        var blocked = _review?.Lines.Count(l => !l.CanInclude) ?? 0;
        _totals.Text = Money.Format(total);
        _count.Text = $"{count} debit{(count == 1 ? "" : "s")} selected" + (blocked > 0 ? $" · {blocked} blocked" : "");
        _generate.Enabled = count > 0;
    }

    private void UpdateButtons()
    {
        var l = Selected;
        _map.Enabled = _newClient.Enabled = l != null && l.Client == null && !string.IsNullOrWhiteSpace(l.Invoice.Contact);
    }

    private void ShowWarnings()
    {
        if (_import == null || _import.Warnings.Count == 0) return;
        var shown = _import.Warnings.Take(40).ToList();
        var more = _import.Warnings.Count - shown.Count;
        Ui.Info(this, "These rows in the export were skipped or only partly read:\n\n" + string.Join("\n", shown)
            + (more > 0 ? $"\n…and {more} more." : ""));
    }

    private void MapToClient()
    {
        if (_ws == null || Selected is not { Client: null } line) return;
        if (_ws.Clients.Count == 0)
        {
            Ui.Info(this, "There are no stored clients yet. Use \"Add as new client…\" instead.");
            return;
        }
        using var dlg = new ChooseClientForm(_ws.Clients, line.Invoice.Contact);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Chosen is not { } client) return;

        var contact = line.Invoice.Contact.Trim();
        client.Aliases.Add(contact);
        try { _ws.SaveVault(); }
        catch (Exception ex)
        {
            client.Aliases.Remove(contact);
            Ui.Error(this, ex, "The match couldn't be saved");
            return;
        }
        _ws.NotifyClients();
    }

    private void Generate()
    {
        if (_ws == null || _review == null || _import == null) return;
        var s = _ws.Settings;
        var settingsErrors = s.Validate();
        if (settingsErrors.Count > 0)
        {
            Ui.Warn(this, "Finish your settings before creating a file:\n\n• " + string.Join("\n• ", settingsErrors));
            SettingsRequested?.Invoke();
            return;
        }

        var lines = _review.IncludedLines.ToList();
        if (lines.Count == 0) { Ui.Info(this, "Tick at least one invoice."); return; }

        UpdateProcessingDate(); // refresh "Next business day" in case the app has been open since yesterday
        var processing = CurrentProcessingDate();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var notes = new List<string>();
        if (processing < today) notes.Add($"⚠ The processing date ({processing:d MMM yyyy}) is in the past.");
        if (processing.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) notes.Add($"⚠ The processing date is a {processing.DayOfWeek}. Debits are only processed on business days.");
        var early = lines.Where(l => l.Invoice.DueDate > processing).ToList();
        if (early.Count > 0)
            notes.Add($"⚠ {early.Count} invoice(s) would be debited before their due date — check this is allowed under your clients' DDR terms:\n"
                + string.Join("\n", early.Take(10).Select(l => $"    {l.Invoice.InvoiceNumber} (due {l.Invoice.DueDate:d MMM yyyy})"))
                + (early.Count > 10 ? $"\n    …and {early.Count - 10} more" : ""));
        var dups = lines.Where(l => l.PreviousRun != null).ToList();
        if (dups.Count > 0)
            notes.Add("⚠ Already debited in an earlier run:\n" + string.Join("\n", dups.Select(d => $"    {d.Invoice.InvoiceNumber} ({d.PreviousRun!.Name})")));

        var outputDir = _ws.Paths.ResolveOutputDir(s);
        var msg = $"Create the direct debit file?\n\n"
            + $"Debits:  {lines.Count}\nTotal:  {Money.Format(lines.Sum(l => l.Invoice.AmountCents))}\n"
            + $"Processing date:  {processing:dddd d MMMM yyyy}\n"
            + $"Mode:  {(s.BalancingMode == BalancingMode.Balanced ? "Balanced (adds a credit line to your account)" : "Unbalanced (debits only)")}\n"
            + $"Saved in:  {outputDir}"
            + (notes.Count > 0 ? "\n\n" + string.Join("\n\n", notes) : "");
        if (!Ui.Confirm(this, msg, notes.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question)) return;

        GeneratedRun run;
        try { run = RunGenerator.Generate(s, outputDir, processing, lines, _import.SourceName, _ws.Runs, DateTime.Now); }
        catch (Exception ex) { Ui.Error(this, ex, "The file couldn't be created"); return; }

        _ws.Runs.Add(run.Record);
        try { _ws.SaveVault(); }
        catch (Exception ex)
        {
            _ws.Runs.Remove(run.Record);
            RunGenerator.Rollback(run);
            Ui.Error(this, ex, "The run history couldn't be saved, so the file was not kept");
            return;
        }

        _manualTicks.Clear();
        _ws.NotifyRuns();
        if (Ui.Confirm(this, $"Created {run.Record.AbaFileName}\n{run.Record.Count} debit(s), total {Money.Format(run.Record.TotalCents)}.\n\n"
                + "The folder also has a summary and a CSV for the Xero batch deposit.\n\nOpen the folder now?", MessageBoxIcon.Information))
            Ui.OpenFolder(run.FolderPath);
    }
}
