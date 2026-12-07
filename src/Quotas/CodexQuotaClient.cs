using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace QuotaRail;

internal static class CodexQuotaClient
{
    private const string Executable = "codex.exe";

    public static string ValidatePath(string path)
    {
        try
        {
            if (Path.IsPathFullyQualified(path) && string.Equals(Path.GetFileName(path), Executable, StringComparison.OrdinalIgnoreCase))
                return Storage.LocalPath(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        throw new SourceException("请选择本地的 codex.exe 文件。", ConnectionState.NeedsSetup);
    }

    public static async Task<JsonDocument> ReadAsync(string path, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(FindExecutable(path))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Storage.DirectoryPath
        };
        foreach (string setting in new[] { "check_for_update_on_startup=false", "analytics.enabled=false", "otel.exporter=\"none\"",
            "otel.metrics_exporter=\"none\"", "otel.trace_exporter=\"none\"", "features.plugins=false", "features.remote_plugin=false" })
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(setting);
        }
        start.ArgumentList.Add("app-server");
        start.ArgumentList.Add("--listen");
        start.ArgumentList.Add("stdio://");

        Process process;
        try { process = Process.Start(start) ?? throw new InvalidOperationException(); }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        { throw new SourceException("无法启动 Codex CLI，请检查安装路径。", ConnectionState.NeedsSetup); }

        using (process)
        using (var drain = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
        {
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, drain.Token);
            try { return await ReadProtocolAsync(process.StandardOutput, process.StandardInput, cancellation).ConfigureAwait(false); }
            finally
            {
                drain.Cancel();
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception) { }
                try { await stderr.ConfigureAwait(false); }
                catch (Exception error) when (error is IOException or OperationCanceledException) { }
            }
        }
    }

    internal static async Task<JsonDocument> ReadProtocolAsync(TextReader output, TextWriter input, CancellationToken token)
    {
        string initialize = JsonSerializer.Serialize(new
        {
            id = 1, method = "initialize", @params = new
            {
                clientInfo = new { name = "quotarail", title = "QuotaRail", version = ReleaseUpdater.LocalVersion }
            }
        });
        await SendAsync(initialize).ConfigureAwait(false);
        using var ready = await ReadResultAsync(output, 1, token).ConfigureAwait(false);
        await SendAsync("""{"method":"initialized"}""").ConfigureAwait(false);
        await SendAsync("""{"method":"account/rateLimits/read","id":2}""").ConfigureAwait(false);
        return await ReadResultAsync(output, 2, token).ConfigureAwait(false);

        async Task SendAsync(string line)
        {
            await input.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
            await input.FlushAsync(token).ConfigureAwait(false);
        }
    }

    private static async Task<JsonDocument> ReadResultAsync(TextReader output, int id, CancellationToken cancellation)
    {
        for (int count = 0; count < 96; count++)
        {
            var line = await output.ReadLineAsync(cancellation).ConfigureAwait(false);
            if (line is null) break;
            if (line.Length > 1_048_576) throw new SourceException("上游额度响应超过大小限制。");
            using var packet = JsonDocument.Parse(line);
            if (packet.RootElement.At("id").Number() != id) continue;
            var result = packet.RootElement.At("result");
            if (result.ValueKind == JsonValueKind.Object) return JsonDocument.Parse(result.GetRawText());
            string error = packet.RootElement.At("error").At("message").String() ?? "";
            if (error.Contains("ChatGPT account", StringComparison.OrdinalIgnoreCase) ||
                error.Contains("not logged in", StringComparison.OrdinalIgnoreCase))
                throw new SourceException("请先使用 ChatGPT 账户登录 Codex CLI。", ConnectionState.NeedsSetup);
            break;
        }
        throw new SourceException(id == 1 ? "Codex CLI 无法初始化额度连接。" : "Codex CLI 未能读取上游额度。");
    }

    private static string FindExecutable(string selected)
    {
        if (selected.Length > 0)
        {
            string executable = ValidatePath(selected);
            if (File.Exists(executable)) return executable;
        }
        else
        {
            foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                try
                {
                    string candidate = ValidatePath(Path.Combine(directory.Trim('"'), Executable));
                    if (File.Exists(candidate)) return candidate;
                }
                catch (Exception error) when (error is SourceException or ArgumentException) { }
            }
        }
        throw new SourceException("找不到 Codex CLI，请安装后选择 codex.exe。", ConnectionState.NeedsSetup);
    }
}
