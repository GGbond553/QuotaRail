using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace QuotaRail;

internal static class UsageParser
{
    public static QuotaWindow[] Parse(string provider, JsonElement root, DateTimeOffset now, string fields) =>
        provider switch
        {
            "codex" => Codex(root),
            "claude" => Claude(root),
            "go" => OpenCode(root),
            "zhipu" or "zai" => Glm(root),
            "minimax" => MiniMax(root, now),
            "mimo" => MiMo(root),
            "router" => OpenRouter(root),
            "custom" => Custom(root, fields),
            _ => []
        };

    private static QuotaWindow[] Codex(JsonElement result)
    {
        var windows = new List<QuotaWindow>();
        var byLimit = result.At("rateLimitsByLimitId");
        if (byLimit.ValueKind == JsonValueKind.Object)
        {
            var entries = byLimit.EnumerateObject().OrderBy(entry => entry.Name == "codex" ? 0 : 1);
            foreach (var entry in entries)
            {
                var label = entry.Name == "codex" ? "" : (entry.Value.At("limitName").String() ?? entry.Name) + " · ";
                AddCodexWindows(windows, entry.Value, label);
            }
        }
        if (windows.Count == 0) AddCodexWindows(windows, result.At("rateLimits"), "");
        return windows.Distinct().Take(24).ToArray();
    }

    private static void AddCodexWindows(List<QuotaWindow> windows, JsonElement group, string prefix)
    {
        Add(windows, group.At("primary"), "主要窗口");
        Add(windows, group.At("secondary"), "次要窗口");

        void Add(List<QuotaWindow> target, JsonElement item, string fallback)
        {
            double? duration = item.At("windowDurationMins").Number();
            AddPercent(target, prefix + Period(duration, fallback), item.At("usedPercent").Number(), item.At("resetsAt").Time(),
                duration switch { 300 => QuotaPeriod.FiveHours, 10080 => QuotaPeriod.Weekly, 43200 => QuotaPeriod.Monthly, _ => QuotaPeriod.Other });
        }
    }

    public static QuotaWindow[] Claude(JsonElement root)
    {
        var windows = new List<QuotaWindow>();
        var limits = root.At("rate_limits");
        foreach (var (key, label) in new[] { ("five_hour", "5 小时"), ("seven_day", "7 天") })
        {
            var limit = limits.At(key);
            AddPercent(windows, label, limit.At("used_percentage").Number(), limit.At("resets_at").Time());
        }
        return [.. windows];
    }

    private static QuotaWindow[] OpenCode(JsonElement root)
    {
        var windows = new List<QuotaWindow>(3);
        var usage = root.At("usage");
        foreach (var (key, label, period) in new[]
        {
            ("rolling", "5 小时", QuotaPeriod.FiveHours), ("weekly", "每周", QuotaPeriod.Weekly), ("monthly", "每月", QuotaPeriod.Monthly)
        })
        {
            var item = usage.At(key);
            var percent = item.At("percent").Number();
            if (percent is not (>= 0 and <= 100))
                throw new SourceException(L.T($"OpenCode Go 返回的{QuotaWindow.CycleLabel(period)}数据不完整，等待下次刷新。",
                    $"The OpenCode Go {L.QuotaLabel(QuotaWindow.CycleLabel(period))} snapshot is incomplete."));
            bool limited = item.At("status").String() is "rate-limited" or "limited" or "exhausted";
            windows.Add(new(label, percent, item.At("resetsAt").Time(), Period: period, Limited: limited));
        }
        return [.. windows];
    }

