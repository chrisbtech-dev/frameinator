using SSR_Frameinator.Core.Dto;
using SSR_Frameinator.Core.Models;

namespace SSR_Frameinator.Core.Services;

public class PhotoFetchService(HttpClient client) : IAssetSource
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
                Message = ex.StatusCode is null
                    ? $"Couldn't reach the server: {ex.Message}"
                    : $"Immich returned {(int)ex.StatusCode}.",
            };
        }
        catch (Exception ex) when (ex is TaskCanceledException or System.Text.Json.JsonException
                                       or InvalidOperationException)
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
                Data = body ?? new GetVersionResponse() { Major = -1, Minor = -1, Patch = -1 },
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
        catch (Exception ex) when (ex is TaskCanceledException or System.Text.Json.JsonException
                                       or InvalidOperationException)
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
        catch (Exception ex) when (ex is TaskCanceledException or System.Text.Json.JsonException
                                       or InvalidOperationException)
        {
            return new ServiceResponse<GetAlbumsResponse> { Success = false, Message = ex.Message };
        }
    }

public async Task<ServiceResponse<SearchAlbumAssetResponse>> SearchAlbumAssetAsync(
    IReadOnlyList<string> albumIds, CancellationToken ct = default)
{
    var body = new SearchMetadataBody
    {
        Filter = new SearchFilter
        {
            Type = new FilterTypeAsset { Eq = AssetTypeEnum.Image },
            AlbumIds = albumIds.Count > 0 ? new IdsFilter { Any = albumIds.ToList() } : null,
        },
    };

    var ids = new List<string>();
    try
    {
        for (var page = 0; page < 500; page++)   // safety cap: 500 pages x 1000 = 500k photos
        {
            using var response = await _client.PostAsJsonAsync("api/search/metadata", body, ct);
            if (!response.IsSuccessStatusCode)
            {
                // Immich's 400 body says exactly which field it didn't like; worth surfacing while developing.
                var detail = await response.Content.ReadAsStringAsync(ct);
                return new ServiceResponse<SearchAlbumAssetResponse>
                {
                    Success = false,
                    StatusCode = response.StatusCode,
                    Message = $"Immich returned {(int)response.StatusCode}: {detail}",
                };
            }

            var result = await response.Content.ReadFromJsonAsync<SearchMetadataResponse>(ct);
            ids.AddRange(result?.Assets.Items.Select(a => a.Id) ?? []);

            body.Cursor = result?.Assets.NextCursor;
            if (body.Cursor is null)
            {
                break;
            }
        }

        return new ServiceResponse<SearchAlbumAssetResponse>
        {
            Success = true,
            Data = new SearchAlbumAssetResponse { AssetIds = ids },
        };
    }
    catch (HttpRequestException ex)
    {
        return new ServiceResponse<SearchAlbumAssetResponse>
        {
            Success = false,
            StatusCode = ex.StatusCode ?? 0,
            Message = ex.StatusCode is null ? $"Couldn't reach the server: {ex.Message}" : $"Immich returned {(int)ex.StatusCode}.",
        };
    }
    catch (Exception ex) when (ex is TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
    {
        return new ServiceResponse<SearchAlbumAssetResponse> { Success = false, Message = ex.Message };
    }
}

    /// <summary>
    /// Starts streaming an asset's preview image (Immich's resized JPEG, a good fit for a frame and an old tablet).
    /// Returns the raw response so the caller can pass the bytes straight through; the caller disposes it.
    /// Failures come back as a response with a status code rather than an exception.
    /// </summary>
    public async Task<HttpResponseMessage> GetPreviewAsync(GetPreviewRequest request, CancellationToken ct = default)
    {
        // Asset IDs are UUIDs; anything else can't exist, so don't bother Immich with it.
        if (!Guid.TryParse(request.Id, out _))
        {
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        }

        try
        {
            // ResponseHeadersRead: return as soon as the headers arrive so the image is streamed through,
            // not buffered in memory. "fullsize" isn't used: it can redirect to the original, which needs asset.download.
            return await _client.GetAsync(
                $"api/assets/{Uri.EscapeDataString(request.Id)}/thumbnail?size=preview",
                HttpCompletionOption.ResponseHeadersRead,
                ct);
        }
        catch (HttpRequestException)
        {
            return new HttpResponseMessage(System.Net.HttpStatusCode.BadGateway); // Immich unreachable
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new HttpResponseMessage(System.Net.HttpStatusCode.GatewayTimeout);
        }
        catch (InvalidOperationException)
        {
            return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable); // not set up yet
        }
    }

    /// <summary>One asset's details (date, place, description) for the frame's info overlay. Needs asset.read.</summary>
    public async Task<ServiceResponse<ImmichAsset>> GetAssetAsync(string id, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out _))
        {
            return new ServiceResponse<ImmichAsset> { Success = false, StatusCode = System.Net.HttpStatusCode.NotFound, Message = "Not an asset ID." };
        }

        try
        {
            var asset = await _client.GetFromJsonAsync<ImmichAsset>($"api/assets/{Uri.EscapeDataString(id)}", ct);
            return asset is null
                ? new ServiceResponse<ImmichAsset> { Success = false, Message = "Immich returned an empty asset." }
                : new ServiceResponse<ImmichAsset> { Success = true, Data = asset };
        }
        catch (HttpRequestException ex)
        {
            return new ServiceResponse<ImmichAsset>
            {
                Success = false,
                StatusCode = ex.StatusCode ?? 0,
                Message = ex.StatusCode is null ? $"Couldn't reach the server: {ex.Message}" : $"Immich returned {(int)ex.StatusCode}.",
            };
        }
        catch (Exception ex) when (ex is TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return new ServiceResponse<ImmichAsset> { Success = false, Message = ex.Message };
        }
    }
}