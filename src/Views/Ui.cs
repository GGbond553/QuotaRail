using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaRail;

internal static class Ui
{
    public static readonly Brush Canvas = Color("#201E1B");
    public static readonly Brush Surface = Color("#292622");
    public static readonly Brush Raised = Color("#35302A");
    public static readonly Brush Line = Color("#474037");
    public static readonly Brush Text = Color("#F2ECE2");
    public static readonly Brush Muted = Color("#B8AEA1");
    public static readonly Brush Accent = Color("#A9CCB3");
    public static readonly Brush Warm = Color("#EFB77A");
    public static readonly Brush Danger = Color("#F69D98");
    public static readonly Brush RailBackground = Color("#F2212423");
    public static readonly Brush RailBorder = Color("#444A46");
    public static readonly FontFamily Family = new("Segoe UI Variable Text, Microsoft YaHei UI");
    public static readonly FontFamily Numbers = new("Bahnschrift, Segoe UI Variable Display");

    public static Brush Color(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    public static TextBlock Label(string text, double size = 13, Brush? color = null, bool strong = false) => new()
    {
        Text = L.T(text), FontSize = size, Foreground = color ?? Text,
        FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };

    public static TextBlock Wrapped(string text, double size = 13, Brush? color = null)
    {
        var label = Label(text, size, color ?? Muted);
        label.TextWrapping = TextWrapping.Wrap;
        label.TextTrimming = TextTrimming.None;
        return label;
    }

    public static Button Button(string title, Action click, string? style = null)
    {
        var button = new Button { Content = L.T(title), MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };
        if (style is not null) button.SetResourceReference(FrameworkElement.StyleProperty, style);
        button.Click += (_, _) => click();
        return button;
    }

    public static Border Card(UIElement child, double padding = 16) => new()
    {
        Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1),
        Padding = new Thickness(padding), CornerRadius = new CornerRadius(13), Child = child
    };

    public static Border Mark(string letter, Brush accent, int size = 36) => new()
    {
        Width = size, Height = size, Background = Raised, CornerRadius = new CornerRadius(size / 4d),
        Child = new TextBlock { Text = letter, Foreground = accent, FontFamily = Numbers, FontWeight = FontWeights.SemiBold,
            FontSize = size * 0.47, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }
    };

    public static Border Brand(int size = 34)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 3,13 H 11 M 3,9 H 15 M 7,5 H 17"), Stroke = Color("#182820"),
            StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Stretch = Stretch.Uniform, Width = size * 0.53, Height = size * 0.4,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        };
        return new Border { Width = size, Height = size, Background = Accent, CornerRadius = new CornerRadius(size / 4d), Child = icon };
    }

    public static Grid Columns(params GridLength[] widths)
    {
        var grid = new Grid();
        foreach (var width in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    public static readonly GridLength Star = new(1, GridUnitType.Star);
    public static void Add(Grid grid, UIElement child, int column)
    {
        Grid.SetColumn(child, column);
        grid.Children.Add(child);
    }

    public static Border Progress(double percent, Brush color, int height = 4)
    {
        var grid = Columns(new GridLength(percent, GridUnitType.Star), new GridLength(100 - percent, GridUnitType.Star));
        grid.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(height / 2d) });
        return new Border { Background = Line, CornerRadius = new CornerRadius(height / 2d), Height = height, Child = grid };
    }

    public static Brush QuotaColor(QuotaWindow window, Brush accent) => window.Limited ? Danger : window.Remaining switch
    {
        <= 0 => Danger,
        <= 20 => Warm,
        _ => accent
    };

    public static void Name(DependencyObject input, string title) => AutomationProperties.SetName(input, L.T(title));

}
