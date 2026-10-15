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

    // Wrong keys typed or put in a link: after MaxWrongKeys from one address within WrongKeyWindow, that address
    // can't try keys for WrongKeyLockout (even the right one), so a short key can't be guessed by trying many.
    // A device that already has the cookie keeps working.
    private const int MaxWrongKeys = 10;
    private static readonly TimeSpan WrongKeyWindow = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan WrongKeyLockout = TimeSpan.FromMinutes(10);
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (int Count, DateTimeOffset Since, DateTimeOffset LockedUntil)> _wrongKeys = new();

    public async Task InvokeAsync(HttpContext context)
    {
        var key = options.CurrentValue.Key.Trim();
        if (key.Length == 0 || IsAlwaysPublic(context.Request.Path))
        {
            await next(context);
            return;
        }

        if (Matches(context.Request.Cookies[CookieName], key))
        {
            await next(context);
            return;
        }

        var fromQuery = context.Request.Query[QueryName].ToString();
        var client = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (fromQuery.Length > 0)
        {
            if (IsBlocked(client))
            {
                await WritePrivatePageAsync(context, StatusCodes.Status429TooManyRequests, "Too many wrong keys. Try again in a few minutes.");
                return;
            }

            if (Matches(fromQuery, key))
            {
                Remember(context, key);
                await next(context);
                return;
            }

            RecordWrongKey(client);
            await WritePrivatePageAsync(context, StatusCodes.Status401Unauthorized, "That key isn't right.");
            return;
        }

        await WritePrivatePageAsync(context, StatusCodes.Status401Unauthorized, message: null);
    }

    /// <summary>
    /// "This frame is private", with a box to type the access key. Plain HTML (works on Safari 12, no script). The form
    /// sends the key as ?key=, the same as an access link, so the address bar then holds the full link: ready to add to
    /// an iPad's home screen.
    /// </summary>
    private static Task WritePrivatePageAsync(HttpContext context, int status, string? message)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";

        var action = System.Net.WebUtility.HtmlEncode(context.Request.PathBase + context.Request.Path);
        var notice = message is null
            ? ""
            : $"<p style=\"color:#f2878a\">{System.Net.WebUtility.HtmlEncode(message)}</p>";

        return context.Response.WriteAsync(
            "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
            "<title>Frameinator</title></head>" +
            "<body style=\"margin:0;background:#000;color:#a1a1a1;font-family:-apple-system,'Segoe UI',Roboto,sans-serif;text-align:center;padding:20vh 16px 0\">" +
            "<p style=\"font-size:1.1rem;color:#e5e7eb\">This frame is private.</p>" +
            "<p>Enter its access key, or open it with its access link.</p>" +
            $"<form method=\"get\" action=\"{action}\" style=\"margin:1.5rem 0\">" +
            "<input name=\"key\" type=\"password\" autocomplete=\"current-password\" autocapitalize=\"off\" autocorrect=\"off\" " +
            "spellcheck=\"false\" placeholder=\"Access key\" aria-label=\"Access key\" required " +
            "style=\"width:16rem;max-width:70%;padding:.6rem .9rem;border:1px solid #333;border-radius:.5rem;background:#111;color:#e5e7eb;font-size:1rem\"> " +
            "<button type=\"submit\" style=\"padding:.6rem 1.2rem;border:0;border-radius:.5rem;background:#accbfa;color:#000;font-size:1rem;font-weight:500\">Open</button>" +
            "</form>" +
            notice +
            "</body></html>");
    }

    private bool IsBlocked(string client)
    {
        lock (_gate)
        {
            return _wrongKeys.TryGetValue(client, out var state) && DateTimeOffset.UtcNow < state.LockedUntil;
        }
    }

    private void RecordWrongKey(string client)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            if (_wrongKeys.Count > 1024)
            {
                foreach (var stale in _wrongKeys.Where(e => now - e.Value.Since > WrongKeyWindow && now >= e.Value.LockedUntil)
                             .Select(e => e.Key).ToList())
                {
                    _wrongKeys.Remove(stale);
                }
            }

            var state = _wrongKeys.TryGetValue(client, out var existing) && now - existing.Since <= WrongKeyWindow
                ? existing
                : (Count: 0, Since: now, LockedUntil: DateTimeOffset.MinValue);

            state.Count++;
            if (state.Count >= MaxWrongKeys)
            {
                state = (0, now, now + WrongKeyLockout);
            }

            _wrongKeys[client] = state;
        }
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
