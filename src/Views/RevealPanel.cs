using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaRail;

/// <summary>
/// Height/opacity reveal used for inline editors. The panel owns the animation; the hosting page only
/// asks it to show or hide content, so accordions stay free of storyboard code.
/// </summary>
internal sealed class RevealPanel : Border
{
    private FrameworkElement? _content;

    public RevealPanel()
    {
        ClipToBounds = true;
        Background = System.Windows.Media.Brushes.Transparent;
        MaxHeight = double.PositiveInfinity;
    }

    public FrameworkElement? Content => _content;

    public void Show(FrameworkElement content, bool animate = true, Action? shown = null)
    {
        if (ReferenceEquals(_content, content)) return;
        _content = content;
        Child = content;
        if (!animate || !Motion.Enabled)
        {
            MaxHeight = double.PositiveInfinity;
            Opacity = 1;
            shown?.Invoke();
            return;
        }
        UpdateLayout();
        content.Measure(new Size(Math.Max(240, ActualWidth), double.PositiveInfinity));
        double height = Math.Max(1, content.DesiredSize.Height);
        MaxHeight = 1;
        Opacity = 0;
        int pending = 2;
        void Done()
        {
            if (--pending != 0) return;
            MaxHeight = double.PositiveInfinity;
            shown?.Invoke();
        }
        Motion.AnimateHeight(this, height, Motion.Slow, Motion.EaseOut, Done);
        Motion.FadeIn(this, Motion.Normal, 20, Done);
    }

    public void Hide(bool animate = true, Action? hidden = null)
    {
        if (_content is null)
        {
            hidden?.Invoke();
            return;
        }
        if (!animate || !Motion.Enabled)
        {
            Reset();
            hidden?.Invoke();
            return;
        }
        double height = Math.Max(1, ActualHeight);
        MaxHeight = height;
        Opacity = 1;
        int pending = 2;
        void Done()
        {
            if (--pending != 0) return;
            Reset();
            hidden?.Invoke();
        }
        Motion.AnimateHeight(this, 1, Motion.Normal, Motion.EaseIn, Done);
        Motion.FadeOut(this, Motion.Quick, 0, Done);
    }

    private void Reset()
    {
        Child = null;
        _content = null;
        MaxHeight = double.PositiveInfinity;
        Opacity = 1;
        RenderTransform = Transform.Identity;
    }
}
