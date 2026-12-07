using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace QuotaRail;

internal sealed record BarReading(string Label, string Value, double Progress, bool Urgent = false);

internal sealed class BarGlyph(bool editor = false) : FrameworkElement
{
    private static readonly Brush DarkText = Ui.Color("#DFD6C9");
    private static readonly Brush LightText = Ui.Color("#3B332A");
    private static readonly Brush DarkTrack = Ui.Color("#4C473F");
    private static readonly Brush LightTrack = Ui.Color("#C9C1B5");
    private BarLayout _layout = new();
    private BarReading[] _readings = [];
    private int _selected;
    private bool _light;

    public void Present(BarLayout layout, BarReading[] readings, bool light = false, int selected = 0)
    {
        _layout = layout;
        _readings = readings;
        _light = light;
        _selected = selected;
        InvalidateVisual();
    }

    private static Rect BandBounds(BarBand band) => new(band.X, band.Y, band.Length, BarLayout.CaptionHeight + band.Thickness);

    public static Rect ArtBounds(BarLayout layout)
    {
        Rect bounds = Rect.Empty;
        foreach (var band in layout.Bands) bounds.Union(BandBounds(band));
        return bounds;
    }

    public Point ToArt(Point point)
    {
        var (bounds, scale, origin) = Camera();
        return new((point.X - origin.X) / scale + bounds.X, (point.Y - origin.Y) / scale + bounds.Y);
    }

    public int HitBand(Point point)
    {
        var art = ToArt(point);
        for (int index = _layout.Count - 1; index >= 0; index--)
        {
            var area = BandBounds(_layout.Bands[index]);
            area.Inflate(3, 4);
            if (area.Contains(art)) return index;
        }
        return -1;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var (bounds, scale, origin) = Camera();
        if (editor) drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        drawing.PushTransform(new TranslateTransform(origin.X - bounds.X * scale, origin.Y - bounds.Y * scale));
        drawing.PushTransform(new ScaleTransform(scale, scale));
        bool contrast = SystemParameters.HighContrast;
        for (int i = 0; i < _layout.Count; i++)
        {
            var band = _layout.Bands[i];
            var value = _readings.ElementAtOrDefault(i);
            var area = BandBounds(band);
            var ink = contrast ? SystemColors.WindowTextBrush : _light ? LightText : DarkText;
            var track = contrast ? SystemColors.GrayTextBrush : band.Track.Length != 0 ? Ui.Color(band.Track) : _light ? LightTrack : DarkTrack;
            var fill = contrast ? SystemColors.HighlightBrush : value?.Urgent == true ? Ui.Danger :
                band.Fill.Length != 0 ? Ui.Color(band.Fill) : RingGlyph.Tone(i, _light);
            bool caption = _layout.ShowLabel || _layout.ShowValue;
            if (editor && i == _selected)
            {
                var box = area;
                box.Inflate(3, 3);
                drawing.DrawRoundedRectangle(null, new Pen(Ui.Line, 1 / scale), box, 4, 4);
            }
            if (caption)
            {
                if (_layout.ShowLabel) DrawText(value?.Label ?? "", area.Left, area.Top, band.Length * (_layout.ShowValue ? .55 : .99), TextAlignment.Left);
                if (_layout.ShowValue)
                {
                    double width = band.Length * (_layout.ShowLabel ? .45 : .99);
                    DrawText(value?.Value ?? "—", area.Right - width, area.Top, width, TextAlignment.Right);
                }
            }
            double y = area.Top + (caption ? BarLayout.CaptionHeight : BarLayout.CaptionHeight / 2);
            double radius = _layout.Rounded ? band.Thickness / 2 : 0;
            drawing.DrawRoundedRectangle(track, null, new Rect(area.Left, y, band.Length, band.Thickness), radius, radius);
            double progress = (value?.Progress ?? 0) * band.Length;
            if (progress > 0)
                drawing.DrawRoundedRectangle(fill, null, new Rect(area.Left, y, progress, band.Thickness), Math.Min(radius, progress / 2), radius);

            void DrawText(string text, double x, double top, double limit, TextAlignment alignment)
            {
                var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(Ui.Family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 13, ink,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip)
                {
                    MaxTextWidth = limit, MaxLineCount = 1, TextAlignment = alignment, Trimming = TextTrimming.CharacterEllipsis
                };
                drawing.DrawText(formatted, new Point(x, top - 1));
            }
        }
        drawing.Pop();
        drawing.Pop();
    }

    private (Rect Bounds, double Scale, Point Origin) Camera()
    {
        var bounds = editor ? new Rect(0, 0, BarLayout.ArtWidth, BarLayout.ArtHeight) : ArtBounds(_layout);
        double scale = Math.Max(.01, Math.Min((ActualWidth - 10) / bounds.Width, (ActualHeight - 7) / bounds.Height));
        if (!editor) scale = Math.Min(1.06, scale);
        return (bounds, scale, new Point((ActualWidth - bounds.Width * scale) / 2, (ActualHeight - bounds.Height * scale) / 2));
    }
}
