using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace QuotaRail;

internal sealed record ReleaseAsset(Version Version, string FileName, Uri Url, string Sha256, long Length);
internal sealed record ReleaseInfo(Version Version, ReleaseAsset? Asset);

internal sealed class ReleaseUpdater(HttpMessageHandler? handler = null) : IDisposable
{
    public const string Repository = "GGbond553/QuotaRail";
    public static string LocalVersion => Format(CurrentVersion);
    internal static string Format(Version version) => version.Revision > 0 ? version.ToString(4) : version.ToString(3);
    public static string UpdateDirectory => Storage.LocalPath(Path.Combine(Storage.DirectoryPath, "updates"));
    private static Version CurrentVersion => Assembly.GetExecutingAssembly().GetName().Version!;
    private const long MaxPackageBytes = 180 * 1024 * 1024;
    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(12)
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public async Task<ReleaseInfo?> CheckAsync(CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = Request(new Uri($"https://api.github.com/repos/{Repository}/releases/latest"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var bytes = await ReadReleaseAsync(response.Content, timeout.Token).ConfigureAwait(false);
        var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        return Parse(bytes, CurrentVersion, arch);
    }

    internal static ReleaseInfo Parse(ReadOnlyMemory<byte> payload, Version current, string arch)
    {
        using var json = JsonDocument.Parse(payload);
        var release = json.RootElement;
        string tag = release.At("tag_name").String() ?? "";
        if (release.At("draft").ValueKind == JsonValueKind.True || release.At("prerelease").ValueKind == JsonValueKind.True ||
            !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) || version.Build < 0 ||
            tag != "v" + (version.Revision > 0 ? version.ToString(4) : version.ToString(3)))
            throw new InvalidDataException("Unrecognized release tag.");
        if (Normalize(version) <= Normalize(current)) return new(version, null);
        string expected = $"QuotaRail-{tag}-win-{arch}.zip";
        string prefix = $"https://github.com/{Repository}/releases/download/{tag}/";
        foreach (var asset in release.At("assets").Items())
        {
            string? url = asset.At("browser_download_url").String();
            string? digest = asset.At("digest").String();
            double? size = asset.At("size").Number();
            if (asset.At("name").String() != expected || url != prefix + expected ||
                digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
                digest.AsSpan(7).IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0 || size is not (> 0 and <= MaxPackageBytes))
                continue;
            return new(version, new(version, expected, new Uri(url), digest[7..], (long)size.Value));
        }
        return new(version, null);
    }

    public async Task<string> DownloadAsync(ReleaseAsset asset, CancellationToken cancellation, string? outputDirectory = null)
    {
        var folder = outputDirectory is null ? UpdateDirectory : Storage.LocalPath(outputDirectory);
        Directory.CreateDirectory(folder);
        string destination = Storage.LocalPath(Path.Combine(folder, asset.FileName));
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var token = timeout.Token;
        try
        {
            using var response = await GetAssetAsync(asset.Url, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length != asset.Length)
                throw new InvalidDataException("Release asset length differs from metadata.");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using (var target = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[64 * 1024];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
                {
                    total += read;
                    if (total > asset.Length) throw new InvalidDataException("Release asset exceeded its advertised size.");
                    hash.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                }
                if (total != asset.Length || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(asset.Sha256)))
                    throw new InvalidDataException("Release asset failed SHA-256 verification.");
                await target.FlushAsync(token).ConfigureAwait(false);
            }
            File.Move(temporary, destination, true);
            return destination;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private async Task<HttpResponseMessage> GetAssetAsync(Uri uri, CancellationToken token)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (!AllowedAssetUri(uri)) throw new InvalidDataException("Release asset redirected outside GitHub.");
            using var request = Request(uri);
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return response;
            using (response)
            {
                if (response.Headers.Location is not Uri next) throw new InvalidDataException("Missing GitHub redirect location.");
                uri = next.IsAbsoluteUri ? next : new Uri(uri, next);
            }
        }
        throw new InvalidDataException("Too many GitHub release asset redirects.");
    }

    internal static bool AllowedAssetUri(Uri uri) =>
        uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
         uri.AbsolutePath.StartsWith($"/{Repository}/releases/download/", StringComparison.Ordinal) ||
         uri.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com");

    private static async Task<byte[]> ReadReleaseAsync(HttpContent content, CancellationToken token)
    {
        const int limit = 1024 * 1024;
        if (content.Headers.ContentLength > limit) throw new InvalidDataException("GitHub release metadata is too large.");
        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var data = new MemoryStream();
        var buffer = new byte[8192];
        int length;
        while ((length = await stream.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            if (data.Length + length > limit) throw new InvalidDataException("GitHub release metadata is too large.");
            data.Write(buffer, 0, length);
        }
        return data.ToArray();
    }

    private static HttpRequestMessage Request(Uri url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("QuotaRail");
        return request;
    }

    public static bool IsNewer(Version version) => Normalize(version) > Normalize(CurrentVersion);

    // Release tags carry three or four components (0.1.2, 0.1.2.1). Comparing the raw Version values
    // would make 0.1.2 look newer than 0.1.2.0, so both sides are padded before the comparison.
    private static Version Normalize(Version version) =>
        new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
    public void Dispose() => _http.Dispose();
}
