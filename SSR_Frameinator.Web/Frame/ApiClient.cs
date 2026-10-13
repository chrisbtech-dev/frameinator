namespace SSR_Frameinator.Web.Frame;

/// <summary>Talks to SSR_Frameinator.Api. The Web app never calls Immich directly.</summary>
public sealed class ApiClient(HttpClient http, ILogger<ApiClient> logger)
{
    /// <summary>Returns the next asset to show, or null if the API has nothing (or is unreachable).</summary>
    public async Task<string?> GetNextAssetIdAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var next = await http.GetFromJsonAsync<NextAsset>("/assets/next", cancellationToken);
            return string.IsNullOrWhiteSpace(next?.Id) ? null : next.Id;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "Could not get the next asset from the API");
            return null;
        }
    }

    /// <summary>Starts streaming an asset's display image. Caller owns (disposes) the response.</summary>
    public Task<HttpResponseMessage> GetImageAsync(string id, CancellationToken cancellationToken = default) =>
        http.GetAsync($"/assets/{Uri.EscapeDataString(id)}/image", HttpCompletionOption.ResponseHeadersRead, cancellationToken);

    private sealed record NextAsset(string? Id);
}
