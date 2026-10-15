using SSR_Frameinator.Core.Assets;

namespace SSR_Frameinator.Web.Frame;

/// <summary>
/// Plain HTTP endpoints polled by wwwroot/frame.js. Images are proxied through here so the browser
/// never talks to Immich (and never sees its address or API key).
/// </summary>
public static class FrameEndpoints
{
    // Relative (no leading slash) so it resolves against <base href="/">.
    public static string ImagePath(string id) => $"frame/image/{Uri.EscapeDataString(id)}";

    public static IEndpointRouteBuilder MapFrameEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/frame");

        group.MapGet("/next", async (FrameService frame, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";

            // 503 when there's nothing to show yet (e.g. not set up): frame.js keeps waiting and retrying.
            var next = await frame.GetNextAsync(ct);
            return next is null
                ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
                : Results.Json(FrameSlide.From(next, FrameCulture.FromRequest(context.Request)));
        });

        // The calendar overlay, laid out in the tablet's time zone (tz = IANA name from the browser, off = its
        // getTimezoneOffset() as a fallback) and language. 204 when the calendar is switched off.
        group.MapGet("/calendar", async (string? tz, int? off, FrameService frame, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";

            var agenda = await frame.GetCalendarAsync(FrameTimeZone.Resolve(tz, off), FrameCulture.FromRequest(context.Request), ct);
            return agenda is null ? Results.NoContent() : Results.Json(agenda);
        });

        group.MapGet("/image/{id}", async (string id, FrameService frame, HttpContext context, CancellationToken ct) =>
        {
            var upstream = await frame.OpenImageAsync(id, ct);
            if (!upstream.IsSuccessStatusCode)
            {
                var status = (int)upstream.StatusCode;
                upstream.Dispose();
                return Results.StatusCode(status);
            }

            // Stream straight through; the response is disposed once the body has been sent.
            context.Response.RegisterForDispose(upstream);
            context.Response.Headers.CacheControl = "private, max-age=86400";

            var contentType = upstream.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            return Results.Stream(await upstream.Content.ReadAsStreamAsync(ct), contentType);
        });

        return app;
    }
}
