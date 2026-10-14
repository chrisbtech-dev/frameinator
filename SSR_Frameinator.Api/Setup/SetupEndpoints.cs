using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Api.Assets;
using SSR_Frameinator.Api.Display;
using SSR_Frameinator.Api.Immich;
using SSR_Frameinator.Api.Services;
using SSR_Frameinator.Api.Settings;
using SSR_Frameinator.Contracts.Frame;
using SSR_Frameinator.Contracts.Setup;

namespace SSR_Frameinator.Api.Setup;

/// <summary>
/// Endpoints behind the Web app's setup page. Internal only: the Api has no external endpoint,
/// so only the Web app can reach these.
/// </summary>
public static class SetupEndpoints
{
    private const int MaxAlbums = 200;
    private const int PreviewAttempts = 5;

    public static IEndpointRouteBuilder MapSetupEndpoints(this IEndpointRouteBuilder app)
    {
        var setup = app.MapGroup("/setup");

        // Display settings don't need Immich, so they work before (or without) a connection.
        setup.MapGet("/display", (IOptionsMonitor<DisplayOptions> display) => display.CurrentValue.ToSettings());

        setup.MapPut("/display", async (
            DisplaySettings request,
            SettingsStore store,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            await store.SaveDisplayAsync(request, ct); // interval and text sizes are clamped on save
            ReloadNow(configuration);
            return Results.NoContent();
        });

        // A real photo for the Display step's preview. Tries a few random photos and keeps the one with the most
        // details (a date and a location show the overlay off best). 204 = no photo; the page shows its sample.
        setup.MapGet("/preview", async (IPhotoPool pool, PhotoFetchService photos, CancellationToken ct) =>
        {
            var everything = DisplaySettings.Default with { ShowDate = true, ShowLocation = true, ShowDescription = true };
            DisplayPreviewResponse? best = null;
            var bestScore = -1;

            for (var attempt = 0; attempt < PreviewAttempts; attempt++)
            {
                if (await pool.SampleAsync(ct) is not { } id)
                {
                    break;
                }

                var asset = await photos.GetAssetAsync(id, ct);
                var details = asset is { Success: true, Data: not null }
                    ? AssetDetailsMapper.Map(asset.Data, everything)
                    : new AssetDetails(null, null, null);

                var score = (details.TakenOn is null ? 0 : 1)
                    + (details.Location is null ? 0 : 2)
                    + (details.Description is null ? 0 : 1);

                if (score > bestScore)
                {
                    best = new DisplayPreviewResponse(id, details);
                    bestScore = score;
                }

                if (score >= 3) // has a date and a location: good enough
                {
                    break;
                }
            }

            return best is null ? Results.NoContent() : Results.Ok(best);
        });

        setup.MapGet("/status", (IOptionsMonitor<ImmichOptions> options) =>
        {
            var current = options.CurrentValue;
            return new SetupStatusResponse(
                current.IsConfigured,
                current.IsConfigured ? current.ServerUrl : null,
                SavedBySetup: current.ApiKeyProtected.Length > 0,
                current.AlbumIds);
        });

        // Test only: nothing is saved. Always 200 unless the request itself is malformed.
        setup.MapPost("/test", async (SetupConnectionRequest request, ImmichProbe probe, CancellationToken ct) =>
        {
            if (!TryNormalize(request, out var serverUrl, out var apiKey, out var invalid))
            {
                return Results.BadRequest(invalid);
            }

            return Results.Ok(await RunTestAsync(probe, serverUrl, apiKey, ct));
        });

        // Test again, then save. 400 (with the failed test result) if the test fails.
        setup.MapPost("/connection", async (
            SetupConnectionRequest request,
            ImmichProbe probe,
            SettingsStore store,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            if (!TryNormalize(request, out var serverUrl, out var apiKey, out var invalid))
            {
                return Results.BadRequest(invalid);
            }

            var test = await RunTestAsync(probe, serverUrl, apiKey, ct);
            if (!test.Ok)
            {
                return Results.BadRequest(test);
            }

            await store.SaveConnectionAsync(serverUrl, apiKey, ct);
            ReloadNow(configuration);

            return Results.Ok(test with { Message = $"Saved. {test.Message}" });
        });

        setup.MapGet("/albums", async (PhotoFetchService photos, IOptionsMonitor<ImmichOptions> options, CancellationToken ct) =>
        {
            if (!options.CurrentValue.IsConfigured)
            {
                return Results.Problem("Connect to Immich first.", statusCode: StatusCodes.Status409Conflict);
            }

            var result = await photos.GetAlbumsAsync(ct);
            if (!result.Success || result.Data is null)
            {
                return Results.Problem(result.Message, statusCode: StatusCodes.Status502BadGateway);
            }

            var albums = result.Data.Albums
                .Select(a => new AlbumSummary(a.Id, a.AlbumName, a.AssetCount, a.Shared))
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            return Results.Ok(new SetupAlbumsResponse(albums, options.CurrentValue.AlbumIds));
        });

        setup.MapPut("/albums", async (
            AlbumSelectionRequest request,
            SettingsStore store,
            IOptionsMonitor<ImmichOptions> options,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            if (!options.CurrentValue.IsConfigured)
            {
                return Results.Problem("Connect to Immich first.", statusCode: StatusCodes.Status409Conflict);
            }

            var ids = (request.AlbumIds ?? [])
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (ids.Count > MaxAlbums || ids.Any(id => !Guid.TryParse(id, out _)))
            {
                return Results.Problem("Album IDs must be Immich album UUIDs.", statusCode: StatusCodes.Status400BadRequest);
            }

            await store.SaveAlbumsAsync(ids, ct);
            ReloadNow(configuration);

            return Results.NoContent();
        });

        return app;
    }

