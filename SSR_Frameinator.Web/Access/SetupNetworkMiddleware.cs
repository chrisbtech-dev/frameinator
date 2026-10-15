using Microsoft.Extensions.Options;
using SSR_Frameinator.Core.Setup;

namespace SSR_Frameinator.Web.Access;

/// <summary>
/// Keeps the setup page on the local network unless <see cref="SetupOptions.AllowRemote"/> (env Setup__AllowRemote)
/// is on: from a public address, /setup and the connection it runs over (/_blazor) answer 404, as if they didn't
/// exist. A backstop for a reverse proxy that forwards everything; the frame itself is unaffected.
///
/// Through a reverse proxy, the address checked is the real visitor's (from X-Forwarded-For, trusted only from
/// local addresses and only one hop deep: see Program.cs). With two proxies in a row (e.g. Cloudflare in front of
/// Nginx Proxy Manager) visitors show up as the outer proxy's public address, so setup stays blocked: it fails
/// closed, never open.
/// </summary>
public sealed class SetupNetworkMiddleware(RequestDelegate next, IOptionsMonitor<SetupOptions> options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (IsSetupPath(context.Request.Path)
            && !options.CurrentValue.AllowRemote
            && !LocalNetwork.Contains(context.Connection.RemoteIpAddress))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next(context);
    }

    public static bool IsSetupPath(PathString path) =>
        path.StartsWithSegments("/setup", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/_blazor", StringComparison.OrdinalIgnoreCase);
}
