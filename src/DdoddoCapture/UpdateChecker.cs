using System.Diagnostics;
using System.Numerics;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DdoddoCapture;

internal sealed record ReleaseInfo(string Version, string PageUrl, string Notes);

/// <summary>GitHub Releases에서 최신 버전을 조용히 확인한다.</summary>
internal static class UpdateChecker
{
    private const string ApiUrl = "https://api.github.com/repos/dukdo2/DdoddoCapture/releases/latest";
    private const string RepositoryUrl = "https://github.com/dukdo2/DdoddoCapture";
    private const string SponsorsUrl = "https://github.com/sponsors/dukdo2";
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DdoddoCapture", CurrentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    internal static string CurrentVersion
    {
        get
        {
            var assembly = System.Reflection.Assembly.GetEntryAssembly() ?? typeof(UpdateChecker).Assembly;
            var version = assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                       .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion
                   ?? assembly.GetName().Version?.ToString(3)
                   ?? "0.2.0";
            var metadata = version.IndexOf('+');
            return metadata < 0 ? version : version[..metadata];
        }
    }

    internal static async Task<ReleaseInfo?> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await Client.GetAsync(ApiUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = json.RootElement;
            var tag = root.TryGetProperty("tag_name", out var tagValue) ? tagValue.GetString() : null;
            var page = root.TryGetProperty("html_url", out var pageValue) ? pageValue.GetString() : null;
            var notes = root.TryGetProperty("body", out var bodyValue) ? bodyValue.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag) || !IsAllowedUrl(page)) return null;
            return new ReleaseInfo(tag, page!, notes ?? "이번 버전의 바뀐 점이 등록되지 않았습니다.");
        }
        catch (OperationCanceledException) { return null; }
        catch (HttpRequestException) { return null; }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    internal static async Task<ReleaseInfo?> GetUpdateAsync(CancellationToken cancellationToken = default)
    {
        var latest = await GetLatestAsync(cancellationToken).ConfigureAwait(false);
        return latest != null && CompareVersions(latest.Version, CurrentVersion) > 0 ? latest : null;
    }

    internal static int CompareVersions(string left, string right)
    {
        if (!TryParseVersion(left, out var a) || !TryParseVersion(right, out var b))
            return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);

        for (var i = 0; i < Math.Max(a.Core.Length, b.Core.Length); i++)
        {
            var x = i < a.Core.Length ? a.Core[i] : BigInteger.Zero;
            var y = i < b.Core.Length ? b.Core[i] : BigInteger.Zero;
            var comparison = x.CompareTo(y);
            if (comparison != 0) return comparison;
        }

        if (a.PreRelease.Length == 0) return b.PreRelease.Length == 0 ? 0 : 1;
        if (b.PreRelease.Length == 0) return -1;
        for (var i = 0; i < Math.Min(a.PreRelease.Length, b.PreRelease.Length); i++)
        {
            var x = a.PreRelease[i];
            var y = b.PreRelease[i];
            var xn = BigInteger.TryParse(x, out var xv);
            var yn = BigInteger.TryParse(y, out var yv);
            var comparison = xn && yn ? xv.CompareTo(yv)
                : xn ? -1
                : yn ? 1
                : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
            if (comparison != 0) return comparison;
        }
        return a.PreRelease.Length.CompareTo(b.PreRelease.Length);
    }

    private static bool TryParseVersion(string value, out ParsedVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var text = value.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        var plus = text.IndexOf('+');
        if (plus >= 0) text = text[..plus];
        var dash = text.IndexOf('-');
        var coreText = dash >= 0 ? text[..dash] : text;
        var preText = dash >= 0 ? text[(dash + 1)..] : string.Empty;
        if (coreText.Length == 0 || (dash >= 0 && preText.Length == 0)) return false;
        var components = coreText.Split('.');
        var core = new BigInteger[components.Length];
        for (var i = 0; i < components.Length; i++)
            if (!BigInteger.TryParse(components[i], out core[i]) || core[i] < 0) return false;
        var pre = preText.Length == 0 ? Array.Empty<string>() : preText.Split('.');
        if (pre.Any(part => part.Length == 0 || part.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch != '-'))) return false;
        version = new ParsedVersion(core, pre);
        return true;
    }

    private readonly record struct ParsedVersion(BigInteger[] Core, string[] PreRelease);

    internal static bool IsAllowedUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        var value = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return value.Equals(SponsorsUrl, StringComparison.OrdinalIgnoreCase)
            || value.Equals(RepositoryUrl, StringComparison.OrdinalIgnoreCase)
            || value.StartsWith(RepositoryUrl + "/", StringComparison.OrdinalIgnoreCase);
    }

    internal static void OpenUrl(string? url)
    {
        if (!IsAllowedUrl(url)) return;
        try { Process.Start(new ProcessStartInfo(url!) { UseShellExecute = true }); }
        catch { }
    }
}
