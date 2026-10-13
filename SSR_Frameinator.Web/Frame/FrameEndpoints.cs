namespace SSR_Frameinator.Web.Frame;

/// <summary>
/// Plain HTTP endpoints polled by wwwroot/frame.js. Images are proxied through here so the
/// browser only ever talks to the Web app (the API and Immich stay unreachable to it).
/// </summary>
public static class FrameEndpoints
{
    // Relative (no leading slash) so it resolves against <base href="/">.
    public static string ImagePath(string id) => $"frame/image/{Uri.EscapeDataString(id)}";

    public static IEndpointRouteBuilder MapFrameEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/frame");

        group.MapGet("/next", async (ApiClient api, HttpResponse response, CancellationToken ct) =>
        {
            response.Headers.CacheControl = "no-store";

            var id = await api.GetNextAssetIdAsync(ct);
            return id is null
                ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
                : Results.Json(new { src = ImagePath(id) });
        });

        group.MapGet("/image/{id}", async (string id, ApiClient api, HttpContext context, CancellationToken ct) =>
        {
            var upstream = await api.GetImageAsync(id, ct);
            if (!upstream.IsSuccessStatusCode)
            {
                var status = (int)upstream.StatusCode;
                upstream.Dispose();
                return Results.StatusCode(status);
            }

            context.Response.RegisterForDispose(upstream);
            context.Response.Headers.CacheControl = "private, max-age=86400";

            var contentType = upstream.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            return Results.Stream(await upstream.Content.ReadAsStreamAsync(ct), contentType);
        });

        return app;
    }
}
