using System.Diagnostics;

namespace QuotaRail;

/// <summary>
/// One top-level window as found in the desktop z-order, measured in physical pixels.
/// Kept as plain data so the full-screen rules can be verified without a live desktop.
/// </summary>
internal readonly record struct ScreenWindow(
    nint Monitor, Pixels Frame, long Style, long ExStyle, bool Visible, bool Minimized, bool Maximized,
    bool Cloaked, bool OwnProcess, string ClassName, string ProcessName);

/// <summary>
/// Reports displays that another application covers completely, so the rail steps aside instead of
/// floating above a full-screen game, a borderless full-screen video or a presentation.
/// </summary>
internal static class FullscreenScan
{
    // DWM reports a full-screen window's visible frame a few pixels inside the monitor on some
    // players, while a normal window always leaves the taskbar uncovered. Wider gaps are not full screen.
    internal const int Tolerance = 6;

    private const long StyleCaption = 0x00C00000;
    private const long ExTransparent = 0x00000020, ExToolWindow = 0x00000080, ExNoActivate = 0x08000000;

    /// <summary>Shell surfaces can cover a display without being the application the user looks at.</summary>
    internal static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "MultitaskingViewFrame",
        "TaskSwitcherWnd", "TaskListThumbnailWnd", "ForegroundStaging", "XamlExplorerHostIslandWindow",
        "Windows.UI.Core.CoreWindow", "Windows.Internal.Shell.TabProxyWindow", "ApplicationManager_DesktopShellWindow",
        "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "tooltips_class32", "SysShadow"
    };

    /// <summary>explorer.exe is deliberately absent: File Explorer's own F11 full screen should count.</summary>
    internal static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ShellHost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp", "TextInputHost", "LockApp"
    };

    /// <summary>Handles of the displays that are completely covered by another application.</summary>
    public static HashSet<nint> CoveredMonitors(IReadOnlyList<Display> displays, bool includeOwnProcess = false)
    {
        var monitors = new Dictionary<nint, Pixels>();
        foreach (var display in displays)
            if (display.Monitor != 0) monitors[display.Monitor] = display.Bounds;
        if (monitors.Count == 0) return [];

        var windows = new List<ScreenWindow>();
        var processes = new Dictionary<uint, string>();
        uint own = (uint)Environment.ProcessId;
        // GetTopWindow plus GW_HWNDNEXT walks the desktop from the top of the z-order downwards, so the
        // first real window found on a display is the one the user is actually looking at. The
        // foreground window alone is not enough: it changes when the user touches any other window.
        int guard = 0;
        for (nint window = Native.GetTopWindow(0); window != 0 && guard++ < 4096; window = Native.GetWindow(window, 2))
        {
            if (!Native.IsWindowVisible(window) || Native.IsIconic(window)) continue;
            var monitor = Native.MonitorFromWindow(window, 0);
            if (!monitors.ContainsKey(monitor) || Native.IsCloaked(window)) continue;
            long style = Native.GetWindowLongPtr(window, -16).ToInt64();
            long exStyle = Native.GetWindowLongPtr(window, -20).ToInt64();
            if ((exStyle & (ExTransparent | ExToolWindow | ExNoActivate)) != 0) continue;
            bool maximized = Native.IsZoomed(window);
            if (maximized && (style & StyleCaption) == StyleCaption) continue;
            string className = Native.ClassName(window);
            if (ShellClasses.Contains(className)) continue;
            if (Native.GetWindowThreadProcessId(window, out var pid) == 0) continue;
            if (!processes.TryGetValue(pid, out var process)) processes[pid] = process = ProcessName(pid);
            if (ShellProcesses.Contains(process)) continue;
            windows.Add(new(monitor, Native.ExtendedFrame(window), style, exStyle, true, false, maximized, false,
                pid == own, className, process));
            if (windows.Count >= 512) break;
        }
        return Decide(windows, monitors, includeOwnProcess);
    }

    /// <summary>
    /// The topmost real window of each display decides. A window in front of a full-screen app means
    /// the user is working with that window, so the display is not treated as covered.
    /// </summary>
    internal static HashSet<nint> Decide(IEnumerable<ScreenWindow> zOrder, IReadOnlyDictionary<nint, Pixels> monitors,
        bool includeOwnProcess = false)
    {
        var covered = new HashSet<nint>();
        var decided = new HashSet<nint>();
        foreach (var window in zOrder)
        {
            if (decided.Contains(window.Monitor)) continue;
            if (!monitors.TryGetValue(window.Monitor, out var screen) || !IsCandidate(window, includeOwnProcess)) continue;
            decided.Add(window.Monitor);
            if (Covers(screen, window.Frame)) covered.Add(window.Monitor);
        }
        return covered;
    }

    internal static bool IsCandidate(in ScreenWindow window, bool includeOwnProcess = false) =>
        window.Visible && !window.Minimized && !window.Cloaked && (includeOwnProcess || !window.OwnProcess) &&
        (window.ExStyle & (ExTransparent | ExToolWindow | ExNoActivate)) == 0 &&
        !(window.Maximized && (window.Style & StyleCaption) == StyleCaption) &&
        !ShellClasses.Contains(window.ClassName) && !ShellProcesses.Contains(window.ProcessName);

    /// <summary>A window covers a display when its visible frame reaches every physical edge.</summary>
    internal static bool Covers(Pixels screen, Pixels frame) =>
        frame.Left <= screen.Left + Tolerance && frame.Top <= screen.Top + Tolerance &&
        frame.Right >= screen.Right - Tolerance && frame.Bottom >= screen.Bottom - Tolerance;

    private static readonly Dictionary<uint, (string Name, long Observed)> ProcessNames = new();

    private static string ProcessName(uint pid)
    {
        long observed = Environment.TickCount64;
        if (ProcessNames.TryGetValue(pid, out var cached) && observed - cached.Observed < 4000) return cached.Name;
        string name;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // A protected process still owns a real window; treat it as a normal application.
            name = "";
        }
        if (ProcessNames.Count > 512) ProcessNames.Clear();
        ProcessNames[pid] = (name, observed);
        return name;
    }
}
