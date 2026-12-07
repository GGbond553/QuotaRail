using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;

namespace QuotaRail;

internal sealed class QuotaMonitor : IDisposable
{
    private readonly SemaphoreSlim _concurrency = new(4);
    private readonly Dictionary<Guid, CancellationTokenSource> _requests = [];
    private Dictionary<Guid, AccountView> _entries = [];
    private readonly bool _demo;
    private bool _disposed;

    public event Action? Changed;
    public Preferences Preferences { get; private set; }
    public AccountView[] Views => Preferences.Accounts.Select(account => _entries[account.Id]).ToArray();

    private sealed record CacheEntry(Account Account, QuotaReading Reading);

    public QuotaMonitor(Preferences preferences, bool demo)
    {
        _demo = demo;
        Preferences = preferences;
        if (demo)
        {
            AddDemo();
            return;
        }
        try
        {
            foreach (var item in Storage.Read<CacheEntry[]>(Storage.CachePath) ?? [])
            {
                if (item?.Account is not Account account || item.Reading?.Windows is not { Length: > 0 }) continue;
                _entries[account.Id] = Blank(account) with { Reading = item.Reading };
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or CryptographicException) { }
        Apply(preferences);
    }

    public void Apply(Preferences preferences, Guid? forget = null)
    {
        var next = new Dictionary<Guid, AccountView>();
        bool cacheChanged = false;
        foreach (var account in preferences.Accounts)
        {
            _entries.TryGetValue(account.Id, out var existing);
            if (existing is not null && existing.Account.SameConnection(account) && forget != account.Id)
            {
                var state = !account.Enabled ? ConnectionState.Disabled : existing.State == ConnectionState.Disabled ? ConnectionState.Pending : existing.State;
                next[account.Id] = existing with
                {
                    Account = account, State = state, Refreshing = account.Enabled && existing.Refreshing,
                    Due = account.Enabled && (existing.State == ConnectionState.Disabled ||
                        (Preferences.RefreshMinutes != preferences.RefreshMinutes && account.Provider != "claude"))
                        ? DateTimeOffset.MinValue : existing.Due
                };
                if (!account.Enabled) Cancel(account.Id);
            }
            else
            {
                Cancel(account.Id);
                next[account.Id] = Blank(account);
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

    public void Refresh(bool force = false)
    {
        if (_disposed || _demo) return;
        var now = DateTimeOffset.UtcNow;
        var pending = new List<(AccountView Row, CancellationTokenSource Request)>();
        foreach (var row in Views)
        {
            var account = row.Account;
            if (!account.Enabled || row.Refreshing || (!force && row.Due > now)) continue;
            var request = new CancellationTokenSource();
            _requests[account.Id] = request;
            _entries[account.Id] = row with { Refreshing = true };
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
                try { return QuotaSource.Read(account, request.Token); }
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
        var now = DateTimeOffset.UtcNow;
        var due = account.Provider == "claude" && account.FilePath.Length == 0 ? now.AddSeconds(10) : now.AddMinutes(Preferences.RefreshMinutes);
        if (reading is not null && account.Provider != "claude")
        {
            var firstReset = reading.Windows.Where(window => window.ResetsAt > now).Select(window => window.ResetsAt).Min();
            if (firstReset is DateTimeOffset reset && reset.AddSeconds(5) < due) due = reset.AddSeconds(5);
        }

        var next = row with
        {
            Reading = reading ?? row.Reading,
            State = failure?.State ?? (reading is null ? ConnectionState.Error : ConnectionState.Ready),
            Message = failure?.Message ?? "",
            Due = due,
            Refreshing = false
        };
        _entries[account.Id] = next;
        bool changedReading = reading is not null && (row.Reading is null || row.Reading.ObservedAt != reading.ObservedAt);
        if (changedReading) SaveCache();
        Changed?.Invoke();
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
                .Select(view => new CacheEntry(view.Account, view.Reading!)).ToArray();
            Storage.Write(Storage.CachePath, cache);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException) { }
    }

    private static AccountView Blank(Account account) => new(
        account, null, account.Enabled ? ConnectionState.Pending : ConnectionState.Disabled, "", DateTimeOffset.MinValue, false);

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
    }
}