    private static QuotaWindow[] Glm(JsonElement root)
    {
        var windows = new List<QuotaWindow>();
        foreach (var item in root.At("data").At("limits").Items())
        {
            var kind = item.At("type").String();
            var duration = item.At("number").Number();
            var unit = item.At("unit").Number();
            string label = kind switch
            {
                "TIME_LIMIT" => "MCP 调用",
                "CREDIT_LIMIT" => "套餐积分",
                "TOKENS_LIMIT" => "模型用量",
                _ => "套餐额度"
            };
            if (duration is double amount && amount > 0)
            {
                string? caption = unit switch { 3 => $"{amount:0} 小时", 5 => $"{amount:0} 月", 6 => $"{amount:0} 周", _ => null };
                if (caption is not null) label += $" · {caption}";
            }
            var percent = item.At("percentage").Number() ?? Ratio(item.At("currentValue").Number(), item.At("usage").Number());
            var period = kind == "TIME_LIMIT" ? QuotaPeriod.Other : (unit, duration) switch
            {
                (3, 5) => QuotaPeriod.FiveHours,
                (5, 1) => QuotaPeriod.Monthly,
                (6, 1) => QuotaPeriod.Weekly,
                _ => QuotaPeriod.Other
            };
            AddPercent(windows, label, percent, item.At("nextResetTime").Time(), period);
        }
        return windows.Distinct().Take(24).ToArray();
    }

    private static QuotaWindow[] MiniMax(JsonElement root, DateTimeOffset now)
    {
        var windows = new List<QuotaWindow>();
        foreach (var model in root.At("model_remains").Items())
        {
            var modelName = model.At("model_name").String();
            var prefix = string.IsNullOrWhiteSpace(modelName) ? "" : modelName + " · ";
            AddWindow("current_interval", "end_time", "remains_time", "5 小时");
            AddWindow("current_weekly", "weekly_end_time", "weekly_remains_time", "7 天");

            void AddWindow(string field, string end, string duration, string label)
            {
                double? remaining = model.At(field + "_remaining_percent").Number();
                var total = model.At(field + "_total_count").Number();
                remaining ??= Ratio(model.At(field + "_remain_count").Number(), total);
                remaining ??= Ratio(model.At(field + "_remaining_count").Number(), total);
                // In the legacy MiniMax response, *_usage_count is the unused count.
                remaining ??= Ratio(model.At(field + "_usage_count").Number(), total);
                DateTimeOffset? reset = model.At(end).Time();
                var durationMs = model.At(duration).Number();
                if (reset is null && durationMs is > 0 and < 691_200_000) reset = now.AddMilliseconds(durationMs.Value);
                AddPercent(windows, prefix + label, 100 - remaining, reset, QuotaWindow.ReadPeriod(label));
            }
        }
        return windows.Distinct().Take(24).ToArray();
    }

    private static QuotaWindow[] MiMo(JsonElement root)
    {
        var quota = root.At("quota");
        var total = quota.At("total_credits").Number();
        var percent = Ratio(quota.At("used_credits").Number(), total) ?? (100 - Ratio(quota.At("remaining_credits").Number(), total));
        return percent is double used ? [new("套餐积分 · 账期", Math.Clamp(used, 0, 100), root.At("period").At("end_at").Time())] : [];
    }

    private static QuotaWindow[] OpenRouter(JsonElement root)
    {
        var data = root.At("data");
        var total = data.At("limit").Number();
        var remaining = Ratio(data.At("limit_remaining").Number(), total);
        if (remaining is double percent)
        {
            var period = QuotaWindow.ReadPeriod(data.At("limit_reset").String() ?? "");
            return [new("密钥消费上限", Math.Clamp(100 - percent, 0, 100), data.At("resets_at").Time(), Period: period)];
        }
        if (data.At("usage").Number() is double amount) return [new("累计消费", null, null, amount, "USD")];
        return [];
    }

    private static QuotaWindow[] Custom(JsonElement root, string fields)
    {
        var windows = new List<QuotaWindow>();
        foreach (var field in ParseFields(fields))
        {
            var value = Resolve(root, field[1]).Number();
            var time = field[2].Length > 0 ? Resolve(root, field[2]).Time() : null;
            AddPercent(windows, field[0], field.Length == 4 && field[3] == "remaining" ? 100 - value : value, time);
        }
        if (!string.IsNullOrWhiteSpace(fields)) return [.. windows];

        foreach (var item in root.At("windows").Items().Take(24))
        {
            var value = item.At("usedPercent").Number() ?? (100 - item.At("remainingPercent").Number()) ??
                Ratio(item.At("used").Number(), item.At("total").Number());
            var label = item.At("label").String() ?? "额度";
            var reset = item.At("resetsAt").Time();
            if (value is null && item.At("amount").Number() is double amount)
                windows.Add(new QuotaWindow(LimitLabel(label), null, reset, amount, LimitLabel(item.At("unit").String() ?? "", 12)));
            else
                AddPercent(windows, label, value, reset, QuotaWindow.ReadPeriod(item.At("period").String() ?? label));
        }
        return [.. windows];
    }

