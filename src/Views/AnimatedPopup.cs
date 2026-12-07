using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace QuotaRail;

internal abstract class AnimatedPopup : Window
{
    private readonly FrameworkElement _panel;
    private Pixels _target;
    private Pixels _screen;
    private int _travel;
    private bool _closing;
    private bool _moving;
    private bool _mica;
    private bool _layeredFallback;
    private long _start;
    private double _from;
    private double _progress;

    protected AnimatedPopup(FrameworkElement panel, double width, double height, Brush fallback, Brush tint)
    {
        _panel = panel;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = fallback;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = width;
        Height = height;
        FontFamily = Ui.Family;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Content = panel;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0)
        });
        ContinuousCorners.Attach(this, _panel);
        SourceInitialized += (_, _) =>
        {
            _mica = MicaBackdrop.Apply(this, smallCorners: true);
            if (_mica && _panel is System.Windows.Controls.Border border) border.Background = tint;
        };
        Deactivated += (_, _) => Dismiss();
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            Dismiss();
        };
    }

    public bool Expanded { get; private set; }
    internal bool IsAnimating => _moving;

    protected void OpenAt(Pixels bounds, Display display, bool belowAnchor)
    {
        FollowAt(bounds, display, belowAnchor, move: false);
        Expanded = true;
        _panel.IsHitTestVisible = true;
        if (!IsVisible)
        {
            _progress = SystemParameters.ClientAreaAnimation ? 0 : 1;
            _panel.Opacity = _progress;
            var handle = new WindowInteropHelper(this).EnsureHandle();
            ApplyAlpha(handle);
            Native.PositionOverlay(handle, MotionBounds(), raise: false);
            Show();
            Native.PositionOverlay(handle, MotionBounds(), raise: true);
        }
        else
        {
            Position(raise: true);
        }
        Activate();
        Animate();
    }

    protected void FollowAt(Pixels bounds, Display display, bool belowAnchor, bool move = true)
    {
        _target = bounds;
        _screen = display.Bounds;
        _travel = (int)Math.Round(display.Scale * (belowAnchor ? -8 : 8));
        if (move && IsVisible) Position();
    }

    public void Dismiss(bool immediate = false)
    {
        if (_closing || !IsVisible) return;
        if (!Expanded && !immediate) return;
        Expanded = false;
        _panel.IsHitTestVisible = false;
        if (immediate) Complete();
        else Animate();
    }

    internal static double Ease(double value, bool opening) => opening ? 1 - Math.Pow(1 - value, 3) : value * value * value;

    private void Animate()
    {
        if (!SystemParameters.ClientAreaAnimation || _progress == (Expanded ? 1 : 0))
        {
            Complete();
            return;
        }
        _from = _progress;
        _start = Stopwatch.GetTimestamp();
        if (_moving) return;
        _moving = true;
        CompositionTarget.Rendering += Frame;
    }

    private void Frame(object? sender, EventArgs args)
    {
        double elapsed = Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
        double duration = Expanded ? 220 : 165;
        if (elapsed >= duration)
        {
            Complete();
            return;
        }
        double t = Ease(elapsed / duration, Expanded);
        _progress = _from + ((Expanded ? 1 : 0) - _from) * t;
        ApplyAlpha(new WindowInteropHelper(this).Handle);
        Position();
    }

    private void Complete()
    {
        StopAnimation();
        _progress = Expanded ? 1 : 0;
        ApplyAlpha(new WindowInteropHelper(this).Handle);
        if (!Expanded) Hide();
        else Position();
    }

    private Pixels MotionBounds()
    {
        int top = _target.Top + (int)Math.Round((1 - _progress) * _travel);
        top = Math.Clamp(top, _screen.Top, Math.Max(_screen.Top, _screen.Bottom - _target.Height));
        return _target with { Top = top, Bottom = top + _target.Height };
    }

    private void Position(bool raise = false) =>
        Native.PositionOverlay(new WindowInteropHelper(this).Handle, MotionBounds(), raise);

    private void ApplyAlpha(nint handle)
    {
        if (!_mica && !_layeredFallback && SystemParameters.ClientAreaAnimation)
        {
            var styles = Native.GetWindowLongPtr(handle, -20).ToInt64();
            Native.SetWindowLongPtr(handle, -20, (nint)(styles | Native.ExLayered));
            _layeredFallback = true;
        }
        if (_layeredFallback && Native.SetLayeredWindowAttributes(handle, 0, (byte)Math.Round(_progress * 255), 2))
            _panel.Opacity = 1;
        else
            _panel.Opacity = _progress;
    }

    private void StopAnimation()
    {
        if (!_moving) return;
        CompositionTarget.Rendering -= Frame;
        _moving = false;
    }

    protected override void OnClosing(CancelEventArgs args)
    {
        _closing = true;
        StopAnimation();
        base.OnClosing(args);
    }
}
