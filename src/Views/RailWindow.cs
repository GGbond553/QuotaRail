using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace QuotaRail;

internal sealed class RailWindow : Window
{
    public const int WidthDip = 148;
    public const int CompactWidthDip = 110;
    public const int HeightDip = 43;
    public const double RingGapDip = 10;
    // 10 physical pixels on the current 72-pixel taskbar (48 DIP); 20/3 DIP at 150% scaling.
    public const double RingGapTripleDip = 20.0 / 3.0;
    private static readonly FontFamily Serif = new("Georgia, SimSun, Microsoft YaHei UI");
    private static readonly Brush DarkInk = Ui.Color("#F0E8DA");
    private static readonly Brush DarkMuted = Ui.Color("#BEB5A8");
    private static readonly Brush LightInk = Ui.Color("#2E2B26");
    private static readonly Brush LightMuted = Ui.Color("#534B41");
    private readonly Button _trigger;
    private readonly DispatcherTimer _pointerTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
    private Native.Point? _pressed;
    private Native.Point? _cursor;
    private int _releasedTicks;
    private bool _dragging, _locked;
    private double _scale = 1;
    private string? _rendered;

    public event Action<Native.Point>? DragStarted;
    public event Action<Native.Point>? DragMoved;
    public event Action<Native.Point?>? DragFinished;
    public event Action? TriggerPressed;

    public RailWindow(Action toggle, Action openMenu)
    {
        Title = L.T("QuotaRail 任务栏额度");
        Background = Brushes.Transparent;
        FontFamily = Ui.Family;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Width = WidthDip;
        Height = HeightDip;
        SourceInitialized += (_, _) =>
        {
            var style = Native.GetWindowLongPtr(Handle, -20).ToInt64();
            Native.SetWindowLongPtr(Handle, -20, (nint)(style | Native.ExNoActivate | Native.ExToolWindow));
            if (PresentationSource.FromVisual(this) is HwndSource source) source.AddHook(PreventActivation);
        };

        _trigger = new Button { Cursor = Cursors.Hand, Focusable = false, BorderThickness = new Thickness(0), Padding = new Thickness(0) };
        TextOptions.SetTextRenderingMode(_trigger, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(_trigger, TextFormattingMode.Display);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        // A one-alpha hit surface lets layered HWNDs receive clicks between the text strokes.
        var hitArea = new FrameworkElementFactory(typeof(Border));
        hitArea.SetValue(Border.BackgroundProperty, Ui.Color("#01000000"));
        hitArea.AppendChild(presenter);
        _trigger.Template = new ControlTemplate(typeof(Button)) { VisualTree = hitArea };
        _trigger.Click += (_, _) => toggle();
        _trigger.PreviewMouseLeftButtonDown += (_, args) =>
        {
            // The dispatched mouse message retains the press coordinates even during a fast drag.
            uint messagePos = Native.GetMessagePos();
            var point = new Native.Point(unchecked((short)messagePos), unchecked((short)(messagePos >> 16)));
            if (!(Native.GetWindowRect(Handle, out var bounds) && bounds.Contains(point)) && !Native.GetCursorPos(out point)) return;
            args.Handled = true;
            TriggerPressed?.Invoke();
            _pressed = point;
            _releasedTicks = 0;
            _cursor = point;
            _trigger.CaptureMouse();
            _pointerTimer.Start();
        };
        _trigger.PreviewMouseLeftButtonUp += (_, args) =>
        {
            if (!_pressed.HasValue) return;
            args.Handled = true;
        };
        _trigger.MouseRightButtonUp += (_, args) => { args.Handled = true; openMenu(); };
        _pointerTimer.Tick += (_, _) =>
        {
            if (_pressed is not Native.Point start || !Native.GetCursorPos(out var point)) return;
            if (Native.GetAsyncKeyState(1) >= 0) // VK_LBUTTON
            {
                if (++_releasedTicks >= 2) FinishPress(point);
                return;
            }
            _releasedTicks = 0;
            if (_locked) return;
            if (!_dragging)
            {
                double threshold = 5 * _scale;
                if (Math.Abs(start.X - point.X) < threshold && Math.Abs(start.Y - point.Y) < threshold) return;
                _dragging = true;
                Cursor = Cursors.SizeAll;
                _trigger.Cursor = Cursors.SizeAll;
                DragStarted?.Invoke(start);
            }
            if (_cursor != point)
            {
                _cursor = point;
                DragMoved?.Invoke(point);
            }
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) CancelPress(); };
        Closed += (_, _) => CancelPress();
        Content = _trigger;

        void FinishPress(Native.Point point)
        {
            bool dragged = _dragging;
            ReleasePress();
            if (dragged) DragFinished?.Invoke(point);
            else if (Native.GetWindowRect(Handle, out var bounds) && bounds.Contains(point)) toggle();
            else DragFinished?.Invoke(null);
        }
    }

