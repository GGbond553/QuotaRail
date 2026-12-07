using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Microsoft.Win32;

namespace QuotaRail;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct Pixels(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool Contains(Pixels other) => other.Left >= Left && other.Top >= Top && other.Right <= Right && other.Bottom <= Bottom;
    public bool Contains(Native.Point point) => point.X >= Left && point.X < Right && point.Y >= Top && point.Y < Bottom;
    public bool Intersects(Pixels other) => other.Left < Right && other.Right > Left && other.Top < Bottom && other.Bottom > Top;
}

internal enum ScreenEdge { Bottom, Top, Left, Right }

internal sealed record Display(string Device, Pixels Bounds, Pixels Work, double Scale, bool Primary,
    nint Taskbar, Pixels Band, ScreenEdge Edge, bool Fullscreen, bool AutoHide = false, string? MonitorId = null, string? MonitorName = null)
{
    public string Id => MonitorId ?? Device;
    public string Label => L.T("显示器", "Display") + $" {Device.Split("DISPLAY")[^1]}" + (Primary ? $" · {L.T("主显示器")}" : "");

    public bool TaskbarVisible => Taskbar != 0 && (Edge is ScreenEdge.Top or ScreenEdge.Bottom) && Bounds.Contains(Band) &&
        Band.Width == Bounds.Width && Band.Height / Scale >= 28 &&
        (Edge == ScreenEdge.Bottom ? Band.Bottom == Bounds.Bottom : Band.Top == Bounds.Top);
}

internal readonly record struct SlotProbe(bool Known, Pixels? Free);
internal sealed record TaskbarSpace(Pixels Band, Pixels[] Occupied, int Margin)
{
    public Pixels? Fit(Display display, Preferences preferences, double? anchor = null, Pixels? held = null)
    {
        int width = (int)Math.Round(display.Scale * RailWindow.PreferredWidth(preferences));
        int compact = (int)Math.Round(display.Scale * RailWindow.MinimumWidth(preferences));
        int height = Math.Min(Band.Height - 2, (int)Math.Round(display.Scale * RailWindow.HeightDip));
        return Taskbar.FindSlot(Band, Occupied, width, compact, height, Margin, anchor, held);
    }
}

