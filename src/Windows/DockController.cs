using System.Windows.Threading;

namespace QuotaRail;

internal sealed class LockedSlot
{
    private Pixels? _pending;
    private bool _placedBefore;

    public Pixels? Bounds { get; private set; }

    public void Observe(SlotProbe probe)
    {
        if (!probe.Known)
        {
            _pending = null;
            return;
        }
        if (probe.Free == Bounds)
        {
            _pending = null;
            return;
        }

        // Stop intercepting clicks immediately when an actual taskbar control takes this space.
        Bounds = null;
        if (!_placedBefore || _pending == probe.Free)
        {
            Bounds = probe.Free;
            _placedBefore |= Bounds.HasValue;
            _pending = null;
        }
        else
        {
            _pending = probe.Free;
        }
    }
}

internal sealed class DockController(Action openMenu, Action openOverview, Action<string, RingPosition> savePosition) : IDisposable
{
    private sealed class MonitorRail(RailWindow window)
    {
        public RailWindow Window { get; } = window;
        public LockedSlot Slot { get; set; } = new();
        public Display? Layout { get; set; }
        public TaskbarSpace? Space { get; set; }
        public RingPosition? Position { get; set; }
        public (int Width, int Minimum) Width { get; set; }
        public Pixels? Bounds { get; set; }
    }

    private sealed record ProbeRequest(Display Display, MonitorRail Rail);
    private sealed record Drag(string Origin, double OffsetX, double OffsetY, string? Target = null, RingPosition? Position = null);
    private readonly Dictionary<string, MonitorRail> _rails = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _fullscreen = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
    private HashSet<nint> _covered = new();
    private Display[] _displays = [];
    private DateTimeOffset _nextScan = DateTimeOffset.MinValue;
    private Native.WinEventCallback? _focusCallback;
    private nint _focusHook;
    private bool _focusQueued, _scanning, _closed;
    private string? _flyoutDisplay;
    private QuotaFlyout? _flyout;
    private RailGroup? _activeGroup;
    private AccountView[] _views = [];
    private Preferences _preferences = new();
    private DateTimeOffset _now;
    private Drag? _drag;
    private bool _light;
    private bool _updateQueued;
    private string? _triggerWasExpanded;

    public string Placement { get; private set; } = "";

