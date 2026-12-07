namespace QuotaRail;

internal sealed record RingBand(QuotaPeriod Period, double X, double Y, double Radius)
{
    public RingBand Validate()
    {
        var radius = RingLayout.Coordinate(Radius, 3, 22, 12);
        return this with
        {
            Period = RingLayout.Periods.Contains(Period) ? Period : QuotaPeriod.Unspecified,
            X = RingLayout.Coordinate(X, radius + 2, RingLayout.ArtWidth - radius - 2, RingLayout.ArtWidth / 2),
            Y = RingLayout.Coordinate(Y, radius + 2, RingLayout.ArtHeight - radius - 2, RingLayout.ArtHeight / 2),
            Radius = radius
        };
    }
}

internal sealed record RingLayout
{
    public const double ArtWidth = 96;
    public const double ArtHeight = 54;
    public static readonly QuotaPeriod[] Periods = [QuotaPeriod.Unspecified, QuotaPeriod.FiveHours, QuotaPeriod.Weekly, QuotaPeriod.Monthly];

    public int Count { get; init; } = 2;
    public RingBand[] Bands { get; init; } = Defaults();
    public Dictionary<int, RingBand[]> SavedBands { get; init; } = [];

    public RingLayout Validate()
    {
        var saved = (SavedBands ?? []).Where(item => item.Key is >= 1 and <= 3 && item.Value is not null)
            .ToDictionary(item => item.Key, item => ValidateBands(item.Value));
        return this with { Count = Math.Clamp(Count, 1, 3), Bands = ValidateBands(Bands), SavedBands = saved };
    }

    private static RingBand[] ValidateBands(RingBand[]? values)
    {
        var bands = Defaults();
        for (int i = 0; i < bands.Length && i < (values?.Length ?? 0); i++)
            bands[i] = values![i]?.Validate() ?? bands[i];
        return bands;
    }

    public RingLayout SwitchCount(int count)
    {
        count = Math.Clamp(count, 1, 3);
        if (count == Count) return this;
        var saved = new Dictionary<int, RingBand[]>(SavedBands) { [Count] = Bands };
        if (!saved.Remove(count, out var next)) next = Defaults();
        return this with { Count = count, Bands = next, SavedBands = saved };
    }

    public static RingBand[] Defaults() =>
    [
        new(QuotaPeriod.FiveHours, ArtWidth / 2, ArtHeight / 2, 12.5),
        new(QuotaPeriod.Weekly, ArtWidth / 2, ArtHeight / 2, 8.25),
        new(QuotaPeriod.Monthly, ArtWidth / 2, ArtHeight / 2, 4)
    ];

    public static string Name(int count) => count switch { 1 => "单环", 3 => "三环", _ => "双环" };
    public static double Coordinate(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    public RailMetric? Metric(RailGroup? group, int index) => ChooseMetric(group, Bands[index].Period, index);

    internal static RailMetric? ChooseMetric(RailGroup? group, QuotaPeriod period, int index)
    {
        if (group is null) return null;
        if (period == QuotaPeriod.Unspecified) return group.Metrics.ElementAtOrDefault(index);
        return group.Metrics.FirstOrDefault(metric => metric.Period == period) ??
            (index == 0 && period == QuotaPeriod.FiveHours && group.Metrics.All(metric => metric.Period == QuotaPeriod.Other)
                ? group.Metrics.FirstOrDefault() : null);
    }
}

internal enum RingLocation { Taskbar, Desktop }

internal sealed record RingPosition(RingLocation Location, double X, double Y)
{
    public static readonly RingPosition DesktopCorner = new(RingLocation.Desktop, 0.03, 0.97);

    public RingPosition Validate() => this with
    {
        Location = Enum.IsDefined(Location) ? Location : RingLocation.Taskbar,
        X = RingLayout.Coordinate(X, 0, 1, 0),
        Y = RingLayout.Coordinate(Y, 0, 1, 0.95)
    };
}
