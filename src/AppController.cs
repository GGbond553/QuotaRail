using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace QuotaRail;

internal sealed class AppController : IDisposable
{
    private readonly QuotaMonitor _monitor;
    private readonly DockController _dock;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(850) };
    private DashboardWindow? _dashboard;
    private Tray? _tray;
    private QuickMenu? _quickMenu;
    private bool _configInvalid;
    private bool _disposed;

    public bool Demo { get; }
    public Preferences Preferences => _monitor.Preferences;
    public AccountView[] Views => _monitor.Views;
    public string Placement => _tray is not null ? _dock.Placement : "";
    public string? ConfigMessage => _configInvalid ? L.T("配置无法读取或写入。请使用当前 Windows 用户和可写的本地文件夹。") : null;

    public AppController(bool demo, UiLanguage? previewLanguage = null)
    {
        Demo = demo;
        var preferences = new Preferences();
        if (!demo)
        {
            try { preferences = Storage.LoadPreferences(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or CryptographicException) { _configInvalid = true; }
        }
        if (previewLanguage is UiLanguage language) preferences = preferences with { Language = language };
        L.Apply(preferences.Language);
        _monitor = new QuotaMonitor(preferences, demo);
        _monitor.Changed += UpdatePresentations;
        _dock = new DockController(OpenQuickMenu, () => OpenDashboard(), SavePosition);
        _timer.Tick += (_, _) => Tick();
    }

    public void Start(bool background)
    {
        _tray = new Tray(this);
        _dock.WatchFocus(() => PresentRail(DateTimeOffset.UtcNow, foregroundChanged: true));
        _dock.WatchFullscreen();
        if (!background) OpenDashboard();
        Tick();
        _timer.Start();
    }

    public void OpenDashboard(DashboardPage page = DashboardPage.Overview)
    {
        if (_disposed) return;
        _dashboard ??= new DashboardWindow(this);
        _dashboard.Navigate(page);
        if (!_dashboard.IsVisible) _dashboard.Show();
        if (_dashboard.WindowState == WindowState.Minimized) _dashboard.WindowState = WindowState.Normal;
        _dashboard.Activate();
    }

    public void Refresh() => _monitor.Refresh(force: true);

    public void QueryUpstream(Guid accountId) => _monitor.QueryUpstream(accountId);

    public void OpenQuickMenu()
    {
        if (_disposed || !Native.GetCursorPos(out var point)) return;
        _dock.HideFlyout(immediate: true);
        _quickMenu ??= new QuickMenu(this);
        if (_quickMenu.Expanded) _quickMenu.Dismiss();
        else _quickMenu.OpenAtPointer(point);
    }

    public void ChangeDisplay(Func<Preferences, Preferences> edit)
    {
        try { SavePreferences(edit(Preferences)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        { MessageBox.Show(L.T("设置保存失败。请将程序放到可写的本地目录。"), "QuotaRail"); }
    }

    private void SavePosition(string id, RingPosition position) => ChangeDisplay(preferences =>
    {
        var positions = new Dictionary<string, RingPosition>(preferences.Positions, StringComparer.OrdinalIgnoreCase) { [id] = position };
        return preferences with { Positions = positions };
    });

    public void ToggleRail()
    {
        ChangeDisplay(preferences => preferences with { ShowRail = !preferences.ShowRail });
    }

    public void SavePreferences(Preferences preferences)
    {
        if (!Demo)
        {
            if (_configInvalid && File.Exists(Storage.PreferencesPath))
                File.Copy(Storage.LocalPath(Storage.PreferencesPath), Storage.PreferencesPath + $".{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.bak");
            Storage.Write(Storage.PreferencesPath, preferences);
        }
        _configInvalid = false;
        bool languageChanged = Preferences.Language != preferences.Language;
        if (languageChanged) L.Apply(preferences.Language);
        _monitor.Apply(preferences);
        _monitor.Refresh();
        _quickMenu?.Update();
        if (languageChanged)
        {
            _dock.ResetViews();
            _quickMenu?.Close();
            _quickMenu = null;
            if (_dashboard?.IsVisible == true) _dashboard.ApplyLanguage();
            UpdatePresentations();
        }
    }

    public Task<QuotaReading> TestAsync(Account account, CancellationToken cancellation) =>
        _monitor.TestAsync(account, cancellation);

    public void SaveAccount(Account account)
    {
        if (Demo) return;
        var previous = Preferences.Accounts.FirstOrDefault(item => item.Id == account.Id);
        var accounts = Preferences.Accounts.Select(item => item.Id == account.Id ? account : item).ToList();
        if (previous is null) accounts.Add(account);
        SavePreferences(Preferences with { Accounts = [.. accounts] });
    }

    public void RemoveAccount(Account account)
    {
        SavePreferences(Preferences with
        {
            Accounts = Preferences.Accounts.Where(item => item.Id != account.Id).ToArray(),
            FirstRailAccount = Preferences.FirstRailAccount == account.Id ? null : Preferences.FirstRailAccount
        });
    }

    public void Exit()
    {
        Dispose();
        Application.Current.Shutdown();
    }

    private void Tick()
    {
        if (_disposed) return;
        _monitor.Refresh();
        PresentRail(DateTimeOffset.UtcNow);
    }

    private void UpdatePresentations()
    {
        if (_disposed) return;
        _dashboard?.UpdateData();
        if (_tray is not null) PresentRail(DateTimeOffset.UtcNow);
    }

    private void PresentRail(DateTimeOffset now, bool foregroundChanged = false)
    {
        var views = _monitor.Views;
        _dock.Update(Preferences, views, now, foregroundChanged);
        if (_quickMenu?.Expanded == true) _quickMenu.Update();
        _dashboard?.UpdateClock(now);
        _tray?.Update(views, Preferences, now);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _tray?.Dispose();
        _quickMenu?.Close();
        _dock.Dispose();
        _monitor.Dispose();
        _dashboard?.CloseForExit();
    }
}
