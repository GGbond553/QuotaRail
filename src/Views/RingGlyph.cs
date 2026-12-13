using System.Windows;
using System.Windows.Media;

namespace QuotaRail;

internal sealed class RingGlyph(bool editor = false) : FrameworkElement
{
    private static readonly Brush[] Dark = [Ui.Color("#EBA38D"), Ui.Color("#A7CDB3"), Ui.Color("#DFC081")];
    private static readonly Brush[] Light = [Ui.Color("#A85239"), Ui.Color("#456E55"), Ui.Color("#92631E")];
    private static readonly Brush DarkTrack = Ui.Color("#565046");
    private static readonly Brush LightTrack = Ui.Color("#C8BDAF");
    private static readonly Brush Guide = Ui.Color("#4B4540");
    private static readonly Brush LightLimit = Ui.Color("#A62E27");
    private RingLayout _layout = new();
    private double[] _fill = [];
    private bool[] _urgent = [];
    private bool _light;
    private int _selected;

    public static Brush Tone(int index, bool light = false) => (light ? Light : Dark)[index];

    public void Present(RingLayout layout, double[] fill, bool[] urgent, bool light = false, int selected = 0)
    {
        _layout = layout;
        _fill = fill;
        _urgent = urgent;
        _light = light;
        _selected = selected;
        InvalidateVisual();
    }

    public static Rect ArtBounds(RingLayout layout)
    {
        Rect bounds = Rect.Empty;
        foreach (var band in layout.Bands.Take(layout.Count))
        {
            double radius = band.Radius + 1.6;
            bounds.Union(new Rect(band.X - radius, band.Y - radius, 2 * radius, 2 * radius));
        }
        return bounds;
    }

    /// <summary>Bounds of the drawn strokes, without the spare room ArtBounds keeps for them.</summary>
    public static Rect VisibleBounds(RingLayout layout)
    {
        Rect bounds = Rect.Empty;
        foreach (var band in layout.Bands.Take(layout.Count))
        {
            double radius = band.Radius + 1.2;
            bounds.Union(new Rect(band.X - radius, band.Y - radius, 2 * radius, 2 * radius));
        }
        return bounds;
    }

    private Rect Source => editor ? new Rect(0, 0, RingLayout.ArtWidth, RingLayout.ArtHeight) : ArtBounds(_layout);

    public Point ToArt(Point point)
    {
        var bounds = Source;
        var (scale, origin) = View(bounds);
        return new((point.X - origin.X) / scale + bounds.X, (point.Y - origin.Y) / scale + bounds.Y);
    }

    public int HitBand(Point point)
    {
        var art = ToArt(point);
        var current = _layout.Bands[_selected];
        if ((art - new Point(current.X, current.Y)).Length < 2) return _selected;
        var hit = _layout.Bands.Take(_layout.Count).Select((band, index) =>
        {
            double distance = Math.Abs((art - new Point(band.X, band.Y)).Length - band.Radius);
            return (index, distance);
        }).MinBy(item => item.distance);
        return hit.distance <= 3 ? hit.index : -1;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var bounds = Source;
        if (bounds.IsEmpty || ActualWidth <= 0 || ActualHeight <= 0) return;
        var (scale, origin) = View(bounds);
        Point Project(double x, double y) => new(origin.X + (x - bounds.X) * scale, origin.Y + (y - bounds.Y) * scale);

        if (editor)
        {
            drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            var guide = new Pen(Guide, 1) { DashStyle = DashStyles.Dot };
            drawing.DrawLine(guide, Project(0, RingLayout.ArtHeight / 2), Project(RingLayout.ArtWidth, RingLayout.ArtHeight / 2));
            drawing.DrawLine(guide, Project(RingLayout.ArtWidth / 2, 0), Project(RingLayout.ArtWidth / 2, RingLayout.ArtHeight));
        }

        bool highContrast = SystemParameters.HighContrast;
        var track = highContrast ? SystemColors.GrayTextBrush : _light ? LightTrack : DarkTrack;
        for (int index = 0; index < _layout.Count; index++)
        {
            var band = _layout.Bands[index];
            var center = Project(band.X, band.Y);
            double radius = band.Radius * scale;
            double thickness = (editor && index == _selected ? 2.65 : 2.15) * scale;
            Brush ink = highContrast ? SystemColors.HighlightBrush :
                _urgent.ElementAtOrDefault(index) ? (_light ? LightLimit : Ui.Danger) : Tone(index, _light);
            drawing.DrawEllipse(null, new Pen(track, thickness), center, radius, radius);
            double value = _fill.ElementAtOrDefault(index);
            if (value <= 0) continue;
            var pen = new Pen(ink, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (value >= 1)
            {
                drawing.DrawEllipse(null, pen, center, radius, radius);
                continue;
            }
            double radians = 2 * Math.PI * value;
            var start = new Point(center.X, center.Y - radius);
            var end = new Point(center.X + radius * Math.Sin(radians), center.Y - radius * Math.Cos(radians));
            var arc = new StreamGeometry();
            using (var path = arc.Open())
            {
                path.BeginFigure(start, false, false);
                path.ArcTo(end, new Size(radius, radius), 0, value > 0.5, SweepDirection.Clockwise, true, false);
            }
            drawing.DrawGeometry(null, pen, arc);
        }
        if (editor)
        {
            var chosen = _layout.Bands[_selected];
            var center = Project(chosen.X, chosen.Y);
            drawing.DrawEllipse(Tone(_selected), new Pen(Ui.Canvas, 1.5), center, 3.6, 3.6);
        }
    }

    private (double Scale, Point Origin) View(Rect bounds)
    {
        double scale = Math.Max(0.01, Math.Min(ActualWidth / bounds.Width, ActualHeight / bounds.Height));
        return (scale, new Point((ActualWidth - bounds.Width * scale) / 2, (ActualHeight - bounds.Height * scale) / 2));
    }
}
