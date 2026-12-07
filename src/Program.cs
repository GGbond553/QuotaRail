using System.Windows;

namespace QuotaRail;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--claude-status"]) return ClaudeBridge.Capture();
        if (args is ["--self-test", var report]) return Preview.Verify(report);

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/QuotaRail;component/Views/Theme.xaml", UriKind.Relative)
        });
        if (args is ["--render-demo", var directory]) return Preview.Render(directory, UiLanguage.Chinese);
        if (args is ["--render-demo", var englishDirectory, "en"]) return Preview.Render(englishDirectory, UiLanguage.English);
        if (args is ["--verify-windows", var windowReport]) return Preview.VerifyWindows(windowReport);

        bool demo = args.Contains("--demo");
        bool background = args.Contains("--background");
        string instance = demo ? "Local\\QuotaRail.Preview.v2" : "Local\\QuotaRail.v2";
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, instance + ".Activate");
        using var mutex = new Mutex(true, instance, out bool first);
        if (!first)
        {
            if (!background) activate.Set();
            return 0;
        }

        using var app = new AppController(demo, demo && args.Contains("--english") ? UiLanguage.English : null);
        var listener = ThreadPool.RegisterWaitForSingleObject(activate,
            (_, _) => application.Dispatcher.BeginInvoke(() => app.OpenDashboard()), null, Timeout.Infinite, false);
        try
        {
            application.Startup += (_, _) => app.Start(background);
            return application.Run();
        }
        finally { listener.Unregister(null); }
    }
}
