using DirectDebitTool.Core;

namespace DirectDebitTool.App;

/// <summary>Business and bank settings. Saved to settings.json next to the exe.</summary>
internal sealed class SettingsForm : DialogBase
{
    private readonly AppPaths _paths;
    private readonly TextBox _business = new() { Width = 320 };
    private readonly TextBox _abn = new() { Width = 160 };
    private readonly TextBox _fi = new() { Width = 60, MaxLength = 3, CharacterCasing = CharacterCasing.Upper };
    private readonly TextBox _userName = new() { Width = 260, MaxLength = AppSettings.UserNameWidth, CharacterCasing = CharacterCasing.Upper };
    private readonly TextBox _apca = new() { Width = 90, MaxLength = 6 };
    private readonly TextBox _description = new() { Width = 140, MaxLength = AppSettings.DescriptionWidth, CharacterCasing = CharacterCasing.Upper };
    private readonly TextBox _remitter = new() { Width = 180, MaxLength = AppSettings.RemitterWidth, CharacterCasing = CharacterCasing.Upper };
    private readonly TextBox _traceBsb = new() { Width = 90, MaxLength = 7 };
    private readonly TextBox _traceAccount = new() { Width = 120, MaxLength = 11 };
    private readonly ComboBox _balancing = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
    private readonly TextBox _balancingTitle = new() { Width = 320, MaxLength = AppSettings.AccountTitleWidth, CharacterCasing = CharacterCasing.Upper };
    private readonly TextBox _reference = new() { Width = 200 };
    private readonly TextBox _output = new() { Width = 320 };
    private readonly NumericUpDown _autoLock = new() { Minimum = 0, Maximum = 480, Width = 70 };
    private readonly ComboBox _defaultProcessing = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly TextBox _xeroUrl = new() { Width = 320 };
    private readonly CheckBox _checkUpdates = new() { Text = "Check for new versions when the app opens", AutoSize = true, Margin = new Padding(3, 7, 3, 3) };

    public AppSettings Result { get; private set; }

    public SettingsForm(AppSettings current, AppPaths paths, bool firstRun) : base(firstRun ? "Welcome — set up your business details" : "Settings")
    {
        _paths = paths;
        Result = current.Clone();

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 3 };
        void Section(string title)
        {
            var l = Ui.Heading(title, Ui.SubheadingFont);
            l.ForeColor = Ui.Accent;
            l.Margin = new Padding(3, 16, 3, 6);
            grid.Controls.Add(l);
            grid.SetColumnSpan(l, 3);
        }
        void Row(string label, Control c, string hint = "")
        {
            c.AccessibleName ??= label;
            grid.Controls.Add(Ui.Label(label));
            grid.Controls.Add(c);
            var h = Ui.Hint(hint);
            h.Margin = new Padding(6, 7, 3, 3);
            h.MaximumSize = new Size(330, 0);
            grid.Controls.Add(h);
        }

