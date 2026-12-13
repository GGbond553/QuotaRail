using System.Globalization;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace QuotaRail;

/// <summary>
/// Inline source editor. Replaces the old modal ConnectionWindow: the card lives inside the Sources
/// page, expands under its account and keeps every validation, test and removal action in place.
/// </summary>
internal sealed class SourceEditor : IDisposable
{
    private readonly AppController _app;
    private readonly Account? _original;
    private readonly Action _saved;
    private readonly Action _cancelled;
    private readonly Action _removed;
    private readonly ComboBox _provider, _mode, _region;
    private readonly TextBox _name, _path, _fields, _url, _codexPath, _interval;
    private readonly PasswordBox _key;
    private readonly CheckBox _enabled, _pinned, _schedule;
    private readonly TextBlock _hint, _target, _status;
    private readonly StackPanel _local, _online, _regionRow, _urlRow, _keyRow, _codexRow, _mapping;
    private readonly StackPanel _removeConfirm;
    private readonly Button _test;
    private readonly Button _claude;
    private readonly CancellationTokenSource _close = new();
    private bool _disposed;

    public SourceEditor(AppController app, Account? account, Action saved, Action cancelled, Action removed)
    {
        _app = app;
        _original = account;
        _saved = saved;
        _cancelled = cancelled;
        _removed = removed;

        var body = new StackPanel();
        var head = Ui.Columns(Ui.Star, GridLength.Auto);
        var titles = new StackPanel();
        titles.Children.Add(Ui.Label(account is null ? "添加服务" : "编辑连接", 18, Ui.Text, true));
        var subtitle = Ui.Label(account is null ? "在服务连接页内直接填写，无需打开新窗口。" : "保存后立即更新额度读取设置。", 11, Ui.Muted);
        subtitle.Margin = new Thickness(0, 2, 0, 0);
        titles.Children.Add(subtitle);
        head.Children.Add(titles);
        var close = GlyphButton("\uE711", "关闭编辑", () => _cancelled());
        Ui.Add(head, close, 1);
        body.Children.Add(head);

        _provider = Form.Combo(ProviderCatalog.All.Select(item => item.Name),
            Math.Max(0, Array.FindIndex(ProviderCatalog.All, item => item.Key == (account?.Provider ?? "go"))));
        _provider.IsEnabled = account is null;
        _name = new TextBox { Text = account?.Alias ?? "", MaxLength = 64 };
        var identity = Ui.Columns(Ui.Star, Ui.Star);
        var providerField = new StackPanel();
        Form.Field(providerField, "服务商", _provider);
        identity.Children.Add(providerField);
        var nameField = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
        Form.Field(nameField, "账户别名（可选）", _name);
        Ui.Add(identity, nameField, 1);
        body.Children.Add(identity);

        var upstream = account?.Upstream;
        _mode = Form.Combo(["本地来源", "上游接口"],
            upstream is not null && UpstreamQuotaSource.Supports(Provider.Key) ? 1 : 0);
        Form.Field(body, "额度来源", _mode);

        _local = new StackPanel();
        body.Children.Add(_local);
        _path = new TextBox { Text = account?.FilePath ?? "", ToolTip = L.T("支持绝对路径或程序目录下的相对路径。") };
        PathField(_local, "本地额度文件", _path, codex: false);
        _hint = Ui.Wrapped("", 11);
        _hint.Margin = new Thickness(0, 4, 0, 0);
        _local.Children.Add(_hint);
        _claude = Ui.Button("复制状态栏命令", () =>
        {
            try { Clipboard.SetText(ClaudeBridge.Command); SetNotice("已复制。", Ui.Accent); }
            catch (System.Runtime.InteropServices.ExternalException) { SetNotice("暂时无法写入剪贴板。", Ui.Warm); }
        });
        _claude.HorizontalAlignment = HorizontalAlignment.Left;
        _claude.Margin = new Thickness(0, 8, 0, 0);
        _local.Children.Add(_claude);

        _online = new StackPanel();
        body.Children.Add(_online);
        _region = Form.Combo(["中国站", "国际站"], upstream?.International == true ? 1 : 0);
        _regionRow = Form.Field(_online, "MiniMax 站点", _region);
        _url = new TextBox { Text = upstream?.Url ?? "", MaxLength = 2048 };
        _urlRow = Form.Field(_online, "HTTPS 额度接口地址", _url);
        _key = new PasswordBox { Password = upstream?.ApiKey ?? "", MaxLength = 8192 };
        _keyRow = Form.Field(_online, "额度查询 API Key", _key);
        _codexPath = new TextBox { Text = upstream?.CodexPath ?? "" };
        _codexRow = PathField(_online, "Codex CLI 路径（可选）", _codexPath, codex: true);
        _target = Ui.Wrapped("", 11);
        _target.Margin = new Thickness(0, 8, 0, 6);
        _online.Children.Add(_target);
        _schedule = Form.Check("允许定时查询此上游", upstream?.Scheduled == true);
        _online.Children.Add(_schedule);
        _interval = new TextBox
        {
            Text = (upstream?.IntervalMinutes ?? UpstreamConnection.DefaultIntervalMinutes).ToString(CultureInfo.InvariantCulture),
            MaxLength = 4
        };
        Form.Field(_online, "上游查询间隔（分钟）", _interval);

        _mapping = new StackPanel();
        body.Children.Add(_mapping);
        _fields = new TextBox
        {
            Text = account?.Fields ?? "", AcceptsReturn = true, Height = 62,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Form.Field(_mapping, "字段映射（可选）", _fields);
        _mapping.Children.Add(Ui.Wrapped("标准 windows 数组可留空。每行可写 标签 | $.used | $.reset | remaining。", 11));

        var flags = new WrapPanel();
        _enabled = Form.Check("启用此服务", account?.Enabled ?? true);
        _pinned = Form.Check("在任务栏常驻显示", account?.Pinned ?? true);
        _pinned.Margin = new Thickness(18, 6, 0, 6);
        flags.Children.Add(_enabled);
        flags.Children.Add(_pinned);
        body.Children.Add(flags);

        _removeConfirm = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
        _removeConfirm.Children.Add(Ui.Label("移除后需要重新添加。", 12, Ui.Warm));
        var confirm = Ui.Button("确认移除", Remove);
        confirm.Margin = new Thickness(10, 0, 6, 0);
        _removeConfirm.Children.Add(confirm);
        var dismiss = Ui.Button("取消", () => _removeConfirm.Visibility = Visibility.Collapsed, "Plain");
        _removeConfirm.Children.Add(dismiss);
        body.Children.Add(_removeConfirm);

        var actions = Ui.Columns(Ui.Star, GridLength.Auto);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        _test = Ui.Button("测试读取", () => _ = TestAsync());
        left.Children.Add(_test);
        if (account is not null)
        {
            var remove = Ui.Button("移除", () => _removeConfirm.Visibility = Visibility.Visible, "Plain");
            remove.Margin = new Thickness(8, 0, 0, 0);
            remove.Foreground = Ui.Danger;
            left.Children.Add(remove);
        }
        actions.Children.Add(left);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        var cancel = Ui.Button("取消", () => _cancelled(), "Plain");
        cancel.Margin = new Thickness(0, 0, 8, 0);
        right.Children.Add(cancel);
        right.Children.Add(Ui.Button("保存连接", Save, "Primary"));
        Ui.Add(actions, right, 1);
        actions.Margin = new Thickness(0, 14, 0, 0);
        body.Children.Add(actions);

        _status = Ui.Wrapped("", 12);
        _status.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(_status);

        var card = Ui.Card(body, 18);
        card.Margin = new Thickness(0, 0, 0, 10);
        card.BorderBrush = Ui.Color("#54685A");
        Root = card;

        _provider.SelectionChanged += (_, _) => { _key.Clear(); _schedule.IsChecked = false; Describe(); };
        _mode.SelectionChanged += (_, _) => Describe();
        _region.SelectionChanged += (_, _) => Describe();
        _url.TextChanged += (_, _) => Describe();
        _schedule.Checked += (_, _) => Describe();
        _schedule.Unchecked += (_, _) => Describe();
        Describe();
    }

    public FrameworkElement Root { get; }

    private ProviderDefinition Provider => ProviderCatalog.All[Math.Max(0, _provider.SelectedIndex)];
    private bool Online => _mode.SelectedIndex == 1;

    public void FocusField() => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (_disposed) return;
        if (_name.Text.Length == 0) _name.Focus();
        else _provider.Focus();
    });

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _close.Cancel();
        _close.Dispose();
    }

    private void Describe()
    {
        string provider = Provider.Key;
        _mode.IsEnabled = UpstreamQuotaSource.Supports(provider);
        if (!_mode.IsEnabled) _mode.SelectedIndex = 0;
        _local.Visibility = Show(!Online);
        _online.Visibility = Show(Online);
        _mapping.Visibility = Show(!Online || provider == "custom");
        _claude.Visibility = Show(provider == "claude");
        _hint.Text = L.T(provider switch
        {
            "codex" => "留空可从本机 Codex 会话日志读取额度，也可指定本地 JSON。",
            "claude" => "留空可使用 Claude Code 状态栏快照。将采集命令接入 Claude Code，或选择本地 JSON。",
            _ => "选择本地 JSON 快照。由你或外部工具提供文件，QuotaRail 只读取本地内容。"
        });
        _regionRow.Visibility = Show(provider == "minimax");
        _urlRow.Visibility = Show(provider == "custom");
        _keyRow.Visibility = Show(provider != "codex");
        _codexRow.Visibility = Show(provider == "codex");
        _key.ToolTip = L.T(provider == "custom" ? "可留空，填写后作为 Bearer Token 发送。" : "密钥加密存储在程序同目录。");
        _interval.IsEnabled = _schedule.IsChecked == true;
        string action = Online ? "测试查询上游" : "测试读取";
        _test.Content = L.T(action);
        Ui.Name(_test, action);
        if (!Online) return;

        var settings = new UpstreamConnection { Url = _url.Text.Trim(), International = _region.SelectedIndex == 1 };
        string target = UpstreamQuotaSource.Destination(provider, settings);
        _target.Text = (target.Length == 0 ? "" : L.T($"请求目标 · {target}", $"Destination · {target}") + "\n") +
            L.T(provider == "codex" ? "留空时从 PATH 查找 Codex CLI，并复用其 ChatGPT 登录。" : "只读额度查询，API Key 仅发送给所选上游。") + "\n" +
            L.T(_schedule.IsChecked == true ? "保存后按设定间隔发送额度请求。" : "手动查询时才会向上游发送额度请求。");
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void Browse(TextBox target, bool codex)
    {
        var picker = new OpenFileDialog
        {
            Filter = codex ? "Codex CLI (codex.exe)|codex.exe" : "JSON (*.json)|*.json",
            Title = L.T(codex ? "选择 Codex CLI" : "选择本地快照"), CheckFileExists = true
        };
        var owner = Application.Current.Windows.OfType<DashboardWindow>().FirstOrDefault(window => window.IsVisible);
        bool? chosen = owner is null ? picker.ShowDialog() : picker.ShowDialog(owner);
        if (chosen != true) return;
        try { target.Text = Storage.LocalPath(picker.FileName); }
        catch (IOException) { SetNotice("只接受本地磁盘上的文件。", Ui.Warm); }
    }

    private Account BuildAccount()
    {
        string path = _path.Text.Trim().Trim('"');
        if (!Online && path.Length != 0)
        {
            try { Storage.LocalPath(path); }
            catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
            { throw new SourceException("只接受本地磁盘上的文件。", ConnectionState.NeedsSetup); }
        }
        if (!Online || Provider.Key == "custom") UsageParser.ParseFields(_fields.Text);
        UpstreamConnection? upstream = null;
        if (Online)
        {
            bool scheduleEnabled = _schedule.IsChecked == true;
            bool validInterval = int.TryParse(_interval.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) &&
                minutes is >= 1 and <= UpstreamConnection.MaximumIntervalMinutes;
            if (scheduleEnabled && !validInterval)
                throw new SourceException("请输入 1 到 1440 分钟的上游查询间隔。", ConnectionState.NeedsSetup);
            upstream = new()
            {
                ApiKey = Provider.Key == "codex" ? "" : _key.Password.Trim(),
                Url = Provider.Key == "custom" ? _url.Text.Trim() : "",
                CodexPath = Provider.Key == "codex" ? _codexPath.Text.Trim().Trim('"') : "",
                International = Provider.Key == "minimax" && _region.SelectedIndex == 1,
                ScheduleEnabled = scheduleEnabled,
                IntervalMinutes = validInterval ? minutes : _original?.Upstream?.IntervalMinutes ?? UpstreamConnection.DefaultIntervalMinutes
            };
        }
        var account = (_original ?? new Account()) with
        {
            Provider = Provider.Key, Alias = _name.Text.Trim(), FilePath = path, Fields = _fields.Text.Trim(),
            Enabled = _enabled.IsChecked == true, Pinned = _pinned.IsChecked == true, Upstream = upstream
        };
        if (Online) UpstreamQuotaSource.Validate(account);
        return account;
    }

    private async Task TestAsync()
    {
        if (_disposed) return;
        try
        {
            _test.IsEnabled = false;
            SetNotice("正在读取额度…", Ui.Muted);
            var result = await _app.TestAsync(BuildAccount(), _close.Token);
            var first = result.Windows[0];
            SetNotice(L.T($"读到 {result.Windows.Length} 个额度窗口。", $"Read {result.Windows.Length} quota windows.") +
                $" {L.QuotaLabel(first.Label)} · {first.Value(false)} · {first.ResetTime(DateTimeOffset.UtcNow)}", Ui.Accent);
        }
        catch (OperationCanceledException) { }
        catch (SourceException error) { SetNotice(error.Message, Ui.Warm); }
        finally { if (!_disposed) _test.IsEnabled = true; }
    }

    private void Save()
    {
        try
        {
            _app.SaveAccount(BuildAccount());
            _saved();
        }
        catch (SourceException error) { SetNotice(error.Message, Ui.Warm); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        { SetNotice("设置保存失败。请将程序放到可写的本地目录。", Ui.Danger); }
    }

    private void Remove()
    {
        if (_original is null) return;
        try { _app.RemoveAccount(_original); _removed(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        { SetNotice("设置保存失败。请将程序放到可写的本地目录。", Ui.Danger); }
    }

    private void SetNotice(string text, Brush brush)
    {
        _status.Text = L.T(text);
        _status.Foreground = brush;
        Motion.FadeIn(_status, Motion.Quick);
    }

    private StackPanel PathField(Panel parent, string label, TextBox input, bool codex)
    {
        var row = Ui.Columns(Ui.Star, GridLength.Auto);
        row.Children.Add(input);
        Ui.Name(input, label);
        var choose = Ui.Button("浏览", () => Browse(input, codex));
        choose.Margin = new Thickness(6, 0, 0, 0);
        Ui.Add(row, choose, 1);
        return Form.Field(parent, label, row);
    }

    private static Button GlyphButton(string glyph, string label, Action action)
    {
        var button = Ui.Button(glyph, action, "Plain");
        button.FontFamily = new FontFamily("Segoe MDL2 Assets");
        button.FontSize = 11;
        button.Width = 32;
        button.Height = 32;
        button.Padding = new Thickness(0);
        button.ToolTip = L.T(label);
        Ui.Name(button, label);
        return button;
    }
}
