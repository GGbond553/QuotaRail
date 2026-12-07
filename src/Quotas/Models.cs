using System.Globalization;

namespace QuotaRail;

internal sealed record Account
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Provider { get; init; } = "codex";
    public string Alias { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public bool Pinned { get; init; } = true;
    public string FilePath { get; init; } = "";
    public string Fields { get; init; } = "";
    public UpstreamConnection? Upstream { get; init; }

    public ProviderDefinition Definition => ProviderCatalog.Find(Provider);
    public string DisplayName => string.IsNullOrWhiteSpace(Alias) ? L.T(Definition.Name) : Alias;
    public string RailName => string.IsNullOrWhiteSpace(Alias) ? L.T(Definition.ShortName) : Alias;

    public bool SameConnection(Account other) =>
        Provider == other.Provider && FilePath == other.FilePath && Fields == other.Fields &&
        Upstream?.WithoutSchedule() == other.Upstream?.WithoutSchedule();
}

internal sealed record UpstreamConnection
{
    public const int MaximumIntervalMinutes = 1440;
    public const int DefaultIntervalMinutes = 5;
    public string ApiKey { get; init; } = "";
    public string Url { get; init; } = "";
    public string CodexPath { get; init; } = "";
    public bool International { get; init; }
    public bool ScheduleEnabled { get; init; }
    public int IntervalMinutes { get; init; } = DefaultIntervalMinutes;

    private bool ValidInterval => IntervalMinutes is >= 1 and <= MaximumIntervalMinutes;
    public bool Scheduled => ScheduleEnabled && ValidInterval;
    public UpstreamConnection WithoutSchedule() => this with { ScheduleEnabled = false, IntervalMinutes = DefaultIntervalMinutes };
    public UpstreamConnection Validate() => this with
    {
        ApiKey = ApiKey?.Trim() ?? "", Url = Url?.Trim() ?? "", CodexPath = CodexPath?.Trim() ?? "",
        ScheduleEnabled = Scheduled, IntervalMinutes = ValidInterval ? IntervalMinutes : DefaultIntervalMinutes
    };

    public override string ToString() => nameof(UpstreamConnection);
}

internal enum QuotaPeriod { Unspecified, Other, FiveHours, Weekly, Monthly }

