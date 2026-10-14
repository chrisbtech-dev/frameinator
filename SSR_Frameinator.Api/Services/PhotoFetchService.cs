using SSR_Frameinator.Api.Dto;

namespace SSR_Frameinator.Api.Services;

public class PhotoFetchService(HttpClient client)
{
    private readonly HttpClient _client = client;

    public async Task<ServiceResponse<PingResponse>> PingAsync(CancellationToken ct = default)
    {
        try
        {
            var body = await _client.GetFromJsonAsync<PingResponse>("/api/server/ping", ct);
            return new ServiceResponse<PingResponse>
            {
                Success = body?.Res == "pong",
                Data = body,
                Message = body?.Res == "pong" ? "Immich is reachable." : "That server didn't answer like Immich.",
            };
        }
        catch (HttpRequestException ex)
        {
            return new ServiceResponse<PingResponse>
            {
                Success = false,
                StatusCode = ex.StatusCode ?? 0,
                Message = ex.StatusCode is null ? $"Couldn't reach the server: {ex.Message}" : $"Immich returned {(int)ex.StatusCode}.",
            };
        }
        catch (Exception ex) when (ex is TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return new ServiceResponse<PingResponse> { Success = false, Message = ex.Message };
        }
    }

    public async Task<ServiceResponse<GetVersionResponse>> GetVersionAsync(CancellationToken ct = default)
    {
        try
        {
            var body = await _client.GetFromJsonAsync<GetVersionResponse>("/api/server/version", ct);
            return new ServiceResponse<GetVersionResponse>
            {
                Success = true,
                Data = body ?? new GetVersionResponse(){Major = -1, Minor = -1, Patch = -1},
            };
        }
        catch (HttpRequestException ex)
        {
            return new ServiceResponse<GetVersionResponse>()
            {
                Success = false,
                StatusCode = ex.StatusCode ?? 0,
                Message = ex.Message
            };
        }
        catch (Exception ex) when (ex is TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return new ServiceResponse<GetVersionResponse> { Success = false, Message = ex.Message };
        }
    }

    public async Task<ServiceResponse<GetKeyInfoResponse>> GetKeyInfoAsync(GetKeyInfoRequest request)
    {
        return new ServiceResponse<GetKeyInfoResponse>();
    }

    public async Task<ServiceResponse<GetAlbumsResponse>> GetAlbumsAsync(CancellationToken ct = default)
    {
        try
        {
            // No query parameters: albums the key's user owns plus albums shared with them.
            var albums = await _client.GetFromJsonAsync<List<ImmichAlbum>>("api/albums", ct);
            return new ServiceResponse<GetAlbumsResponse>
            {
                Success = true,
                Data = new GetAlbumsResponse { Albums = albums ?? [] },
            };
        }
        catch (HttpRequestException ex)
        {
            return new ServiceResponse<GetAlbumsResponse>
            {
                Success = false,
                StatusCode = ex.StatusCode ?? 0,
                Message = ex.StatusCode switch
                {
                    null => $"Couldn't reach the server: {ex.Message}",
                    System.Net.HttpStatusCode.Unauthorized => "Immich rejected the saved API key (invalid or revoked).",
                    System.Net.HttpStatusCode.Forbidden => "The saved API key is missing the album.read permission.",
                    _ => $"Immich returned {(int)ex.StatusCode}.",
                },
            };
        }
        catch (Exception ex) when (ex is TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return new ServiceResponse<GetAlbumsResponse> { Success = false, Message = ex.Message };
        }
    }

    public async Task<ServiceResponse<SearchAlbumAssetResponse>> SearchAlbumAssetAsync(SearchAlbumAssetRequest request)
    {
        return new ServiceResponse<SearchAlbumAssetResponse>();
    }

    public async Task<ServiceResponse<GetPreviewResponse>> GetPreviewAsync(GetPreviewRequest request)
    {
        return new ServiceResponse<GetPreviewResponse>();
    }
}