    /// <summary>Ping -> version -> key check, stopping at the first failure with a message a person can act on.</summary>
    private static async Task<SetupTestResponse> RunTestAsync(ImmichProbe probe, string serverUrl, string apiKey, CancellationToken ct)
    {
        // 1. Is it reachable, and is it Immich?
        var ping = await TryAsync(() => probe.PingAsync(serverUrl, ct), ct);
        if (ping.Error is not null)
        {
            return SetupTestResponse.Failed(ping.Error.StatusCode is null
                ? $"Couldn't reach {serverUrl}. Check the address and that Immich is running."
                : $"{serverUrl} answered with HTTP {ping.Error.StatusCode}. Is this your Immich server's address (usually port 2283)?");
        }

        if (ping.Value?.Res != "pong")
        {
            return SetupTestResponse.Failed($"{serverUrl} answered, but not like an Immich server.");
        }

        // 2. Which version? (Doesn't need the key.)
        var version = await TryAsync(() => probe.GetVersionAsync(serverUrl, ct), ct);
        var versionText = version.Value?.ToString();

        // 3. Is the key valid, and does it have what the frame needs?
        var key = await TryAsync(() => probe.GetKeyInfoAsync(serverUrl, apiKey, ct), ct);
        if (key.Error is not null)
        {
            return SetupTestResponse.Failed(key.Error.StatusCode == (int)HttpStatusCode.Unauthorized
                ? "Immich rejected the API key. Check it was copied completely and hasn't been deleted."
                : $"Couldn't check the API key ({key.Error.Message}).") with { Version = versionText };
        }

        List<string> granted = key.Value?.Permissions ?? [];
        List<string> missing = granted.Contains("all")
            ? []
            : ImmichProbe.RequiredPermissions.Except(granted).ToList();

        var connectedTo = versionText is null ? "Immich" : $"Immich v{versionText}";
        if (missing.Count > 0)
        {
            return new SetupTestResponse(
                false,
                $"Connected to {connectedTo}, but the API key is missing: {string.Join(", ", missing)}. "
                + "Edit the key's permissions in Immich (Account Settings → API Keys) and test again.",
                versionText,
                key.Value?.Name,
                missing);
        }

        return new SetupTestResponse(
            true,
            $"Connected to {connectedTo} using the key \"{key.Value?.Name}\".",
            versionText,
            key.Value?.Name,
            []);
    }

    private sealed record StepError(int? StatusCode, string Message);

    private readonly record struct StepResult<T>(T? Value, StepError? Error);

    /// <summary>Runs one probe call, turning network/HTTP/JSON failures into a <see cref="StepError"/>.</summary>
    private static async Task<StepResult<T>> TryAsync<T>(Func<Task<T?>> call, CancellationToken ct)
    {
        try
        {
            return new StepResult<T>(await call(), null);
        }
        catch (HttpRequestException ex)
        {
            return new StepResult<T>(default, new StepError((int?)ex.StatusCode, ex.Message));
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new StepResult<T>(default, new StepError(null, "timed out"));
        }
        catch (JsonException ex)
        {
            // Something answered with a non-JSON page (another web app on that port, a login portal...).
            return new StepResult<T>(default, new StepError(200, ex.Message));
        }
    }

    private static bool TryNormalize(
        SetupConnectionRequest request,
        out string serverUrl,
        out string apiKey,
        out SetupTestResponse? invalid)
    {
        serverUrl = ImmichOptions.NormalizeServerUrl(request.ServerUrl);
        apiKey = (request.ApiKey ?? "").Trim();
        invalid = null;

        if (!ImmichOptions.IsValidServerUrl(serverUrl))
        {
            invalid = SetupTestResponse.Failed("Enter a full address starting with http:// or https://, e.g. http://192.168.1.50:2283");
        }
        else if (apiKey.Length == 0)
        {
            invalid = SetupTestResponse.Failed("Enter an API key.");
        }

        return invalid is null;
    }

    /// <summary>
    /// Re-reads configuration immediately so the very next request (e.g. loading albums right after
    /// saving the connection) sees the new values, instead of waiting for the file watcher.
    /// </summary>
    private static void ReloadNow(IConfiguration configuration) =>
        (configuration as IConfigurationRoot)?.Reload();
}
