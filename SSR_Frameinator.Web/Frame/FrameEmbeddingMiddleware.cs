namespace SSR_Frameinator.Web.Frame;

/// <summary>
/// Lets the frame be shown inside another page (e.g. a Corsair iCUE web widget, a dashboard's iframe). Blazor and
/// antiforgery mark every page as "same origin only" (X-Frame-Options, CSP frame-ancestors); that stays on for
/// /setup, so no other site can overlay the PIN form, and is lifted for the frame page and its /frame/* requests,
/// where there's nothing to trick anyone into (the worst a framing page can do is skip a photo).
/// </summary>
public sealed class FrameEmbeddingMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (IsFramePath(context.Request.Path))
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers.Remove("X-Frame-Options");
                if (context.Response.Headers.ContentSecurityPolicy.ToString().Trim() is "frame-ancestors 'self'")
                {
                    context.Response.Headers.Remove("Content-Security-Policy");
                }

                return Task.CompletedTask;
            });
        }

        return next(context);
    }

    private static bool IsFramePath(PathString path) =>
        path == "/" || path.StartsWithSegments("/frame", StringComparison.OrdinalIgnoreCase);
}
