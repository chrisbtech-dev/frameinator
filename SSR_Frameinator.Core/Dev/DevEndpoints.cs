using Microsoft.Extensions.Options;
using SSR_Frameinator.Core.Immich;
using SSR_Frameinator.Core.Services;

namespace SSR_Frameinator.Core.Dev;

/// <summary>
/// Development-only endpoints for poking at the Immich layer and the pool from Rider's HTTP client or a browser.
/// The Web app maps these only when the environment is Development. Each one shows exactly what the method
/// returned: Success, Message, StatusCode and Data.
/// </summary>
public static class DevEndpoints
{
    public static IEndpointRouteBuilder MapFrameinatorDevEndpoints(this IEndpointRouteBuilder app)
    {
        // ---- IImmichClient (PhotoFetchService), through the saved connection ----------------------

        app.MapGet("/dev/immich/albums", async (IImmichClient immich, CancellationToken ct) =>
            Show(await immich.GetAlbumsAsync(ct)));

        // The saved album selection (or the whole timeline when none is selected). Shows a count and a few IDs.
        app.MapGet("/dev/immich/search", async (IImmichClient immich, IOptionsMonitor<ImmichOptions> options, CancellationToken ct) =>
        {
            var result = await immich.SearchImageIdsAsync(options.CurrentValue.AlbumIds, ct);
            return Results.Ok(new
            {
                result.Success,
                result.Message,
                StatusCode = (int)result.StatusCode,
                Count = result.Data?.Count,
                Sample = result.Data?.Take(5),
            });
        });

        app.MapGet("/dev/immich/asset/{id}", async (string id, IImmichClient immich, CancellationToken ct) =>
            Show(await immich.GetAssetInfoAsync(id, ct)));

        // Opens in a browser as the image itself when it works.
        app.MapGet("/dev/immich/preview/{id}", async (string id, IImmichClient immich, HttpContext context, CancellationToken ct) =>
        {
            var response = await immich.GetPreviewAsync(id, ct);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                response.Dispose();
                return Results.Problem($"GetPreviewAsync returned HTTP {status}.", statusCode: status);
            }

            context.Response.RegisterForDispose(response);
            return Results.Stream(await response.Content.ReadAsStreamAsync(ct),
                response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream");
        });

        // ---- IImmichProbe (ImmichProbe), with the saved values (the setup page passes typed-in ones) ---

        app.MapGet("/dev/probe/ping", async (IImmichProbe probe, IOptionsMonitor<ImmichOptions> options, CancellationToken ct) =>
            Show(await probe.PingAsync(options.CurrentValue.ServerUrl, ct)));

        app.MapGet("/dev/probe/version", async (IImmichProbe probe, IOptionsMonitor<ImmichOptions> options, CancellationToken ct) =>
            Show(await probe.GetVersionAsync(options.CurrentValue.ServerUrl, ct)));

        app.MapGet("/dev/probe/key", async (IImmichProbe probe, IOptionsMonitor<ImmichOptions> options, CancellationToken ct) =>
        {
            // Options, not raw config: a key saved by the setup page is only in config encrypted.
            var result = await probe.GetKeyInfoAsync(options.CurrentValue.ServerUrl, options.CurrentValue.ApiKey, ct);
            var granted = result.Data?.Permissions ?? [];
            var missing = granted.Contains("all") ? [] : IImmichProbe.RequiredPermissions.Except(granted).ToArray();
            return Results.Ok(new { result.Success, result.Message, StatusCode = (int)result.StatusCode, result.Data, missing });
        });

        // ---- Photo pool -----------------------------------------------------------------------------

        app.MapGet("/dev/pool", (IPhotoPool pool) => pool.GetStatus());
        app.MapGet("/dev/pool/next", async (IPhotoPool pool, CancellationToken ct) =>
        {
            var id = await pool.NextAsync(ct);
            return id is null ? Results.NoContent() : Results.Ok(new { id, status = pool.GetStatus() });
        });

        return app;
    }

    private static IResult Show<T>(ServiceResponse<T> result) =>
        Results.Ok(new { result.Success, result.Message, StatusCode = (int)result.StatusCode, result.Data });
}