    private void ReleasePress()
    {
        _pressed = null;
        _cursor = null;
        _releasedTicks = 0;
        _pointerTimer.Stop();
        _dragging = false;
        Cursor = null;
        _trigger.Cursor = Cursors.Hand;
        if (_trigger.IsMouseCaptured) _trigger.ReleaseMouseCapture();
    }

    private void CancelPress()
    {
        bool pressed = _pressed.HasValue;
        ReleasePress();
        if (pressed) DragFinished?.Invoke(null);
    }

    public FrameworkElement Surface => _trigger;
    internal nint Handle => new WindowInteropHelper(this).Handle;

    private static nint PreventActivation(nint window, int message, nint wp, nint lp, ref bool handled)
    {
        if (message != 0x0021) return 0;
        handled = true;
        return 3; // WM_MOUSEACTIVATE / MA_NOACTIVATE
    }

    public void Place(Pixels bounds, Display display, bool foregroundChanged)
    {
        _scale = display.Scale;
        double width = bounds.Width / display.Scale;
        double height = bounds.Height / display.Scale;
        if (Width != width) Width = width;
        if (Height != height) Height = height;
        bool presenting = !IsVisible;
        if (presenting)
        {
            Opacity = 0;
            var unseen = new WindowInteropHelper(this).EnsureHandle();
            Native.PositionOverlay(unseen, bounds, raise: false);
            Show();
        }
        var handle = Handle;
        var style = Native.GetWindowLongPtr(handle, -20).ToInt64();
        bool iconic = Native.IsIconic(handle);
        if (iconic) Native.ShowWindow(handle, 4); // SW_SHOWNOACTIVATE
        bool unseenWindow = !Native.IsWindowVisible(handle);
        bool raise = foregroundChanged || presenting || iconic || unseenWindow ||
            (style & Native.ExTopmost) == 0 || Taskbar.IsAbove(display.Taskbar, handle);
        Native.PositionOverlay(handle, bounds, raise, reveal: unseenWindow);
        if (presenting) Opacity = 1;
    }

    public static int PreferredWidth(RingLayout layout) =>
        (layout.Count switch { 1 => 108, 3 => 192, _ => WidthDip }) + (int)Math.Clamp(RingGlyph.ArtBounds(layout).Width - 30, 0, 52);

    public static int MinimumWidth(RingLayout layout) => layout.Count switch { 1 => 74, 3 => 144, _ => CompactWidthDip };

    public static int PreferredWidth(Preferences preferences) => preferences.WidgetStyle == WidgetStyle.Bars
        ? (int)Math.Clamp(BarGlyph.ArtBounds(preferences.Bars).Width * .66 + 10, 70, 215)
        : PreferredWidth(preferences.Rings);

    public static int MinimumWidth(Preferences preferences) => preferences.WidgetStyle == WidgetStyle.Bars
        ? (int)(PreferredWidth(preferences) * .76)
        : MinimumWidth(preferences.Rings);

    /// <summary>Height of a docked rail in physical pixels; the values and caption decide it.</summary>
    public static int TaskbarHeight(Display display, Preferences preferences) =>
        Math.Min(display.Band.Height - 2, (int)Math.Round(display.Scale * HeightDip));

