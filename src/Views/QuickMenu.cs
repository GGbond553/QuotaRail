using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaRail;

internal sealed class QuickMenu : AnimatedPopup
{
    private const int WidthDip = 266;
    private const int HeightDip = 373;
    private readonly AppController _app;
    private readonly TextBlock _account = Ui.Label("", 14, Ui.Text, true);
    private readonly TextBlock _readings = Ui.Label("", 11, Ui.Muted);
    private readonly Button[] _presets = new Button[3];
    private readonly Button[] _styles = new Button[2];
    private readonly TextBlock _visibility;
    private readonly TextBlock _lock;

    public QuickMenu(AppController app) : this(app, new Border()) { }
    public FrameworkElement Surface => (FrameworkElement)Content;

    private QuickMenu(AppController app, Border panel)
        : base(panel, WidthDip, HeightDip, Ui.Surface, Ui.Color("#48393127"))
    {
        _app = app;
        Title = L.T("QuotaRail 快速操作");
        panel.Background = Ui.Surface;
        panel.BorderBrush = Ui.Line;
        panel.BorderThickness = new Thickness(1);
        panel.Padding = new Thickness(12, 15, 12, 10);
        var body = new StackPanel();
        panel.Child = body;

        var identity = Ui.Columns(GridLength.Auto, Ui.Star);
        var badge = Ui.Brand(30);
        badge.Margin = new Thickness(0, 0, 9, 0);
        identity.Children.Add(badge);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(_account);
        labels.Children.Add(_readings);
        Ui.Add(identity, labels, 1);
        identity.Margin = new Thickness(3, 0, 3, 10);
        body.Children.Add(identity);

        var styleRow = Ui.Columns(Ui.Star, Ui.Star);
        for (int i = 0; i < _styles.Length; i++)
        {
            var style = (WidgetStyle)i;
            var button = Ui.Button(i == 0 ? "圆环" : "进度条", () =>
                _app.ChangeDisplay(preferences => preferences with { WidgetStyle = style }), "Plain");
            button.Padding = new Thickness(4, 3, 4, 3);
            button.MinHeight = 27;
            _styles[i] = button;
            Ui.Add(styleRow, button, i);
        }
        body.Children.Add(styleRow);
        var presets = Ui.Columns(Ui.Star, Ui.Star, Ui.Star);
        for (int i = 0; i < _presets.Length; i++)
        {
            int count = i + 1;
            var button = Ui.Button(RingLayout.Name(count), () =>
            {
                _app.ChangeDisplay(preferences => preferences.WidgetStyle == WidgetStyle.Bars
                    ? preferences with { Bars = preferences.Bars.SwitchCount(count) }
                    : preferences with { Rings = preferences.Rings.SwitchCount(count) });
                Update();
            }, "Plain");
            button.Padding = new Thickness(4, 3, 4, 3);
            button.MinHeight = 31;
            _presets[i] = button;
            Ui.Add(presets, button, i);
        }
        body.Children.Add(new Border { Child = presets, CornerRadius = new CornerRadius(7), Background = Ui.Raised });
        body.Children.Add(Divider());
        body.Children.Add(Row("\uE80F", "打开额度概览", () => Open(DashboardPage.Overview), out _));
        body.Children.Add(Row("\uE713", "显示设置", () => Open(DashboardPage.Display), out _));
        body.Children.Add(Row("\uE896", "软件更新", () => Open(DashboardPage.Updates), out _));
        var refresh = Row("\uE72C", "刷新本地额度", () => { _app.Refresh(); Dismiss(); }, out _, "F5");
        refresh.IsEnabled = !app.Demo;
        body.Children.Add(refresh);
        body.Children.Add(Row("\uE890", "", () => { _app.ToggleRail(); Update(); }, out _visibility));
        body.Children.Add(Row("\uE72E", "", () =>
        {
            _app.ChangeDisplay(preferences => preferences with { LockPosition = !preferences.LockPosition });
            Update();
        }, out _lock));
        body.Children.Add(Divider());
        var exit = Row("\uE8BB", _app.Demo ? "退出示例" : "退出 QuotaRail", _app.Exit, out var exitLabel);
        exitLabel.Foreground = Ui.Danger;
        body.Children.Add(exit);
    }

