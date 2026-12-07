using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace QuotaRail;

internal sealed class UpstreamQuotaSource(HttpMessageHandler? handler = null) : IDisposable
{
    private const int MaximumResponseBytes = 1024 * 1024;
    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(8),
        AutomaticDecompression = DecompressionMethods.All
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public static bool Supports(string provider) => provider is "codex" or "custom" || Address(provider, false) is not null;

    private static string? Address(string provider, bool international) => provider switch
    {
        "go" => "https://opencode.ai/inference/go/v1/usage",
        "zhipu" => "https://open.bigmodel.cn/api/monitor/usage/quota/limit",
        "zai" => "https://api.z.ai/api/monitor/usage/quota/limit",
        "minimax" => international ? "https://www.minimax.io/v1/token_plan/remains" : "https://www.minimax.cn/v1/token_plan/remains",
        "mimo" => "https://token-plan-cn.xiaomimimo.com/v1/platform/token_plan",
        "router" => "https://openrouter.ai/api/v1/key",
        _ => null
    };

    public static string Destination(string provider, UpstreamConnection settings)
    {
        if (provider == "codex") return "OpenAI · Codex CLI";
        return Endpoint(provider, settings)?.IdnHost ?? "";
    }

    private static Uri? Endpoint(string provider, UpstreamConnection settings) =>
        Uri.TryCreate(provider == "custom" ? settings.Url : Address(provider, settings.International), UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && uri.Host.Length != 0 ? uri : null;

    public static void Validate(Account account)
    {
        var settings = account.Upstream;
        if (settings is null || !Supports(account.Provider))
            throw new SourceException("此服务未配置上游额度接口。", ConnectionState.NeedsSetup);
        if (account.Provider == "codex")
        {
            if (settings.CodexPath.Length != 0) CodexQuotaClient.ValidatePath(settings.CodexPath);
            return;
        }
        if (Endpoint(account.Provider, settings) is null)
            throw new SourceException("请输入有效的 HTTPS 额度接口地址。", ConnectionState.NeedsSetup);
        if ((settings.ApiKey.Length == 0 && account.Provider != "custom") ||
            settings.ApiKey.Length > 8192 || settings.ApiKey.Any(character => character is < '!' or > '~'))
            throw new SourceException("请填写有效的额度查询 API Key。", ConnectionState.NeedsSetup);
    }

    public async Task<QuotaReading> ReadAsync(Account account, CancellationToken cancellation)
    {
        Validate(account);
        var settings = account.Upstream!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        try
        {
            using var data = account.Provider == "codex"
                ? await CodexQuotaClient.ReadAsync(settings.CodexPath, token).ConfigureAwait(false)
                : await ReadHttpAsync(account.Provider, settings, token).ConfigureAwait(false);
            var now = DateTimeOffset.UtcNow;
            var windows = UsageParser.Parse(account.Provider, data.RootElement, now, account.Fields);
            if (windows.Length == 0) throw new SourceException("上游未返回可识别的额度窗口。");
            return new(now, windows);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new SourceException("上游额度查询超时。"); }
        catch (HttpRequestException)
        { throw new SourceException("无法连接额度上游，请检查网络或代理。"); }
        catch (JsonException)
        { throw new SourceException("上游额度响应不是有效的 JSON。"); }
        catch (IOException)
        { throw new SourceException("无法完整读取上游额度响应。"); }
    }

    private async Task<JsonDocument> ReadHttpAsync(string provider, UpstreamConnection settings, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint(provider, settings)!);
        request.Headers.UserAgent.ParseAdd("QuotaRail");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (provider is "zhipu" or "zai") request.Headers.TryAddWithoutValidation("Authorization", settings.ApiKey);
        else if (settings.ApiKey.Length != 0) request.Headers.Authorization = new("Bearer", settings.ApiKey);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new SourceException("上游拒绝访问，请检查 API Key 和订阅权限。", ConnectionState.NeedsSetup);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var now = DateTimeOffset.UtcNow;
            var retry = response.Headers.RetryAfter;
            var after = retry?.Date ?? now.Add(retry?.Delta ?? TimeSpan.FromMinutes(5));
            throw new SourceException("上游请求过于频繁，稍后可再查询。", retryNotBefore: after);
        }
        if (!response.IsSuccessStatusCode)
            throw new SourceException(L.T($"上游额度查询失败（HTTP {(int)response.StatusCode}）。",
                $"The upstream quota request failed (HTTP {(int)response.StatusCode})."));

        if (response.Content.Headers.ContentLength > MaximumResponseBytes)
            throw new SourceException("上游额度响应超过大小限制。");
        await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int count;
        while ((count = await body.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            if (buffer.Length + count > MaximumResponseBytes) throw new SourceException("上游额度响应超过大小限制。");
            buffer.Write(chunk, 0, count);
        }
        return JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, (int)buffer.Length));
    }

    public void Dispose() => _http.Dispose();
}