internal sealed record Preferences
{
    public int Version { get; init; } = 5;
    public bool ShowRail { get; init; } = true;
    // Older settings contain AllMonitors. A saved selection takes precedence.
    public bool AllMonitors { get; init; }
    public string[]? SelectedDisplays { get; init; }
    public bool ShowUsed { get; init; }
    public UiLanguage Language { get; init; }
    public WidgetStyle WidgetStyle { get; init; }
    public RingLayout Rings { get; init; } = new();
    public BarLayout Bars { get; init; } = new();
    public bool LockPosition { get; init; }
    public Dictionary<string, RingPosition> Positions { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Guid? FirstRailAccount { get; init; }
    public int RefreshMinutes { get; init; } = 1;
    public Account[] Accounts { get; init; } = [new Account()];

    public Preferences Validate() => this with
    {
        RefreshMinutes = Math.Clamp(RefreshMinutes, 1, 30),
        Version = 5,
        Language = Enum.IsDefined(Language) ? Language : UiLanguage.System,
        WidgetStyle = Enum.IsDefined(WidgetStyle) ? WidgetStyle : WidgetStyle.Rings,
        Rings = (Rings ?? new()).Validate(),
        Bars = (Bars ?? new()).Validate(),
        Positions = (Positions ?? []).Where(item => !string.IsNullOrWhiteSpace(item.Key) && item.Value is not null)
            .DistinctBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(item => item.Key, item => item.Value.Validate(), StringComparer.OrdinalIgnoreCase),
        SelectedDisplays = SelectedDisplays?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
        Accounts = (Accounts ?? []).Where(account => account is not null && account.Id != Guid.Empty &&
            ProviderCatalog.IsKnown(account.Provider) && account.Alias is not null && account.FilePath is not null &&
            account.Fields is not null).DistinctBy(account => account.Id)
            .Select(account => account with { Upstream = account.Upstream?.Validate() }).ToArray()
    };

    public bool ShowsOn(Display display) =>
        SelectedDisplays?.Contains(display.Id, StringComparer.OrdinalIgnoreCase) ?? (AllMonitors || display.Primary);
}

internal sealed record QuotaWindow(string Label, double? UsedPercent, DateTimeOffset? ResetsAt,
    double? Amount = null, string? Unit = null, QuotaPeriod Period = QuotaPeriod.Unspecified, bool Limited = false)
{
    public double? Remaining => 100 - UsedPercent;
    public QuotaPeriod Cycle => Period == QuotaPeriod.Unspecified ? ReadPeriod(Label) : Period;

    // Older quota caches only stored the human-readable name.
    public static QuotaPeriod ReadPeriod(string label) => label.Split(" · ")[^1].Trim().ToLowerInvariant() switch
    {
        "5 小时" or "5小时" or "5h" => QuotaPeriod.FiveHours,
        "7 天" or "7天" or "1 周" or "每周" or "本周" or "周" or "周额度" or "weekly" => QuotaPeriod.Weekly,
        "30 天" or "30天" or "1 月" or "每月" or "本月" or "月" or "月额度" or "monthly" => QuotaPeriod.Monthly,
        _ => QuotaPeriod.Other
    };

    public static string CycleLabel(QuotaPeriod period) => period switch
    {
        QuotaPeriod.FiveHours => "5 小时",
        QuotaPeriod.Weekly => "周额度",
        QuotaPeriod.Monthly => "月额度",
        _ => "额度"
    };

    public string Value(bool showUsed)
    {
        if (UsedPercent is double used)
        {
            double percent = showUsed ? used : 100 - used;
            return (percent is > 0 and < 1 ? "<1" : percent.ToString("0.#", CultureInfo.InvariantCulture)) + "%";
        }
        return Amount is double amount ? $"{amount:0.##} {Unit}".Trim() : "—";
    }

    public bool Expired(DateTimeOffset now) => ResetsAt is DateTimeOffset reset && reset <= now;

    public string? LimitState(DateTimeOffset now) => Expired(now) ? null : Limited ? "限流" : Remaining <= 0 ? "已用完" : null;

    public string CompactCountdown(DateTimeOffset now)
    {
        if (ResetsAt is not DateTimeOffset reset) return "—";
        var remaining = reset - now;
        if (remaining <= TimeSpan.Zero) return L.T("待更新");
        if (remaining.TotalDays >= 1) return L.T($"{remaining.Days}天{remaining.Hours}时", $"{remaining.Days}d {remaining.Hours}h");
        if (remaining.TotalHours >= 1) return L.T($"{remaining.Hours}时{remaining.Minutes:00}分", $"{remaining.Hours}h {remaining.Minutes:00}m");
        if (remaining.TotalMinutes >= 1) return L.T($"{remaining.Minutes}分{remaining.Seconds:00}秒", $"{remaining.Minutes}m {remaining.Seconds:00}s");
        return L.T($"{Math.Max(1, remaining.Seconds)}秒", $"{Math.Max(1, remaining.Seconds)}s");
    }

    public string Countdown(DateTimeOffset now)
    {
        if (L.English) return CompactCountdown(now);
        if (ResetsAt is not DateTimeOffset reset) return "";
        var remaining = reset - now;
        if (remaining <= TimeSpan.Zero) return "待更新";
        if (remaining.TotalDays >= 1) return $"{remaining.Days}天 {remaining.Hours}小时";
        if (remaining.TotalHours >= 1) return $"{remaining.Hours}小时 {remaining.Minutes:00}分";
        if (remaining.TotalMinutes >= 1) return $"{remaining.Minutes}分 {remaining.Seconds:00}秒";
        return $"{Math.Max(1, remaining.Seconds)}秒";
    }

    public string ResetTime(DateTimeOffset now)
    {
        if (ResetsAt is not DateTimeOffset reset) return L.T("重置时间未提供");
        var local = reset.LocalDateTime;
        return local.Date == now.LocalDateTime.Date ? L.T($"今天 {local:HH:mm}", $"today at {local:HH:mm}") : $"{local:M/d HH:mm}";
    }
}

internal sealed record QuotaReading(DateTimeOffset ObservedAt, QuotaWindow[] Windows);

internal enum ConnectionState { Pending, Ready, NeedsSetup, Error, Disabled }

internal sealed record AccountView(Account Account, QuotaReading? Reading, ConnectionState State,
    string Message, DateTimeOffset Due, bool Refreshing)
{
    public DateTimeOffset? LastRequestAt { get; init; }
    public DateTimeOffset? RetryNotBefore { get; init; }

    public bool CanRefresh(DateTimeOffset now, bool forceLocal, Guid? manualUpstream)
    {
        if (!Account.Enabled || Refreshing || RetryNotBefore > now) return false;
        if (manualUpstream is Guid id) return Account.Upstream is not null && Account.Id == id;
        if (Account.Upstream is null) return forceLocal || Due <= now;
        return !forceLocal && Account.Upstream.Scheduled && Due <= now;
    }

    public bool IsStale(DateTimeOffset now, int intervalMinutes) => Reading is not null &&
        (State != ConnectionState.Ready || (Account.Upstream is not { Scheduled: false } &&
            now - Reading.ObservedAt > TimeSpan.FromMinutes(Account.Upstream is { } upstream
                ? Math.Max(10, upstream.IntervalMinutes * 2) : Account.Provider == "claude" ? 30 : Math.Max(10, intervalMinutes * 2))));

    public string Status(DateTimeOffset now, int intervalMinutes)
    {
        if (State == ConnectionState.Disabled) return "已暂停";
        if (Account.Upstream is not null && Refreshing) return "正在查询…";
        if (IsStale(now, intervalMinutes)) return "缓存";
        if (Refreshing && Reading is null) return "读取中";
        return State switch
        {
            ConnectionState.Ready => "已连接",
            ConnectionState.Error => "读取失败",
            ConnectionState.NeedsSetup => "待连接",
            _ when Account.Upstream is { Scheduled: false } => "等待手动查询",
            _ => "等待刷新"
        };
    }
}

internal sealed record ProviderDefinition(string Key, string Name, string ShortName, string Mark, string Color)
{
    public string Connection => Key switch
    {
        "codex" => "本地 Codex 日志",
        "claude" => "本地 Claude 状态栏",
        _ => "本地 JSON 快照"
    };
}

internal static class ProviderCatalog
{
    public static readonly ProviderDefinition[] All =
    [
        new("codex", "OpenAI Codex", "Codex", "C", "#73E7C0"),
        new("claude", "Claude Code", "Claude", "A", "#F2A88E"),
        new("go", "OpenCode Go", "OpenCode Go", "G", "#B2DFC9"),
        new("zhipu", "智谱 GLM Coding Plan", "智谱 GLM", "Z", "#88C2FF"),
        new("zai", "Z.ai Coding Plan", "Z.ai", "Z", "#88C2FF"),
        new("minimax", "MiniMax M Plan", "MiniMax", "M", "#F3A6EB"),
        new("mimo", "小米 MiMo Token Plan", "MiMo", "M", "#FFC389"),
        new("router", "OpenRouter", "OpenRouter", "R", "#F0C978"),
        new("custom", "自定义 JSON", "JSON", "+", "#AFBDD1")
    ];

    public static bool IsKnown(string key) => All.Any(item => item.Key == key);
    public static ProviderDefinition Find(string key) => All.First(item => item.Key == key);
}