internal static class Taskbar
{
    public static bool IsLightTheme()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "SystemUsesLightTheme", 0) is 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    private static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ShellHost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost",
        "SearchApp", "TextInputHost", "LockApp"
    };

    public static Display[] ReadDisplays()
    {
        var bars = new Dictionary<nint, nint>();
        var primaryBar = Native.FindWindow("Shell_TrayWnd", null);
        if (primaryBar != 0)
        {
            bars[Native.MonitorFromWindow(primaryBar, 2)] = primaryBar;
            Native.GetWindowThreadProcessId(primaryBar, out var explorerPid);
            nint child = 0;
            while ((child = Native.FindWindowEx(0, child, "Shell_SecondaryTrayWnd", null)) != 0)
            {
                Native.GetWindowThreadProcessId(child, out var pid);
                if (pid == explorerPid) bars.TryAdd(Native.MonitorFromWindow(child, 2), child);
            }
        }

        var foreground = Native.GetForegroundWindow();
        var full = ForegroundBounds(foreground);
        var autoHide = primaryBar != 0 && Native.HasAutoHideTaskbar();
        bool? shellForeground = null;
        var displays = new List<Display>();
        Native.EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new Native.MonitorInfo { Size = Marshal.SizeOf<Native.MonitorInfo>() };
            if (!Native.GetMonitorInfo(monitor, ref info)) return true;
            var taskbar = bars.GetValueOrDefault(monitor);
            var band = default(Pixels);
            var dpi = taskbar == 0 ? 0 : Native.GetDpiForWindow(taskbar);
            if (dpi == 0 && Native.GetDpiForMonitor(monitor, 0, out dpi, out _) != 0) dpi = 96;
            if (taskbar != 0 && Native.IsWindowVisible(taskbar)) Native.GetWindowRect(taskbar, out band);
            ScreenEdge edge = GetEdge(info.Bounds, info.WorkArea, band);
            var bounds = info.Bounds;
            bool fullscreen = false;
            if (full is Pixels rect && CoversDisplay(bounds, rect))
            {
                shellForeground ??= IsShellForeground(foreground);
                fullscreen = !shellForeground.Value;
            }
            var (monitorId, monitorName) = Native.ReadMonitor(info.Device);
            displays.Add(new(info.Device, bounds, info.WorkArea, Math.Max(1, dpi) / 96d, (info.Flags & 1) != 0,
                taskbar, band, edge, fullscreen, taskbar != 0 && autoHide, monitorId, monitorName));
            return true;
        }, 0);
        return [.. displays];
    }

    private static Pixels? ForegroundBounds(nint foreground)
    {
        if (foreground == 0 || Native.IsIconic(foreground)) return null;
        if (Native.IsZoomed(foreground) && (Native.GetWindowLongPtr(foreground, -16).ToInt64() & 0x00C00000) != 0) return null;
        if (Native.DwmGetWindowAttribute(foreground, 9, out var frame, Marshal.SizeOf<Pixels>()) == 0 ||
            Native.GetWindowRect(foreground, out frame)) return frame;
        return null;
    }

    internal static bool CoversDisplay(Pixels screen, Pixels frame) =>
        frame.Left <= screen.Left + 2 && frame.Right >= screen.Right - 2 &&
        frame.Top <= screen.Top + 2 && frame.Bottom >= screen.Bottom - 2;

    private static bool IsShellForeground(nint foreground)
    {
        var className = Native.ClassName(foreground);
        if (Native.GetWindowThreadProcessId(foreground, out var pid) == 0 || pid == Environment.ProcessId ||
            className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or
                "MultitaskingViewFrame" or "TaskSwitcherWnd") return true;
        if (className is "CabinetWClass" or "ExploreWClass") return false;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return ShellProcesses.Contains(process.ProcessName);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static ScreenEdge GetEdge(Pixels bounds, Pixels work, Pixels band)
    {
        if (band.Width > 0 && band.Height > 0)
        {
            if (band.Width >= band.Height) return band.Top + band.Bottom < bounds.Top + bounds.Bottom ? ScreenEdge.Top : ScreenEdge.Bottom;
            return band.Left + band.Right < bounds.Left + bounds.Right ? ScreenEdge.Left : ScreenEdge.Right;
        }
        if (work.Top > bounds.Top) return ScreenEdge.Top;
        if (work.Bottom < bounds.Bottom) return ScreenEdge.Bottom;
        if (work.Left > bounds.Left) return ScreenEdge.Left;
        if (work.Right < bounds.Right) return ScreenEdge.Right;
        return ScreenEdge.Bottom;
    }

    public static Pixels FlyoutBounds(Display display, Pixels anchor, double widthDip, double heightDip, bool floating = false)
    {
        int width = (int)Math.Round(widthDip * display.Scale);
        int height = (int)Math.Round(heightDip * display.Scale);
        int gap = (int)Math.Ceiling(display.Scale * 8);
        var screen = display.Bounds;
        int x = Math.Clamp(anchor.Left, screen.Left, Math.Max(screen.Left, screen.Right - width));
        int y = display.Edge == ScreenEdge.Top ? display.Band.Bottom + gap : display.Band.Top - height - gap;
        if (floating) y = anchor.Top - height - gap >= screen.Top ? anchor.Top - height - gap : anchor.Bottom + gap;
        y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - height));
        return new(x, y, x + width, y + height);
    }

    public static SlotProbe ProbeSlot(Display display, Pixels? held)
    {
        var space = ReadSpace(display);
        return new SlotProbe(space is not null, space?.Fit(display, new Preferences(), held: held));
    }

    public static TaskbarSpace? ReadSpace(Display display)
    {
        var band = display.Band;
        try
        {
            var root = AutomationElement.FromHandle(display.Taskbar);
            var obstacles = ReadOccupied(root, band);
            if (obstacles is null || !Native.GetWindowRect(display.Taskbar, out var current) || current != band) return null;
            return new TaskbarSpace(band, [.. obstacles], (int)Math.Ceiling(display.Scale * 8));
        }
        catch (Exception error) when (error is ElementNotAvailableException or COMException or InvalidOperationException or ArgumentException) { }
        return null;
    }

    internal static Pixels? FindSlot(Pixels band, IEnumerable<Pixels> obstacles, int width, int compactWidth, int height, int margin,
        double? anchor, Pixels? held)
    {
        int first = band.Left + margin;
        int last = (anchor.HasValue ? band.Right : band.Left + band.Width / 2) - margin;
        if (compactWidth > last - first || height <= 0 || height + 2 > band.Height) return null;

        var occupied = obstacles.Select(rect => rect with { Left = rect.Left - margin, Right = rect.Right + margin })
            .Where(rect => rect.Right > first && rect.Left < last).OrderBy(rect => rect.Left).ToArray();
        if (held is Pixels locked && locked.Left >= first && locked.Right <= last && band.Contains(locked)
            && locked.Width >= compactWidth && locked.Width <= width && locked.Height == height && !occupied.Any(locked.Intersects))
            return locked;

        var gaps = new List<(int Left, int Right)>();
        int start = first;
        foreach (var rect in occupied)
        {
            if (rect.Left - start >= compactWidth) gaps.Add((start, rect.Left));
            start = Math.Max(start, rect.Right);
        }
        if (last - start >= compactWidth) gaps.Add((start, last));
        if (gaps.Count == 0) return null;
        int y = band.Top + (band.Height - height) / 2;
        int preferred = first + (int)Math.Round((last - first - Math.Min(width, last - first)) * (anchor ?? 0));
        return gaps.Select(gap =>
        {
            int actualWidth = Math.Min(gap.Right - gap.Left, width);
            int x = Math.Clamp(preferred, gap.Left, gap.Right - actualWidth);
            return new Pixels(x, y, x + actualWidth, y + height);
        }).MinBy(bounds => Math.Abs(bounds.Left - preferred));
    }

    public static Pixels FloatingBounds(Display display, Preferences preferences, RingPosition position)
    {
        var work = display.Work;
        int width = Math.Min(work.Width, (int)Math.Round(display.Scale * RailWindow.PreferredWidth(preferences)));
        int height = Math.Min(work.Height, (int)Math.Round(display.Scale * RailWindow.HeightDip));
        int x = work.Left + (int)Math.Round((work.Width - width) * position.X);
        int y = work.Top + (int)Math.Round((work.Height - height) * position.Y);
        return new(x, y, x + width, y + height);
    }

    public static RingPosition PositionFromPointer(Display display, Preferences preferences, Native.Point point, double offsetX, double offsetY)
    {
        bool taskbar = display.TaskbarVisible && display.Band.Contains(point);
        var area = taskbar ? display.Band : display.Work;
        double width = Math.Min(area.Width, Math.Round(display.Scale * RailWindow.PreferredWidth(preferences)));
        double height = Math.Min(area.Height, display.Scale * RailWindow.HeightDip);
        int margin = taskbar ? (int)Math.Ceiling(display.Scale * 8) : 0;
        double x = (point.X - offsetX * width - area.Left - margin) / Math.Max(1, area.Width - width - 2 * margin);
        double y = (point.Y - offsetY * height - area.Top) / Math.Max(1, area.Height - height);
        return new RingPosition(taskbar ? RingLocation.Taskbar : RingLocation.Desktop, x, y).Validate();
    }

    private static List<Pixels>? ReadOccupied(AutomationElement root, Pixels band)
    {
        bool windows11 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
        bool frameSeen = false, taskListSeen = false, traySeen = false;
        var occupied = new List<Pixels>();
        var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None, TreeScope = TreeScope.Element, TreeFilter = Automation.RawViewCondition };
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(AutomationElement.AutomationIdProperty);
        using (cache.Activate())
        {
            foreach (AutomationElement node in root.FindAll(TreeScope.Descendants, Automation.RawViewCondition))
            {
                var item = node.Cached;
                var bounds = item.BoundingRectangle;
                if (item.IsOffscreen || bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) continue;
                var rect = new Pixels((int)Math.Floor(bounds.Left), (int)Math.Floor(bounds.Top),
                    (int)Math.Ceiling(bounds.Right), (int)Math.Ceiling(bounds.Bottom));
                if (!band.Intersects(rect)) continue;

                bool frame = item.AutomationId == "TaskbarFrame" && item.ClassName == "Taskbar.TaskbarFrameAutomationPeer";
                frameSeen |= frame && rect == band;
                taskListSeen |= windows11 ? item.AutomationId == "TaskbarFrameRepeater" : item.ClassName == "MSTaskListWClass";
                traySeen |= item.AutomationId == "SystemTrayIcon" || item.ClassName == "TrayNotifyWnd";
                if (frame || item.ClassName is "Windows.UI.Composition.DesktopWindowContentBridge" or "Windows.UI.Input.InputSite.WindowClass" or "tooltips_class32") continue;
                occupied.Add(rect);
            }
        }
        return taskListSeen && traySeen && (!windows11 || frameSeen) ? occupied : null;
    }

    public static bool IsAbove(nint possibleCover, nint window)
    {
        if (possibleCover == 0) return false;
        // GW_HWNDPREV follows the native stacking order, including click-through windows.
        var above = Native.GetWindow(window, 3);
        for (int count = 0; above != 0 && count < 128; count++, above = Native.GetWindow(above, 3))
        {
            if (above == possibleCover) return true;
            if (above == window) break;
        }
        return false;
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MonitorInfo
    {
        public int Size;
        public Pixels Bounds, WorkArea;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int Size;
        public nint Window;
        public uint Callback, Edge;
        public Pixels Rect;
        public nint Param;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Point(int X, int Y);

    internal delegate bool MonitorCallback(nint monitor, nint dc, nint bounds, nint data);
    internal delegate void WinEventCallback(nint hook, uint eventType, nint window, int objectId, int child, uint thread, uint time);

    internal const uint NoSize = 0x0001, NoMove = 0x0002, NoZOrder = 0x0004, NoActivate = 0x0010,
        ShowWindowFlag = 0x0040, NoOwnerZOrder = 0x0200;
    internal const long ExTopmost = 0x00000008, ExToolWindow = 0x00000080, ExNoActivate = 0x08000000;
    internal const long ExLayered = 0x00080000;

    [DllImport("user32.dll")] internal static extern bool EnumDisplayMonitors(nint dc, nint bounds, MonitorCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice result, uint flags);
    [DllImport("shcore.dll")] internal static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern nint FindWindow(string className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern nint FindWindowEx(nint parent, nint after, string className, string? title);
    [DllImport("user32.dll")] internal static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] internal static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint window, out Pixels rect);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] internal static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] internal static extern uint GetMessagePos();
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(nint window, int command);
    [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(nint window, uint attribute, out Pixels rect, int size);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] internal static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] internal static extern nint SetWindowLongPtr(nint window, int index, nint style);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] internal static extern bool SetLayeredWindowAttributes(nint window, uint colorKey, byte alpha, uint flags);
    [DllImport("user32.dll")] internal static extern bool DestroyIcon(nint handle);
    [DllImport("user32.dll")] internal static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventCallback callback, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(nint hook);
    [DllImport("shell32.dll")] private static extern nuint SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, System.Text.StringBuilder buffer, int size);

    internal static string ClassName(nint hwnd)
    {
        var buffer = new System.Text.StringBuilder(128);
        return GetClassName(hwnd, buffer, buffer.Capacity) > 0 ? buffer.ToString() : "";
    }

    internal static bool HasAutoHideTaskbar()
    {
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
        return (SHAppBarMessage(4, ref data) & 1) != 0; // ABM_GETSTATE / ABS_AUTOHIDE
    }

    internal static void PositionOverlay(nint window, Pixels bounds, bool raise, bool reveal = false)
    {
        uint flags = NoActivate | NoOwnerZOrder;
        if (reveal) flags |= ShowWindowFlag;
        if (!raise) flags |= NoZOrder;
        if (!GetWindowRect(window, out var current) || current != bounds)
        {
            SetWindowPos(window, -1, bounds.Left, bounds.Top, bounds.Width, bounds.Height, flags);
            // WPF can resize the HWND during WM_DPICHANGED. Reapply the physical-pixel anchor after the DPI change.
            if (GetWindowRect(window, out var adjusted) && adjusted != bounds)
                SetWindowPos(window, -1, bounds.Left, bounds.Top, bounds.Width, bounds.Height, flags | NoZOrder);
        }
        else if (raise || reveal)
        {
            SetWindowPos(window, -1, 0, 0, 0, 0, flags | NoMove | NoSize);
        }
    }

    internal static (string? Id, string? Name) ReadMonitor(string device)
    {
        for (uint index = 0; ; index++)
        {
            var monitor = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(device, index, ref monitor, 1)) return (null, null); // EDD_GET_DEVICE_INTERFACE_NAME
            if ((monitor.Flags & 1) != 0) return (string.IsNullOrWhiteSpace(monitor.Id) ? null : monitor.Id, monitor.Description);
        }
    }
}
