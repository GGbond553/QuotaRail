using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace QuotaRail;

internal sealed class OverviewPage(DashboardContext context) : DashboardPageView(context)
{
    private readonly List<Action<DateTimeOffset>> _clockText = [];
    private Button? _usedButton;
    private Button? _remainingButton;

    public override DashboardPage Kind => DashboardPage.Overview;
    public override string Title => "额度概览";
    public override string Description => "所有已连接来源的额度与重置时间";

    public override string DataKey(DateTimeOffset now) => AccountKey(App, now);

    public override FrameworkElement CreateContent()
    {
        _clockText.Clear();
        var now = DateTimeOffset.UtcNow;
        var views = App.Views;
        var result = new StackPanel();
        if (App.ConfigMessage is string configMessage)
        {
            var warning = Ui.Card(Ui.Wrapped(configMessage, 12, Ui.Warm));
            warning.Margin = new Thickness(0, 0, 9, 10);
            result.Children.Add(warning);
        }
        if (views.Length == 0)
        {
            var empty = new StackPanel();
            empty.Children.Add(Ui.Label("还没有连接额度来源", 17, Ui.Text, true));
            var add = Ui.Button("添加服务", () => Context.EditSource(null), "Primary");
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 13, 0, 0);
            empty.Children.Add(add);
            result.Children.Add(Ui.Card(empty));
            return result;
        }

