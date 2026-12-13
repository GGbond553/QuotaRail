using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace QuotaRail;

/// <summary>
/// Shared motion tokens and one-shot animation helpers. Pages and controls never build their own
/// storyboards: navigation, sidebars and inline reveals all use these primitives, so timing changes
/// in one place and reduced-motion settings are respected everywhere.
/// </summary>
internal static class Motion
{
    public const int Quick = 140;
    public const int Normal = 220;
    public const int Slow = 320;

    public static bool Enabled => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    public static IEasingFunction EaseOut { get; } = new CubicEase { EasingMode = EasingMode.EaseOut };
    public static IEasingFunction EaseIn { get; } = new CubicEase { EasingMode = EasingMode.EaseIn };
    public static IEasingFunction EaseInOut { get; } = new CubicEase { EasingMode = EasingMode.EaseInOut };

    /// <summary>Fades an element to fully visible. The base value ends at the target, so a later call
    /// can reuse the element without leaving a held animation behind.</summary>
    public static void FadeIn(UIElement element, int duration = Normal, int delay = 0, Action? completed = null) =>
        Fade(element, element.Opacity, 1, duration, delay, completed);

    public static void FadeOut(UIElement element, int duration = Quick, int delay = 0, Action? completed = null) =>
        Fade(element, element.Opacity, 0, duration, delay, completed);

    /// <summary>Fades and slides an element in from the given offset. The offset is applied as the
    /// transform base while the animation is pending, so a delayed reveal never flashes at rest.</summary>
    public static void SlideFadeIn(FrameworkElement element, double offsetX, double offsetY,
        int duration = Normal, int delay = 0, Action? completed = null)
    {
        var transform = PrepareTransform(element, offsetX, offsetY);
        element.Opacity = 0;
        if (!Enabled || duration <= 0)
        {
            element.Opacity = 1;
            transform.X = 0;
            transform.Y = 0;
            completed?.Invoke();
            return;
        }
        int pending = 3;
        void Step()
        {
            if (--pending != 0) return;
            Clear(transform, TranslateTransform.XProperty, 0);
            Clear(transform, TranslateTransform.YProperty, 0);
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1;
            completed?.Invoke();
        }
        Animate(transform, TranslateTransform.XProperty, offsetX, 0, duration, delay, EaseOut, Step);
        Animate(transform, TranslateTransform.YProperty, offsetY, 0, duration, delay, EaseOut, Step);
        Animate(element, UIElement.OpacityProperty, 0, 1, duration, delay, EaseOut, Step);
    }

    public static void SlideFadeOut(FrameworkElement element, double offsetX, double offsetY,
        int duration = Quick, int delay = 0, Action? completed = null)
    {
        var transform = PrepareTransform(element, 0, 0);
        double opacity = element.Opacity;
        if (!Enabled || duration <= 0)
        {
            element.Opacity = 0;
            completed?.Invoke();
            return;
        }
        int pending = opacity <= 0.001 ? 2 : 3;
        void Step()
        {
            if (--pending != 0) return;
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 0;
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            transform.X = offsetX;
            transform.Y = offsetY;
            completed?.Invoke();
        }
        if (opacity > 0.001) Animate(element, UIElement.OpacityProperty, opacity, 0, duration, delay, EaseIn, Step);
        Animate(transform, TranslateTransform.XProperty, 0, offsetX, duration, delay, EaseIn, Step);
        Animate(transform, TranslateTransform.YProperty, 0, offsetY, duration, delay, EaseIn, Step);
    }

    public static void AnimateY(TranslateTransform transform, double to, int duration = Slow,
        int delay = 0, IEasingFunction? easing = null, Action? completed = null) =>
        Animate(transform, TranslateTransform.YProperty, transform.Y, to, duration, delay, easing ?? EaseOut, completed);

    public static void AnimateHeight(FrameworkElement element, double to, int duration = Slow,
        IEasingFunction? easing = null, Action? completed = null) =>
        Animate(element, FrameworkElement.MaxHeightProperty, element.MaxHeight, to, duration, 0, easing ?? EaseOut, completed);

    /// <summary>Gently staggers the direct children of a panel into place. Used when a page or an
    /// account list is rebuilt; the animation belongs to the container, not to the page logic.</summary>
    public static void RevealChildren(Panel panel, int stagger = 22, int duration = Normal, int limit = 8)
    {
        if (!Enabled) return;
        int index = 0;
        foreach (FrameworkElement child in panel.Children.OfType<FrameworkElement>())
        {
            int delay = Math.Min(index++, limit) * stagger;
            child.Opacity = 0;
            var transform = PrepareTransform(child, 0, 9);
            Animate(transform, TranslateTransform.YProperty, 9, 0, duration, delay, EaseOut);
            Animate(child, UIElement.OpacityProperty, 0, 1, duration, delay, EaseOut);
            if (index > limit) break;
        }
    }

    /// <summary>Stops one-shot animations so an element can be removed or reused without leaving a
    /// clock or a held value behind.</summary>
    public static void Stop(UIElement element)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        if (element is FrameworkElement framework) framework.BeginAnimation(FrameworkElement.MaxHeightProperty, null);
        if (element.RenderTransform is TranslateTransform transform)
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.BeginAnimation(TranslateTransform.YProperty, null);
        }
    }

    private static void Fade(UIElement element, double from, double to, int duration, int delay, Action? completed)
    {
        if (!Enabled || duration <= 0)
        {
            element.Opacity = to;
            completed?.Invoke();
            return;
        }
        Animate(element, UIElement.OpacityProperty, from, to, duration, delay, to > from ? EaseOut : EaseIn, () =>
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = to;
            completed?.Invoke();
        });
    }

    private static TranslateTransform PrepareTransform(FrameworkElement element, double x, double y)
    {
        if (element.RenderTransform is not TranslateTransform transform || element.RenderTransform.IsFrozen)
        {
            transform = new TranslateTransform(x, y);
            element.RenderTransform = transform;
            return transform;
        }
        transform.BeginAnimation(TranslateTransform.XProperty, null);
        transform.BeginAnimation(TranslateTransform.YProperty, null);
        transform.X = x;
        transform.Y = y;
        return transform;
    }

    private static void Animate(UIElement target, DependencyProperty property, double from, double to,
        int duration, int delay, IEasingFunction easing, Action? completed = null) =>
        AnimateCore(target, target, property, from, to, duration, delay, easing, completed);

    private static void Animate(Animatable target, DependencyProperty property, double from, double to,
        int duration, int delay, IEasingFunction easing, Action? completed = null) =>
        AnimateCore(target, target, property, from, to, duration, delay, easing, completed);

    private static void AnimateCore(DependencyObject owner, IAnimatable target, DependencyProperty property,
        double from, double to,
        int duration, int delay, IEasingFunction easing, Action? completed = null)
    {
        if (!Enabled || duration <= 0 || Math.Abs(to - from) < 0.001)
        {
            target.BeginAnimation(property, null);
            owner.SetValue(property, to);
            completed?.Invoke();
            return;
        }
        var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(duration))
        {
            BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = easing, FillBehavior = FillBehavior.HoldEnd
        };
        animation.Completed += (_, _) =>
        {
            target.BeginAnimation(property, null);
            owner.SetValue(property, to);
            completed?.Invoke();
        };
        owner.SetValue(property, from);
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static void Clear(Animatable target, DependencyProperty property, double value)
    {
        target.BeginAnimation(property, null);
        target.SetValue(property, value);
    }
}
