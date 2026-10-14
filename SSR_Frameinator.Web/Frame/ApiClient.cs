using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using SSR_Frameinator.Contracts.Frame;
using SSR_Frameinator.Contracts.Setup;

namespace SSR_Frameinator.Web.Frame;

/// <summary>Talks to SSR_Frameinator.Api. The Web app never calls Immich directly.</summary>
public sealed class ApiClient(HttpClient http, ILogger<ApiClient> logger)
{
    private const string Unreachable = "Couldn't reach the Frameinator API. Check that it's running.";

    /// <summary>The next photo with its details and the display settings, or null if there's nothing to show (or the API is unreachable).</summary>
    public async Task<NextAssetResponse?> GetNextAssetAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await http.GetAsync("/assets/next", cancellationToken);
            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                return null; // nothing to show yet (e.g. not set up): expected, not an error
            }

            response.EnsureSuccessStatusCode();
            var next = await response.Content.ReadFromJsonAsync<NextAssetResponse>(cancellationToken);
            return string.IsNullOrWhiteSpace(next?.Id) ? null : next;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            logger.LogWarning(ex, "Could not get the next asset from the API");
            return null;
        }
    }

    /// <summary>Starts streaming an asset's display image. Caller owns (disposes) the response.</summary>
    public Task<HttpResponseMessage> GetImageAsync(string id, CancellationToken cancellationToken = default) =>
        http.GetAsync($"/assets/{Uri.EscapeDataString(id)}/image", HttpCompletionOption.ResponseHeadersRead, cancellationToken);

    // ---- Setup --------------------------------------------------------------------------------

    /// <summary>
    /// Sends the setup PIN with every later setup call made through this client. A typed HttpClient instance
    /// belongs to the component that injected it, so the PIN only lives as long as that setup page.
    /// </summary>
    public void UsePin(string pin)
    {
        http.DefaultRequestHeaders.Remove("X-Setup-Pin");
        http.DefaultRequestHeaders.Add("X-Setup-Pin", pin.Trim());
    }

    /// <summary>Checks a setup PIN.</summary>
    public async Task<SetupUnlockResponse> UnlockAsync(string pin, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("/setup/unlock", new SetupUnlockRequest(pin), cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new SetupUnlockResponse(false, await ReadErrorAsync(response, cancellationToken));
            }

            return await response.Content.ReadFromJsonAsync<SetupUnlockResponse>(cancellationToken)
                ?? new SetupUnlockResponse(false, "The API returned an empty response.");
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            logger.LogWarning(ex, "Could not check the setup PIN");
            return new SetupUnlockResponse(false, Unreachable);
        }
    }

    /// <summary>Current setup state, or null if the API can't be reached.</summary>
    public async Task<SetupStatusResponse?> GetSetupStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await http.GetFromJsonAsync<SetupStatusResponse>("/setup/status", cancellationToken);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            logger.LogWarning(ex, "Could not get setup status from the API");
            return null;
        }
    }

    /// <summary>Tests a connection without saving it.</summary>
    public Task<SetupTestResponse> TestConnectionAsync(SetupConnectionRequest request, CancellationToken cancellationToken = default) =>
        PostConnectionAsync("/setup/test", request, cancellationToken);

    /// <summary>Tests a connection and saves it if the test passes.</summary>
    public Task<SetupTestResponse> SaveConnectionAsync(SetupConnectionRequest request, CancellationToken cancellationToken = default) =>
        PostConnectionAsync("/setup/connection", request, cancellationToken);

    /// <summary>Albums visible to the saved connection, plus the current selection; or an error message.</summary>
    public async Task<(SetupAlbumsResponse? Albums, string? Error)> GetAlbumsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await http.GetAsync("/setup/albums", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return (null, await ReadErrorAsync(response, cancellationToken));
            }

            var albums = await response.Content.ReadFromJsonAsync<SetupAlbumsResponse>(cancellationToken);
            return albums is null ? (null, "The API returned an empty album list.") : (albums, null);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            logger.LogWarning(ex, "Could not load albums from the API");
            return (null, Unreachable);
        }
    }

    /// <summary>Saves the album selection. Returns null on success, otherwise an error message.</summary>
    public async Task<string?> SaveAlbumsAsync(IReadOnlyList<string> albumIds, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await http.PutAsJsonAsync("/setup/albums", new AlbumSelectionRequest(albumIds), cancellationToken);
            return response.IsSuccessStatusCode ? null : await ReadErrorAsync(response, cancellationToken);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            logger.LogWarning(ex, "Could not save the album selection");
            return Unreachable;
        }
    }

    /// <summary>Current display settings, or null if the API can't be reached.</summary>
    public async Task<DisplaySettings?> GetDisplayAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await http.GetFromJsonAsync<DisplaySettings>("/setup/display", cancellationToken);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            logger.LogWarning(ex, "Could not load display settings");
            return null;
        }
    }

    /// <summary>Saves display settings. Returns null on success, otherwise an error message.</summary>
    public async Task<string?> SaveDisplayAsync(DisplaySettings display, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await http.PutAsJsonAsync("/setup/display", display, cancellationToken);
            return response.IsSuccessStatusCode ? null : await ReadErrorAsync(response, cancellationToken);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            logger.LogWarning(ex, "Could not save display settings");
            return Unreachable;
        }
    }

    /// <summary>A photo (with all its details) for the setup page's preview, or null to use the bundled sample.</summary>
    public async Task<DisplayPreviewResponse?> GetDisplayPreviewAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await http.GetAsync("/setup/preview", cancellationToken);
            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content.ReadFromJsonAsync<DisplayPreviewResponse>(cancellationToken);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            logger.LogWarning(ex, "Could not load a preview photo");
            return null;
        }
    }

    private async Task<SetupTestResponse> PostConnectionAsync(string path, SetupConnectionRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(path, request, cancellationToken);

            // Both 200 and 400 (validation or failed test) carry a SetupTestResponse.
            if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.BadRequest)
            {
                var result = await response.Content.ReadFromJsonAsync<SetupTestResponse>(cancellationToken);
                if (!string.IsNullOrWhiteSpace(result?.Message))
                {
                    return result;
                }
            }

            return SetupTestResponse.Failed(await ReadErrorAsync(response, cancellationToken));
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            logger.LogWarning(ex, "Setup request to {Path} failed", path);
            return SetupTestResponse.Failed(Unreachable);
        }
    }

    /// <summary>Uses the ProblemDetails "detail" if the API sent one, else a generic message.</summary>
    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(cancellationToken);
            if (!string.IsNullOrWhiteSpace(problem?.Detail))
            {
                return problem.Detail;
            }
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Not JSON; fall through to the generic message.
        }

        return $"The Frameinator API returned {(int)response.StatusCode}.";
    }

    private static bool IsTransportFailure(Exception ex) =>
        ex is HttpRequestException or JsonException or NotSupportedException or TaskCanceledException;
}
