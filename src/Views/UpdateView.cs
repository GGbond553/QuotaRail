using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace QuotaRail;

internal sealed class UpdateView : StackPanel
{
    private readonly TextBlock _status = Ui.Wrapped("");
    private readonly Button _check;
    private readonly Button _download;
    private readonly Button _folder;
    private CancellationTokenSource? _operation;
    private ReleaseAsset? _asset;

    public UpdateView(bool demo)
    {
        var body = new StackPanel();
        body.Children.Add(Ui.Label(L.T($"当前版本 v{ReleaseUpdater.LocalVersion}", $"Version v{ReleaseUpdater.LocalVersion}"), 19, Ui.Text, true));
        var policy = Ui.Wrapped(demo ? "模拟模式不访问 GitHub。" : "仅在手动检查或下载时访问 GitHub。", 12);
        policy.Margin = new Thickness(0, 6, 0, 14);
        body.Children.Add(policy);
        var actions = new WrapPanel();
        _check = Ui.Button("检查更新", () => _ = RunAsync(download: false), "Primary");
        _check.IsEnabled = !demo;
        actions.Children.Add(_check);
        _download = Ui.Button("下载并校验", () => _ = RunAsync(download: true));
        _download.Visibility = Visibility.Collapsed;
        _download.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(_download);
        _folder = Ui.Button("打开下载位置", () =>
        {
            try { Process.Start(new ProcessStartInfo(ReleaseUpdater.UpdateDirectory) { UseShellExecute = true }); }
            catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            { Report("无法打开本地下载目录。", "Could not open the local downloads folder.", true); }
        });
        _folder.Margin = new Thickness(8, 0, 0, 0);
        _folder.Visibility = Visibility.Collapsed;
        actions.Children.Add(_folder);
        body.Children.Add(actions);
        _status.Margin = new Thickness(0, 11, 0, 0);
        body.Children.Add(_status);
        Children.Add(Ui.Card(body, 18));
        Unloaded += (_, _) => _operation?.Cancel();
    }

    private async Task RunAsync(bool download)
    {
        if (_operation is not null) return;
        using var operation = _operation = new CancellationTokenSource();
        _check.IsEnabled = _download.IsEnabled = false;
        try
        {
            using var updater = new ReleaseUpdater();
            if (download && _asset is not null)
            {
                Report("正在下载并验证 SHA-256…");
                await updater.DownloadAsync(_asset, operation.Token);
                Report("更新已校验。退出 QuotaRail 后将 ZIP 解压覆盖程序文件。");
                _folder.Visibility = Visibility.Visible;
                return;
            }
            _download.Visibility = Visibility.Collapsed;
            _asset = null;
            Report("正在检查 GitHub…");
            var release = await updater.CheckAsync(operation.Token);
            if (release is null) { Report("GitHub 上暂时没有正式发行版。"); return; }
            if (!ReleaseUpdater.IsNewer(release.Version)) { Report("当前已是最新正式版。"); return; }
            _asset = release.Asset;
            if (_asset is null) { Report("更新包缺少 SHA-256 或与此版本不兼容。", warning: true); return; }
            _download.Visibility = Visibility.Visible;
            string available = ReleaseUpdater.Format(release.Version);
            Report($"发现 v{available}。", $"Version v{available} is available.");
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
        { Report("无法连接 GitHub，请检查网络或代理后重试。", warning: true); }
        catch (Exception error) when (error is InvalidDataException or JsonException)
        { Report("更新包完整性检查失败。", warning: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { Report("无法写入程序同级的更新目录。", "Could not write to the update folder beside the application.", true); }
        finally
        {
            _operation = null;
            _check.IsEnabled = _download.IsEnabled = true;
        }
    }

    private void Report(string text, string? english = null, bool warning = false)
    {
        _status.Text = english is null ? L.T(text) : L.T(text, english);
        _status.Foreground = warning ? Ui.Warm : Ui.Muted;
        Motion.FadeIn(_status, Motion.Quick);
    }
}
