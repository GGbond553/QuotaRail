using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace QuotaRail;

/// <summary>
/// Settings shell: a permanent sidebar, one page at a time, and a header that belongs to the shell.
/// Page construction lives in <see cref="DashboardPage"/> classes; transitions live in
/// <see cref="PageHost"/> and <see cref="Motion"/>; this class only wires them together.
/// </summary>
internal sealed class DashboardWindow : Window
{
    private readonly AppController _app;
    private readonly DashboardContext _context;
    private readonly Grid _root;
    private readonly DashboardSidebar _sidebar;
    private readonly PageHost _pageHost;
    private readonly ScrollViewer _scroll;
    private readonly Grid _header;
    private readonly StackPanel _heading;
    private readonly TextBlock _headerTitle;
    private readonly TextBlock _headerDescription;
    private readonly StackPanel _headerActions = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _notice;
    private readonly DispatcherTimer _noticeTimer;
    private TextBlock _dockStatus = null!;
    private TextBlock _demoStatus = null!;
    private readonly List<(Button Button, string Label)> _chrome = [];
    private DashboardPageView? _page;
    private string _dataKey = "";
    private int _noticeVersion;
    private Action? _pendingHeader;
    private bool _canClose;
    private bool _hiding;

    public DashboardWindow(AppController app)
    {
        _app = app;
        _context = new DashboardContext(app, page => Navigate(page), RefreshPage, EditSource, ShowNotice);
        Title = L.T("QuotaRail · AI 编码额度");
        Width = 1010;
        Height = 790;
        MinWidth = 720;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.Canvas;
        FontFamily = Ui.Family;
        WindowStyle = WindowStyle.None;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/QuotaRail.ico"));
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0)
        });
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                if (_page?.Dismiss() != true) HidePanel();
            }
            else if (args.Key == Key.F5 && !_app.Demo) _app.Refresh();
        };

        _root = new Grid { Background = Ui.Canvas };
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(202) });
        _root.ColumnDefinitions.Add(new ColumnDefinition());
        _sidebar = new DashboardSidebar(page => Navigate(page));
        Grid.SetColumn(_sidebar, 0);
        _root.Children.Add(_sidebar);
        MouseDrag(_sidebar.DragSurface);

        var right = new DockPanel { LastChildFill = true };
        var topBar = BuildTopBar();
        DockPanel.SetDock(topBar, Dock.Top);
        right.Children.Add(topBar);

        _heading = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _headerTitle = Ui.Label("", 26, Ui.Text, true);
        _headerDescription = Ui.Label("", 12, Ui.Muted);
        _headerDescription.Margin = new Thickness(0, 3, 0, 0);
        _heading.Children.Add(_headerTitle);
        _heading.Children.Add(_headerDescription);
        _header = Ui.Columns(Ui.Star, GridLength.Auto);
        _header.Margin = new Thickness(30, 12, 40, 18);
        _header.Children.Add(_heading);
        Ui.Add(_header, _headerActions, 1);
        DockPanel.SetDock(_header, Dock.Top);
        right.Children.Add(_header);

        _notice = Ui.Wrapped("", 12, Ui.Accent);
        _notice.Margin = new Thickness(30, 0, 40, 10);
        _notice.Visibility = Visibility.Collapsed;
        DockPanel.SetDock(_notice, Dock.Top);
        right.Children.Add(_notice);
        _noticeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
        _noticeTimer.Tick += (_, _) =>
        {
            _noticeTimer.Stop();
            int version = _noticeVersion;
            Motion.FadeOut(_notice, Motion.Quick, 0, () =>
            {
                if (version != _noticeVersion) return;
                _notice.Visibility = Visibility.Collapsed;
                _notice.Opacity = 1;
            });
        };

        var footer = BuildFooter();
        DockPanel.SetDock(footer, Dock.Bottom);
        right.Children.Add(footer);

        _pageHost = new PageHost { Margin = new Thickness(30, 0, 30, 10) };
        _pageHost.Revealed += ApplyPendingHeader;
        _scroll = new ScrollViewer
        {
            // Always reserve the scrollbar column; only its opacity changes when it is not needed, so a
            // page crossing the viewport height never reflows its cards or text.
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _pageHost,
            Focusable = false
        };
        right.Children.Add(_scroll);
        Grid.SetColumn(right, 1);
        _root.Children.Add(right);
        Content = _root;

        SourceInitialized += (_, _) =>
        {
            if (MicaBackdrop.Apply(this, smallCorners: false)) _root.Background = Ui.Color("#45322921");
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            _root.Opacity = 0;
            Motion.FadeIn(_root, Motion.Normal, 0);
        };
        Navigate(DashboardPage.Overview);
    }

    public FrameworkElement Surface => _root;

    public void Navigate(DashboardPage page, bool force = false)
    {
        if (!force && _page?.Kind == page)
        {
            _sidebar.Select(page, animate: true);
            return;
        }
        int previous = _page is null ? PageIndex(page) : PageIndex(_page.Kind);
        var next = CreatePage(page);
        var content = next.CreateContent();
        _headerActions.IsEnabled = false;
        _pendingHeader = () =>
        {
            _headerActions.Children.Clear();
            next.CreateHeader(_headerActions);
            _headerActions.IsEnabled = true;
            _headerActions.Opacity = 0.35;
            if (IsVisible) Motion.FadeIn(_headerActions, Motion.Quick);
            else _headerActions.Opacity = 1;
            _headerTitle.Text = L.T(next.Title);
            _headerDescription.Text = L.T(next.Description);
            _headerDescription.Visibility = string.IsNullOrEmpty(next.Description) ? Visibility.Collapsed : Visibility.Visible;
            _sidebar.Select(page, animate: IsVisible);
            if (!IsVisible) return;
            _heading.Opacity = 0.55;
            _heading.RenderTransform = Transform.Identity;
            Motion.FadeIn(_heading, Motion.Quick);
        };
        var old = _page;
        _page = next;
        old?.Dispose();
        _pageHost.Show(content, animate: IsVisible, forward: PageIndex(page) >= previous);
        _dataKey = next.DataKey(DateTimeOffset.UtcNow);
        _scroll.ScrollToTop();
        next.OnShown();
    }

    public void ApplyLanguage()
    {
        Title = L.T("QuotaRail · AI 编码额度");
        _sidebar.ApplyLanguage();
        _demoStatus.Text = L.T("模拟数据");
        foreach (var (button, label) in _chrome)
        {
            button.ToolTip = L.T(label);
            Ui.Name(button, label);
        }
        Navigate(_page?.Kind ?? DashboardPage.Overview, force: true);
    }

    public void UpdateData()
    {
        if (!IsVisible || _page is null) return;
        string key = _page.DataKey(DateTimeOffset.UtcNow);
        if (key == _dataKey) return;
        _dataKey = key;
        double offset = _scroll.VerticalOffset;
        var content = _page.CreateContent();
        RebuildHeader();
        _pageHost.Swap(content, Motion.Enabled);
        Dispatcher.InvokeAsync(() => _scroll.ScrollToVerticalOffset(offset), DispatcherPriority.Loaded);
        _page.UpdateClock(DateTimeOffset.UtcNow);
    }

    public void UpdateClock(DateTimeOffset now)
    {
        _dockStatus.Text = _app.Placement;
        if (!IsVisible) return;
        _page?.UpdateClock(now);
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
            HidePanel();
        }
        else
        {
            _page?.Dispose();
        }
        base.OnClosing(e);
    }

    private void RefreshPage()
    {
        if (_page is null) return;
        double offset = _scroll.VerticalOffset;
        var content = _page.CreateContent();
        RebuildHeader();
        _pageHost.Swap(content, Motion.Enabled);
        _dataKey = _page.DataKey(DateTimeOffset.UtcNow);
        Dispatcher.InvokeAsync(() => _scroll.ScrollToVerticalOffset(offset), DispatcherPriority.Loaded);
        _page.UpdateClock(DateTimeOffset.UtcNow);
    }

    private void RebuildHeader()
    {
        if (_page is null) return;
        _pendingHeader = null;
        _headerActions.Children.Clear();
        _page.CreateHeader(_headerActions);
        _headerActions.Opacity = 0.35;
        Motion.FadeIn(_headerActions, Motion.Quick);
        _headerTitle.Text = L.T(_page.Title);
        _headerDescription.Text = L.T(_page.Description);
        _headerDescription.Visibility = string.IsNullOrEmpty(_page.Description) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyPendingHeader()
    {
        var apply = _pendingHeader;
        _pendingHeader = null;
        apply?.Invoke();
    }

    private void EditSource(Account? account)
    {
        Navigate(DashboardPage.Connections);
        if (_page is SourcesPage sources) sources.BeginEdit(account);
    }

    private void ShowNotice(string text, bool warning)
    {
        _noticeVersion++;
        _notice.Text = L.T(text);
        _notice.Foreground = warning ? Ui.Warm : Ui.Accent;
        _notice.Visibility = Visibility.Visible;
        _notice.Opacity = 0;
        Motion.FadeIn(_notice, Motion.Quick);
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    private void HidePanel()
    {
        if (!IsVisible || _hiding) return;
        _hiding = true;
        if (Motion.Enabled) Motion.FadeOut(_root, Motion.Quick, 0, Finish);
        else Finish();
        void Finish()
        {
            _hiding = false;
            Hide();
            _root.Opacity = 1;
        }
    }

    private static DashboardPageView CreatePage(DashboardPage page, DashboardContext context) => page switch
    {
        DashboardPage.Connections => new SourcesPage(context),
        DashboardPage.Display => new AppearancePage(context),
        DashboardPage.Updates => new UpdatesPage(context),
        _ => new OverviewPage(context)
    };

    private DashboardPageView CreatePage(DashboardPage page) => CreatePage(page, _context);

    private static int PageIndex(DashboardPage page) => page switch
    {
        DashboardPage.Connections => 1,
        DashboardPage.Display => 2,
        DashboardPage.Updates => 3,
        _ => 0
    };

    private UIElement BuildTopBar()
    {
        var bar = new Grid { Height = 46 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var drag = new Border { Background = Brushes.Transparent };
        MouseDrag(drag);
        bar.Children.Add(drag);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0)
        };
        actions.Children.Add(ChromeButton("\uE712", "快速操作", _app.OpenQuickMenu));
        actions.Children.Add(ChromeButton("\uE921", "最小化", () => WindowState = WindowState.Minimized));
        actions.Children.Add(ChromeButton("\uE922", "最大化或还原", ToggleMaximize));
        actions.Children.Add(ChromeButton("\uE8BB", "关闭面板", HidePanel));
        Ui.Add(bar, actions, 1);
        return new Border { Child = bar, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    private UIElement BuildFooter()
    {
        var footer = Ui.Columns(Ui.Star, GridLength.Auto);
        footer.Height = 33;
        footer.Margin = new Thickness(30, 0, 40, 0);
        _dockStatus = Ui.Label("", 11, Ui.Muted);
        footer.Children.Add(_dockStatus);
        _demoStatus = Ui.Label("模拟数据", 11, Ui.Muted);
        if (_app.Demo) Ui.Add(footer, _demoStatus, 1);
        return new Border { Child = footer, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0) };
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

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
