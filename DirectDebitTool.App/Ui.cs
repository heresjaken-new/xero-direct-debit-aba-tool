using System.Diagnostics;
using System.ComponentModel;

namespace DirectDebitTool.App;

/// <summary>Colours, fonts and small control factories so every screen looks the same.</summary>
internal static class Ui
{
    public const string AppTitle = AppInfo.Name;

    // Palette
    public static readonly Color Accent = Color.FromArgb(28, 61, 100);        // navy
    public static readonly Color AccentHover = Color.FromArgb(40, 84, 135);
    public static readonly Color AccentSoft = Color.FromArgb(225, 235, 246);
    public static readonly Color Back = Color.FromArgb(243, 245, 248);
    public static readonly Color Surface = Color.White;
    public static readonly Color Border = Color.FromArgb(222, 226, 232);
    public static readonly Color TextColor = Color.FromArgb(30, 36, 44);
    public static readonly Color MutedFore = Color.FromArgb(104, 112, 124);
    public static readonly Color Success = Color.FromArgb(22, 120, 66);
    public static readonly Color WarningFore = Color.FromArgb(146, 92, 0);
    public static readonly Color WarningBack = Color.FromArgb(255, 247, 222);
    public static readonly Color BlockedFore = Color.FromArgb(180, 40, 30);
    public static readonly Color BlockedBack = Color.FromArgb(248, 249, 251);
    public static readonly Color DisabledBack = Color.FromArgb(170, 182, 196);

    // Fonts
    public static readonly Font BaseFont = new("Segoe UI", 9.75f);
    public static readonly Font SmallFont = new("Segoe UI", 9f);
    public static readonly Font SemiboldFont = new("Segoe UI Semibold", 9.75f);
    public static readonly Font HeadingFont = new("Segoe UI Semibold", 15f);
    public static readonly Font SubheadingFont = new("Segoe UI Semibold", 11.5f);
    public static readonly Font BigNumberFont = new("Segoe UI Semibold", 13f);

    public enum Kind { Secondary, Primary, Link }

    /// <summary>Shows an error. Messages from the core library never include full account numbers.</summary>
    public static void Error(IWin32Window? owner, Exception ex, string? heading = null)
    {
        var msg = ex is AggregateException { InnerException: not null } agg ? agg.InnerException!.Message : ex.Message;
        if (heading != null) msg = heading + ":\n\n" + msg;
        MessageBox.Show(owner, msg, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    public static void Info(IWin32Window? owner, string text) =>
        MessageBox.Show(owner, text, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static void Warn(IWin32Window? owner, string text) =>
        MessageBox.Show(owner, text, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public static bool Confirm(IWin32Window? owner, string text, MessageBoxIcon icon = MessageBoxIcon.Question) =>
        MessageBox.Show(owner, text, AppTitle, MessageBoxButtons.YesNo, icon, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    public static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    public static void OpenUrl(string url) =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>App icon (embedded in the exe).</summary>
    public static Icon? AppIcon { get; } = LoadIcon();

    private static Icon? LoadIcon()
    {
        try { return Environment.ProcessPath is { } p ? Icon.ExtractAssociatedIcon(p) : null; }
        catch { return null; }
    }

    public static Label Label(string text, bool bold = false)
    {
        var l = new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 10, 3), ForeColor = TextColor };
        if (bold) l.Font = SemiboldFont;
        return l;
    }

    public static Label Heading(string text, Font? font = null) => new()
    {
        Text = text,
        AutoSize = true,
        Font = font ?? HeadingFont,
        ForeColor = TextColor,
        Margin = new Padding(2, 0, 3, 8),
    };

    public static Label Hint(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = MutedFore,
        Font = SmallFont,
        Margin = new Padding(3, 1, 3, 6),
        MaximumSize = new Size(560, 0),
    };

    public static Button Button(string text, EventHandler onClick, Kind kind = Kind.Secondary)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10, 3, 10, 3),
            Margin = new Padding(3, 3, 6, 3),
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            MinimumSize = new Size(0, 32),
        };
        Style(b, kind);
        b.Click += onClick;
        return b;
    }

    public static void Style(Button b, Kind kind)
    {
        switch (kind)
        {
            case Kind.Primary:
                b.BackColor = Accent;
                b.ForeColor = Color.White;
                b.Font = SemiboldFont;
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor = AccentHover;
                b.FlatAppearance.MouseDownBackColor = Accent;
                b.EnabledChanged += (_, _) => b.BackColor = b.Enabled ? Accent : DisabledBack;
                break;
            case Kind.Link:
                b.BackColor = Color.Transparent;
                b.ForeColor = Accent;
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor = AccentSoft;
                b.FlatAppearance.MouseDownBackColor = AccentSoft;
                break;
            default:
                b.BackColor = Surface;
                b.ForeColor = TextColor;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = Border;
                b.FlatAppearance.MouseOverBackColor = Color.FromArgb(238, 242, 247);
                b.FlatAppearance.MouseDownBackColor = AccentSoft;
                break;
        }
    }

