namespace SSR_Frameinator.Core.Immich;

/// <summary>
/// Immich connection settings, bound from the "Immich" section. Sources, later wins:
/// appsettings.json -> environment variables (Aspire parameters, Docker -e) -> data/settings.json (setup page).
/// Coerced in Program.cs (PostConfigure) so nothing downstream sees nulls or an unusable URL.
/// </summary>
public sealed class ImmichOptions
{
    public string ServerUrl { get; set; } = "";

    /// <summary>Plain-text key. Only from environment/appsettings; the setup page never writes this.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>Data Protection-encrypted key written by the setup page. Wins over <see cref="ApiKey"/>.</summary>
    public string ApiKeyProtected { get; set; } = "";

    /// <summary>Albums to show. Empty means "use the default pool".</summary>
    public List<string> AlbumIds { get; set; } = [];

    public bool IsConfigured => ServerUrl.Length > 0 && ApiKey.Length > 0;

    /// <summary>Base for Immich API calls, e.g. http://192.168.1.50:2283/ (always ends in a slash).</summary>
    public Uri BaseUri => new(ServerUrl + "/");

    /// <summary>
    /// Trims whitespace and trailing slashes, and drops a pasted "/api" suffix, so
    /// "http://host:2283/api/" and "http://host:2283" end up the same.
    /// </summary>
    public static string NormalizeServerUrl(string? url)
    {
        var normalized = (url ?? "").Trim().TrimEnd('/');
        if (normalized.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^4];
        }

        return normalized;
    }

    /// <summary>True for an absolute http(s) URL.</summary>
    public static bool IsValidServerUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