        foreach (var view in views.OrderByDescending(view => view.Account.Id == App.Preferences.FirstRailAccount)
            .ThenByDescending(view => view.Account.Enabled).ThenByDescending(view => view.Account.Provider == "go"))
            result.Children.Add(BuildQuotaCard(view, now));
        return result;
    }

    public override void CreateHeader(Panel actions)
    {
        var modes = new StackPanel { Orientation = Orientation.Horizontal };
        _remainingButton = ModeButton("剩余", false);
        _usedButton = ModeButton("已用", true);
        modes.Children.Add(_remainingButton);
        modes.Children.Add(_usedButton);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Border
        {
            Child = modes, CornerRadius = new CornerRadius(8), Background = Ui.Surface,
            BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(2)
        });
        if (!App.Demo)
        {
            var refresh = Ui.Button("刷新本地额度", App.Refresh);
            refresh.ToolTip = L.T("刷新本地额度 · F5");
            refresh.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(refresh);
        }
        actions.Children.Add(row);
        UpdateModeButtons();
    }

    public override void UpdateClock(DateTimeOffset now)
    {
        foreach (var update in _clockText) update(now);
    }

    private Button ModeButton(string text, bool showUsed)
    {
        var button = Ui.Button(text, () =>
        {
            if (App.Preferences.ShowUsed == showUsed) return;
            try { App.SavePreferences(App.Preferences with { ShowUsed = showUsed }); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
            {
                Context.Notice(L.T("无法保存额度显示方式。"), true);
            }
        }, "Plain");
        button.Padding = new Thickness(11, 3, 11, 3);
        button.MinHeight = 27;
        return button;
    }

    private void UpdateModeButtons()
    {
        if (_usedButton is null || _remainingButton is null) return;
        var current = App.Preferences.ShowUsed ? _usedButton : _remainingButton;
        var other = App.Preferences.ShowUsed ? _remainingButton : _usedButton;
        current.Background = Ui.Raised;
        current.Foreground = Ui.Text;
        other.Background = Brushes.Transparent;
        other.Foreground = Ui.Muted;
    }

    private Border BuildQuotaCard(AccountView view, DateTimeOffset now)
    {
        var body = new StackPanel();
        var color = Ui.Color(view.Account.Definition.Color);
        var status = view.Status(now, App.Preferences.RefreshMinutes);
        var head = Ui.Columns(GridLength.Auto, Ui.Star, GridLength.Auto);
        var logo = Ui.Mark(view.Account.Definition.Mark, color, 28);
        logo.Margin = new Thickness(0, 0, 8, 0);
        head.Children.Add(logo);
        var title = Ui.Label(view.Account.DisplayName, 15, Ui.Text, true);
        title.ToolTip = view.Account.DisplayName;
        Ui.Add(head, title, 1);
        string meta = view.Reading is not null
            ? L.T($"更新于 {view.Reading.ObservedAt.LocalDateTime:HH:mm}", $"Updated {view.Reading.ObservedAt.LocalDateTime:HH:mm}")
            : L.T(status);
        if (view.Reading is not null && status != "已连接") meta = $"{L.T(status)} · {meta}";
        var updated = Ui.Label(meta, 11, StatusColor(status));
        updated.ToolTip = L.T(string.IsNullOrEmpty(view.Message) ? view.Account.Definition.Connection : view.Message);
        Ui.Add(head, updated, 2);
        body.Children.Add(head);

        if (view.Reading?.Windows is { Length: > 0 } windows)
        {
            var quotas = new UniformGrid { Columns = Math.Min(3, windows.Length), Margin = new Thickness(0, 6, -6, 0) };
            foreach (var window in windows) quotas.Children.Add(BuildQuotaRow(window, view, now));
            body.Children.Add(quotas);
        }
        else
        {
            var message = Ui.Wrapped(view.Message.Length == 0 ? "等待首次额度读数。" : view.Message, 12);
            message.Margin = new Thickness(0, 16, 0, 10);
            body.Children.Add(message);
            if (!App.Demo)
            {
                var edit = Ui.Button("连接设置", () => Context.EditSource(view.Account));
                edit.HorizontalAlignment = HorizontalAlignment.Left;
                body.Children.Add(edit);
            }
        }
        var card = Ui.Card(body, 13);
        card.Margin = new Thickness(0, 0, 0, 9);
        return card;
    }

    private Border BuildQuotaRow(QuotaWindow window, AccountView view, DateTimeOffset now)
    {
        bool showUsed = App.Preferences.ShowUsed;
        var row = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
        var quota = Ui.Columns(Ui.Star, GridLength.Auto);
        string fullLabel = window.Label.Contains(" · ", StringComparison.Ordinal) || window.Cycle == QuotaPeriod.Other ?
            window.Label : QuotaWindow.CycleLabel(window.Cycle);
        var label = Ui.Label(L.QuotaLabel(fullLabel), 12, Ui.Muted, true);
        label.ToolTip = L.QuotaLabel(window.Label);
        quota.Children.Add(label);
        var number = Ui.Label(window.Value(showUsed), 23, Ui.QuotaColor(window, Ui.Text), true);
        number.FontFamily = Ui.Numbers;
        Ui.Add(quota, number, 1);
        row.Children.Add(quota);
        Border? meter = null;
        if (window.UsedPercent is double used)
        {
            meter = Ui.Progress(showUsed ? used : 100 - used, Ui.QuotaColor(window, Ui.Accent), 3);
            meter.Margin = new Thickness(0, 3, 0, 5);
            row.Children.Add(meter);
        }
        var times = Ui.Columns(Ui.Star, GridLength.Auto);
        var localReset = Ui.Label(window.ResetTime(now), 11, Ui.Muted);
        times.Children.Add(localReset);
        var countdown = Ui.Label(window.CompactCountdown(now), 11, Ui.Muted);
        Ui.Add(times, countdown, 1);
        row.Children.Add(times);
        UpdateTime(now);
        _clockText.Add(UpdateTime);
        return new Border
        {
            Background = Ui.Canvas, CornerRadius = new CornerRadius(8), Child = row,
            Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 3, 10, 8)
        };

        void UpdateTime(DateTimeOffset time)
        {
            bool stale = window.Expired(time) || view.IsStale(time, App.Preferences.RefreshMinutes);
            number.Foreground = stale ? Ui.Muted : Ui.QuotaColor(window, Ui.Text);
            if (meter is not null) meter.Opacity = stale ? 0.62 : 1;
            string? limit = window.LimitState(time);
            localReset.Text = window.ResetsAt.HasValue
                ? L.T($"重置 {window.ResetTime(time)}", $"Resets {window.ResetTime(time)}")
                : L.T("重置时间未提供");
            countdown.Text = limit is null ? window.CompactCountdown(time) : $"{L.T(limit)} · {window.CompactCountdown(time)}";
            countdown.Foreground = stale ? Ui.Warm : limit is null ? Ui.Muted : Ui.Danger;
        }
    }

    private static Brush StatusColor(string state) => state is "缓存" or "读取失败" ? Ui.Warm : Ui.Muted;
}
