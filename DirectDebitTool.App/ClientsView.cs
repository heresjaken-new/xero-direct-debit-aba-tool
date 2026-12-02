using DirectDebitTool.Core;

namespace DirectDebitTool.App;

/// <summary>Client list with an edit panel. Account numbers stay masked unless "Show" is pressed.</summary>
internal sealed class ClientsView : UserControl
{
    private Workspace? _ws;
    private Client? _editing;          // stored client being edited (null = new client)
    private bool _dirty, _loading;
    private Guid? _selectAfterRefresh;

    private readonly TextBox _search = new() { PlaceholderText = "Search clients…", Dock = DockStyle.Fill };
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _heading = new() { AutoSize = true, Margin = new Padding(3, 3, 3, 8) };
    private readonly TextBox _contact = new() { Width = 360 };
    private readonly TextBox _aliases = new() { Width = 360, Height = 54, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
    private readonly TextBox _title = new() { Width = 360, MaxLength = 40 };
    private readonly Label _titleCount = new() { AutoSize = true, ForeColor = Ui.MutedFore, Margin = new Padding(3, 0, 3, 4) };
    private readonly TextBox _bsb = new() { Width = 100, MaxLength = 7 };
    private readonly TextBox _account = new() { Width = 140, MaxLength = 11, UseSystemPasswordChar = true };
    private readonly Button _reveal;
    private readonly DateTimePicker _ddrDate = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "d MMM yyyy", ShowCheckBox = true, Width = 160 };
    private readonly TextBox _signatory = new() { Width = 360 };
    private readonly TextBox _ddrRef = new() { Width = 360 };
    private readonly CheckBox _active = new() { Text = "Active (untick to suspend debits)", AutoSize = true };
    private readonly TextBox _notes = new() { Width = 360, Height = 70, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
    private readonly Button _save, _delete, _revert;
    private readonly System.Windows.Forms.Timer _revealTimer = new() { Interval = 30_000 };

    public ClientsView()
    {
        BackColor = Ui.Back;
        _heading.Font = Ui.SubheadingFont;
        _heading.ForeColor = Ui.TextColor;
        _reveal = Ui.Button("Show", (_, _) => ToggleReveal());
        _save = Ui.Button("Save client", (_, _) => Save(), Ui.Kind.Primary);
        _delete = Ui.Button("Delete", (_, _) => Delete());
        _delete.ForeColor = Ui.BlockedFore;
        _revert = Ui.Button("Undo changes", (_, _) => DiscardEdits());
        _revealTimer.Tick += (_, _) => SetRevealed(false);
        _search.Margin = new Padding(0, 0, 0, 10);

        // Left: search + list
        _grid.Columns.AddRange(
            Ui.TextCol("Xero contact", 130, fill: true),
            Ui.TextCol("Account title", 130),
            Ui.TextCol("BSB", 80),
            Ui.TextCol("Account", 82),
            Ui.TextCol("DDR signed", 96),
            Ui.TextCol("Status", 100));
        _grid.SelectionChanged += (_, _) => OnSelectionChanged();
        _search.TextChanged += (_, _) => RefreshGrid();

        var listHeader = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 6) };
        listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var listTitle = Ui.Heading("Clients", Ui.SubheadingFont);
        listTitle.Anchor = AnchorStyles.Left;
        listHeader.Controls.Add(listTitle);
        listHeader.Controls.Add(Ui.Button("+ New client", (_, _) => StartNew(), Ui.Kind.Primary));

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, BackColor = Ui.Surface };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.Controls.Add(listHeader);
        left.Controls.Add(_search);
        left.Controls.Add(_grid);

        // Right: editor
        var form = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Padding = new Padding(4, 0, 8, 8), BackColor = Ui.Surface };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        void Row(string label, Control c, string? hint = null)
        {
            c.AccessibleName ??= label;
            form.Controls.Add(Ui.Label(label));
            if (hint == null) form.Controls.Add(c);
            else
            {
                var stack = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
                stack.Controls.Add(c);
                var h = Ui.Hint(hint);
                h.MaximumSize = new Size(360, 0);
                stack.Controls.Add(h);
                form.Controls.Add(stack);
            }
        }
        form.Controls.Add(_heading);
        form.SetColumnSpan(_heading, 2);
        Row("Xero contact name", _contact, "Exactly as it appears in Xero.");
        Row("Other Xero names", _aliases, "Optional, one per line — any other contact names that should match this client.");
        _title.AccessibleName = "Account title";
        _account.AccessibleName = "Account number";
        _search.AccessibleName = "Search clients";
        _grid.AccessibleName = "Clients";
        var titleStack = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        titleStack.Controls.Add(_title);
        titleStack.Controls.Add(_titleCount);
        Row("Account title", titleStack);
        Row("BSB", _bsb);
        var acctRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        acctRow.Controls.Add(_account);
        acctRow.Controls.Add(_reveal);
        Row("Account number", acctRow);
        Row("DDR signed date", _ddrDate, "Tick the box when a signed Direct Debit Request is on file.");
        Row("DDR signatory", _signatory);
        Row("DDR file reference", _ddrRef);
        form.Controls.Add(new Label());
        form.Controls.Add(_active);
        Row("Notes", _notes);
        form.Controls.Add(new Label());
        form.Controls.Add(new FlowLayoutPanel { AutoSize = true, Controls = { _save, _revert, _delete }, Margin = new Padding(0, 10, 0, 0) });

        var right = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Ui.Surface };
        right.Controls.Add(form);

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2, SplitterWidth = 14, BackColor = Ui.Back };
        split.Panel1.Controls.Add(Ui.Card(left));
        split.Panel2.Controls.Add(Ui.Card(right, new Padding(18, 16, 6, 6)));
        Controls.Add(split);
        bool splitSet = false;
        split.SizeChanged += (_, _) =>
        {
            // Size the editor once the page has its real width; after that the user's splitter position wins.
            if (splitSet || split.Width < 800) return;
            splitSet = true;
            split.Panel2MinSize = 460;
            split.SplitterDistance = Math.Max(340, split.Width - 600);
        };

        foreach (var c in new Control[] { _contact, _aliases, _title, _bsb, _account, _signatory, _ddrRef, _notes })
            c.TextChanged += (_, _) => MarkDirty();
        _ddrDate.ValueChanged += (_, _) => MarkDirty();
        _active.CheckedChanged += (_, _) => MarkDirty();
        _title.TextChanged += (_, _) => UpdateTitleCount();
        _bsb.Leave += (_, _) => { if (BankDetails.NormalizeBsb(_bsb.Text) is { } b) _bsb.Text = b; };

        SetEditorEnabled(false);
    }

    public void Bind(Workspace ws)
    {
        _ws = ws;
        ws.ClientsChanged += OnClientsChanged;
        RefreshGrid();
        if (_grid.Rows.Count == 0) StartNew();
    }

    public void Unbind()
    {
        if (_ws != null) _ws.ClientsChanged -= OnClientsChanged;
        _ws = null;
        _editing = null;
        _loading = true;
        _grid.Rows.Clear();
        foreach (var tb in new[] { _contact, _aliases, _title, _bsb, _account, _signatory, _ddrRef, _notes }) tb.Clear();
        _search.Clear();
        _loading = false;
        _dirty = false;
        SetRevealed(false);
        SetEditorEnabled(false);
    }

    private void OnClientsChanged()
    {
        if (_editing != null) _selectAfterRefresh ??= _editing.Id;
        RefreshGrid();
    }

    private void RefreshGrid()
    {
        if (_ws == null) return;
        var keep = _selectAfterRefresh ?? (_grid.CurrentRow?.Tag as Client)?.Id ?? _editing?.Id;
        _selectAfterRefresh = null;
        var q = _search.Text.Trim();
        var list = _ws.Clients
            .Where(c => q.Length == 0
                || c.XeroContactName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || c.AccountTitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                || c.Aliases.Any(a => a.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(c => c.XeroContactName, StringComparer.OrdinalIgnoreCase);

        _loading = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var c in list)
            {
                var status = !c.Active ? "Suspended" : c.Validate().Count > 0 ? "Incomplete" : !c.HasDdr ? "No DDR" : "Active";
                int i = _grid.Rows.Add(c.XeroContactName, c.AccountTitle, c.Bsb, c.MaskedAccount, Ui.DateText(c.DdrSignedDate), status);
                var row = _grid.Rows[i];
                row.Tag = c;
                var statusCell = row.Cells[^1];
                statusCell.Style.Font = Ui.SemiboldFont;
                statusCell.Style.ForeColor = status switch
                {
                    "Active" => Ui.Success,
                    "Suspended" => Ui.BlockedFore,
                    _ => Ui.WarningFore,
                };
                if (status == "Suspended") row.DefaultCellStyle.ForeColor = Ui.MutedFore;
                if (c.Id == keep) row.Selected = true;
            }
            var sel = _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Selected);
            if (sel == null && _editing == null && _grid.Rows.Count > 0 && keep == null) sel = _grid.Rows[0];
            if (sel != null) { _grid.CurrentCell = sel.Cells[0]; sel.Selected = true; }
            else { _grid.CurrentCell = null; _grid.ClearSelection(); }
        }
        finally { _loading = false; }

        if (!_dirty && _grid.CurrentRow?.Tag is Client current && current != _editing) LoadClient(current);
    }

    private void OnSelectionChanged()
    {
        if (_loading || _ws == null) return;
        if (_grid.CurrentRow?.Tag is not Client c || c == _editing) return;
        if (_dirty && !ConfirmLeave())
        {
            // Put the selection back on the client being edited.
            BeginInvoke(() =>
            {
                _loading = true;
                foreach (DataGridViewRow r in _grid.Rows)
                    if (r.Tag == _editing) { _grid.CurrentCell = r.Cells[0]; break; }
                _loading = false;
            });
            return;
        }
        LoadClient(c);
    }

    /// <summary>Asks before throwing away unsaved edits. True = OK to move on.</summary>
    public bool ConfirmLeave()
    {
        if (!_dirty) return true;
        var name = string.IsNullOrWhiteSpace(_contact.Text) ? "this client" : _contact.Text.Trim();
        if (!Ui.Confirm(this, $"Discard unsaved changes to {name}?")) return false;
        DiscardEdits();
        return true;
    }

    public void DiscardEdits()
    {
        _dirty = false;
        if (_editing != null) LoadClient(_editing);
        else if (_grid.CurrentRow?.Tag is Client c) LoadClient(c);
        else StartNew();
    }

    public void StartNew(string contact = "")
    {
        if (_ws == null || !ConfirmLeave()) return;
        _editing = null;
        _loading = true;
        _grid.ClearSelection();
        _heading.Text = "New client";
        _contact.Text = contact;
        _aliases.Clear(); _title.Clear(); _bsb.Clear(); _account.Clear(); _signatory.Clear(); _ddrRef.Clear(); _notes.Clear();
        _ddrDate.Value = DateTime.Today;
        _ddrDate.Checked = false;
        _active.Checked = true;
        _loading = false;
        _dirty = false;
        SetRevealed(false);
        SetEditorEnabled(true);
        _delete.Enabled = false;
        UpdateTitleCount();
        (contact.Length == 0 ? _contact : _title).Focus();
    }

    private void LoadClient(Client c)
    {
        _editing = c;
        _loading = true;
        _heading.Text = c.XeroContactName;
        _contact.Text = c.XeroContactName;
        _aliases.Text = string.Join(Environment.NewLine, c.Aliases);
        _title.Text = c.AccountTitle;
        _bsb.Text = c.Bsb;
        _account.Text = c.AccountNumber;
        _ddrDate.Value = c.DdrSignedDate?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
        _ddrDate.Checked = c.DdrSignedDate.HasValue;
        _signatory.Text = c.DdrSignatory;
        _ddrRef.Text = c.DdrReference;
        _active.Checked = c.Active;
        _notes.Text = c.Notes;
        _loading = false;
        _dirty = false;
        SetRevealed(false);
        SetEditorEnabled(true);
        _delete.Enabled = true;
        UpdateTitleCount();
    }

    private void MarkDirty()
    {
        if (_loading || _ws == null) return;
        _dirty = true;
    }

    private void UpdateTitleCount()
    {
        var clean = AbaText.Clean(_title.Text);
        _titleCount.Text = $"{clean.Length}/{AppSettings.AccountTitleWidth} characters — written to the bank file as: {clean}";
        _titleCount.ForeColor = clean.Length > AppSettings.AccountTitleWidth ? Ui.BlockedFore : Ui.MutedFore;
    }

    private void Save()
    {
        if (_ws == null) return;
        var c = new Client
        {
            Id = _editing?.Id ?? Guid.NewGuid(),
            XeroContactName = _contact.Text.Trim(),
            Aliases = _aliases.Lines.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            AccountTitle = _title.Text.Trim(),
            Bsb = BankDetails.NormalizeBsb(_bsb.Text) ?? _bsb.Text.Trim(),
            AccountNumber = BankDetails.NormalizeAccountNumber(_account.Text) ?? _account.Text.Trim(),
            DdrSignedDate = _ddrDate.Checked ? DateOnly.FromDateTime(_ddrDate.Value) : null,
            DdrSignatory = _signatory.Text.Trim(),
            DdrReference = _ddrRef.Text.Trim(),
            Active = _active.Checked,
            Notes = _notes.Text.Trim(),
        };

        var problems = c.Validate();
        problems.AddRange(ClientMatcher.FindConflicts(_ws.Clients, c));
        if (problems.Count > 0)
        {
            Ui.Warn(this, "Please fix the following:\n\n• " + string.Join("\n• ", problems));
            return;
        }

        try
        {
            if (_editing == null)
            {
                _ws.Clients.Add(c);
                try { _ws.SaveVault(); }
                catch { _ws.Clients.Remove(c); throw; }
                _editing = c;
            }
            else
            {
                var backup = _editing.Clone();
                _editing.CopyFrom(c);
                try { _ws.SaveVault(); }
                catch { _editing.CopyFrom(backup); throw; }
            }
        }
        catch (Exception ex)
        {
            Ui.Error(this, ex, "The client couldn't be saved");
            return;
        }

        _dirty = false;
        _selectAfterRefresh = _editing.Id;
        _search.Clear();
        _ws.NotifyClients();
        LoadClient(_editing);
    }

    private void Delete()
    {
        if (_ws == null || _editing == null) return;
        if (!Ui.Confirm(this, $"Delete {_editing.XeroContactName} and their bank details?\n\nPast run history isn't affected.", MessageBoxIcon.Warning))
            return;
        var c = _editing;
        int index = _ws.Clients.IndexOf(c);
        _ws.Clients.Remove(c);
        try { _ws.SaveVault(); }
        catch (Exception ex)
        {
            _ws.Clients.Insert(Math.Max(0, index), c);
            Ui.Error(this, ex, "The client couldn't be deleted");
            return;
        }
        _editing = null;
        _dirty = false;
        _ws.NotifyClients();
        if (_grid.CurrentRow?.Tag is Client next) LoadClient(next);
        else StartNew();
    }

    private void ToggleReveal() => SetRevealed(_account.UseSystemPasswordChar);

    private void SetRevealed(bool revealed)
    {
        _account.UseSystemPasswordChar = !revealed;
        _reveal.Text = revealed ? "Hide" : "Show";
        _revealTimer.Stop();
        if (revealed) _revealTimer.Start();
    }

    private void SetEditorEnabled(bool enabled)
    {
        foreach (var c in new Control[] { _contact, _aliases, _title, _bsb, _account, _reveal, _ddrDate, _signatory, _ddrRef, _active, _notes, _save, _revert, _delete })
            c.Enabled = enabled;
        if (!enabled) _heading.Text = "";
    }
}
