using Microsoft.Extensions.Options;
using SSR_Frameinator.Core.Dto;
using SSR_Frameinator.Core.Immich;
using SSR_Frameinator.Core.Services;

namespace SSR_Frameinator.Core.Dev;

/// <summary>
/// Development-only endpoints for poking at Immich and the pool from Rider's HTTP client / a browser.
/// The Web app maps these only when the environment is Development.
/// </summary>
public static class DevEndpoints
{
    public static IEndpointRouteBuilder MapFrameinatorDevEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/dev/immich/ping", async (PhotoFetchService photos, CancellationToken ct) =>
        {
            var result = await photos.PingAsync(ct);
            return result.Success ? Results.Ok(result.Data) : Results.Problem(result.Message, statusCode: 502);
        });
        app.MapGet("/dev/immich/version", async (PhotoFetchService photos, CancellationToken ct) =>
        {
            var result = await photos.GetVersionAsync(ct);
            return result.Success ? Results.Ok(result.Data) : Results.Problem(result.Message, statusCode: 502);
        });
        app.MapGet("/dev/immich/key", async (ImmichProbe probe, IOptionsMonitor<ImmichOptions> options, CancellationToken ct) =>
        {
            // Options, not raw config: a key saved by the setup page is only in config encrypted.
            var serverUrl = options.CurrentValue.ServerUrl;
            var apiKey = options.CurrentValue.ApiKey;
            if (string.IsNullOrWhiteSpace(serverUrl) || string.IsNullOrWhiteSpace(apiKey))
            {
                return Results.Problem("Immich:ServerUrl or Immich:ApiKey isn't set.", statusCode: 500);
            }

            try
            {
                var key = await probe.GetKeyInfoAsync(serverUrl, apiKey, ct);
                List<string> granted = key?.Permissions ?? [];
                string[] missing = granted.Contains("all")
                    ? []
                    : ImmichProbe.RequiredPermissions.Except(granted).ToArray();

                return Results.Ok(new { key?.Name, granted, missing });
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                return Results.Problem("Immich rejected the API key (invalid or revoked).", statusCode: 502);
            }
            catch (HttpRequestException ex)
            {
                return Results.Problem(ex.StatusCode is null
                    ? $"Couldn't reach the server: {ex.Message}"
                    : $"Immich returned {(int)ex.StatusCode}.", statusCode: 502);
            }
        });
        app.MapGet("/dev/immich/search", async (PhotoFetchService photos, IOptionsMonitor<ImmichOptions> options, CancellationToken ct) =>
        {
            var result = await photos.SearchAlbumAssetAsync(options.CurrentValue.AlbumIds, ct);
            return result.Success
                ? Results.Ok(new { count = result.Data!.AssetIds.Count, sample = result.Data.AssetIds.Take(5) })
                : Results.Problem(result.Message, statusCode: 502);
        });
        app.MapGet("/dev/immich/preview/{id}", async (string id, PhotoFetchService photos, HttpContext context, CancellationToken ct) =>
        {
            var response = await photos.GetPreviewAsync(new GetPreviewRequest { Id = id }, ct);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                response.Dispose();
                return Results.StatusCode(status);
            }

            context.Response.RegisterForDispose(response);
            return Results.Stream(await response.Content.ReadAsStreamAsync(ct),
                response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream");
        });
        app.MapGet("/dev/pool", (IPhotoPool pool) => pool.GetStatus());
        app.MapGet("/dev/pool/next", async (IPhotoPool pool, CancellationToken ct) =>
        {
            var id = await pool.NextAsync(ct);
            return id is null ? Results.NoContent() : Results.Ok(new { id, status = pool.GetStatus() });
        });

        return app;
    }
}
