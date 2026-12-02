using DirectDebitTool.Core;

namespace DirectDebitTool.App;

/// <summary>Base for small modal dialogs with OK/Cancel.</summary>
internal abstract class DialogBase : Form
{
    protected readonly TableLayoutPanel Body = new() { AutoSize = true, ColumnCount = 1, Padding = new Padding(22, 18, 22, 10), BackColor = Ui.Surface };
    protected readonly Button Ok;
    protected readonly Button Cancel;

    protected DialogBase(string title, bool hasCancel = true)
    {
        Text = title;
        Font = Ui.BaseFont;
        BackColor = Ui.Surface;
        if (Ui.AppIcon != null) Icon = Ui.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        Ok = Ui.Button("OK", (_, _) => { if (OnOk()) { DialogResult = DialogResult.OK; Close(); } }, Ui.Kind.Primary);
        Ok.MinimumSize = new Size(96, 34);
        Cancel = Ui.Button("Cancel", (_, _) => { }, Ui.Kind.Secondary);
        Cancel.DialogResult = DialogResult.Cancel;
        Cancel.MinimumSize = new Size(96, 34);
        Cancel.Visible = hasCancel;
        AcceptButton = Ok;
        CancelButton = hasCancel ? Cancel : Ok;

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(14, 10, 14, 10), BackColor = Ui.Back };
        buttons.Controls.Add(Cancel);
        buttons.Controls.Add(Ok);
        var outer = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 2, Location = Point.Empty, BackColor = Ui.Surface };
        outer.Controls.Add(Body);
        outer.Controls.Add(buttons);
        Controls.Add(outer);
    }

    /// <summary>Return true to close with OK.</summary>
    protected abstract bool OnOk();
}

internal sealed class InputForm : DialogBase
{
    private readonly TextBox _text = new() { Width = 420 };

    private InputForm(string title, string prompt) : base(title)
    {
        Body.Controls.Add(new Label { Text = prompt, AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(3, 3, 3, 8) });
        Body.Controls.Add(_text);
    }

    protected override bool OnOk() => true;

    /// <summary>The text entered, or null if cancelled.</summary>
    public static string? Ask(IWin32Window owner, string title, string prompt)
    {
        using var f = new InputForm(title, prompt);
        return f.ShowDialog(owner) == DialogResult.OK ? f._text.Text : null;
    }
}

internal sealed class ChooseClientForm : DialogBase
{
    private readonly ComboBox _clients = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
    public Client? Chosen { get; private set; }

    public ChooseClientForm(IEnumerable<Client> clients, string contact) : base("Match to existing client")
    {
        Body.Controls.Add(new Label
        {
            Text = $"Xero contact \"{contact}\" doesn't match a stored client.\n\nChoose the client it belongs to. "
                + "The name is saved as one of that client's \"Other Xero names\" so it matches automatically next time.",
            AutoSize = true,
            MaximumSize = new Size(420, 0),
            Margin = new Padding(3, 3, 3, 10),
        });
        foreach (var c in clients.OrderBy(c => c.XeroContactName, StringComparer.OrdinalIgnoreCase)) _clients.Items.Add(c);
        Body.Controls.Add(_clients);
    }

    protected override bool OnOk()
    {
        Chosen = _clients.SelectedItem as Client;
        return Chosen != null;
    }
}

internal sealed class ChangePassphraseForm : DialogBase
{
    private readonly VaultSession _vault;
    private readonly TextBox _current = new() { UseSystemPasswordChar = true, Width = 300 };
    private readonly TextBox _new = new() { UseSystemPasswordChar = true, Width = 300 };
    private readonly TextBox _confirm = new() { UseSystemPasswordChar = true, Width = 300 };
    private readonly Label _error = new() { AutoSize = true, ForeColor = Ui.BlockedFore, MaximumSize = new Size(300, 0) };

    public ChangePassphraseForm(VaultSession vault) : base("Change passphrase")
    {
        _vault = vault;
        Body.Controls.Add(Ui.Label("Current passphrase"));
        Body.Controls.Add(_current);
        Body.Controls.Add(Ui.Label($"New passphrase (at least {VaultSession.MinPassphraseLength} characters)"));
        Body.Controls.Add(_new);
        Body.Controls.Add(Ui.Label("Confirm new passphrase"));
        Body.Controls.Add(_confirm);
        Body.Controls.Add(_error);
    }

    protected override bool OnOk()
    {
        _error.Text = "";
        if (_new.Text != _confirm.Text) { _error.Text = "The new passphrases don't match."; return false; }
        UseWaitCursor = true;
        try
        {
            _vault.ChangePassphrase(_current.Text, _new.Text);
            return true;
        }
        catch (WrongPassphraseException) { _error.Text = "The current passphrase is incorrect."; return false; }
        catch (Exception ex) { _error.Text = ex.Message; return false; }
        finally { UseWaitCursor = false; }
    }
}