    /// <summary>A white panel with a thin border — the main building block of each screen.</summary>
    public static Card Card(Control content, Padding? padding = null)
    {
        var c = new Card { Padding = padding ?? new Padding(14), Dock = DockStyle.Fill };
        content.Dock = DockStyle.Fill;
        c.Controls.Add(content);
        return c;
    }

    /// <summary>An auto-sizing white table with a border (for toolbars and summaries).</summary>
    public static TableLayoutPanel CardTable(int columns, Padding? padding = null)
    {
        var t = new TableLayoutPanel
        {
            ColumnCount = columns,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            BackColor = Surface,
            Padding = padding ?? new Padding(14, 10, 14, 10),
            Margin = new Padding(0, 0, 0, 10),
        };
        t.Paint += (_, e) => { using var p = new Pen(Border); e.Graphics.DrawRectangle(p, 0, 0, t.Width - 1, t.Height - 1); };
        t.Resize += (_, _) => t.Invalidate();
        return t;
    }

    public static DataGridView Grid()
    {
        var g = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            BackgroundColor = Surface,
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = Color.FromArgb(236, 239, 243),
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            ReadOnly = true,
            EnableHeadersVisualStyles = false,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 36,
            Font = BaseFont,
        };
        g.RowTemplate.Height = 32;
        g.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(248, 249, 251);
        g.ColumnHeadersDefaultCellStyle.ForeColor = MutedFore;
        g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9f);
        g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(248, 249, 251);
        g.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        g.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        g.DefaultCellStyle.ForeColor = TextColor;
        g.DefaultCellStyle.SelectionBackColor = AccentSoft;
        g.DefaultCellStyle.SelectionForeColor = TextColor;
        return g;
    }

    public static DataGridViewTextBoxColumn TextCol(string header, int width, bool right = false, bool fill = false)
    {
        var c = new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            Width = width,
            SortMode = DataGridViewColumnSortMode.Automatic,
        };
        if (fill) { c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; c.MinimumWidth = width; }
        if (right)
        {
            c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
        }
        return c;
    }

    public static string DateText(DateOnly? d) => d?.ToString("d MMM yyyy") ?? "";
}

/// <summary>White panel with a 1px border.</summary>
internal sealed class Card : Panel
{
    public Card()
    {
        BackColor = Ui.Surface;
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Ui.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}

/// <summary>A flat navigation tab with an accent underline when active.</summary>
internal sealed class NavTab : Button
{
    // A Button underneath, so keyboard, screen readers and UI Automation work as normal; it just paints itself.
    private bool _active, _hover;

    public NavTab(string text)
    {
        Text = text;
        Font = Ui.SemiboldFont;
        Cursor = Cursors.Hand;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(TextRenderer.MeasureText(text, Font).Width + 36, 44);
        Margin = Padding.Empty;
        AccessibleName = text;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Active
    {
        get => _active;
        set { _active = value; Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        // Deliberately not calling base.OnPaint: the tab draws everything itself.
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Ui.Surface);
        if (_hover && !_active)
            using (var b = new SolidBrush(Color.FromArgb(244, 247, 251))) g.FillRectangle(b, ClientRectangle);
        var color = _active ? Ui.Accent : _hover ? Ui.TextColor : Ui.MutedFore;
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        if (_active)
            using (var b = new SolidBrush(Ui.Accent)) g.FillRectangle(b, 10, Height - 3, Width - 20, 3);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -6));
    }
}

/// <summary>Navy header band with the app name, the business name and action buttons.</summary>
internal sealed class HeaderBar : Panel
{
    private readonly Label _title = new() { AutoSize = true, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 13f), BackColor = Color.Transparent };
    private readonly Label _subtitle = new() { AutoSize = true, ForeColor = Color.FromArgb(185, 204, 227), Font = Ui.SmallFont, BackColor = Color.Transparent };
    private readonly PictureBox _icon = new() { Size = new Size(32, 32), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
    public FlowLayoutPanel Actions { get; } = new() { AutoSize = true, Dock = DockStyle.Right, WrapContents = false, BackColor = Color.Transparent, Padding = new Padding(0, 14, 12, 0) };

    public HeaderBar()
    {
        Dock = DockStyle.Top;
        Height = 60;
        BackColor = Ui.Accent;
        if (Ui.AppIcon != null) _icon.Image = new Icon(Ui.AppIcon, 32, 32).ToBitmap();
        _icon.Location = new Point(16, 14);
        _title.Location = new Point(58, 8);
        _subtitle.Location = new Point(60, 34);
        Controls.Add(_icon);
        Controls.Add(_title);
        Controls.Add(_subtitle);
        Controls.Add(Actions);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Title { get => _title.Text; set => _title.Text = value; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Subtitle { get => _subtitle.Text; set => _subtitle.Text = value; }

    /// <summary>A white text button for the header.</summary>
    public Button AddAction(string text, EventHandler onClick)
    {
        var b = Ui.Button(text, onClick, Ui.Kind.Link);
        b.ForeColor = Color.White;
        b.FlatAppearance.MouseOverBackColor = Ui.AccentHover;
        b.FlatAppearance.MouseDownBackColor = Ui.AccentHover;
        b.Margin = new Padding(2, 0, 2, 0);
        Actions.Controls.Add(b);
        return b;
    }
}
