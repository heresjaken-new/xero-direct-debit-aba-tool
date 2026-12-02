using DirectDebitTool.Core;

namespace DirectDebitTool.App;

/// <summary>Passphrase screen: creates the vault on first run, otherwise unlocks it.</summary>
internal sealed class UnlockView : UserControl
{
    private readonly AppPaths _paths;
    private readonly Label _heading = Ui.Heading("");
    private readonly Label _info = new() { AutoSize = true, ForeColor = Ui.MutedFore, MaximumSize = new Size(380, 0), Margin = new Padding(3, 0, 3, 14) };
    private readonly TextBox _pass = new() { UseSystemPasswordChar = true, Width = 380, Margin = new Padding(3, 2, 3, 10) };
    private readonly Label _confirmLabel = Ui.Label("Confirm passphrase");
    private readonly TextBox _confirm = new() { UseSystemPasswordChar = true, Width = 380, Margin = new Padding(3, 2, 3, 10) };
    private readonly Label _error = new() { AutoSize = true, ForeColor = Ui.BlockedFore, MaximumSize = new Size(380, 0), Margin = new Padding(3, 8, 3, 0) };
    private readonly Button _go;
    private bool _busy;

    public event Action<VaultSession, VaultLock>? Unlocked;

    public UnlockView(AppPaths paths)
    {
        _paths = paths;
        BackColor = Ui.Back;
        _go = Ui.Button("Unlock", (_, _) => Go(), Ui.Kind.Primary);
        _go.MinimumSize = new Size(120, 36);
        _go.Margin = new Padding(3, 6, 3, 3);
        _pass.AccessibleName = "Passphrase";
        _confirm.AccessibleName = "Confirm passphrase";

        // The card: white, bordered, padded.
        var form = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, BackColor = Ui.Surface, Padding = new Padding(32, 28, 32, 24), Anchor = AnchorStyles.Top };
        form.Paint += (_, e) => { using var p = new Pen(Ui.Border); e.Graphics.DrawRectangle(p, 0, 0, form.Width - 1, form.Height - 1); };
        form.Controls.Add(_heading);
        form.Controls.Add(_info);
        form.Controls.Add(Ui.Label("Passphrase"));
        form.Controls.Add(_pass);
        form.Controls.Add(_confirmLabel);
        form.Controls.Add(_confirm);
        form.Controls.Add(_go);
        form.Controls.Add(_error);

        var footer = new Label
        {
            AutoSize = true,
            ForeColor = Ui.MutedFore,
            Font = Ui.SmallFont,
            MaximumSize = new Size(460, 0),
            TextAlign = ContentAlignment.MiddleCenter,
            Anchor = AnchorStyles.Top,
            Margin = new Padding(3, 14, 3, 3),
            Text = $"Free, open-source software ({AppInfo.Licence}) · Use at your own risk — see Help for the full disclaimer.",
        };

        var column = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, BackColor = Ui.Back };
        column.Controls.Add(form);
        column.Controls.Add(footer);

        var outer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3, BackColor = Ui.Back };
        outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        outer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        outer.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
        outer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outer.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
        outer.Controls.Add(column, 1, 1);
        Controls.Add(outer);

        foreach (var tb in new[] { _pass, _confirm })
            tb.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                Go();
            };
        Reset();
    }

    private bool CreateMode => !File.Exists(_paths.VaultPath);

    public void Reset()
    {
        _pass.Clear();
        _confirm.Clear();
        _error.Text = "";
        bool create = CreateMode;
        _heading.Text = create ? "Set up your client store" : "Welcome back";
        _info.Text = create
            ? $"Your clients' bank details are encrypted with a passphrase of at least {VaultSession.MinPassphraseLength} characters. "
              + "Keep it somewhere safe, like a password manager. If it's lost, the stored details can't be recovered."
            : "Enter your passphrase to unlock the client store.";
        _confirmLabel.Visible = _confirm.Visible = create;
        _go.Text = create ? "Create client store" : "Unlock";
    }

    public void FocusPassphrase() => _pass.Focus();

    private async void Go()
    {
        if (_busy) return;
        _error.Text = "";
        var pass = _pass.Text;
        bool create = CreateMode;

        if (create)
        {
            try { VaultSession.CheckPassphrase(pass); }
            catch (ArgumentException ex) { _error.Text = ex.Message; return; }
            if (pass != _confirm.Text) { _error.Text = "The passphrases don't match."; return; }
        }
        else if (pass.Length == 0) return;

        var other = VaultLock.ReadOther(_paths.LockPath);
        if (other != null && !Ui.Confirm(this,
                $"The client store looks like it's already open on {other.Machine} ({other.User}) since "
                + $"{other.OpenedAtUtc.ToLocalTime():d MMM h:mm tt}.\n\nIf it really is open there, changes made on both PCs "
                + "can clash when OneDrive syncs. Open it here anyway?", MessageBoxIcon.Warning))
            return;

        _busy = true;
        _go.Enabled = false;
        _go.Text = create ? "Creating…" : "Unlocking…";
        UseWaitCursor = true;
        try
        {
            var path = _paths.VaultPath;
            var session = await Task.Run(() => create ? VaultSession.Create(path, pass) : VaultSession.Open(path, pass));
            var lk = VaultLock.Acquire(_paths.LockPath);
            _pass.Clear();
            _confirm.Clear();
            Unlocked?.Invoke(session, lk);
        }
        catch (WrongPassphraseException)
        {
            _error.Text = "Incorrect passphrase.";
            _pass.SelectAll();
            _pass.Focus();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
        finally
        {
            _busy = false;
            UseWaitCursor = false;
            _go.Enabled = true;
            _go.Text = CreateMode ? "Create client store" : "Unlock";
        }
    }
}
