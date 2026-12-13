using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaRail;

/// <summary>
/// Hosts one page at a time and owns the page transition. Navigation fades the outgoing page away
/// before the newcomer slides in, so two different layouts never ghost through each other; data
/// refreshes use a shorter cross-fade that keeps the structure and scroll position.
/// </summary>
internal sealed class PageHost : Grid
{
    private FrameworkElement? _current;
    private int _generation;

    public event Action? Revealed;

    public PageHost()
    {
        ClipToBounds = true;
    }

    public bool HasContent => _current is not null;

    public void Show(FrameworkElement next, bool animate, bool forward)
    {
        if (ReferenceEquals(next, _current)) return;
        int generation = ++_generation;
        var old = _current;
        _current = next;
        foreach (FrameworkElement stale in Children.OfType<FrameworkElement>().Where(child => child != old).ToArray())
        {
            Motion.Stop(stale);
            Children.Remove(stale);
        }
        Children.Add(next);
        next.Opacity = 0;
        next.IsHitTestVisible = false;
        if (old is null)
        {
            next.IsHitTestVisible = true;
            if (animate && Motion.Enabled) Motion.SlideFadeIn(next, forward ? 20 : -20, 0, Motion.Normal);
            else next.Opacity = 1;
            Revealed?.Invoke();
            return;
        }
        old.IsHitTestVisible = false;
        if (!animate || !Motion.Enabled)
        {
            Motion.Stop(old);
            Children.Remove(old);
            next.IsHitTestVisible = true;
            next.Opacity = 1;
            next.RenderTransform = Transform.Identity;
            Revealed?.Invoke();
            return;
        }
        void BeginIn()
        {
            if (generation != _generation) return;
            next.IsHitTestVisible = true;
            Motion.SlideFadeIn(next, forward ? 20 : -20, 0, Motion.Normal);
            Revealed?.Invoke();
        }
        if (old.Opacity <= 0.01)
        {
            Children.Remove(old);
            BeginIn();
            return;
        }
        Motion.SlideFadeOut(old, forward ? -14 : 14, 0, 90, 0, () =>
        {
            if (generation != _generation) return;
            Children.Remove(old);
            BeginIn();
        });
    }

    /// <summary>Replaces the content after a data change. No horizontal travel: the page stays put,
    /// only its content cross-fades, so the user does not read the refresh as a navigation.</summary>
    public void Swap(FrameworkElement next, bool animate)
    {
        if (ReferenceEquals(next, _current)) return;
        int generation = ++_generation;
        var old = _current;
        _current = next;
        foreach (FrameworkElement stale in Children.OfType<FrameworkElement>().Where(child => child != old).ToArray())
        {
            Motion.Stop(stale);
            Children.Remove(stale);
        }
        Children.Add(next);
        next.Opacity = 0;
        if (old is null)
        {
            next.Opacity = 1;
            return;
        }
        old.IsHitTestVisible = false;
        if (animate && Motion.Enabled)
        {
            Motion.FadeOut(old, Motion.Quick, 0, () =>
            {
                if (generation == _generation) Children.Remove(old);
            });
            Motion.FadeIn(next, Motion.Normal);
        }
        else
        {
            Motion.Stop(old);
            Children.Remove(old);
            next.Opacity = 1;
        }
    }

    public void Clear()
    {
        _generation++;
        foreach (FrameworkElement child in Children.OfType<FrameworkElement>().ToArray()) Motion.Stop(child);
        Children.Clear();
        _current = null;
    }
}
