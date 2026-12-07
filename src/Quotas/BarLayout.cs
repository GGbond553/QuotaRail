namespace QuotaRail;

internal enum WidgetStyle { Rings, Bars }

internal sealed record BarBand(QuotaPeriod Period, double X, double Y, double Length, double Thickness, string Fill = "", string Track = "")
{
    public BarBand Validate()
    {
        double length = RingLayout.Coordinate(Length, 34, 220, 94);
        double thickness = RingLayout.Coordinate(Thickness, 2, 16, 5);
        return this with
        {
            Period = RingLayout.Periods.Contains(Period) ? Period : QuotaPeriod.Unspecified,
            X = RingLayout.Coordinate(X, 0, BarLayout.ArtWidth - length, 0),
            Y = RingLayout.Coordinate(Y, 0, BarLayout.ArtHeight - BarLayout.CaptionHeight - thickness, 0),
            Length = length,
            Thickness = thickness,
            Fill = Hex(Fill) ? Fill.ToUpperInvariant() : "",
            Track = Hex(Track) ? Track.ToUpperInvariant() : ""
        };
    }

    public static bool Hex(string? value) => value is { Length: 7 } && value[0] == '#' && value.AsSpan(1).IndexOfAnyExcept("0123456789ABCDEFabcdef") < 0;
}

internal sealed record BarLayout
{
    public const double ArtWidth = 262;
    public const double ArtHeight = 75;
    public const double CaptionHeight = 16;
    public int Count { get; init; } = 2;
    public bool ShowLabel { get; init; } = true;
    public bool ShowValue { get; init; } = true;
    public bool Rounded { get; init; } = true;
    public BarBand[] Bands { get; init; } = Defaults(2);
    public Dictionary<int, BarBand[]> Saved { get; init; } = [];

    public BarLayout Validate()
    {
        int count = Math.Clamp(Count, 1, 3);
        return this with
        {
            Count = count, Bands = ValidateBands(Bands, count),
            Saved = (Saved ?? []).Where(item => item.Key is >= 1 and <= 3)
                .ToDictionary(item => item.Key, item => ValidateBands(item.Value, item.Key))
        };
    }

    public BarLayout SwitchCount(int count)
    {
        count = Math.Clamp(count, 1, 3);
        if (count == Count) return this;
        var saved = new Dictionary<int, BarBand[]>(Saved) { [Count] = Bands };
        if (!saved.Remove(count, out var next)) next = Defaults(count);
        return this with { Count = count, Bands = next, Saved = saved };
    }

    private static BarBand[] ValidateBands(BarBand[]? bands, int count)
    {
        var result = Defaults(count);
        for (int i = 0; bands is not null && i < Math.Min(count, bands.Length); i++)
            result[i] = bands[i]?.Validate() ?? result[i];
        return result;
    }

    public static BarBand[] Defaults(int count)
    {
        double length = count switch { 1 => 129, 3 => 74, _ => 91 };
        const double gap = 12;
        double start = (ArtWidth - ((length + gap) * count - gap)) / 2;
        return Enumerable.Range(0, count).Select(index =>
            new BarBand(RingLayout.Periods[index + 1], start + (length + gap) * index, 26, length, 5)).ToArray();
    }

    public RailMetric? Metric(RailGroup? group, int index) => RingLayout.ChooseMetric(group, Bands[index].Period, index);
}
