using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace QuotaRail;

/// <summary>
/// Dark navigation rail with a travelling selection light. The light is one drawn element shared by
/// all rows, borrowed from QuotaBar's settings window: a hairline rail with a lit segment that slides
/// between rows with a small overshoot, plus a bloom so it reads as light rather than a rectangular chip.
/// </summary>
internal sealed class DashboardSidebar : Grid
{
    private const double ItemHeight = 42;
    private const double ItemStride = 44;
    private const double SegmentHeight = 20;
    private const double SegmentTop = 13;

    private readonly Action<DashboardPage> _navigate;
    private readonly List<(DashboardPage Page, Button Row, TextBlock Glyph, TextBlock Label)> _items = [];
    private readonly TranslateTransform _segmentShift = new();
    private readonly TranslateTransform _hoverShift = new();
    private readonly Border _hover;
    private readonly Grid _nav;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _wordmark;
    private readonly TextBlock _subtitle;
    private readonly TextBlock _version;
    private readonly Border _brand;
    private bool _positioned;
    private int _hoverIndex = -1;

    public DashboardSidebar(Action<DashboardPage> navigate)
    {
        _navigate = navigate;
        Width = 202;
        Background = Ui.Color("#191714");
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(118) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _brand = new Border { Background = Brushes.Transparent, Padding = new Thickness(22, 20, 20, 18) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var logo = Ui.Brand(32);
        logo.Margin = new Thickness(0, 0, 11, 0);
        brand.Children.Add(logo);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _wordmark = Ui.Label("QuotaRail", 15, Ui.Text, true);
        _subtitle = Ui.Label("AI 编码额度", 10.5, Ui.Muted);
        words.Children.Add(_wordmark);
        words.Children.Add(_subtitle);
        brand.Children.Add(words);
        _brand.Child = brand;
        Children.Add(_brand);

        // A transparent background makes the whole rail hit-testable, so sliding between rows (including
        // the two-pixel gap between them) never leaves the navigation and never starts a hide.
        _nav = new Grid { Margin = new Thickness(10, 0, 10, 0), Background = Brushes.Transparent };
        _hover = new Border
        {
            Height = ItemHeight, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Top,
            CornerRadius = new CornerRadius(9), Background = Ui.Raised, Opacity = 0, IsHitTestVisible = false,
            RenderTransform = _hoverShift
        };
        _nav.Children.Add(_hover);
        var railBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 0x47, 0x40, 0x37), 0),
                new GradientStop(Color.FromArgb(255, 0x47, 0x40, 0x37), 0.12),
                new GradientStop(Color.FromArgb(255, 0x47, 0x40, 0x37), 0.88),
                new GradientStop(Color.FromArgb(0, 0x47, 0x40, 0x37), 1)
            }
        };
        var rail = new Border
        {
            Width = 1, Background = railBrush, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(12, 10, 0, 10), IsHitTestVisible = false
        };
        _nav.Children.Add(rail);
        var segment = new Border
        {
            Width = 3, Height = SegmentHeight, CornerRadius = new CornerRadius(1.5), Background = Ui.Accent,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(11, 0, 0, 0), IsHitTestVisible = false, RenderTransform = _segmentShift,
            Effect = new DropShadowEffect
            {
                Color = ((SolidColorBrush)Ui.Color("#A9CCB3")).Color, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.85
            }
        };
        _nav.Children.Add(segment);
        AddRow(_rows, DashboardPage.Overview, "\uE80F", "概览");
        AddRow(_rows, DashboardPage.Connections, "\uE8A4", "服务连接");
        AddRow(_rows, DashboardPage.Display, "\uE7F4", "显示设置");
        AddRow(_rows, DashboardPage.Updates, "\uE777", "更新");
        _nav.Children.Add(_rows);
        _nav.MouseMove += (_, args) => TrackHover(args.GetPosition(_nav));
        _nav.MouseLeave += (_, _) => HideHover();
        Grid.SetRow(_nav, 1);
        Children.Add(_nav);

        _version = Ui.Label("", 10.5, Ui.Muted);
        _version.Margin = new Thickness(22, 0, 0, 18);
        _version.Text = "v" + ReleaseUpdater.LocalVersion;
        Grid.SetRow(_version, 3);
        Children.Add(_version);
    }

    public FrameworkElement DragSurface => _brand;

    internal void HoverForTest(Point point) => TrackHover(point);

    internal void HoverForRender(int index)
    {
        _hoverIndex = index;
        _hoverShift.Y = 2 + index * ItemStride;
        Motion.Stop(_hover);
        _hover.Opacity = 1;
    }

    internal (int Index, double Top) HoverState => (_hoverIndex, _hoverShift.Y);

    internal double HoverInset => _hover.Margin.Left;

    internal double SelectionY => _segmentShift.Y;

    private void AddRow(Panel rows, DashboardPage page, string glyph, string label)
    {
        var row = new Button
        {
            Height = ItemHeight, Margin = new Thickness(0, 2, 0, 0),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, Focusable = true,
            ToolTip = L.T(label), Padding = new Thickness(0), BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch
        };
        var template = new ControlTemplate(typeof(Button));
        var surface = new FrameworkElementFactory(typeof(Border));
        surface.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        surface.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        template.VisualTree = surface;
        row.Template = template;
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        var glyphText = new TextBlock
        {
            Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0), Foreground = Ui.Muted
        };
        var labelText = Ui.Label(label, 13, Ui.Muted);
        labelText.Margin = new Thickness(2, 0, 0, 0);
        Grid.SetColumn(glyphText, 0);
        Grid.SetColumn(labelText, 1);
        content.Children.Add(glyphText);
        content.Children.Add(labelText);
        row.Content = content;
        row.Click += (_, _) => _navigate(page);
        Ui.Name(row, label);
        AutomationProperties.SetAutomationId(row, "Nav" + page);
        rows.Children.Add(row);
        _items.Add((page, row, glyphText, labelText));
    }

    private void TrackHover(Point point)
    {
        // The hover layer spans the full rail width and is drawn underneath the rail and the travelling
        // light, so the whole row is a hover target instead of a narrowed strip.
        if (point.Y < 2 || point.Y >= 2 + _items.Count * ItemStride)
        {
            HideHover();
            return;
        }
        int index = (int)((point.Y - 2) / ItemStride);
        if (index < 0 || index >= _items.Count) HideHover();
        else SetHover(index);
    }

    private void SetHover(int index)
    {
        if (_hoverIndex == index) return;
        _hoverIndex = index;
        // The hover follows the pointer exactly: it jumps to the row under the cursor instead of
        // travelling after it. FadeIn is unconditional because a hide may still be running when the
        // pointer re-enters; leaving it in place made the hover finish its fade at the new row and
        // vanish under a stationary pointer.
        _hoverShift.BeginAnimation(TranslateTransform.YProperty, null);
        _hoverShift.Y = 2 + index * ItemStride;
        Motion.FadeIn(_hover, Motion.Quick);
    }

    private void HideHover()
    {
        if (_hoverIndex < 0) return;
        _hoverIndex = -1;
        Motion.FadeOut(_hover, Motion.Quick);
    }

    public void Select(DashboardPage page, bool animate)
    {
        int index = _items.FindIndex(item => item.Page == page);
        if (index < 0) return;
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            bool selected = i == index;
            item.Label.Foreground = selected ? Ui.Accent : Ui.Muted;
            item.Glyph.Foreground = selected ? Ui.Accent : Ui.Muted;
        }
        double target = index * ItemStride + SegmentTop;
        if (!animate || !Motion.Enabled || !_positioned)
        {
            _segmentShift.Y = target;
            _positioned = true;
        }
        else
        {
            Motion.AnimateY(_segmentShift, target, Motion.Slow, 0, new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 });
        }
    }

    public void ApplyLanguage()
    {
        _subtitle.Text = L.T("AI 编码额度");
        _version.ToolTip = L.T("QuotaRail 版本");
        foreach (var item in _items)
        {
            string label = item.Page switch
            {
                DashboardPage.Connections => L.T("服务连接"),
                DashboardPage.Display => L.T("显示设置"),
                DashboardPage.Updates => L.T("更新"),
                _ => L.T("概览")
            };
            item.Label.Text = label;
            item.Row.ToolTip = label;
            Ui.Name(item.Row, label);
        }
    }
}