/// <summary>First-run disclaimer. Must be accepted before the app can be used.</summary>
internal sealed class DisclaimerForm : DialogBase
{
    private readonly CheckBox _accept = new() { Text = "I have read and accept this disclaimer", AutoSize = true, Font = Ui.SemiboldFont, Margin = new Padding(3, 12, 3, 4) };

    public DisclaimerForm() : base("Before you start — " + AppInfo.Name)
    {
        Body.Controls.Add(Ui.Heading("Before you start"));
        Body.Controls.Add(new Label
        {
            AutoSize = true,
            MaximumSize = new Size(600, 0),
            ForeColor = Ui.MutedFore,
            Margin = new Padding(3, 0, 3, 12),
            Text = $"Please read this disclaimer. You need to accept it to use {AppInfo.Name}.",
        });
        Body.Controls.Add(new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Width = 600,
            Height = 300,
            BackColor = Ui.Back,
            BorderStyle = BorderStyle.FixedSingle,
            Text = AppInfo.Disclaimer,
            TabStop = false,
            AccessibleName = "Disclaimer",
        });
        Body.Controls.Add(_accept);

        Ok.Text = "Continue";
        Ok.Enabled = false;
        Cancel.Text = "Exit";
        _accept.CheckedChanged += (_, _) => Ok.Enabled = _accept.Checked;
    }

    protected override bool OnOk() => _accept.Checked;
}

/// <summary>About, help and licence information.</summary>
internal sealed class HelpForm : DialogBase
{
    public HelpForm(AppPaths paths, Action checkForUpdates) : base("About & help", hasCancel: false)
    {
        Ok.Text = "Close";
        Body.Controls.Add(Ui.Heading(AppInfo.Name));
        var version = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 14) };
        version.Controls.Add(new Label { AutoSize = true, ForeColor = Ui.MutedFore, Margin = new Padding(3, 0, 6, 0), Text = $"Version {AppInfo.Version}" });
        var check = Link("Check for updates", null);
        check.Font = Ui.BaseFont;
        check.Margin = Padding.Empty;
        check.LinkClicked += (_, _) => checkForUpdates();
        version.Controls.Add(check);
        Body.Controls.Add(version);

        Section(AppInfo.Credit);
        Body.Controls.Add(Link(AppInfo.Website.TrimEnd('/'), AppInfo.Website));
        Paragraph($"Released free for anyone to use, under the {AppInfo.Licence}. "
            + "You can download, use, copy and change it to suit your needs. The licence is in the LICENSE file that comes with the source code.");

        Section("How a run works");
        Paragraph("1. In Xero, open your saved Aged Receivables Detail report (New run → Open report in Xero takes you there once its link is saved in Settings).\n"
            + "2. Filter the report so it only shows the invoices you want to direct debit — for example only your direct debit "
            + "contacts, or invoices with the reference \"Direct Debit\" — and make sure it includes the Invoice Number, "
            + "Invoice Reference, Due Date and Total columns. Then export it as CSV or Excel.\n"
            + "3. New run → Import Xero report. Check the matched invoices and untick any you don't want to debit.\n"
            + "4. Generate ABA file, then upload the .aba file to your bank's direct entry service. Use the same date as the "
            + "\"Debit on\" date and check the totals match.\n"
            + "5. Once the debits clear, record a batch deposit in Xero using the CSV saved next to the .aba file.");

        Section("Disclaimer");
        Body.Controls.Add(new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Width = 600,
            Height = 150,
            BackColor = Ui.Back,
            BorderStyle = BorderStyle.FixedSingle,
            Text = AppInfo.DisclaimerWithCredit,
            TabStop = false,
            AccessibleName = "Disclaimer",
        });

        Section("Your files");
        Paragraph($"App folder: {paths.BaseDir}");
    }

    private void Section(string text)
    {
        var l = Ui.Heading(text, Ui.SubheadingFont);
        l.Margin = new Padding(3, 10, 3, 4);
        Body.Controls.Add(l);
    }

    private void Paragraph(string text) =>
        Body.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(600, 0), Text = text, ForeColor = Ui.TextColor, Margin = new Padding(3, 2, 3, 6) });

    private static LinkLabel Link(string text, string? url)
    {
        var l = new LinkLabel { Text = text, AutoSize = true, LinkColor = Ui.Accent, ActiveLinkColor = Ui.AccentHover, Margin = new Padding(3, 0, 3, 8), Font = Ui.SemiboldFont };
        if (url != null) l.LinkClicked += (_, _) => Ui.OpenUrl(url);
        return l;
    }

    protected override bool OnOk() => true;
}
