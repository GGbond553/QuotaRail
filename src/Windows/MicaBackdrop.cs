using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace QuotaRail;

internal static class MicaBackdrop
{
    private const int UseImmersiveDarkMode = 20;
    private const int CornerPreference = 33;
    private const int SystemBackdrop = 38;
    private const int Mica = 2;

    public static bool Apply(Window window, bool smallCorners)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) || SystemParameters.HighContrast) return false;
        var handle = new WindowInteropHelper(window).Handle;
        if (HwndSource.FromHwnd(handle)?.CompositionTarget is not HwndTarget target) return false;
        int dark = 1;
        int round = smallCorners ? 3 : 2;
        DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref dark, sizeof(int));
        DwmSetWindowAttribute(handle, CornerPreference, ref round, sizeof(int));
        int backdrop = Mica;
        var margin = new Margins(-1, -1, -1, -1);
        if (DwmExtendFrameIntoClientArea(handle, ref margin) != 0 ||
            DwmSetWindowAttribute(handle, SystemBackdrop, ref backdrop, sizeof(int)) != 0) return false;
        target.BackgroundColor = Colors.Transparent;
        window.Background = Brushes.Transparent;
        return true;
    }

    internal static bool IsRequested(nint handle) =>
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) &&
        DwmGetWindowAttribute(handle, SystemBackdrop, out int backdrop, sizeof(int)) == 0 && backdrop == Mica;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Margins(int Left, int Right, int Top, int Bottom);

    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
