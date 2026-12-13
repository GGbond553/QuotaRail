using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;

namespace QuotaRail;

internal sealed class AppearancePage(DashboardContext context) : DashboardPageView(context)
{
    private Action? _save;
    private TextBlock? _note;

    public override DashboardPage Kind => DashboardPage.Display;
    public override string Title => "显示设置";
    public override string Description => "挂件样式、屏幕位置与后台行为";

    public override FrameworkElement CreateContent()
    {
        var preferences = App.Preferences;
        var layout = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        _note = Ui.Wrapped("", 12);
        _note.Visibility = Visibility.Collapsed;
        _note.Margin = new Thickness(0, 0, 0, 10);
        layout.Children.Add(_note);

        var show = Form.Check("显示常驻条", preferences.ShowRail);
        var displays = Taskbar.ReadDisplays().OrderByDescending(display => display.Primary).ThenBy(display => display.Device).ToArray();
        var screens = displays.Select(display => (Display: display, Check: Form.Check(display.Label, preferences.ShowsOn(display)))).ToArray();
        var placements = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);
        var lockPosition = Form.Check("锁定挂件位置", preferences.LockPosition);
        var startup = Form.Check("登录 Windows 时自动启动", !App.Demo && StartupRegistration.IsEnabled());
        startup.IsEnabled = !App.Demo;
        int[] intervals = [.. new[] { 1, 2, 3, 5, 10, 15, 30, preferences.RefreshMinutes }.Distinct().Order()];
        var interval = Form.Combo(intervals.Select(minutes => L.T($"{minutes} 分钟", $"{minutes} min")),
            Array.IndexOf(intervals, preferences.RefreshMinutes));
        var pinned = preferences.Accounts.Where(account => account.Enabled && account.Pinned).ToArray();
        var first = Form.Combo(new[] { "自动 · 优先 OpenCode Go" }.Concat(pinned.Select(account => account.DisplayName)),
            Array.FindIndex(pinned, account => account.Id == preferences.FirstRailAccount) + 1);

        var railSettings = new StackPanel();
        railSettings.Children.Add(show);
        railSettings.Children.Add(lockPosition);
        railSettings.Children.Add(Form.Setting("优先显示", first));
        var guidance = Ui.Wrapped("按住挂件拖动，可在任务栏空位和桌面之间摆放。松手后会保存该屏的位置。", 11);
        guidance.Margin = new Thickness(0, 5, 0, 0);
        railSettings.Children.Add(guidance);
        var editor = new RingEditor(preferences.Rings, preferences.ShowUsed);
        var bars = new BarEditor(preferences.Bars, preferences.ShowUsed);
        var style = Form.Combo(["圆环", "进度条"], (int)preferences.WidgetStyle);
        var language = Form.Combo(["跟随系统", "简体中文", "English"], (int)preferences.Language);
        var options = new StackPanel();
        options.Children.Add(Form.Setting("语言 / Language", language));
        options.Children.Add(Form.Setting("额度样式", style));
        options.Margin = new Thickness(0, 0, 0, 10);
        var editStyle = new ContentControl { Content = preferences.WidgetStyle == WidgetStyle.Bars ? bars : editor };
        options.Children.Add(editStyle);
        style.SelectionChanged += (_, _) =>
        {
            var next = style.SelectedIndex == (int)WidgetStyle.Bars ? (FrameworkElement)bars : editor;
            editStyle.Content = next;
            Motion.SlideFadeIn(next, 0, 6, Motion.Normal);
        };
        var appearance = Ui.Card(options, 15);
        appearance.Margin = new Thickness(0, 0, 0, 12);
        layout.Children.Add(appearance);

