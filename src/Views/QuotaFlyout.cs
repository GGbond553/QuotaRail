using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaRail;

internal sealed class QuotaFlyout : AnimatedPopup
{
    public const int WidthDip = 330;
    public const int HeightDip = 208;
    private static readonly FontFamily Serif = new("Georgia, SimSun, Microsoft YaHei UI");
    private static readonly Brush Body = Ui.Color("#242320");
    private static readonly Brush MicaTint = Ui.Color("#423C3027");
    private static readonly Brush SurfaceLine = Ui.Color("#4B453B");
    private static readonly Brush Track = Ui.Color("#514C44");
    private static readonly Brush Text = Ui.Color("#F1EADF");
    private static readonly Brush Muted = Ui.Color("#C0B6A5");
    private static readonly Brush Peach = Ui.Color("#EBA38D");
    private static readonly Brush Sage = Ui.Color("#9CC3AA");
    private static readonly Brush Gold = Ui.Color("#DCBA79");
    private static readonly Brush Danger = Ui.Color("#FFA99C");
    private readonly Action _openOverview;
    private readonly Border _panel;
    private readonly TextBlock _name = Ui.Label("", 23, Text);
    private readonly TextBlock _mode = Ui.Label("", 12, Muted, true);
    private readonly StackPanel _swatches = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _detail;
    private readonly Border _summary;
    private TextBlock? _reset;
    private TextBlock? _countdown;
    private RailGroup? _group;
    private bool _showUsed;
    private string? _rendered;
    private int _selected;

    public QuotaFlyout(Action openOverview) : this(openOverview, new Border()) { }

    private QuotaFlyout(Action openOverview, Border panel) : base(panel, WidthDip, HeightDip, Body, MicaTint)
    {
        _openOverview = openOverview;
        Title = L.T("QuotaRail 额度详情");

        var header = Ui.Columns(Ui.Star, GridLength.Auto);
        _name.FontFamily = Serif;
        header.Children.Add(_name);
        Ui.Add(header, _swatches, 1);
        _mode.Margin = new Thickness(0, 2, 0, 9);

        _detail = new Border { Background = Ui.Color("#D12D2B27"), BorderBrush = SurfaceLine, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(11, 7, 11, 7), Height = 66 };
        _summary = new Border { Background = Ui.Color("#D12D2B27"), BorderBrush = SurfaceLine, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(17), Padding = new Thickness(4, 2, 4, 2), Height = 40, Margin = new Thickness(0, 9, 0, 0) };
        var content = new StackPanel();
        content.Children.Add(header);
        content.Children.Add(_mode);
        content.Children.Add(_detail);
        content.Children.Add(_summary);
        _panel = panel;
        _panel.Padding = new Thickness(16, 13, 16, 13);
        _panel.Background = Body;
        _panel.BorderBrush = SurfaceLine;
        _panel.BorderThickness = new Thickness(1);
        _panel.Child = content;
    }

    public FrameworkElement Surface => _panel;

    public void Open(Display display, Pixels anchor, RailGroup? group, Preferences preferences, DateTimeOffset now, bool floating = false)
    {
        if (!Expanded) _selected = 0;
        _rendered = null;
        Present(group, preferences, now);
        var bounds = Taskbar.FlyoutBounds(display, anchor, WidthDip, HeightDip, floating);
        OpenAt(bounds, display, bounds.Top >= anchor.Bottom);
    }

    public void Follow(Display display, Pixels anchor, bool floating = false)
    {
        if (!IsVisible) return;
        var bounds = Taskbar.FlyoutBounds(display, anchor, WidthDip, HeightDip, floating);
        FollowAt(bounds, display, bounds.Top >= anchor.Bottom);
    }

    public void Present(RailGroup? group, Preferences preferences, DateTimeOffset now)
    {
        if (group?.View.Account.Id != _group?.View.Account.Id) _selected = 0;
        _group = group;
        _showUsed = preferences.ShowUsed;
        string? status = group?.View.Status(now, preferences.RefreshMinutes);
        string key = $"{group?.View.Account.DisplayName}|{_showUsed}|{status}|" +
            string.Join("|", group?.Metrics.Select(metric =>
                $"{metric.Label}|{metric.Window?.Value(_showUsed)}|{metric.Window?.ResetsAt:O}|{metric.Window?.LimitState(now)}") ?? []);
        if (key != _rendered)
        {
            _rendered = key;
            _name.Text = group?.View.Account.DisplayName ?? "QuotaRail";
            _mode.Text = L.T(_showUsed ? "已用额度" : "剩余额度");
            if (status is not null and not "已连接") _mode.Text += $" · {L.T(status)}";
            _mode.ToolTip = L.T(group?.View.Message ?? "");
            RenderMetrics(now);
        }
        UpdateClock(now);
    }

