using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace QuotaRail;

internal static class ContinuousCorners
{
    public const double PopupCorner = 39;

    public static Geometry Shape(double width, double height, double radius = PopupCorner)
    {
        double r = Math.Min(radius, Math.Min(width, height) / 2);
        var geometry = new StreamGeometry();
        using (var figure = geometry.Open())
        {
            figure.BeginFigure(new Point(r, 0), isFilled: true, isClosed: true);
            figure.LineTo(new Point(width - r, 0), true, false);
            Corner((x, y) => new(width - r + x * r, y * r));
            figure.LineTo(new Point(width, height - r), true, false);
            Corner((x, y) => new(width - y * r, height - r + x * r));
            figure.LineTo(new Point(r, height), true, false);
            Corner((x, y) => new(r - x * r, height - y * r));
            figure.LineTo(new Point(0, r), true, false);
            Corner((x, y) => new(y * r, r - x * r));

            // Two cubic segments meet with matching tangent and curvature. The curvature
            // also approaches zero where each corner joins a straight edge.
            void Corner(Func<double, double, Point> point)
            {
                figure.BezierTo(point(.4, 0), point(.64, 0), point(.82, .18), true, true);
                figure.BezierTo(point(1, .36), point(1, .6), point(1, 1), true, true);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    public static void Attach(Window window, FrameworkElement surface)
    {
        (int Width, int Height, double Dpi)? last = null;
        surface.SizeChanged += (_, _) => Reflow();
        window.DpiChanged += (_, _) => Reflow();
        window.IsVisibleChanged += (_, _) => { if (window.IsVisible) Reflow(); };

        void Reflow()
        {
            if (surface.ActualWidth <= 0 || surface.ActualHeight <= 0) return;
            surface.Clip = Shape(surface.ActualWidth, surface.ActualHeight);
            _ = window.Dispatcher.InvokeAsync(() =>
            {
                var handle = new WindowInteropHelper(window).Handle;
                if (handle == 0 || !Native.GetWindowRect(handle, out var windowRect)) return;
                double dpi = Native.GetDpiForWindow(handle) / 96d;
                if (dpi == 0 || windowRect.Width <= 0 || windowRect.Height <= 0) return;
                var size = (windowRect.Width, windowRect.Height, dpi);
                if (last == size) return;
                var path = Shape(size.Width, size.Height, PopupCorner * dpi)
                    .GetFlattenedPathGeometry(.23, ToleranceType.Absolute).Figures[0];
                var vertices = new List<Native.Point> { Pixel(path.StartPoint) };
                foreach (var segment in path.Segments)
                {
                    if (segment is PolyLineSegment poly) vertices.AddRange(poly.Points.Select(Pixel));
                    else if (segment is LineSegment line) vertices.Add(Pixel(line.Point));
                }
                var region = CreatePolygonRgn(vertices.ToArray(), vertices.Count, 2);
                if (region == 0) return;
                if (SetWindowRgn(handle, region, true) != 0) last = size;
                else DeleteObject(region);
            }, DispatcherPriority.Loaded);
        }

        static Native.Point Pixel(Point p) => new((int)Math.Round(p.X), (int)Math.Round(p.Y));
    }

    internal static bool HasNativeShape(nint window)
    {
        if (!Native.GetWindowRect(window, out var bounds)) return false;
        var region = CreateRectRgn(0, 0, 0, 0);
        try { return GetWindowRgn(window, region) > 0 && !PtInRegion(region, 0, 0) && PtInRegion(region, bounds.Width / 2, 1); }
        finally { DeleteObject(region); }
    }

    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern bool PtInRegion(nint region, int x, int y);
    [DllImport("gdi32.dll")] private static extern nint CreatePolygonRgn(Native.Point[] points, int count, int mode);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(nint window, nint region);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint window, nint region, bool redraw);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint value);
}