    public void WatchFocus(Action update)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        _focusCallback = (_, _, _, _, _, _, _) =>
        {
            if (_closed || _focusQueued) return;
            _focusQueued = true;
            dispatcher.InvokeAsync(() =>
            {
                _focusQueued = false;
                if (!_closed) update();
            }, DispatcherPriority.Background);
        };
        const uint foregroundChanged = 3;
        _focusHook = Native.SetWinEventHook(foregroundChanged, foregroundChanged, 0, _focusCallback, 0, 0, 0);
    }

    /// <summary>
    /// Watches for apps that cover a whole display. Going full screen often keeps the same foreground
    /// window (a video player, F11 in a browser), so the focus hook alone would miss it and the rail
    /// would stay on top of the app. The scan is cheap and only triggers a full present on a change.
    /// </summary>
    public void WatchFullscreen()
    {
        _fullscreen.Tick += (_, _) => PollFullscreen();
        _fullscreen.Start();
    }

    private void PollFullscreen()
    {
        if (_closed || _drag is not null || _displays.Length == 0) return;
        if (FullscreenScan.CoveredMonitors(_displays).SetEquals(_covered)) return;
        QueueUpdate();
    }

    public void Update(Preferences preferences, AccountView[] views, DateTimeOffset now, bool foregroundChanged = false)
    {
        _preferences = preferences;
        _views = views;
        _activeGroup = RailGroup.Current(views, preferences);
        _now = now;
        _displays = preferences.ShowRail ? Taskbar.ReadDisplays().Where(preferences.ShowsOn).ToArray() : [];
        _covered = _displays.Where(display => display.Fullscreen).Select(display => display.Monitor).ToHashSet();
        var active = _displays.Select(display => display.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var id in _rails.Keys.Where(id => !active.Contains(id)).ToArray())
        {
            if (_flyoutDisplay == id) HideFlyout();
            if (_drag?.Origin == id) _drag = null;
            _rails[id].Window.Close();
            _rails.Remove(id);
        }

        var requests = new List<ProbeRequest>();
        var locations = new List<string>();
        _light = _displays.Length != 0 && Taskbar.IsLightTheme();
        var width = (RailWindow.PreferredWidth(preferences), RailWindow.MinimumWidth(preferences));
        foreach (var display in _displays)
        {
            string id = display.Id;
            if (!_rails.TryGetValue(id, out var rail))
            {
                var window = new RailWindow(() => ToggleFlyout(id), openMenu);
                window.TriggerPressed += () => _triggerWasExpanded =
                    _flyoutDisplay == id && _flyout?.IsVisible == true ? id : null;
                window.DragStarted += point => StartDrag(id, point);
                window.DragMoved += MoveDrag;
                window.DragFinished += FinishDrag;
                _rails[id] = rail = new MonitorRail(window);
            }
            var layout = display with { Fullscreen = false };
            var position = preferences.Positions.GetValueOrDefault(id);
            if (rail.Layout != layout)
            {
                rail.Layout = layout;
                rail.Space = null;
                _nextScan = DateTimeOffset.MinValue;
            }
            if (rail.Position != position || rail.Width != width || rail.Space is null)
            {
                rail.Position = position;
                rail.Width = width;
                rail.Slot = new LockedSlot();
                if (rail.Space is not null) rail.Slot.Observe(new(true, rail.Space.Fit(layout, preferences, position?.X)));
            }
            bool floating = position?.Location == RingLocation.Desktop;
            if (display.TaskbarVisible && !display.Fullscreen && (!floating || _drag is not null))
                requests.Add(new(layout, rail));
            if (_drag?.Origin == id || _drag?.Target == id) continue;
            if (display.Fullscreen || (!floating && !display.TaskbarVisible))
            {
                HideRail(id, hideFlyout: display.Fullscreen || !display.AutoHide || display.Taskbar == 0);
                string reason = display.Fullscreen ? "全屏应用" : display.AutoHide ? "等待任务栏出现" : "未显示任务栏";
                locations.Add($"{display.Label} · {L.T(reason)}");
                continue;
            }
            var destination = floating ? Taskbar.FloatingBounds(display, preferences, position!) : rail.Slot.Bounds;
            if (destination is not Pixels bounds)
            {
                HideRail(id, hideFlyout: true);
                locations.Add($"{display.Label} · {L.T("等待任务栏空位")}");
                continue;
            }
            RenderRail(rail, display, bounds, foregroundChanged);
            if (_flyoutDisplay == id) _flyout?.Follow(display, bounds, floating: floating);
            locations.Add($"{display.Label} · {L.T(floating ? "桌面" : position is null ? "任务栏左侧" : "任务栏")}");
        }
        if (_flyout?.IsVisible == true) _flyout.Present(_activeGroup, preferences, now);
        Placement = _drag is not null ? L.T("拖动中 · 松手保存位置") : !preferences.ShowRail ? L.T("常驻条已隐藏") :
            locations.Count == 0 ? L.T("未选择在线显示器") : string.Join(" 　", locations);
        if (requests.Count != 0 && !_scanning && now >= _nextScan) _ = ScanAsync(requests);
    }

    private void RenderRail(MonitorRail rail, Display display, Pixels bounds, bool raise)
    {
        rail.Bounds = bounds;
        rail.Window.Present(_activeGroup, _preferences, _now, _light,
            bounds.Width / display.Scale < RailWindow.PreferredWidth(_preferences) - 1,
            RailWindow.RingHeight(display, _preferences));
        rail.Window.Place(bounds, display, raise);
    }

    private void StartDrag(string id, Native.Point point)
    {
        if (_drag is not null || !_rails.TryGetValue(id, out var rail) || rail.Bounds is not Pixels bounds) return;
        HideFlyout(immediate: true);
        _triggerWasExpanded = null;
        _drag = new(id, Math.Clamp((point.X - bounds.Left) / (double)bounds.Width, 0, 1),
            Math.Clamp((point.Y - bounds.Top) / (double)bounds.Height, 0, 1));
        _nextScan = DateTimeOffset.MinValue;
    }

    private void MoveDrag(Native.Point point)
    {
        if (_drag is not Drag drag || !_rails.TryGetValue(drag.Origin, out var origin)) return;
        var display = _displays.FirstOrDefault(screen => !screen.Fullscreen && screen.Bounds.Contains(point));
        if (display is null || !_rails.TryGetValue(display.Id, out var target))
        {
            _drag = drag with { Position = null };
            return;
        }
        var position = Taskbar.PositionFromPointer(display, _preferences, point, drag.OffsetX, drag.OffsetY);
        var destination = position.Location == RingLocation.Taskbar ? target.Space?.Fit(display, _preferences, position.X) :
            Taskbar.FloatingBounds(display, _preferences, position);
        if (destination is not Pixels bounds)
        {
            _drag = drag with { Position = null };
            return;
        }
        _drag = drag with { Target = display.Id, Position = position };
        if (target != origin && target.Window.IsVisible) target.Window.Hide();
        RenderRail(origin, display, bounds, false);
    }

    private void FinishDrag(Native.Point? point)
    {
        _triggerWasExpanded = null;
        if (_drag is null || _closed) return;
        if (point is Native.Point cursor) MoveDrag(cursor);
        var drag = _drag;
        _drag = null;
        if (point.HasValue && drag.Target is string id && drag.Position is RingPosition position) savePosition(id, position);
        QueueUpdate();
    }

    private void QueueUpdate()
    {
        if (_updateQueued || _closed) return;
        _updateQueued = true;
        System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
        {
            _updateQueued = false;
            if (!_closed) Update(_preferences, _views, DateTimeOffset.UtcNow);
        }, DispatcherPriority.Background);
    }

    private void ToggleFlyout(string id)
    {
        bool close = _triggerWasExpanded == id || (_flyout?.IsVisible == true && _flyoutDisplay == id);
        _triggerWasExpanded = null;
        if (close)
        {
            HideFlyout();
            return;
        }
        if (!_rails.TryGetValue(id, out var rail) || rail.Layout is not Display display || rail.Bounds is not Pixels bounds) return;
        _flyout ??= new QuotaFlyout(() =>
        {
            HideFlyout();
            openOverview();
        });
        _flyoutDisplay = id;
        _flyout.Open(display, bounds, _activeGroup, _preferences, _now, floating: rail.Position?.Location == RingLocation.Desktop);
    }

    private void HideRail(string id, bool hideFlyout)
    {
        if (_rails.TryGetValue(id, out var rail) && rail.Window.IsVisible) rail.Window.Hide();
        if (hideFlyout && _flyoutDisplay == id) HideFlyout(immediate: true);
    }

    internal void HideFlyout(bool immediate = false)
    {
        _flyoutDisplay = null;
        _flyout?.Dismiss(immediate);
    }

    private async Task ScanAsync(List<ProbeRequest> requests)
    {
        _scanning = true;
        try
        {
            var observations = await Task.Run(() => requests.Select(request =>
                (Request: request, Space: Taskbar.ReadSpace(request.Display))).ToArray());
            if (_closed) return;
            bool changed = false;
            foreach (var (request, space) in observations)
            {
                var rail = request.Rail;
                if (rail.Layout != request.Display || !_rails.TryGetValue(request.Display.Id, out var current) || current != rail) continue;
                if (space is not null) rail.Space = space;
                var previous = rail.Slot.Bounds;
                rail.Slot.Observe(new(space is not null, space?.Fit(request.Display, _preferences, rail.Position?.X, rail.Slot.Bounds)));
                changed |= previous != rail.Slot.Bounds;
            }
            if (changed) QueueUpdate();
        }
        finally
        {
            _scanning = false;
            _nextScan = DateTimeOffset.UtcNow.AddSeconds(2);
        }
    }

    public void Dispose()
    {
        _closed = true;
        _fullscreen.Stop();
        if (_focusHook != 0) Native.UnhookWinEvent(_focusHook);
        ResetViews();
    }

    public void ResetViews()
    {
        _drag = null;
        _flyout?.Close();
        _flyout = null;
        _flyoutDisplay = null;
        foreach (var rail in _rails.Values) rail.Window.Close();
        _rails.Clear();
        _nextScan = DateTimeOffset.MinValue;
    }
}
