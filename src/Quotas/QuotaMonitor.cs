using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace QuotaRail;

internal sealed class QuotaMonitor : IDisposable
{
    private readonly SemaphoreSlim _concurrency = new(4);
    private readonly UpstreamQuotaSource _upstream;
    private readonly TimeProvider _clock;
    private readonly string _cachePath;
    private readonly Dictionary<Guid, CancellationTokenSource> _requests = [];
    private Dictionary<Guid, AccountView> _entries = [];
    private readonly bool _demo;
    private bool _disposed;

    public event Action? Changed;
    public Preferences Preferences { get; private set; }
    public AccountView[] Views => Preferences.Accounts.Select(account => _entries[account.Id]).ToArray();

    private sealed record CacheEntry(Account Account, QuotaReading Reading, string? KeyHash = null);

    public QuotaMonitor(Preferences preferences, bool demo, UpstreamQuotaSource? upstream = null,
        TimeProvider? clock = null, string? cachePath = null)
    {
        _demo = demo;
        _upstream = upstream ?? new();
        _clock = clock ?? TimeProvider.System;
        _cachePath = cachePath ?? Storage.CachePath;
        Preferences = preferences;
        if (demo)
        {
            AddDemo();
            return;
        }
        try
        {
            var accounts = preferences.Accounts.ToDictionary(account => account.Id);
            foreach (var item in Storage.Read<CacheEntry[]>(_cachePath) ?? [])
            {
                if (item?.Account is not Account cached || item.Reading?.Windows is not { Length: > 0 } ||
                    !accounts.TryGetValue(cached.Id, out var account) || !cached.SameConnection(WithoutKey(account)) ||
                    item.KeyHash != KeyHash(account)) continue;
                var cachedRow = Blank(account, _clock.GetUtcNow());
                _entries[account.Id] = cachedRow with
                {
                    Reading = item.Reading, State = account.Upstream is { Scheduled: false } && account.Enabled ? ConnectionState.Ready : cachedRow.State
                };
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or CryptographicException) { }
        Apply(preferences);
    }

    public void Apply(Preferences preferences, Guid? forget = null)
    {
        var next = new Dictionary<Guid, AccountView>();
        var now = _clock.GetUtcNow();
        bool cacheChanged = false;
        foreach (var account in preferences.Accounts)
        {
            _entries.TryGetValue(account.Id, out var existing);
            if (existing is not null && existing.Account.SameConnection(account) && forget != account.Id)
            {
                var state = !account.Enabled ? ConnectionState.Disabled : existing.State == ConnectionState.Disabled ? ConnectionState.Pending : existing.State;
                bool stop = !account.Enabled || existing.Account.Upstream is { Scheduled: true } && account.Upstream is { Scheduled: false };
                if (stop) Cancel(account.Id);
                bool intervalChanged = account.Upstream is null
                    ? Preferences.RefreshMinutes != preferences.RefreshMinutes && account.Provider != "claude"
                    : existing.Account.Upstream?.Scheduled != account.Upstream.Scheduled ||
                        existing.Account.Upstream?.IntervalMinutes != account.Upstream.IntervalMinutes;
                var due = existing.Due;
                if (account.Enabled && (existing.State == ConnectionState.Disabled || intervalChanged))
                {
                    due = InitialDue(account, now);
                    if (existing.RetryNotBefore is DateTimeOffset retry && retry > due) due = retry;
                }
                next[account.Id] = existing with
                {
                    Account = account, State = state, Refreshing = !stop && existing.Refreshing, Due = due
                };
            }
            else
            {
                Cancel(account.Id);
                next[account.Id] = Blank(account, now);
                cacheChanged |= existing?.Reading is not null;
            }
        }
        foreach (Guid id in _entries.Keys.Except(next.Keys))
        {
            Cancel(id);
            cacheChanged |= _entries[id].Reading is not null;
        }
        _entries = next;
        Preferences = preferences;
        if (cacheChanged) SaveCache();
        Changed?.Invoke();
    }

    public void Refresh(bool force = false) => Queue(force, null);

    public void QueryUpstream(Guid id) => Queue(false, id);

    public Task<QuotaReading> TestAsync(Account account, CancellationToken token) => _demo
        ? Task.FromException<QuotaReading>(new SourceException("模拟模式使用示例额度。"))
        : Task.Run(() => ReadAsync(account, token), token);

    private Task<QuotaReading> ReadAsync(Account account, CancellationToken token) => account.Upstream is null
        ? Task.FromResult(QuotaSource.Read(account, token)) : _upstream.ReadAsync(account, token);

    private void Queue(bool forceLocal, Guid? manualUpstream)
    {
        if (_disposed || _demo) return;
        var now = _clock.GetUtcNow();
        var pending = new List<(AccountView Row, CancellationTokenSource Request)>();
        foreach (var row in Views)
        {
            var account = row.Account;
            if (!row.CanRefresh(now, forceLocal, manualUpstream)) continue;
            var request = new CancellationTokenSource();
            _requests[account.Id] = request;
            _entries[account.Id] = row with
            {
                Refreshing = true, LastRequestAt = account.Upstream is null ? row.LastRequestAt : now
            };
            pending.Add((row, request));
        }
        if (pending.Count == 0) return;
        Changed?.Invoke();
        foreach (var (row, request) in pending) _ = PollAsync(row.Account, request);
    }

    private async Task PollAsync(Account account, CancellationTokenSource request)
    {
        QuotaReading? reading = null;
        SourceException? failure = null;
        try
        {
            reading = await Task.Run(async () =>
            {
                await _concurrency.WaitAsync(request.Token).ConfigureAwait(false);
                try { return await ReadAsync(account, request.Token).ConfigureAwait(false); }
                finally { _concurrency.Release(); }
            });
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (SourceException error) { failure = error; }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            failure = new SourceException("无法完成额度读取，请检查连接设置。");
        }

        bool isCurrent = _requests.TryGetValue(account.Id, out var active) && active == request;
        request.Dispose();
        if (_disposed || !isCurrent) return;
        _requests.Remove(account.Id);

        var row = _entries[account.Id];
        var now = _clock.GetUtcNow();
        var due = NextDue(row.Account, reading, failure, Preferences.RefreshMinutes, now);
        var next = row with
        {
            Reading = reading ?? row.Reading,
            State = failure?.State ?? (reading is null ? ConnectionState.Error : ConnectionState.Ready),
            Message = failure?.Message ?? "",
            Due = due,
            Refreshing = false,
            RetryNotBefore = failure?.RetryNotBefore
        };
        _entries[account.Id] = next;
        bool changedReading = reading is not null && (row.Reading is null || row.Reading.ObservedAt != reading.ObservedAt);
        if (changedReading) SaveCache();
        Changed?.Invoke();
    }

    internal static DateTimeOffset NextDue(Account account, QuotaReading? reading, SourceException? failure,
        int localIntervalMinutes, DateTimeOffset now)
    {
        if (account.Upstream is not null)
        {
            var next = failure?.State == ConnectionState.NeedsSetup ? DateTimeOffset.MaxValue : InitialDue(account, now);
            return failure?.RetryNotBefore is DateTimeOffset retry && retry > next ? retry : next;
        }
        if (account.Provider == "claude") return account.FilePath.Length == 0 ? now.AddSeconds(10) : now.AddMinutes(localIntervalMinutes);
        var due = now.AddMinutes(localIntervalMinutes);
        var reset = reading?.Windows.Where(window => window.ResetsAt > now).Select(window => window.ResetsAt).Min();
        return reset is DateTimeOffset time && time.AddSeconds(5) < due ? time.AddSeconds(5) : due;
    }

    private void Cancel(Guid id)
    {
        if (_requests.Remove(id, out var request)) request.Cancel();
    }

    private void SaveCache()
    {
        if (_demo) return;
        try
        {
            var cache = _entries.Values.Where(view => view.Reading is not null)
                .Select(view => new CacheEntry(WithoutKey(view.Account), view.Reading!, KeyHash(view.Account))).ToArray();
            Storage.Write(_cachePath, cache);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException) { }
    }

    private static Account WithoutKey(Account account) => account.Upstream is null
        ? account : account with { Upstream = account.Upstream with { ApiKey = "" } };

    private static string? KeyHash(Account account)
    {
        if (account.Upstream?.ApiKey is not { Length: > 0 } key) return null;
        var bytes = Encoding.UTF8.GetBytes(key);
        try { return Convert.ToHexString(SHA256.HashData(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static DateTimeOffset InitialDue(Account account, DateTimeOffset now)
    {
        if (account.Upstream is null) return DateTimeOffset.MinValue;
        return account.Upstream.Scheduled ? now.AddMinutes(account.Upstream.IntervalMinutes) : DateTimeOffset.MaxValue;
    }

    private static AccountView Blank(Account account, DateTimeOffset now) => new(
        account, null, account.Enabled ? ConnectionState.Pending : ConnectionState.Disabled, "", InitialDue(account, now), false);

    private void AddDemo()
    {
        var now = DateTimeOffset.UtcNow;
        var display = new (string Provider, QuotaWindow[] Windows, int Age)[]
        {
            ("go", [new("5 小时", 24, now.AddMinutes(112), Period: QuotaPeriod.FiveHours),
                new("每周", 48, now.AddDays(2).AddHours(7), Period: QuotaPeriod.Weekly),
                new("每月", 64, now.AddDays(18).AddHours(4), Period: QuotaPeriod.Monthly)], 0),
            ("codex", [new("5 小时", 28, now.AddMinutes(94)), new("7 天", 37, now.AddDays(3).AddHours(4))], 0),
            ("claude", [new("5 小时", 64, now.AddMinutes(46)), new("7 天", 35, now.AddDays(4).AddHours(6))], 3),
            ("zhipu", [new("模型用量 · 5 小时", 12, now.AddMinutes(184)), new("模型用量 · 1 周", 39, now.AddDays(6))], 67)
        };
        var accounts = display.Select(item => new Account { Provider = item.Provider }).ToArray();
        for (int i = 0; i < accounts.Length; i++)
        {
            var (provider, windows, age) = display[i];
            var state = provider == "zhipu" ? ConnectionState.Error : ConnectionState.Ready;
            var message = provider == "zhipu" ? "额度服务暂时不可用。" : "";
            _entries[accounts[i].Id] = new(accounts[i], new(now.AddMinutes(-age), windows), state, message, now.AddMinutes(3), false);
        }
        Preferences = Preferences with { Accounts = accounts, ShowUsed = true };
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var request in _requests.Values) request.Cancel();
        _requests.Clear();
        _upstream.Dispose();
    }
}
