using System.ComponentModel;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace QuotaRail;

internal enum DashboardPage { Overview, Connections, Display, Updates }

internal sealed class DashboardWindow : Window
{
    private readonly AppController _app;
    private readonly Grid _root;
    private readonly StackPanel _navigation = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly ScrollViewer _scroll;
    private readonly Grid _header = Ui.Columns(Ui.Star, GridLength.Auto);
    private readonly TextBlock _dockStatus = Ui.Label("", 11, Ui.Muted);
    private readonly TextBlock _notice = Ui.Wrapped("", 11, Ui.Warm);
    private readonly TextBlock _demoStatus = Ui.Label("模拟数据", 11, Ui.Muted);
    private readonly List<(Button Button, string Label)> _chrome = [];
    private readonly List<Action<DateTimeOffset>> _clockText = [];
    private readonly List<(Button Button, DateTimeOffset At)> _queryCooldowns = [];
    private DashboardPage _page;
    private string _viewKey = "";
    private Button? _usedButton;
    private Button? _remainingButton;
    private bool _canClose;

    public DashboardWindow(AppController app)
    {
        _app = app;
        Title = L.T("QuotaRail · AI 编码额度");
        Width = Math.Min(940, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(752, SystemParameters.WorkArea.Height - 24);
        MinWidth = 614;
        MinHeight = 470;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.Canvas;
        FontFamily = Ui.Family;
        WindowStyle = WindowStyle.None;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/QuotaRail.ico"));
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0) });
        PreviewKeyDown += (_, eventArgs) =>
        {
            if (eventArgs.Key == Key.Escape) Hide();
            else if (eventArgs.Key == Key.F5 && !_app.Demo) _app.Refresh();
        };
        _root = new Grid();
        _root.Background = Ui.Canvas;
        SourceInitialized += (_, _) =>
        {
            if (MicaBackdrop.Apply(this, smallCorners: false)) _root.Background = Ui.Color("#45322921");
        };
        Content = _root;

        var main = new DockPanel { LastChildFill = true };
        AddDock(main, BuildTopBar(), Dock.Top);
        _header.Margin = new Thickness(27, 16, 27, 14);
        AddDock(main, _header, Dock.Top);
        _notice.Margin = new Thickness(27, 0, 27, 8);
        _notice.Visibility = Visibility.Collapsed;
        AddDock(main, _notice, Dock.Top);
        AddDock(main, BuildFooter(), Dock.Bottom);
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        main.Children.Add(_scroll);
        _root.Children.Add(main);
        Navigate(DashboardPage.Overview);
    }

    public FrameworkElement Surface => _root;

    public void Navigate(DashboardPage page)
    {
        _page = page;
        _navigation.Children.Clear();
        AddNav(DashboardPage.Overview, "概览");
        AddNav(DashboardPage.Connections, "服务连接");
        AddNav(DashboardPage.Display, "显示设置");
        AddNav(DashboardPage.Updates, "更新");
        _notice.Visibility = Visibility.Collapsed;
        RenderHeader();
        RenderPage();
        _scroll.ScrollToTop();
    }

    public void ApplyLanguage()
    {
        Title = L.T("QuotaRail · AI 编码额度");
        _demoStatus.Text = L.T("模拟数据");
        foreach (var (button, label) in _chrome)
        {
            button.ToolTip = L.T(label);
            Ui.Name(button, label);
        }
        Navigate(_page);
    }

    public void UpdateData()
    {
        if (_page is DashboardPage.Display or DashboardPage.Updates || !IsVisible) return;
        string contentKey = GetViewKey();
        if (contentKey == _viewKey) return;
        UpdateModeButtons();
        double offset = _scroll.VerticalOffset;
        RenderPage();
        Dispatcher.InvokeAsync(() => _scroll.ScrollToVerticalOffset(offset), DispatcherPriority.Loaded);
    }

    public void UpdateClock(DateTimeOffset now)
    {
        _dockStatus.Text = _app.Placement;
        if (!IsVisible) return;
        foreach (var update in _clockText) update(now);
        _queryCooldowns.RemoveAll(cooldown =>
        {
            if (cooldown.At > now) return false;
            cooldown.Button.IsEnabled = true;
            return true;
        });
    }

    public void CloseForExit()
    {
        _canClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_canClose)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    private UIElement BuildTopBar()
    {
        var bar = Ui.Columns(GridLength.Auto, GridLength.Auto, Ui.Star, GridLength.Auto);
        bar.Height = 58;
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 0, 28, 0),
            VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(Ui.Brand(26));
        var word = Ui.Label("QuotaRail", 15, Ui.Text, true);
        word.Margin = new Thickness(8, 0, 0, 0);
        brand.Children.Add(word);
        MouseDrag(brand);
        bar.Children.Add(brand);
        Ui.Add(bar, _navigation, 1);
        var dragArea = new Border { Background = Brushes.Transparent };
        MouseDrag(dragArea);
        Ui.Add(bar, dragArea, 2);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(ChromeButton("\uE712", "快速操作", _app.OpenQuickMenu));
        actions.Children.Add(ChromeButton("\uE921", "最小化", () => WindowState = WindowState.Minimized));
        actions.Children.Add(ChromeButton("\uE922", "最大化或还原", ToggleMaximize));
        actions.Children.Add(ChromeButton("\uE8BB", "关闭面板", Hide));
        Ui.Add(bar, actions, 3);
        return new Border { Child = bar, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    private UIElement BuildFooter()
    {
        var footer = Ui.Columns(Ui.Star, GridLength.Auto);
        footer.Margin = new Thickness(27, 0, 27, 0);
        footer.Height = 33;
        footer.Children.Add(_dockStatus);
        if (_app.Demo) Ui.Add(footer, _demoStatus, 1);
        return new Border { Child = footer, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0) };
    }

    private void AddNav(DashboardPage page, string title)
    {
        bool selected = _page == page;
        var button = Ui.Button(title, () => Navigate(page), "Plain");
        button.Margin = new Thickness(0, 0, 4, 0);
        button.Padding = new Thickness(11, 5, 11, 5);
        button.Foreground = selected ? Ui.Accent : Ui.Muted;
        if (selected)
        {
            button.Background = Ui.Raised;
            button.BorderBrush = Ui.Line;
        }
        Ui.Name(button, title);
        _navigation.Children.Add(button);
    }

    private Button ChromeButton(string glyph, string label, Action action)
    {
        var button = Ui.Button(glyph, action, "Plain");
        button.FontFamily = new FontFamily("Segoe MDL2 Assets");
        button.FontSize = 11;
        button.Width = 37;
        button.Padding = new Thickness(0);
        button.ToolTip = L.T(label);
        Ui.Name(button, label);
        _chrome.Add((button, label));
        return button;
    }

    private void MouseDrag(UIElement area) => area.MouseLeftButtonDown += (_, args) =>
    {
        if (args.ClickCount == 2) ToggleMaximize();
        else if (args.ButtonState == MouseButtonState.Pressed && IsVisible) DragMove();
    };

    private void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void RenderHeader()
    {
        _header.Children.Clear();
        _header.RowDefinitions.Clear();
        _remainingButton = _usedButton = null;
        var title = _page switch
        {
            DashboardPage.Connections => "服务连接",
            DashboardPage.Display => "显示设置",
            DashboardPage.Updates => "软件更新",
            _ => "额度概览"
        };
        _header.Children.Add(Ui.Label(title, 28, Ui.Text, true));
        if (_page == DashboardPage.Overview)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var modes = new StackPanel { Orientation = Orientation.Horizontal };
            _remainingButton = ModeButton("剩余", false);
            _usedButton = ModeButton("已用", true);
            modes.Children.Add(_remainingButton);
            modes.Children.Add(_usedButton);
            actions.Children.Add(new Border { Child = modes, CornerRadius = new CornerRadius(8), Background = Ui.Surface,
                BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(2) });
            if (!_app.Demo)
            {
                var refresh = Ui.Button("刷新本地额度", _app.Refresh);
                refresh.ToolTip = L.T("刷新本地额度 · F5");
                refresh.Margin = new Thickness(8, 0, 0, 0);
                actions.Children.Add(refresh);
            }
            Ui.Add(_header, actions, 1);
            UpdateModeButtons();
        }
        if (_page == DashboardPage.Connections && !_app.Demo)
            Ui.Add(_header, Ui.Button("添加服务", () => Edit(null), "Primary"), 1);
    }

    private Button ModeButton(string text, bool showUsed)
    {
        var button = Ui.Button(text, () =>
        {
            if (_app.Preferences.ShowUsed == showUsed) return;
            try { _app.SavePreferences(_app.Preferences with { ShowUsed = showUsed }); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
            {
                _notice.Text = L.T("无法保存额度显示方式。");
                _notice.Visibility = Visibility.Visible;
            }
        }, "Plain");
        button.Padding = new Thickness(11, 3, 11, 3);
        button.MinHeight = 27;
        return button;
    }

    private void UpdateModeButtons()
    {
        if (_usedButton is null || _remainingButton is null) return;
        var current = _app.Preferences.ShowUsed ? _usedButton : _remainingButton;
        var other = _app.Preferences.ShowUsed ? _remainingButton : _usedButton;
        current.Background = Ui.Raised;
        current.Foreground = Ui.Text;
        other.Background = Brushes.Transparent;
        other.Foreground = Ui.Muted;
    }

    private void RenderPage()
    {
        _clockText.Clear();
        _queryCooldowns.Clear();
        var body = _page switch
        {
            DashboardPage.Connections => BuildConnections(),
            DashboardPage.Display => BuildDisplay(),
            DashboardPage.Updates => new UpdateView(_app.Demo),
            _ => BuildOverview()
        };
        body.Margin = new Thickness(27, 0, 27, 8);
        _scroll.Content = body;
        _viewKey = GetViewKey();
        UpdateClock(DateTimeOffset.UtcNow);
    }

    private string GetViewKey()
    {
        var now = DateTimeOffset.UtcNow;
        return $"{_app.Preferences.ShowUsed}|{_app.Preferences.FirstRailAccount}|" + string.Join('|', _app.Views.Select(view =>
            $"{view.Account.Id}|{view.Account.DisplayName}|{view.Account.Pinned}|{view.Status(now, _app.Preferences.RefreshMinutes)}|{view.Message}|{view.Reading?.ObservedAt:O}|" +
            $"{view.Refreshing}|{view.LastRequestAt:O}|{(view.Account.Upstream is null ? null : (DateTimeOffset?)view.Due):O}|" +
            $"{view.Account.Upstream?.Scheduled}|{view.Account.Upstream?.IntervalMinutes}"));
    }

    private StackPanel BuildOverview()
    {
        var now = DateTimeOffset.UtcNow;
        var views = _app.Views;
        var result = new StackPanel();
        if (_app.ConfigMessage is string configMessage)
        {
            var warning = Ui.Card(Ui.Wrapped(configMessage, 12, Ui.Warm));
            warning.Margin = new Thickness(0, 0, 9, 10);
            result.Children.Add(warning);
        }
        if (views.Length == 0)
        {
            var empty = new StackPanel();
            empty.Children.Add(Ui.Label("还没有连接额度来源", 17, Ui.Text, true));
            var add = Ui.Button("添加服务", () => Edit(null), "Primary");
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 13, 0, 0);
            empty.Children.Add(add);
            result.Children.Add(Ui.Card(empty));
            return result;
        }

        foreach (var view in views.OrderByDescending(view => view.Account.Id == _app.Preferences.FirstRailAccount)
            .ThenByDescending(view => view.Account.Enabled).ThenByDescending(view => view.Account.Provider == "go"))
            result.Children.Add(BuildQuotaCard(view, now));
        return result;
    }

    private Border BuildQuotaCard(AccountView view, DateTimeOffset now)
    {
        var body = new StackPanel();
        var color = Ui.Color(view.Account.Definition.Color);
        var status = view.Status(now, _app.Preferences.RefreshMinutes);
        var head = Ui.Columns(GridLength.Auto, Ui.Star, GridLength.Auto);
        var logo = Ui.Mark(view.Account.Definition.Mark, color, 28);
        logo.Margin = new Thickness(0, 0, 8, 0);
        head.Children.Add(logo);
        var title = Ui.Label(view.Account.DisplayName, 15, Ui.Text, true);
        title.ToolTip = view.Account.DisplayName;
        Ui.Add(head, title, 1);
        string meta = view.Reading is not null ? L.T($"更新于 {view.Reading.ObservedAt.LocalDateTime:HH:mm}",
            $"Updated {view.Reading.ObservedAt.LocalDateTime:HH:mm}") : L.T(status);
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
            if (!_app.Demo)
            {
                var edit = Ui.Button("连接设置", () => Edit(view.Account));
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
        bool showUsed = _app.Preferences.ShowUsed;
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
        return new Border { Background = Ui.Canvas, CornerRadius = new CornerRadius(8), Child = row,
            Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 3, 10, 8) };

        void UpdateTime(DateTimeOffset time)
        {
            bool stale = window.Expired(time) || view.IsStale(time, _app.Preferences.RefreshMinutes);
            number.Foreground = stale ? Ui.Muted : Ui.QuotaColor(window, Ui.Text);
            if (meter is not null) meter.Opacity = stale ? 0.62 : 1;
            string? limit = window.LimitState(time);
            localReset.Text = window.ResetsAt.HasValue ? L.T($"重置 {window.ResetTime(time)}", $"Resets {window.ResetTime(time)}") : L.T("重置时间未提供");
            countdown.Text = limit is null ? window.CompactCountdown(time) : $"{L.T(limit)} · {window.CompactCountdown(time)}";
            countdown.Foreground = stale ? Ui.Warm : limit is null ? Ui.Muted : Ui.Danger;
        }
    }

    private StackPanel BuildConnections()
    {
        var list = new StackPanel();
        var now = DateTimeOffset.UtcNow;
        foreach (var view in _app.Views)
        {
            var account = view.Account;
            var line = Ui.Columns(GridLength.Auto, Ui.Star, GridLength.Auto);
            var mark = Ui.Mark(account.Definition.Mark, Ui.Color(account.Definition.Color), 38);
            mark.Margin = new Thickness(0, 0, 10, 0);
            line.Children.Add(mark);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(Ui.Label(account.DisplayName, 14, Ui.Text, true));
            var online = account.Upstream;
            string source = online is not null
                ? L.T("上游接口") + " · " + UpstreamQuotaSource.Destination(account.Provider, online) : L.T(account.Definition.Connection);
            labels.Children.Add(Ui.Wrapped($"{source}  ·  {L.T(view.Status(now, _app.Preferences.RefreshMinutes))}" +
                (account.Pinned && account.Enabled ? $"  ·  {L.T("常驻")}" : ""), 11, Ui.Muted));
            if (online is not null)
            {
                string schedule = online.Scheduled
                    ? L.T($"每 {online.IntervalMinutes} 分钟", $"Every {online.IntervalMinutes} min") : L.T("仅手动查询");
                var last = view.LastRequestAt ?? view.Reading?.ObservedAt;
                if (last is DateTimeOffset previous)
                    schedule += L.T($" · 上次 {previous.ToLocalTime():M/d HH:mm}", $" · Last {previous.ToLocalTime():M/d HH:mm}");
                if (account.Enabled && online.Scheduled && !view.Refreshing && view.Due < DateTimeOffset.MaxValue)
                    schedule += L.T($" · 下次 {view.Due.ToLocalTime():M/d HH:mm}", $" · Next {view.Due.ToLocalTime():M/d HH:mm}");
                labels.Children.Add(Ui.Wrapped(schedule, 11));
                if (view.Message.Length > 0) labels.Children.Add(Ui.Wrapped(L.T(view.Message), 11, Ui.Warm));
            }
            Ui.Add(line, labels, 1);
            if (!_app.Demo)
            {
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
                if (account.Upstream is not null)
                {
                    var query = Ui.Button(view.Refreshing ? "正在查询…" : "查询上游", () => _app.QueryUpstream(account.Id));
                    query.IsEnabled = account.Enabled && !view.Refreshing;
                    if (query.IsEnabled && view.RetryNotBefore is DateTimeOffset retry && retry > now)
                    {
                        query.IsEnabled = false;
                        _queryCooldowns.Add((query, retry));
                    }
                    query.Margin = new Thickness(0, 0, 7, 0);
                    actions.Children.Add(query);
                }
                actions.Children.Add(Ui.Button("编辑", () => Edit(account)));
                Ui.Add(line, actions, 2);
            }
            var card = Ui.Card(line, 13);
            card.Margin = new Thickness(0, 0, 7, 9);
            list.Children.Add(card);
        }
        if (list.Children.Count == 0) list.Children.Add(Ui.Card(Ui.Wrapped("添加服务后，即可读取用量与重置时间。")));
        return list;
    }

    private StackPanel BuildDisplay()
    {
        var preferences = _app.Preferences;
        var layout = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var show = Check("显示常驻条", preferences.ShowRail);
        var displays = Taskbar.ReadDisplays().OrderByDescending(display => display.Primary).ThenBy(display => display.Device).ToArray();
        var screens = displays.Select(display => (Display: display, Check: Check(display.Label, preferences.ShowsOn(display)))).ToArray();
        var placements = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);
        var lockPosition = Check("锁定挂件位置", preferences.LockPosition);
        var startup = Check("登录 Windows 时自动启动", !_app.Demo && StartupRegistration.IsEnabled());
        startup.IsEnabled = !_app.Demo;
        int[] intervals = new[] { 1, 2, 3, 5, 10, 15, 30, preferences.RefreshMinutes }.Distinct().Order().ToArray();
        var interval = Combo(intervals.Select(minutes => L.T($"{minutes} 分钟", $"{minutes} min")), Array.IndexOf(intervals, preferences.RefreshMinutes));
        var pinned = preferences.Accounts.Where(account => account.Enabled && account.Pinned).ToArray();
        var first = Combo(new[] { "自动 · 优先 OpenCode Go" }.Concat(pinned.Select(account => account.DisplayName)),
            Array.FindIndex(pinned, account => account.Id == preferences.FirstRailAccount) + 1);

        var railSettings = new StackPanel();
        railSettings.Children.Add(show);
        railSettings.Children.Add(lockPosition);
        railSettings.Children.Add(Setting("优先显示", first));
        var guidance = Ui.Wrapped("按住挂件拖动，可在任务栏空位和桌面之间摆放。松手后会保存该屏的位置。", 11);
        guidance.Margin = new Thickness(0, 5, 0, 0);
        railSettings.Children.Add(guidance);
        var editor = new RingEditor(preferences.Rings, preferences.ShowUsed);
        var bars = new BarEditor(preferences.Bars, preferences.ShowUsed);
        var style = Combo(["圆环", "进度条"], (int)preferences.WidgetStyle);
        var language = Combo(["跟随系统", "简体中文", "English"], (int)preferences.Language);
        var options = new StackPanel();
        options.Children.Add(Setting("语言 / Language", language));
        options.Children.Add(Setting("额度样式", style));
        options.Margin = new Thickness(0, 0, 0, 10);
        var editStyle = new ContentControl { Content = preferences.WidgetStyle == WidgetStyle.Bars ? bars : editor };
        options.Children.Add(editStyle);
        style.SelectionChanged += (_, _) => editStyle.Content = style.SelectedIndex == (int)WidgetStyle.Bars ? bars : editor;
        var appearance = Ui.Card(options, 15);
        appearance.Margin = new Thickness(0, 0, 0, 12);
        layout.Children.Add(appearance);

        var monitorSettings = new StackPanel();
        foreach (var (display, check) in screens)
        {
            var line = Ui.Columns(Ui.Star, new GridLength(194));
            line.Margin = new Thickness(0, 4, 0, 4);
            var displayInfo = new StackPanel();
            displayInfo.Children.Add(check);
            var description = $"{display.Bounds.Width} × {display.Bounds.Height}";
            if (!string.IsNullOrWhiteSpace(display.MonitorName)) description = $"{display.MonitorName} · {description}";
            if (display.Taskbar == 0) description += $" · {L.T("未显示任务栏")}";
            var info = Ui.Label(description, 11, Ui.Muted);
            info.Margin = new Thickness(24, 0, 0, 0);
            displayInfo.Children.Add(info);
            line.Children.Add(displayInfo);
            string currentPlace = preferences.Positions.GetValueOrDefault(display.Id)?.Location switch
            {
                RingLocation.Desktop => "当前位置 · 桌面", RingLocation.Taskbar => "当前位置 · 任务栏", _ => "当前位置 · 左侧"
            };
            var position = Combo([currentPlace, "恢复任务栏左侧", "移到任务栏中部", "移到任务栏右侧", "移到桌面左下角"], 0);
            position.VerticalAlignment = VerticalAlignment.Center;
            Ui.Name(position, L.T($"{display.Label}的挂件位置", $"{display.Label} widget position"));
            placements.Add(display.Id, position);
            Ui.Add(line, position, 1);
            monitorSettings.Children.Add(line);
        }
        layout.Children.Add(SettingCard("显示器（可多选）", monitorSettings));
        layout.Children.Add(SettingCard("挂件", railSettings));

        var background = new StackPanel();
        background.Children.Add(Setting("本地读取间隔", interval));
        background.Children.Add(startup);
        layout.Children.Add(SettingCard("后台", background));

        var note = Ui.Wrapped("", 12);
        note.Visibility = Visibility.Collapsed;
        var save = Ui.Button("保存设置", () =>
        {
            note.Visibility = Visibility.Visible;
            if (!bars.ColorsValid)
            {
                note.Text = L.T("请输入有效的十六进制颜色，例如 #EBA38D。", "Enter a valid hex color, such as #EBA38D.");
                note.Foreground = Ui.Warm;
                return;
            }
            try
            {
                var current = _app.Preferences;
                var connectedIds = displays.Select(display => display.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var selected = screens.Where(item => item.Check.IsChecked == true).Select(item => item.Display.Id);
                var disconnected = current.SelectedDisplays?.Where(id => !connectedIds.Contains(id)) ?? [];
                var positions = new Dictionary<string, RingPosition>(current.Positions, StringComparer.OrdinalIgnoreCase);
                foreach (var (id, position) in placements)
                {
                    switch (position.SelectedIndex)
                    {
                        case 1: positions.Remove(id); break;
                        case 2: positions[id] = new(RingLocation.Taskbar, 0.5, 0); break;
                        case 3: positions[id] = new(RingLocation.Taskbar, 1, 0); break;
                        case 4: positions[id] = RingPosition.DesktopCorner; break;
                    }
                }
                var edited = current with
                {
                    ShowRail = show.IsChecked == true, AllMonitors = false, SelectedDisplays = [.. selected.Concat(disconnected)],
                    FirstRailAccount = first.SelectedIndex > 0 ? pinned[first.SelectedIndex - 1].Id : null,
                    RefreshMinutes = intervals[Math.Max(0, interval.SelectedIndex)],
                    Rings = editor.Edited ? editor.Draft : current.Rings, Bars = bars.Edited ? bars.Draft : current.Bars,
                    Language = (UiLanguage)Math.Max(0, language.SelectedIndex),
                    WidgetStyle = (WidgetStyle)Math.Max(0, style.SelectedIndex),
                    LockPosition = lockPosition.IsChecked == true, Positions = positions
                };
                _app.SavePreferences(edited);
                if (!_app.Demo && StartupRegistration.IsEnabled() != (startup.IsChecked == true)) StartupRegistration.Set(startup.IsChecked == true);
                note.Text = L.T("设置已保存。");
                note.Foreground = Ui.Accent;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or CryptographicException)
            {
                note.Text = L.T("无法保存全部设置，请检查 Windows 权限。");
                note.Foreground = Ui.Danger;
            }
        }, "Primary");
        Ui.Add(_header, save, 1);
        note.Margin = new Thickness(0, 4, 0, 8);
        _header.RowDefinitions.Clear();
        _header.RowDefinitions.Add(new RowDefinition());
        _header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(note, 1);
        Grid.SetColumnSpan(note, 2);
        _header.Children.Add(note);
        return layout;
    }

    internal static CheckBox Check(string title, bool enabled) => new() { Content = L.T(title), IsChecked = enabled, Margin = new Thickness(0, 6, 0, 6) };

    internal static ComboBox Combo(IEnumerable<string> items, int selected)
    {
        var combo = new ComboBox { ItemsSource = items.Select(L.T).ToArray(), SelectedIndex = selected, MaxDropDownHeight = 300 };
        return combo;
    }

    internal static UIElement Setting(string label, Control control)
    {
        var row = Ui.Columns(new GridLength(172), Ui.Star);
        row.Margin = new Thickness(0, 4, 0, 4);
        row.Children.Add(Ui.Label(label, 12, Ui.Muted));
        Ui.Name(control, label);
        Ui.Add(row, control, 1);
        return row;
    }

    private static Border SettingCard(string title, StackPanel options)
    {
        options.Children.Insert(0, Ui.Label(title, 15, Ui.Text, true));
        var card = Ui.Card(options, 14);
        card.Margin = new Thickness(0, 0, 0, 12);
        return card;
    }

    private void Edit(Account? account)
    {
        var editor = new ConnectionWindow(_app, account) { Owner = this };
        editor.ShowDialog();
    }

    private static Brush StatusColor(string state) => state is "缓存" or "读取失败" ? Ui.Warm : Ui.Muted;

    private static void AddDock(DockPanel panel, UIElement child, Dock dock)
    {
        DockPanel.SetDock(child, dock);
        panel.Children.Add(child);
    }
}