    public void OpenAtPointer(Native.Point point)
    {
        var displays = Taskbar.ReadDisplays();
        var display = displays.FirstOrDefault(screen => screen.Bounds.Contains(point)) ?? displays.FirstOrDefault(screen => screen.Primary);
        if (display is null) return;
        int width = (int)Math.Round(WidthDip * display.Scale);
        int height = (int)Math.Round(HeightDip * display.Scale);
        int gap = (int)Math.Round(display.Scale * 8);
        var screen = display.Work;
        int x = Math.Clamp(point.X - width / 3, screen.Left + gap, Math.Max(screen.Left + gap, screen.Right - width - gap));
        bool below = point.Y - height - gap < screen.Top && point.Y + height + gap <= screen.Bottom;
        int y = Math.Clamp(below ? point.Y + gap : point.Y - height - gap, screen.Top, Math.Max(screen.Top, screen.Bottom - height));
        Update();
        OpenAt(new Pixels(x, y, x + width, y + height), display, below);
    }

    public void Update()
    {
        var preferences = _app.Preferences;
        var group = RailGroup.Current(_app.Views, preferences);
        _account.Text = group?.View.Account.DisplayName ?? "QuotaRail";
        _readings.Text = group?.View.Reading is null ? L.T(group?.View.Status(DateTimeOffset.UtcNow, preferences.RefreshMinutes) ?? "未选择服务") :
            string.Join("  ·  ", group!.Metrics.Select(metric => $"{metric.ShortLabel} {metric.Window?.Value(preferences.ShowUsed) ?? "—"}"));
        _visibility.Text = L.T(preferences.ShowRail ? "隐藏挂件" : "显示挂件");
        _lock.Text = L.T(preferences.LockPosition ? "解锁拖动" : "锁定位置");
        bool bars = preferences.WidgetStyle == WidgetStyle.Bars;
        for (int i = 0; i < _presets.Length; i++)
        {
            bool selected = i + 1 == (bars ? preferences.Bars.Count : preferences.Rings.Count);
            _presets[i].Content = L.T(bars ? (i switch { 0 => "一条", 1 => "两条", _ => "三条" }) : RingLayout.Name(i + 1));
            _presets[i].Foreground = selected ? Ui.Accent : Ui.Muted;
            _presets[i].Background = selected ? Ui.Canvas : Brushes.Transparent;
        }
        for (int i = 0; i < _styles.Length; i++) _styles[i].Foreground = i == (int)preferences.WidgetStyle ? Ui.Accent : Ui.Muted;
    }

    private void Open(DashboardPage page)
    {
        Dismiss();
        _app.OpenDashboard(page);
    }

    private static Border Divider() => new() { Height = 1, Background = Ui.Line, Margin = new Thickness(3, 6, 3, 5) };

    private static Button Row(string glyph, string title, Action action, out TextBlock label, string? shortcut = null)
    {
        var row = Ui.Columns(new GridLength(24), Ui.Star, GridLength.Auto);
        var icon = Ui.Label(glyph, 12, Ui.Muted);
        icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
        row.Children.Add(icon);
        label = Ui.Label(title, 12, Ui.Text);
        Ui.Add(row, label, 1);
        if (shortcut is not null) Ui.Add(row, Ui.Label(shortcut, 10, Ui.Muted), 2);
        var button = Ui.Button(title, action, "Plain");
        button.Content = row;
        button.Padding = new Thickness(6, 2, 6, 2);
        button.MinHeight = 31;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        if (title.Length > 0) Ui.Name(button, title);
        else button.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,
            new System.Windows.Data.Binding(nameof(TextBlock.Text)) { Source = label });
        return button;
    }
}