    /// <summary>
    /// Ring size in device-independent pixels. The stroke keeps a proportional gap above and below
    /// the taskbar, so the whole widget scales with display DPI; three rings get a little more room.
    /// </summary>
    public static double RingHeight(Display display, Preferences preferences)
    {
        if (preferences.WidgetStyle != WidgetStyle.Rings) return HeightDip;
        var art = RingGlyph.ArtBounds(preferences.Rings);
        var visible = RingGlyph.VisibleBounds(preferences.Rings);
        if (art.Height <= 0 || visible.Height <= 0) return HeightDip;
        double band = display.Band.Height / display.Scale;
        double gap = preferences.Rings.Count == 3 ? RingGapTripleDip : RingGapDip;
        double target = Math.Max(8, band - 2 * gap);
        return Math.Max(8, target * art.Height / visible.Height);
    }

    public void Present(RailGroup? group, Preferences preferences, DateTimeOffset now, bool light, bool compact,
        double? ringHeightDip = null)
    {
        _locked = preferences.LockPosition;
        var layout = preferences.Rings;
        var metrics = Enumerable.Range(0, layout.Count).Select(index => layout.Metric(group, index)).ToArray();
        bool stale = group?.View.IsStale(now, preferences.RefreshMinutes) == true;
        bool highContrast = SystemParameters.HighContrast;
        string status = group?.View.Status(now, preferences.RefreshMinutes) ?? "添加服务";
        bool hasReading = group?.View.Reading is not null;
        var labels = metrics.Select((metric, index) => metric?.ShortLabel ?? ShortLabel(layout.Bands[index].Period)).ToArray();
        string legend = hasReading ? Legend(layout, labels) : L.T(status);
        if (stale) legend = compact ? L.T("已缓存 · 点击展开") : L.T("缓存") + " · " + legend;
        string mode = L.T(preferences.ShowUsed ? "已用" : "剩余");
        string name = group?.View.Account.DisplayName ?? "QuotaRail";
        var details = group?.Metrics.Select(metric => $"{L.QuotaLabel(metric.Label)} {metric.Window?.Value(preferences.ShowUsed) ?? "—"}" +
            (metric.Window?.ResetsAt.HasValue == true
                ? L.T($" · {metric.Window.ResetTime(now)} 重置", $" · Resets {metric.Window.ResetTime(now)}") : "")) ?? [];
        string info = string.Join("\n", details);
        var progress = metrics.Select(metric => Fraction(metric?.Window)).ToArray();
        var urgent = metrics.Select(metric => metric?.Window?.LimitState(now) is not null).ToArray();
        var bars = preferences.Bars;
        double ringHeight = Math.Max(12, ringHeightDip ?? HeightDip);
        string key = $"{name}|{mode}|{info}|{legend}|{compact}|{light}|{highContrast}|{_locked}|{preferences.WidgetStyle}|{ringHeight:0.##}|" +
            string.Join("|", layout.Bands.Take(layout.Count)) + "|" + string.Join("|", progress.Zip(urgent));
        if (preferences.WidgetStyle == WidgetStyle.Bars)
            key += $"|{bars.ShowLabel}|{bars.ShowValue}|{bars.Rounded}|" + string.Join("|", bars.Bands) + "|" +
                string.Join("|", Enumerable.Range(0, bars.Count).Select(index =>
                {
                    var window = bars.Metric(group, index)?.Window;
                    return $"{Fraction(window)}:{window?.LimitState(now)}";
                }));
        if (key == _rendered) return;
        _rendered = key;

        Ui.Name(_trigger, L.T($"{name} {mode}，点击展开", $"{name} {mode}, click to expand"));
        _trigger.ToolTip = (info.Length == 0 ? name : $"{name} · {mode}\n{info}") +
            (_locked ? "" : "\n" + L.T("按住拖动可摆放"));
        if (preferences.WidgetStyle == WidgetStyle.Bars)
        {
            var readingsForBars = Enumerable.Range(0, bars.Count).Select(index =>
            {
                var metric = bars.Metric(group, index);
                var window = metric?.Window;
                return new BarReading(hasReading ? metric?.ShortLabel ?? ShortLabel(bars.Bands[index].Period) : index == 0 ? L.T(status) : "",
                    window?.Value(preferences.ShowUsed) ?? "—", Fraction(window), window?.LimitState(now) is not null);
            }).ToArray();
            var glyph = new BarGlyph { Width = compact ? MinimumWidth(preferences) : PreferredWidth(preferences), Height = HeightDip - 3 };
            glyph.Present(bars, readingsForBars, light);
            _trigger.Content = new Viewbox { Child = glyph, StretchDirection = StretchDirection.DownOnly };
            return;
        }

        Brush ink = highContrast ? SystemColors.WindowTextBrush : light ? LightInk : DarkInk;
        Brush muted = highContrast ? SystemColors.WindowTextBrush : light ? LightMuted : DarkMuted;
        var readings = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var art = RingGlyph.ArtBounds(layout);
        var rings = new RingGlyph
        {
            Width = Math.Max(18, ringHeight * art.Width / Math.Max(1, art.Height)), Height = Math.Max(18, ringHeight),
            Margin = new Thickness(0, 0, compact ? 5 : 9, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        rings.Present(layout, progress, urgent, light);
        for (int index = 0; index < metrics.Length; index++)
        {
            if (index > 0)
            {
                var slash = Number("/", muted, compact);
                double spacing = compact || layout.Count == 3 ? 3 : 7;
                slash.Margin = new Thickness(spacing, 0, spacing, 0);
                readings.Children.Add(slash);
            }
            var window = metrics[index]?.Window;
            var amount = Number(window?.Value(preferences.ShowUsed) ?? "—", stale || window?.Expired(now) == true ? muted : ink, compact);
            readings.Children.Add(amount);
        }

        var caption = Ui.Label(legend, compact ? 10.5 : 11.5, muted, true);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.Margin = new Thickness(0, 2, 0, 0);
        // A long status caption must not squeeze the ring. Give the caption the width left over
        // beside the ring and let only the caption scale down when it does not fit.
        var captionBox = new Viewbox
        {
            Child = caption, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            MaxWidth = Math.Max(24, (compact ? MinimumWidth(layout) : PreferredWidth(layout)) - rings.Width -
                rings.Margin.Right - 2),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        // The ring fills the rail on its own; the values and caption sit beside it and stay centred,
        // so the caption can no longer push the ring upwards.
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(readings);
        text.Children.Add(captionBox);
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        content.Children.Add(rings);
        content.Children.Add(text);
        _trigger.Content = new Viewbox { Child = content, StretchDirection = StretchDirection.DownOnly };
        ToolTipService.SetInitialShowDelay(_trigger, 900);

        double Fraction(QuotaWindow? window)
        {
            if (window?.UsedPercent is not double used || window.Expired(now) || stale) return 0;
            return Math.Clamp((preferences.ShowUsed ? used : 100 - used) / 100, 0, 1);
        }
    }

    private static TextBlock Number(string text, Brush ink, bool compact)
    {
        var value = Ui.Label(text, compact ? 14 : 16.5, ink, true);
        value.FontFamily = Serif;
        return value;
    }

    private static string Legend(RingLayout layout, string[] labels)
    {
        var outer = layout.Bands[0];
        if (layout.Count == 2 && layout.Bands[1].X == outer.X && layout.Bands[1].Y == outer.Y && outer.Radius > layout.Bands[1].Radius)
            return $"{L.T("外环")} {labels[0]} · {L.T("内环")} {labels[1]}";
        return string.Join("  ·  ", labels);
    }

    private static string ShortLabel(QuotaPeriod period) => period switch
    {
        QuotaPeriod.FiveHours => "5h", QuotaPeriod.Weekly => L.T("周"), QuotaPeriod.Monthly => L.T("月"), _ => L.T("额度")
    };
}