    private void RenderMetrics(DateTimeOffset now)
    {
        var metrics = _group?.Metrics ?? [];
        _selected = Math.Clamp(_selected, 0, Math.Max(0, metrics.Length - 1));
        _swatches.Children.Clear();
        _reset = _countdown = null;
        var selected = metrics.ElementAtOrDefault(_selected);
        if (selected is null)
        {
            _detail.Child = Ui.Wrapped(_group?.View.Message is { Length: > 0 } message ? message : "暂无额度读数。", 12, Muted);
            _summary.Child = QuietButton("打开额度概览", _openOverview);
            return;
        }

        for (int i = 0; i < metrics.Length; i++)
        {
            var metric = metrics[i];
            var swatch = new Border
            {
                Width = 10, Height = 10, CornerRadius = new CornerRadius(4), Margin = new Thickness(6, 0, 0, 0),
                Background = metric.Window is null ? Track : Tone(metric, now), ToolTip = metric.Label
            };
            _swatches.Children.Add(swatch);
        }

        var window = selected.Window;
        var detail = new StackPanel();
        var reading = Ui.Columns(Ui.Star, GridLength.Auto);
        reading.Children.Add(Ui.Label(L.QuotaLabel(selected.Label), 13, Muted, true));
        var number = Ui.Label(window?.Value(_showUsed) ?? "—", 15, Text, true);
        Ui.Add(reading, number, 1);
        detail.Children.Add(reading);
        double percent = window?.UsedPercent is double used ? Math.Clamp(_showUsed ? used : 100 - used, 0, 100) : 0;
        var meter = Ui.Progress(percent, Tone(selected, now), 5);
        meter.Background = Track;
        meter.Margin = new Thickness(0, 4, 0, 3);
        detail.Children.Add(meter);

        var timing = Ui.Columns(Ui.Star, GridLength.Auto);
        _reset = Ui.Label("", 10.5, Muted);
        _countdown = Ui.Label("", 10.5, Muted);
        timing.Children.Add(_reset);
        Ui.Add(timing, _countdown, 1);
        detail.Children.Add(timing);
        _detail.Child = detail;

        var summary = Ui.Columns();
        for (int i = 0; i < metrics.Length; i++)
        {
            int index = i;
            var metric = metrics[i];
            string label = metric.Period == QuotaPeriod.FiveHours ? L.T("5 小时", "5h") : metric.ShortLabel;
            string value = metric.Window?.Value(_showUsed) ?? "—";
            var button = QuietButton($"{label} {value}", () =>
            {
                if (_selected == index) return;
                _selected = index;
                RenderMetrics(DateTimeOffset.UtcNow);
                UpdateClock(DateTimeOffset.UtcNow);
                if (_summary.Child is Grid current && current.Children[index] is Button selectedButton) selectedButton.Focus();
            });
            button.Foreground = i == _selected ? Text : Muted;
            button.ToolTip = metric.Window?.ResetTime(now);
            Ui.Name(button, L.T($"{metric.Label} {value}，查看重置时间", $"{L.QuotaLabel(metric.Label)} {value}, show reset time"));
            summary.ColumnDefinitions.Add(new() { Width = new GridLength(i == 0 ? 1.25 : 1, GridUnitType.Star) });
            Ui.Add(summary, button, i);
        }
        _summary.Child = summary;
    }

    private void UpdateClock(DateTimeOffset now)
    {
        if (_reset is null || _countdown is null) return;
        var window = _group?.Metrics.ElementAtOrDefault(_selected)?.Window;
        _reset.Text = window switch
        {
            null => L.T("等待读数"),
            { ResetsAt: null } => L.T("重置时间未提供"),
            _ => L.T($"重置 {window.ResetTime(now)}", $"Resets {window.ResetTime(now)}")
        };
        _countdown.Text = window?.LimitState(now) is string limit ? $"{L.T(limit)} · {window.CompactCountdown(now)}" :
            window?.CompactCountdown(now) ?? "";
    }

    private static Brush Tone(RailMetric metric, DateTimeOffset now)
    {
        if (metric.Window?.LimitState(now) is not null) return Danger;
        if (metric.Window?.Remaining <= 20) return Gold;
        return metric.Period switch { QuotaPeriod.Weekly => Sage, QuotaPeriod.Monthly => Gold, _ => Peach };
    }

    private static Button QuietButton(string title, Action activate)
    {
        var button = Ui.Button(title, activate, "Plain");
        var label = new TextBlock { Text = L.T(title), FontFamily = Serif, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis };
        button.Content = label;
        button.Padding = new Thickness(5, 1, 5, 1);
        button.MinWidth = 0;
        button.MinHeight = 30;
        button.Foreground = Text;
        return button;
    }
}