        var monitorSettings = new StackPanel();
        foreach (var (display, check) in screens)
        {
            var line = Ui.Columns(Ui.Star, new GridLength(194));
            line.Margin = new Thickness(0, 4, 0, 4);
            var displayInfo = new StackPanel();
            displayInfo.Children.Add(check);
            var description = $"{display.Bounds.Width} × {display.Bounds.Height}";
            if (!string.IsNullOrWhiteSpace(display.MonitorName)) description = $"{display.MonitorName} · {description}";
            if (display.Taskbar == 0) description += $" · {L.T("未显示任务栏")}";
            var info = Ui.Label(description, 11, Ui.Muted);
            info.Margin = new Thickness(24, 0, 0, 0);
            displayInfo.Children.Add(info);
            line.Children.Add(displayInfo);
            string currentPlace = preferences.Positions.GetValueOrDefault(display.Id)?.Location switch
            {
                RingLocation.Desktop => "当前位置 · 桌面", RingLocation.Taskbar => "当前位置 · 任务栏", _ => "当前位置 · 左侧"
            };
            var position = Form.Combo([currentPlace, "恢复任务栏左侧", "移到任务栏中部", "移到任务栏右侧", "移到桌面左下角"], 0);
            position.VerticalAlignment = VerticalAlignment.Center;
            Ui.Name(position, L.T($"{display.Label}的挂件位置", $"{display.Label} widget position"));
            placements.Add(display.Id, position);
            Ui.Add(line, position, 1);
            monitorSettings.Children.Add(line);
        }
        layout.Children.Add(Form.SettingCard("显示器（可多选）", monitorSettings));
        layout.Children.Add(Form.SettingCard("挂件", railSettings));

        var background = new StackPanel();
        background.Children.Add(Form.Setting("本地读取间隔", interval));
        background.Children.Add(startup);
        layout.Children.Add(Form.SettingCard("后台", background));

        _save = () =>
        {
            if (_note is null) return;
            _note.Visibility = Visibility.Visible;
            Motion.FadeIn(_note, Motion.Quick);
            if (!bars.ColorsValid)
            {
                _note.Text = L.T("请输入有效的十六进制颜色，例如 #EBA38D。", "Enter a valid hex color, such as #EBA38D.");
                _note.Foreground = Ui.Warm;
                Context.Notice(L.T("请输入有效的十六进制颜色，例如 #EBA38D。", "Enter a valid hex color, such as #EBA38D."), true);
                return;
            }
            try
            {
                var current = App.Preferences;
                var connectedIds = displays.Select(display => display.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var selected = screens.Where(item => item.Check.IsChecked == true).Select(item => item.Display.Id);
                var disconnected = current.SelectedDisplays?.Where(id => !connectedIds.Contains(id)) ?? [];
                var positions = new Dictionary<string, RingPosition>(current.Positions, StringComparer.OrdinalIgnoreCase);
                foreach (var (id, position) in placements)
                {
                    switch (position.SelectedIndex)
                    {
                        case 1: positions.Remove(id); break;
                        case 2: positions[id] = new(RingLocation.Taskbar, 0.5, 0); break;
                        case 3: positions[id] = new(RingLocation.Taskbar, 1, 0); break;
                        case 4: positions[id] = RingPosition.DesktopCorner; break;
                    }
                }
                var edited = current with
                {
                    ShowRail = show.IsChecked == true, AllMonitors = false,
                    SelectedDisplays = [.. selected.Concat(disconnected)],
                    FirstRailAccount = first.SelectedIndex > 0 ? pinned[first.SelectedIndex - 1].Id : null,
                    RefreshMinutes = intervals[Math.Max(0, interval.SelectedIndex)],
                    Rings = editor.Edited ? editor.Draft : current.Rings,
                    Bars = bars.Edited ? bars.Draft : current.Bars,
                    Language = (UiLanguage)Math.Max(0, language.SelectedIndex),
                    WidgetStyle = (WidgetStyle)Math.Max(0, style.SelectedIndex),
                    LockPosition = lockPosition.IsChecked == true, Positions = positions
                };
                App.SavePreferences(edited);
                if (!App.Demo && StartupRegistration.IsEnabled() != (startup.IsChecked == true))
                    StartupRegistration.Set(startup.IsChecked == true);
                _note.Text = L.T("设置已保存。");
                _note.Foreground = Ui.Accent;
                Context.Notice(L.T("设置已保存。"), false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or CryptographicException)
            {
                _note.Text = L.T("无法保存全部设置，请检查 Windows 权限。");
                _note.Foreground = Ui.Danger;
                Context.Notice(L.T("无法保存全部设置，请检查 Windows 权限。"), true);
            }
        };
        return layout;
    }

    public override void CreateHeader(Panel actions)
    {
        var save = Ui.Button("保存设置", () => _save?.Invoke(), "Primary");
        actions.Children.Add(save);
    }
}
