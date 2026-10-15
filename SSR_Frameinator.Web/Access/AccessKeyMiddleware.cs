using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace SSR_Frameinator.Web.Access;

/// <summary>
/// Optional access key for exposing Frameinator beyond the home network (e.g. through a reverse proxy).
/// Bound from "Access" (env <c>Access__Key</c> on the web container). Empty = no key required (local network).
/// </summary>
public sealed class AccessOptions
{
    public const int RecommendedMinLength = 16;

    public string Key { get; set; } = "";

    public bool Enabled => !string.IsNullOrWhiteSpace(Key);
}

/// <summary>
/// When an access key is configured, everything except health checks and static files needs it: the frame,
/// its photos, and the setup page. Open the frame once as <c>/?key=…</c>; the key is then remembered in an
/// HttpOnly cookie so the frame's photo requests and reloads keep working.
///
/// The key stays in the address (no redirect that strips it) on purpose: on iOS a home-screen web app has its
/// own cookie jar, so a bookmark or home-screen icon must carry the key itself to keep working.
/// The cookie is set by the server, not script, so Safari's 7-day limit on script-set cookies doesn't apply.
/// </summary>
public sealed class AccessKeyMiddleware(RequestDelegate next, IOptionsMonitor<AccessOptions> options)
{
    public const string QueryName = "key";
    public const string CookieName = "frameinator_key";

    // Files with these extensions carry no photos or settings (fingerprinted CSS/JS, the sample preview, fonts,
    // the home-screen icon), so they stay reachable. Photos come from /frame/image/{id}, which has no extension.
    private static readonly HashSet<string> PublicExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".css", ".js", ".map", ".svg", ".ico", ".png", ".woff", ".woff2", ".br", ".gz",
    };

    public async Task InvokeAsync(HttpContext context)
    {
        var key = options.CurrentValue.Key.Trim();
        if (key.Length == 0 || IsAlwaysPublic(context.Request.Path))
        {
            await next(context);
            return;
        }

        var fromQuery = context.Request.Query[QueryName].ToString();
        if (Matches(fromQuery, key))
        {
            Remember(context, key);
            await next(context);
            return;
        }

        if (Matches(context.Request.Cookies[CookieName], key))
        {
            await next(context);
            return;
        }

        // Deliberately plain: no hint about what's behind it.
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(
            "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\">" +
            "<title>Frameinator</title></head><body style=\"background:#000;color:#a1a1a1;font-family:sans-serif;" +
            "text-align:center;padding-top:20vh\"><p>This frame is private.</p><p>Open it with its access link.</p></body></html>");
    }

    private static bool IsAlwaysPublic(PathString path)
    {
        var value = path.Value ?? "";
        return value.Equals("/health", StringComparison.OrdinalIgnoreCase)
            || value.Equals("/alive", StringComparison.OrdinalIgnoreCase)
            || PublicExtensions.Contains(Path.GetExtension(value));
    }

    private static void Remember(HttpContext context, string key)
    {
        if (Matches(context.Request.Cookies[CookieName], key))
        {
            return; // already remembered; don't reset the cookie on every photo
        }

        context.Response.Cookies.Append(CookieName, key, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            MaxAge = TimeSpan.FromDays(400), // the longest browsers allow
        });
    }

    private static bool Matches(string? candidate, string key) =>
        !string.IsNullOrEmpty(candidate)
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(candidate.Trim()), Encoding.UTF8.GetBytes(key));
}