        if (firstRun)
        {
            Body.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(760, 0),
                Text = "Enter your business's direct entry details. They come from your bank's direct debit (direct entry) "
                    + "approval. You can change them later under Settings → Business & bank settings. They're saved in settings.json in the app folder.",
            });
        }

        Section("Business");
        Row("Business name", _business, "Shown in run summaries only.");
        Row("ABN", _abn, "Optional.");

        Section("Bank file (ABA) — from your bank's direct entry approval");
        Row("Bank code", _fi, "3-letter code of your bank, e.g. BEN, CBA, WBC, NAB, ANZ.");
        Row("User name", _userName, $"Direct entry user name as registered with the bank (max {AppSettings.UserNameWidth}).");
        Row("APCA user ID", _apca, "6-digit direct entry user ID.");
        Row("Description", _description, $"File description in the header (max {AppSettings.DescriptionWidth}), e.g. DIRECT DEBIT.");
        Row("Remitter name", _remitter, $"Shown on your clients' statements (max {AppSettings.RemitterWidth}).");
        Row("Your BSB", _traceBsb, "Account the money goes into (also used for traces and returns).");
        Row("Your account number", _traceAccount, "");
        Row("Balancing", _balancing, "Some banks want a balancing credit line so the file nets to zero. Check with your bank.");
        Row("Balancing account title", _balancingTitle, "Blank = use the user name.");

        Section("Runs");
        Row("Xero report link", _xeroUrl, "Open your saved Aged Receivables Detail report in Xero and paste the address from your browser here. \"Open report in Xero\" on the New run screen then goes straight to it.");
        Row("Default debit date", _defaultProcessing, "What a new run's processing date starts as. You can change it on each run.");
        Row("Direct debit reference", _reference, "Only Xero invoices with this Invoice Reference are picked up. Blank = all invoices.");
        var outRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        outRow.Controls.Add(_output);
        outRow.Controls.Add(Ui.Button("Browse…", (_, _) => BrowseOutput()));
        Row("Output folder", outRow, "A relative path is inside the app folder.");
        Row("Auto-lock after (minutes)", _autoLock, "0 = never.");
        Row("Updates", _checkUpdates, "Only asks GitHub whether a newer version has been released. Nothing is downloaded or installed automatically.");

        Body.Controls.Add(grid);
        var note = Ui.Hint("Note: .aba files contain clients' full BSB and account numbers in plain text (the bank needs them). "
            + "They're saved in the output folder, which syncs with OneDrive if it's inside a OneDrive folder. "
            + "Delete old runs you no longer need, or point the output folder somewhere more restricted.");
        note.MaximumSize = new Size(760, 0);
        note.Margin = new Padding(3, 14, 3, 3);
        Body.Controls.Add(note);

        _balancing.Items.AddRange(["Unbalanced — debit lines only", "Balanced — add a credit line to your account"]);

        _business.Text = current.BusinessName;
        _abn.Text = current.Abn;
        _fi.Text = current.FinancialInstitution;
        _userName.Text = current.UserName;
        _apca.Text = current.ApcaUserId;
        _description.Text = current.Description;
        _remitter.Text = current.RemitterName;
        _traceBsb.Text = current.TraceBsb;
        _traceAccount.Text = current.TraceAccount;
        _balancing.SelectedIndex = current.BalancingMode == BalancingMode.Balanced ? 1 : 0;
        _balancingTitle.Text = current.BalancingAccountTitle;
        _reference.Text = current.DirectDebitReference;
        _output.Text = current.OutputFolder;
        _autoLock.Value = Math.Clamp(current.AutoLockMinutes, 0, 480);
        _defaultProcessing.Items.AddRange(["Next business day", "Same as due date"]);
        _defaultProcessing.SelectedIndex = current.DefaultProcessingDate == ProcessingDateMode.DueDate ? 1 : 0;
        _xeroUrl.Text = current.XeroReportUrl;
        _checkUpdates.Checked = current.CheckForUpdates;
        _traceBsb.Leave += (_, _) => { if (BankDetails.NormalizeBsb(_traceBsb.Text) is { } b) _traceBsb.Text = b; };
        Ok.Text = "Save";
    }

    private void BrowseOutput()
    {
        using var dlg = new FolderBrowserDialog { Description = "Folder for generated ABA files", UseDescriptionForTitle = true };
        var current = string.IsNullOrWhiteSpace(_output.Text) ? _paths.BaseDir : _paths.ResolveOutputDir(new AppSettings { OutputFolder = _output.Text });
        if (Directory.Exists(current)) dlg.InitialDirectory = current;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        // Keep it relative when it's inside the app folder, so the whole folder stays portable.
        var rel = Path.GetRelativePath(_paths.BaseDir, dlg.SelectedPath);
        _output.Text = rel.StartsWith("..") || Path.IsPathRooted(rel) ? dlg.SelectedPath : rel;
    }

    protected override bool OnOk()
    {
        // Start from the current settings so values without a field here (disclaimer acceptance, skipped update) are kept.
        var s = Result.Clone();
        s.BusinessName = _business.Text.Trim();
        s.Abn = _abn.Text.Trim();
        s.FinancialInstitution = _fi.Text.Trim().ToUpperInvariant();
        s.UserName = _userName.Text.Trim();
        s.ApcaUserId = _apca.Text.Trim();
        s.Description = _description.Text.Trim();
        s.RemitterName = _remitter.Text.Trim();
        s.TraceBsb = BankDetails.NormalizeBsb(_traceBsb.Text) ?? _traceBsb.Text.Trim();
        s.TraceAccount = BankDetails.NormalizeAccountNumber(_traceAccount.Text) ?? _traceAccount.Text.Trim();
        s.BalancingMode = _balancing.SelectedIndex == 1 ? BalancingMode.Balanced : BalancingMode.Unbalanced;
        s.BalancingAccountTitle = _balancingTitle.Text.Trim();
        s.DirectDebitReference = _reference.Text.Trim();
        s.OutputFolder = _output.Text.Trim();
        s.AutoLockMinutes = (int)_autoLock.Value;
        s.DefaultProcessingDate = _defaultProcessing.SelectedIndex == 1 ? ProcessingDateMode.DueDate : ProcessingDateMode.NextBusinessDay;
        s.XeroReportUrl = _xeroUrl.Text.Trim();
        s.CheckForUpdates = _checkUpdates.Checked;

        var errors = s.Validate();
        if (errors.Count > 0)
        {
            var save = MessageBox.Show(this,
                "Some settings aren't valid yet — you won't be able to create ABA files until they're fixed:\n\n• "
                + string.Join("\n• ", errors) + "\n\nSave anyway?",
                Ui.AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (save != DialogResult.Yes) return false;
        }
        Result = s;
        return true;
    }
}
