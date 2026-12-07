namespace QuotaRail;

internal sealed record RailMetric(string Label, QuotaWindow? Window, QuotaPeriod Period)
{
    public string ShortLabel => Period switch
    {
        QuotaPeriod.FiveHours => "5h",
        QuotaPeriod.Weekly => L.T("周"),
        QuotaPeriod.Monthly => L.T("月"),
        _ => L.QuotaLabel(Label)
    };
}

internal sealed record RailGroup(AccountView View, RailMetric[] Metrics)
{
    private static readonly QuotaPeriod[] Periods = [QuotaPeriod.FiveHours, QuotaPeriod.Weekly, QuotaPeriod.Monthly];

    public static RailGroup? Current(AccountView[] views, Preferences preferences) =>
        views.Where(view => view.Account.Enabled && view.Account.Pinned)
            .OrderByDescending(view => view.Account.Id == preferences.FirstRailAccount)
            .ThenByDescending(view => view.Account.Provider == "go")
            .Select(view => new RailGroup(view, MetricsFor(view))).FirstOrDefault();

    public (RailMetric? Outer, RailMetric? Inner) CompactMetrics()
    {
        var shortWindow = Metrics.FirstOrDefault(metric => metric.Period == QuotaPeriod.FiveHours);
        var week = Metrics.FirstOrDefault(metric => metric.Period == QuotaPeriod.Weekly);
        if (shortWindow is not null || week is not null) return (shortWindow, week);
        return (Metrics.ElementAtOrDefault(0), Metrics.ElementAtOrDefault(1));
    }

    private static RailMetric[] MetricsFor(AccountView view)
    {
        var windows = view.Reading?.Windows ?? [];
        var metrics = new List<RailMetric>();
        var used = new HashSet<QuotaWindow>();
        foreach (var period in Periods)
        {
            var main = windows.FirstOrDefault(window => window.Cycle == period);
            if (main is null && view.Account.Provider != "go") continue;
            if (main is not null) used.Add(main);
            metrics.Add(new(QuotaWindow.CycleLabel(period), main, period));
        }
        foreach (var window in windows.Where(window => !used.Contains(window)).Take(3 - metrics.Count))
        {
            metrics.Add(new(window.Label, window, window.Cycle));
        }
        return [.. metrics];
    }
}
