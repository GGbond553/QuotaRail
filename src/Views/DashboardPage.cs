using System.Windows;
using System.Windows.Controls;

namespace QuotaRail;

internal enum DashboardPage { Overview, Connections, Display, Updates }

/// <summary>What a page is allowed to do to the shell. Pages never touch the window, the sidebar or
/// transitions directly; they navigate, refresh and report through this narrow surface.</summary>
internal sealed class DashboardContext
{
    public DashboardContext(AppController app, Action<DashboardPage> navigate, Action refresh,
        Action<Account?> editSource, Action<string, bool> notice)
    {
        App = app;
        Navigate = navigate;
        Refresh = refresh;
        EditSource = editSource;
        Notice = notice;
    }

    public AppController App { get; }
    public Action<DashboardPage> Navigate { get; }
    public Action Refresh { get; }
    public Action<Account?> EditSource { get; }
    public Action<string, bool> Notice { get; }
}

/// <summary>One settings page. The shell builds the header and content, then owns all transitions;
/// a page only describes what it wants to show and what should be refreshed on the next tick.</summary>
internal abstract class DashboardPageView : IDisposable
{
    protected DashboardPageView(DashboardContext context) => Context = context;

    protected DashboardContext Context { get; }
    protected AppController App => Context.App;

    public abstract DashboardPage Kind { get; }
    public abstract string Title { get; }
    public virtual string Description => "";

    public abstract FrameworkElement CreateContent();
    public virtual void CreateHeader(Panel actions) { }

    /// <summary>Changes to this key make the shell rebuild the page content with a short cross-fade.
    /// Return an empty string for pages that never refresh from data.</summary>
    public virtual string DataKey(DateTimeOffset now) => "";

    public virtual void UpdateClock(DateTimeOffset now) { }
    public virtual void OnShown() { }
    /// <summary>Lets a page consume Escape before the shell hides the window.</summary>
    public virtual bool Dismiss() => false;
    public virtual void Dispose() { }

    protected static string AccountKey(AppController app, DateTimeOffset now) =>
        $"{app.Preferences.ShowUsed}|{app.Preferences.FirstRailAccount}|" + string.Join('|', app.Views.Select(view =>
            $"{view.Account.Id}|{view.Account.DisplayName}|{view.Account.Pinned}|{view.Status(now, app.Preferences.RefreshMinutes)}|" +
            $"{view.Message}|{view.Reading?.ObservedAt:O}|{view.Refreshing}|{view.LastRequestAt:O}|" +
            $"{(view.Account.Upstream is null ? null : (DateTimeOffset?)view.Due):O}|" +
            $"{view.Account.Upstream?.Scheduled}|{view.Account.Upstream?.IntervalMinutes}"));
}
