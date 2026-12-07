using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace QuotaRail;

internal sealed class Tray : IDisposable
{
    private readonly NotifyIcon _icon;
    private Icon? _bitmap;
    private string _last = "";

    public Tray(AppController app)
    {
        _icon = new NotifyIcon { Text = L.T(app.Demo ? "QuotaRail 示例" : "QuotaRail") };
        _icon.MouseUp += (_, args) =>
        {
            if (args.Button == MouseButtons.Left) app.OpenDashboard();
            else if (args.Button == MouseButtons.Right) app.OpenQuickMenu();
        };
        _bitmap = Draw("Q", Color.FromArgb(169, 223, 193));
        _icon.Icon = _bitmap;
        _icon.Visible = true;
    }

    public void Update(AccountView[] views, Preferences preferences, DateTimeOffset now)
    {
        var tight = views.Where(view => view.Account.Enabled && view.Account.Pinned && !view.IsStale(now, preferences.RefreshMinutes))
            .SelectMany(view => (view.Reading?.Windows ?? []).Where(window => window.UsedPercent is not null && !window.Expired(now))
                .Select(window => (view, window))).OrderBy(item => item.window.Remaining).FirstOrDefault();
        var value = tight.window is null ? "Q" : Math.Round(preferences.ShowUsed ? tight.window.UsedPercent!.Value : tight.window.Remaining!.Value).ToString("0");
        var threshold = tight.window?.Remaining;
        var text = tight.window is null ? $"QuotaRail · {L.T("打开额度概览")}" :
            $"{tight.view.Account.RailName} · {tight.window.Value(preferences.ShowUsed)} {L.T(preferences.ShowUsed ? "已用" : "剩余")}";
        if (text.Length > 63) text = text[..63];
        var tone = tight.window?.Limited == true || threshold <= 0 ? Color.LightSalmon :
            threshold <= 20 ? Color.Khaki : Color.FromArgb(169, 223, 193);
        string key = value + "|" + tone.ToArgb() + "|" + text;
        if (key == _last) return;
        _last = key;
        var next = Draw(value, tone);
        _icon.Icon = next;
        _icon.Text = text;
        _bitmap?.Dispose();
        _bitmap = next;
    }

    private static Icon Draw(string value, Color accent)
    {
        using var bitmap = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var bg = new SolidBrush(Color.FromArgb(33, 36, 35));
        using var ink = new SolidBrush(accent);
        using var font = new Font("Segoe UI", value.Length > 2 ? 12 : 16, FontStyle.Bold, GraphicsUnit.Pixel);
        using var align = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.FillRoundedRectangle(bg, new RectangleF(0.5f, 0.5f, 31, 31), new SizeF(6, 6));
        graphics.DrawString(value, font, ink, new RectangleF(0, 1, 32, 27), align);
        graphics.FillRectangle(ink, 6, 27, 20, 2);
        var handle = bitmap.GetHicon();
        try { using var icon = Icon.FromHandle(handle); return (Icon)icon.Clone(); }
        finally { Native.DestroyIcon(handle); }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _bitmap?.Dispose();
    }
}
