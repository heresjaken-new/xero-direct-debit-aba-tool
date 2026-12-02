using DirectDebitTool.Core;

namespace DirectDebitTool.App;

/// <summary>Thin bar under the header announcing a newer version. Notify only — it just links to the download page.</summary>
internal sealed class UpdateBanner : Panel
{
    private readonly Label _message = new() { AutoSize = true, Font = Ui.SemiboldFont, ForeColor = Ui.TextColor, Margin = new Padding(3, 3, 12, 0) };
    private UpdateInfo? _info;

    public event Action<UpdateInfo>? SkipRequested;

    public UpdateBanner()
    {
        Dock = DockStyle.Top;
        Height = 40;
        BackColor = Color.FromArgb(229, 242, 233);
        Visible = false;
        Paint += (_, e) => { using var p = new Pen(Color.FromArgb(190, 222, 200)); e.Graphics.DrawLine(p, 0, Height - 1, Width, Height - 1); };

        var download = Link("See what's new and download");
        download.LinkClicked += (_, _) => { if (_info != null) Ui.OpenUrl(_info.PageUrl); };
        var skip = Link("Skip this version");
        skip.LinkClicked += (_, _) => { if (_info != null) { Hide(); SkipRequested?.Invoke(_info); } };
        var close = Link("Remind me later");
        close.LinkClicked += (_, _) => Hide();

        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(16, 10, 8, 0), BackColor = Color.Transparent };
        row.Controls.Add(_message);
        row.Controls.Add(download);
        row.Controls.Add(skip);
        row.Controls.Add(close);
        Controls.Add(row);
    }

    public void Show(UpdateInfo info)
    {
        _info = info;
        _message.Text = $"Version {info.Version.ToString(3)} is available (you have {AppInfo.Version}).";
        Visible = true;
    }

    private static LinkLabel Link(string text) => new()
    {
        Text = text,
        AutoSize = true,
        LinkColor = Ui.Accent,
        ActiveLinkColor = Ui.AccentHover,
        Margin = new Padding(3, 3, 14, 0),
        BackColor = Color.Transparent,
    };
}
