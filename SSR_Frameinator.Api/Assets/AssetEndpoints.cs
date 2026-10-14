using System.Net;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Api.Display;
using SSR_Frameinator.Api.Dto;
using SSR_Frameinator.Api.Services;
using SSR_Frameinator.Contracts.Frame;

namespace SSR_Frameinator.Api.Assets;

/// <summary>
/// The contract the Web app's frame relies on (internal only; the browser reaches these through the Web app):
/// <list type="bullet">
/// <item><c>GET /assets/next</c> -> <see cref="NextAssetResponse"/>, or 204 when there's nothing to show (not set up,
/// empty albums, Immich unreachable before the first pool was built).</item>
/// <item><c>GET /assets/{id}/image</c> -> the preview image bytes with Immich's content type.</item>
/// </list>
/// </summary>
public static class AssetEndpoints
{
    public static IEndpointRouteBuilder MapAssetEndpoints(this IEndpointRouteBuilder app)
    {
        var assets = app.MapGroup("/assets");

        // 204, not 503, when empty: "nothing to show yet" is expected (e.g. before setup), and a 5xx would make
        // the Web app's resilience handler retry and log warnings on every frame poll.
        assets.MapGet("/next", async (
            IPhotoPool pool,
            PhotoFetchService photos,
            IOptionsMonitor<DisplayOptions> displayOptions,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (await pool.NextAsync(ct) is not { } id)
            {
                return Results.NoContent();
            }

            var display = displayOptions.CurrentValue.ToSettings();
            AssetDetails? details = null;

            // Only ask Immich for details when an info line is on. A failure here never blocks the photo:
            // it's just shown without its info.
            if (display.WantsDetails)
            {
                var asset = await photos.GetAssetAsync(id, ct);
                if (asset is { Success: true, Data: not null })
                {
                    details = AssetDetailsMapper.Map(asset.Data, display);
                }
                else
                {
                    loggerFactory.CreateLogger("SSR_Frameinator.Api.Assets")
                        .LogDebug("No details for asset {AssetId}: {Message}", id, asset.Message);
                }
            }

            return Results.Ok(new NextAssetResponse(id, details, display));
        });

        assets.MapGet("/{id}/image", async (
            string id,
            PhotoFetchService photos,
            IPhotoPool pool,
            HttpContext context,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var response = await photos.GetPreviewAsync(new GetPreviewRequest { Id = id }, ct);

            if (!response.IsSuccessStatusCode)
            {
                var status = response.StatusCode;
                response.Dispose();

                // Immich answers 400 ("Not found or no asset.view access") or 404 for assets that were deleted or
                // are no longer visible to this key. Either way it can't be shown, so stop serving it.
                if (status is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
                {
                    pool.Remove(id);
                }

                loggerFactory.CreateLogger("SSR_Frameinator.Api.Assets")
                    .LogWarning("Preview for asset {AssetId} failed with {Status}", id, (int)status);
                return Results.StatusCode((int)status);
            }

            // Stream straight through; the response is disposed once the body has been sent.
            context.Response.RegisterForDispose(response);
            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            return Results.Stream(await response.Content.ReadAsStreamAsync(ct), contentType);
        });

        return app;
    }
}