    private static readonly Regex PathPattern = new(@"^\$(?:\.[\p{L}\p{N}_-]+|\[\d{1,5}\])*$", RegexOptions.CultureInvariant);
    private static readonly Regex PathParts = new(@"\.(?<name>[\p{L}\p{N}_-]+)|\[(?<index>\d{1,5})\]", RegexOptions.CultureInvariant);

    public static string[][] ParseFields(string text)
    {
        if (text.Length > 6_000) throw new SourceException("映射内容过长。", ConnectionState.NeedsSetup);
        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length > 24) throw new SourceException("最多可以映射 24 个额度窗口。", ConnectionState.NeedsSetup);
        var result = new List<string[]>();
        foreach (var line in lines)
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length is < 3 or > 4 || parts[0].Length == 0 || !PathPattern.IsMatch(parts[1]) ||
                (parts[2].Length != 0 && !PathPattern.IsMatch(parts[2])) ||
                (parts.Length == 4 && parts[3] is not ("used" or "remaining")))
                throw new SourceException(L.T($"第 {result.Count + 1} 行映射格式无效。", $"Invalid mapping format on line {result.Count + 1}."), ConnectionState.NeedsSetup);
            result.Add(parts);
        }
        return [.. result];
    }

    private static JsonElement Resolve(JsonElement root, string path)
    {
        foreach (Match part in PathParts.Matches(path))
        {
            if (part.Groups["name"].Success) root = root.At(part.Groups["name"].Value);
            else if (root.ValueKind == JsonValueKind.Array && int.TryParse(part.Groups["index"].Value, out int index) && index < root.GetArrayLength())
                root = root[index];
            else return default;
        }
        return root;
    }

    private static string Period(double? duration, string fallback) => duration switch
    {
        >= 1440 when duration % 1440 == 0 => $"{duration / 1440:0} 天",
        >= 60 when duration % 60 == 0 => $"{duration / 60:0} 小时",
        > 0 => $"{duration:0} 分钟",
        _ => fallback
    };

    private static double? Ratio(double? amount, double? total) => total is > 0 && amount is double n ? 100 * (n / total) : null;

    private static void AddPercent(List<QuotaWindow> windows, string label, double? value, DateTimeOffset? reset,
        QuotaPeriod period = QuotaPeriod.Unspecified)
    {
        if (value is double percent && double.IsFinite(percent))
            windows.Add(new(LimitLabel(label), Math.Clamp(percent, 0, 100), reset, Period: period));
    }

    private static string LimitLabel(string text, int max = 72) => new(text.Where(character => !char.IsControl(character)).Take(max).ToArray());
}

internal static class JsonValues
{
    public static JsonElement At(this JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var property) ? property : default;

    public static IEnumerable<JsonElement> Items(this JsonElement value) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    public static string? String(this JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static double? Number(this JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number)) return number;
        if (double.TryParse(value.String(), NumberStyles.Float, CultureInfo.InvariantCulture, out double text) && double.IsFinite(text)) return text;
        return null;
    }

    public static DateTimeOffset? Time(this JsonElement value)
    {
        if (value.Number() is double number)
        {
            if (number is >= 100_000_000_000 and <= 253_402_300_799_999) return DateTimeOffset.FromUnixTimeMilliseconds((long)number);
            if (number is >= 100_000_000 and <= 99_999_999_999) return DateTimeOffset.FromUnixTimeSeconds((long)number);
            return null;
        }
        return DateTimeOffset.TryParse(value.String(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;
    }
}
