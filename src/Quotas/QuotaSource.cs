using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace QuotaRail;

internal sealed class SourceException(string message, ConnectionState state = ConnectionState.Error,
    DateTimeOffset? retryNotBefore = null) : Exception(message)
{
    public ConnectionState State { get; } = state;
    public DateTimeOffset? RetryNotBefore { get; } = retryNotBefore;
}

internal static class QuotaSource
{
    public static QuotaReading Read(Account account, CancellationToken cancellation)
    {
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (account.FilePath.Length > 0) return ReadSnapshot(account);
            if (account.Provider == "claude")
                return Storage.Read<QuotaReading>(Storage.ClaudePath) ??
                    throw new SourceException("等待 Claude Code 状态栏采集首个额度读数。", ConnectionState.NeedsSetup);
            if (account.Provider == "codex") return ReadCodex(cancellation);
            throw new SourceException("请在服务连接中选择本地 JSON 快照。", ConnectionState.NeedsSetup);
        }
        catch (JsonException) { throw new SourceException("本地额度文件的 JSON 格式无法识别。"); }
        catch (UnauthorizedAccessException) { throw new SourceException("Windows 拒绝读取额度来源。"); }
        catch (CryptographicException) { throw new SourceException("此额度缓存无法用当前 Windows 账户解密。"); }
        catch (IOException) { throw new SourceException("无法读取额度文件，请检查本地路径与权限。"); }
    }

    private static QuotaReading ReadSnapshot(Account account)
    {
        var path = Storage.LocalPath(account.FilePath);
        var bytes = Storage.ReadFile(path, 512 * 1024) ??
            throw new SourceException("额度文件尚未生成。", ConnectionState.NeedsSetup);
        ReadOnlyMemory<byte> data = bytes;
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) data = data[3..];
        using var json = JsonDocument.Parse(data);
        var root = json.RootElement;
        var observed = root.At("observedAt").Time() ?? new DateTimeOffset(File.GetLastWriteTimeUtc(path));
        var now = DateTimeOffset.UtcNow;
        if (observed > now) observed = now;
        string format = root.At("windows").ValueKind == JsonValueKind.Array ? "custom" : account.Provider;
        var payload = format == "codex" && root.At("result").ValueKind == JsonValueKind.Object ? root.At("result") : root;
        var windows = UsageParser.Parse(format, payload, observed, account.Fields);
        if (windows.Length == 0) throw new SourceException("文件里未找到额度窗口，请检查格式或字段映射。");
        return new(observed, windows);
    }

    private static QuotaReading ReadCodex(CancellationToken cancellation)
    {
        string home = Environment.GetEnvironmentVariable("CODEX_HOME") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        var sessions = Storage.LocalPath(Path.Combine(home, "sessions"));
        var now = DateTimeOffset.Now;
        var candidates = new List<(string Path, DateTime Modified)>();
        for (int day = 0; day < 8; day++)
        {
            cancellation.ThrowIfCancellationRequested();
            var date = now.AddDays(-day);
            string dir = Storage.LocalPath(Path.Combine(sessions, $"{date:yyyy}", $"{date:MM}", $"{date:dd}"));
            if (!Directory.Exists(dir)) continue;
            candidates.AddRange(Directory.EnumerateFiles(dir, "rollout-*.jsonl")
                .Select(file => (Storage.LocalPath(file), File.GetLastWriteTimeUtc(file))));
        }
        QuotaReading? latest = null;
        foreach (var candidate in candidates.OrderByDescending(item => item.Modified).Take(12))
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var sample = ReadCodexTail(candidate.Path, candidate.Modified, cancellation);
                if (sample is not null && (latest is null || sample.ObservedAt > latest.ObservedAt)) latest = sample;
            }
            catch (FileNotFoundException) { }
        }
        return latest ?? throw new SourceException("未找到 Codex 本地额度记录。使用 Codex 后刷新，或选择 JSON 快照。", ConnectionState.NeedsSetup);
    }

    private static QuotaReading? ReadCodexTail(string path, DateTimeOffset modified, CancellationToken cancellation)
    {
        using var file = Storage.OpenLocal(path);
        long start = Math.Max(0, file.Length - 384 * 1024);
        file.Position = start;
        using var reader = new StreamReader(file, Encoding.UTF8);
        if (start != 0) reader.ReadLine();
        QuotaReading? latest = null;
        int scanned = 0;
        while (reader.ReadLine() is string line && scanned < 512 * 1024)
        {
            cancellation.ThrowIfCancellationRequested();
            scanned += line.Length;
            if (!line.Contains("\"token_count\"", StringComparison.Ordinal) || !line.Contains("\"rate_limits\"", StringComparison.Ordinal)) continue;
            var candidate = ReadCodexEvent(line, modified);
            if (candidate is not null && (latest is null || candidate.ObservedAt >= latest.ObservedAt)) latest = candidate;
        }
        return latest;
    }

    internal static QuotaReading? ReadCodexEvent(string line, DateTimeOffset modified)
    {
        try
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            var payload = root.At("payload");
            if (root.At("type").String() != "event_msg" || payload.At("type").String() != "token_count") return null;
            var sample = payload.At("rate_limits");
            var windows = new List<QuotaWindow>(2);
            Add("primary", "主要窗口");
            Add("secondary", "次要窗口");
            return windows.Count == 0 ? null : new(root.At("timestamp").Time() ?? modified, [.. windows]);

            void Add(string key, string label)
            {
                var window = sample.At(key);
                if (window.At("used_percent").Number() is not double used) return;
                var duration = window.At("window_minutes").Number() ?? window.At("window_duration_mins").Number();
                var period = duration switch { 300 => QuotaPeriod.FiveHours, 10080 => QuotaPeriod.Weekly, 43200 => QuotaPeriod.Monthly, _ => QuotaPeriod.Other };
                if (period != QuotaPeriod.Other) label = QuotaWindow.CycleLabel(period);
                windows.Add(new(label, Math.Clamp(used, 0, 100), window.At("resets_at").Time(), Period: period));
            }
        }
        catch (JsonException) { return null; }
    }

}
