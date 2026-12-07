using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace QuotaRail;

internal sealed class ConnectionWindow : Window
{
    private readonly AppController _app;
    private readonly Account? _original;
    private readonly ComboBox _provider;
    private readonly TextBox _name, _path, _fields;
    private readonly CheckBox _enabled, _pinned;
    private readonly TextBlock _hint, _status;
    private readonly Button _test;
    private readonly Button _claude;
    private readonly CancellationTokenSource _close = new();

    public ConnectionWindow(AppController app, Account? account)
    {
        _app = app;
        _original = account;
        Title = L.T(account is null ? "添加服务" : "编辑连接");
        Owner = Application.Current.Windows.OfType<DashboardWindow>().FirstOrDefault(window => window.IsActive);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Width = 570;
        Height = 600;
        MinHeight = 450;
        Background = Ui.Canvas;
        FontFamily = Ui.Family;
        Closed += (_, _) => { _close.Cancel(); _close.Dispose(); };

        var body = new StackPanel { Margin = new Thickness(22) };
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        body.Children.Add(Ui.Label(Title, 23, Ui.Text, true));
        _provider = DashboardWindow.Combo(ProviderCatalog.All.Select(item => item.Name),
            Math.Max(0, Array.FindIndex(ProviderCatalog.All, item => item.Key == (account?.Provider ?? "go"))));
        _provider.IsEnabled = account is null;
        Field(body, "服务商", _provider);
        _name = new TextBox { Text = account?.Alias ?? "", MaxLength = 64 };
        Field(body, "账户别名（可选）", _name);
        _path = new TextBox { Text = account?.FilePath ?? "", ToolTip = L.T("支持绝对路径或程序目录下的相对路径。") };
        var file = Ui.Columns(Ui.Star, GridLength.Auto);
        file.Children.Add(_path);
        Ui.Name(_path, "本地额度文件");
        var choose = Ui.Button("浏览", Browse);
        choose.Margin = new Thickness(6, 0, 0, 0);
        Ui.Add(file, choose, 1);
        Field(body, "本地额度文件", file);
        _hint = Ui.Wrapped("", 11);
        _hint.Margin = new Thickness(0, 4, 0, 0);
        body.Children.Add(_hint);
        _claude = Ui.Button("复制状态栏命令", () =>
        {
            try { Clipboard.SetText(ClaudeBridge.Command); SetNotice("已复制。", Ui.Accent); }
            catch (System.Runtime.InteropServices.ExternalException) { SetNotice("暂时无法写入剪贴板。", Ui.Warm); }
        });
        _claude.HorizontalAlignment = HorizontalAlignment.Left;
        _claude.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(_claude);
        _fields = new TextBox { Text = account?.Fields ?? "", AcceptsReturn = true, Height = 62, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Field(body, "字段映射（可选）", _fields);
        body.Children.Add(Ui.Wrapped("标准 windows 数组可留空。每行可写 标签 | $.used | $.reset | remaining。", 11));
        _enabled = DashboardWindow.Check("持续刷新此服务", account?.Enabled ?? true);
        _pinned = DashboardWindow.Check("在任务栏常驻显示", account?.Pinned ?? true);
        body.Children.Add(_enabled);
        body.Children.Add(_pinned);
        var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        _test = Ui.Button("测试读取", () => _ = TestAsync());
        actions.Children.Add(_test);
        var save = Ui.Button("保存连接", Save, "Primary");
        save.Margin = new Thickness(8, 0, 8, 0);
        actions.Children.Add(save);
        if (account is not null) actions.Children.Add(Ui.Button("移除此服务", Remove, "Plain"));
        body.Children.Add(actions);
        _status = Ui.Wrapped("", 12);
        _status.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(_status);
        _provider.SelectionChanged += (_, _) => Describe();
        Describe();
    }

    private ProviderDefinition Provider => ProviderCatalog.All[Math.Max(0, _provider.SelectedIndex)];

    private void Describe()
    {
        _claude.Visibility = Provider.Key == "claude" ? Visibility.Visible : Visibility.Collapsed;
        _hint.Text = L.T(Provider.Key switch
        {
            "codex" => "留空可从本机 Codex 会话日志读取额度，也可指定本地 JSON。",
            "claude" => "留空可使用 Claude Code 状态栏快照。将采集命令接入 Claude Code，或选择本地 JSON。",
            _ => "选择本地 JSON 快照。由你或外部工具提供文件，QuotaRail 只读取本地内容。"
        });
    }

    private void Browse()
    {
        var picker = new OpenFileDialog { Filter = "JSON (*.json)|*.json", Title = L.T("选择本地快照"), CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        try { _path.Text = Storage.LocalPath(picker.FileName); }
        catch (IOException) { SetNotice("只接受本地磁盘上的文件。", Ui.Warm); }
    }

    private Account Form()
    {
        string path = _path.Text.Trim().Trim('"');
        if (path.Length != 0)
        {
            try { Storage.LocalPath(path); }
            catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
            { throw new SourceException("只接受本地磁盘上的文件。", ConnectionState.NeedsSetup); }
        }
        UsageParser.ParseFields(_fields.Text);
        return (_original ?? new Account()) with
        {
            Provider = Provider.Key, Alias = _name.Text.Trim(), FilePath = path, Fields = _fields.Text.Trim(),
            Enabled = _enabled.IsChecked == true, Pinned = _pinned.IsChecked == true
        };
    }

    private async Task TestAsync()
    {
        try
        {
            _test.IsEnabled = false;
            SetNotice("正在读取额度…", Ui.Muted);
            var result = await _app.TestAsync(Form(), _close.Token);
            var first = result.Windows[0];
            SetNotice(L.T($"读到 {result.Windows.Length} 个额度窗口。", $"Read {result.Windows.Length} quota windows.") +
                $" {L.QuotaLabel(first.Label)} · {first.Value(false)} · {first.ResetTime(DateTimeOffset.UtcNow)}", Ui.Accent);
        }
        catch (OperationCanceledException) { }
        catch (SourceException error) { SetNotice(error.Message, Ui.Warm); }
        finally { _test.IsEnabled = true; }
    }

    private void Save()
    {
        try { _app.SaveAccount(Form()); Close(); }
        catch (SourceException error) { SetNotice(error.Message, Ui.Warm); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        { SetNotice("设置保存失败。请将程序放到可写的本地目录。", Ui.Danger); }
    }

    private void Remove()
    {
        if (_original is null || MessageBox.Show(this,
            L.T($"移除 {_original.DisplayName} 的连接？", $"Remove the {_original.DisplayName} connection?"), Title,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { _app.RemoveAccount(_original); Close(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        { SetNotice("设置保存失败。请将程序放到可写的本地目录。", Ui.Danger); }
    }

    private void SetNotice(string text, System.Windows.Media.Brush brush)
    {
        _status.Text = L.T(text);
        _status.Foreground = brush;
    }

    private static void Field(Panel parent, string label, FrameworkElement value)
    {
        var caption = Ui.Label(label, 12, Ui.Muted);
        caption.Margin = new Thickness(0, 11, 0, 4);
        parent.Children.Add(caption);
        Ui.Name(value, label);
        parent.Children.Add(value);
    }
}
