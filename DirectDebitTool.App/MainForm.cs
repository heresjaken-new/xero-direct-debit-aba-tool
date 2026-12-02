using DirectDebitTool.Core;

namespace DirectDebitTool.App;

internal sealed class MainForm : Form, IMessageFilter
{
    private readonly AppPaths _paths;
    private AppSettings _settings;
    private Workspace? _ws;
    private VaultLock? _lock;

    private readonly HeaderBar _header = new() { Title = AppInfo.Name };
    private readonly UpdateBanner _banner = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private DateTime? _lastUpdateCheckUtc;
    private bool _checkingForUpdates;
    private readonly Panel _nav = new() { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface, Visible = false };
    private readonly Panel _content = new() { Dock = DockStyle.Fill, BackColor = Ui.Back, Padding = new Padding(16, 14, 16, 12), Visible = false };
    private readonly UnlockView _unlock;
    private readonly RunView _runView = new() { Dock = DockStyle.Fill };
    private readonly ClientsView _clientsView = new() { Dock = DockStyle.Fill };
    private readonly HistoryView _historyView = new() { Dock = DockStyle.Fill };
    private readonly Control[] _pages;
    private readonly NavTab[] _tabs;
    private int _current = -1;

    private readonly Button _lockButton;
    private readonly ToolStripMenuItem _passItem;
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Ui.MutedFore };
    private readonly System.Windows.Forms.Timer _idleTimer = new() { Interval = 15_000 };
    private DateTime _lastActivity = DateTime.UtcNow;

    private const int RunPage = 0, ClientsPage = 1, HistoryPage = 2;

    public MainForm(AppPaths paths)
    {
        _paths = paths;
        Text = AppInfo.Name;
        Size = new Size(1300, 840);
        MinimumSize = new Size(1000, 640);
        StartPosition = FormStartPosition.CenterScreen;
        Font = Ui.BaseFont;
        BackColor = Ui.Back;
        if (Ui.AppIcon != null) Icon = Ui.AppIcon;

        try { _settings = SettingsStore.Load(paths.SettingsPath); }
        catch (Exception ex) { Ui.Error(this, ex); _settings = new AppSettings(); }

        // Header actions with drop-down menus.
        var settingsMenu = new ContextMenuStrip { Font = Ui.BaseFont, ShowImageMargin = false };
        settingsMenu.Items.Add("Business && bank settings…", null, (_, _) => ShowSettings(firstRun: false));
        _passItem = new ToolStripMenuItem("Change passphrase…", null, (_, _) => ChangePassphrase());
        settingsMenu.Items.Add(_passItem);
        settingsMenu.Items.Add(new ToolStripSeparator());
        settingsMenu.Items.Add("Open ABA output folder", null, (_, _) => Ui.OpenFolder(_paths.ResolveOutputDir(_settings)));
        settingsMenu.Items.Add("Open app folder", null, (_, _) => Ui.OpenFolder(_paths.BaseDir));
        settingsMenu.Items.Add(new ToolStripSeparator());
        settingsMenu.Items.Add("Exit", null, (_, _) => Close());
        settingsMenu.Opening += (_, _) => _passItem.Enabled = _ws != null;

        var helpMenu = new ContextMenuStrip { Font = Ui.BaseFont, ShowImageMargin = false };
        helpMenu.Items.Add(new ToolStripMenuItem("About && help…", null, (_, _) => ShowHelp()) { ShortcutKeyDisplayString = "F1" });
        helpMenu.Items.Add("Check for updates…", null, async (_, _) => await CheckForUpdatesAsync(manual: true));

        Button? settingsButton = null, helpButton = null;
        settingsButton = _header.AddAction("Settings ▾", (_, _) => settingsMenu.Show(settingsButton!, 0, settingsButton!.Height));
        helpButton = _header.AddAction("Help ▾", (_, _) => helpMenu.Show(helpButton!, 0, helpButton!.Height));
        _lockButton = _header.AddAction("Lock",(_, _) => { if (_clientsView.ConfirmLeave()) Lock(); });

        // Navigation tabs.
        _pages = [_runView, _clientsView, _historyView];
        _tabs = [new NavTab("New run"), new NavTab("Clients"), new NavTab("Run history")];
        var tabRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(10, 1, 0, 0), BackColor = Ui.Surface };
        for (int i = 0; i < _tabs.Length; i++)
        {
            int page = i;
            _tabs[i].Click += (_, _) => ShowPage(page);
            tabRow.Controls.Add(_tabs[i]);
        }
        _nav.Controls.Add(tabRow);
        _nav.Paint += (_, e) => { using var p = new Pen(Ui.Border); e.Graphics.DrawLine(p, 0, _nav.Height - 1, _nav.Width, _nav.Height - 1); };

        foreach (var page in _pages) { page.Visible = false; _content.Controls.Add(page); }

        _runView.NewClientRequested += contact =>
        {
            if (!ShowPage(ClientsPage)) return;
            _clientsView.StartNew(contact);
        };
        _runView.SettingsRequested += () => ShowSettings(firstRun: false);

        _unlock = new UnlockView(paths) { Dock = DockStyle.Fill };
        _unlock.Unlocked += OnUnlocked;

        var status = new StatusStrip { BackColor = Ui.Surface, SizingGrip = false, Font = Ui.SmallFont };
        status.Items.Add(_status);

        Controls.Add(_content);
        Controls.Add(_unlock);
        Controls.Add(status);
        Controls.Add(_nav);
        Controls.Add(_banner);
        Controls.Add(_header);

        _banner.SkipRequested += info =>
        {
            _settings.SkippedUpdateVersion = info.Version.ToString(3);
            TrySaveSettings();
        };

        Application.AddMessageFilter(this);
        _idleTimer.Tick += async (_, _) =>
        {
            CheckIdle();
            // Long-running sessions still hear about new releases, about once a day.
            if (_settings.CheckForUpdates && UpdateChecker.IsDue(_lastUpdateCheckUtc, DateTime.UtcNow))
                await CheckForUpdatesAsync(manual: false);
        };
        _idleTimer.Start();

        Shown += async (_, _) =>
        {
            if (!EnsureDisclaimerAccepted()) { Close(); return; }
            if (!_settings.IsComplete) ShowSettings(firstRun: true);
            _unlock.FocusPassphrase();
            if (_settings.CheckForUpdates) await CheckForUpdatesAsync(manual: false);
        };
        FormClosing += (_, e) =>
        {
            if (_ws != null && !_clientsView.ConfirmLeave()) { e.Cancel = true; return; }
            Application.RemoveMessageFilter(this);
            Lock();
        };
        UpdateChrome();
    }

    /// <summary>Shows the disclaimer until this version has been accepted in this app folder.</summary>
    private bool EnsureDisclaimerAccepted()
    {
        if (_settings.DisclaimerVersion >= AppInfo.DisclaimerVersion) return true;
        using var dlg = new DisclaimerForm();
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        _settings.DisclaimerVersion = AppInfo.DisclaimerVersion;
        try { SettingsStore.Save(_paths.SettingsPath, _settings); }
        catch (Exception ex) { Ui.Error(this, ex, "Settings couldn't be saved"); }
        return true;
    }

    private bool ShowPage(int index)
    {
        if (_current == index) return true;
        if (_current == ClientsPage && !_clientsView.ConfirmLeave()) return false;
        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = i == index;
            _tabs[i].Active = i == index;
        }
        _current = index;
        return true;
    }

    private void OnUnlocked(VaultSession session, VaultLock lk)
    {
        _ws = new Workspace(_paths, _settings, session);
        _ws.ClientsChanged += UpdateChrome;
        _lock = lk;
        _runView.Bind(_ws);
        _clientsView.Bind(_ws);
        _historyView.Bind(_ws);
        _unlock.Visible = false;
        _nav.Visible = _content.Visible = true;
        ShowPage(_ws.Clients.Count == 0 ? ClientsPage : RunPage);
        _lastActivity = DateTime.UtcNow;
        UpdateChrome();

        var conflicts = _paths.FindConflictCopies().Select(Path.GetFileName).ToList();
        if (conflicts.Count > 0)
            Ui.Warn(this, "OneDrive conflict copies of the client store were found in the Data folder:\n\n"
                + string.Join("\n", conflicts)
                + "\n\nThis happens when it was edited on two PCs at once. Check whether any client changes are missing here, "
                + "then delete the extra file(s).");
    }

    private void Lock()
    {
        if (_ws == null) return;
        _runView.Unbind();
        _clientsView.Unbind();
        _historyView.Unbind();
        _ws.Vault.Dispose();
        _lock?.Dispose();
        _ws = null;
        _lock = null;
        _nav.Visible = _content.Visible = false;
        foreach (var p in _pages) p.Visible = false;
        _current = -1;
        _unlock.Reset();
        _unlock.Visible = true;
        _unlock.FocusPassphrase();
        UpdateChrome();
    }

    private void CheckIdle()
    {
        if (_ws == null || _settings.AutoLockMinutes <= 0) return;
        if (OwnedForms.Length > 0 || Application.OpenForms.Count > 1) return; // a dialog is open
        if (DateTime.UtcNow - _lastActivity > TimeSpan.FromMinutes(_settings.AutoLockMinutes))
        {
            _clientsView.DiscardEdits();
            Lock();
        }
    }

    public bool PreFilterMessage(ref Message m)
    {
        const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204, WM_MOUSEWHEEL = 0x20A;
        if (m.Msg is WM_KEYDOWN or WM_SYSKEYDOWN or WM_MOUSEMOVE or WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MOUSEWHEEL)
            _lastActivity = DateTime.UtcNow;
        return false;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F1) { ShowHelp(); return true; }
        if (_ws != null)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.L: if (_clientsView.ConfirmLeave()) Lock(); return true;
                case Keys.Control | Keys.D1: ShowPage(RunPage); return true;
                case Keys.Control | Keys.D2: ShowPage(ClientsPage); return true;
                case Keys.Control | Keys.D3: ShowPage(HistoryPage); return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ShowSettings(bool firstRun)
    {
        using var dlg = new SettingsForm(_settings, _paths, firstRun);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SettingsStore.Save(_paths.SettingsPath, dlg.Result);
            _settings = dlg.Result;
            if (_ws != null)
            {
                _ws.Settings = _settings;
                _ws.NotifySettings();
            }
            UpdateChrome();
        }
        catch (Exception ex)
        {
            Ui.Error(this, ex, "Settings couldn't be saved");
        }
    }

    private void ChangePassphrase()
    {
        if (_ws == null) return;
        using var dlg = new ChangePassphraseForm(_ws.Vault);
        if (dlg.ShowDialog(this) == DialogResult.OK)
            Ui.Info(this, "Passphrase changed.\n\nNote: the automatic backups in the Data folder (vault.dat.bak1–5) made before this change still open with the old passphrase.");
    }

    private void ShowHelp()
    {
        using var dlg = new HelpForm(_paths, async () => await CheckForUpdatesAsync(manual: true));
        dlg.ShowDialog(this);
    }

    /// <summary>
    /// Notify-only update check against the GitHub releases of <see cref="AppInfo.GitHubRepo"/>.
    /// Automatic checks stay silent on errors; a manual check reports the outcome.
    /// </summary>
    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (_checkingForUpdates) return;
        IWin32Window owner = ActiveForm ?? this;
        if (!UpdateChecker.IsValidRepo(AppInfo.GitHubRepo))
        {
            if (manual) Ui.Info(owner, "Update checks aren't set up in this build.");
            return;
        }

        _checkingForUpdates = true;
        _lastUpdateCheckUtc = DateTime.UtcNow;
        try
        {
            var info = await UpdateChecker.CheckAsync(Http, AppInfo.GitHubRepo, AppInfo.CurrentVersion);
            if (IsDisposed) return;
            if (info == null)
            {
                _banner.Hide();
                if (manual) Ui.Info(owner, $"You have the latest version ({AppInfo.Version}).");
                return;
            }
            var version = info.Version.ToString(3);
            if (!manual && version == _settings.SkippedUpdateVersion) return;
            _banner.Show(info);

            if (manual)
            {
                var notes = string.IsNullOrWhiteSpace(info.Notes) ? "" : $"\n\nWhat's new:\n{info.Notes}";
                if (Ui.Confirm(owner, $"Version {version} is available (you have {AppInfo.Version}).{notes}\n\n"
                        + "Open the download page?\n\nTo update, close the app and replace DirectDebitTool.exe with the new one. "
                        + "Your settings, clients and run history stay where they are.", MessageBoxIcon.Information))
                    Ui.OpenUrl(info.PageUrl);
            }
        }
        catch (Exception ex)
        {
            if (manual && !IsDisposed) Ui.Error(owner, ex, "Couldn't check for updates (are you online?)");
        }
        finally
        {
            _checkingForUpdates = false;
        }
    }

    private void TrySaveSettings()
    {
        try { SettingsStore.Save(_paths.SettingsPath, _settings); }
        catch (Exception ex) { Ui.Error(this, ex, "Settings couldn't be saved"); }
    }

    private void UpdateChrome()
    {
        Text = AppInfo.Name + (_ws == null ? " (locked)" : "");
        _header.Subtitle = AppInfo.Tagline + (_ws == null ? "  ·  Locked" : "");
        _lockButton.Visible = _ws != null;

        var parts = new List<string>();
        if (!_settings.IsComplete) parts.Add("⚠ Settings are incomplete (Settings → Business & bank settings)");
        if (_ws != null) parts.Add($"{_ws.Clients.Count} client{(_ws.Clients.Count == 1 ? "" : "s")}");
        parts.Add(_settings.BalancingMode == BalancingMode.Balanced ? "Balanced files" : "Unbalanced files (debits only)");
        parts.Add($"Output: {_paths.ResolveOutputDir(_settings)}");
        _status.Text = string.Join("     ·     ", parts);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        UpdateChrome();
    }
}
