using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using SSR_Frameinator.Contracts.Setup;
using SSR_Frameinator.Core.Dto.ImmichDto;
using SSR_Frameinator.Core.Immich;
using SSR_Frameinator.Core.Models.ImmichModels;

namespace SSR_Frameinator.Core.Services;

/// <summary>
/// Everything the frame needs from Immich, through the connection saved on the setup page.
///
/// The HttpClient comes already set up: ImmichAuthHandler points every request at the saved server and adds the
/// x-api-key header, so the paths here are relative ("api/albums").
/// Ping and version aren't in here on purpose, the setup page checks those with ImmichProbe before anything is saved.
/// </summary>
public class PhotoFetchService(HttpClient client) : IImmichClient
{
    private readonly HttpClient _client = client;

    // 500 pages x 1000 per page is 500k photos. If a library ever gets past that, we stop and use what we have
    // instead of looping forever.
    private readonly int _maxRequests = 500;

    // Filters that aren't set get left out of the request instead of sent as null.
    private static readonly JsonSerializerOptions RequestJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Gets every album the key's user owns or got shared, for the album picker on the setup page. Turns 401/403
    /// into something that tells you what to go fix.
    /// </summary>
    public async Task<ServiceResponse<IReadOnlyList<AlbumSummary>>> GetAlbumsAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/albums");
        var res = await SendJsonAsync<List<ImmichAlbumDto>>(request, ct);

        res.Message = res.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Immich rejected the saved API key (invalid or revoked).",
            HttpStatusCode.Forbidden => "The saved API key is missing the album.read permission.",
            _ => res.Message,
        };

        return res.Map<IReadOnlyList<AlbumSummary>>(albums =>
            albums.Select(a => new AlbumSummary(a.Id, a.AlbumName, a.AssetCount, a.Shared)).ToList());
    }

    /// <summary>
    /// Every image ID in the selected albums, for the photo pool to shuffle. With no albums selected you get the
    /// key user's own timeline. Immich hands back a page at a time with a nextCursor, so this keeps going until
    /// there isn't one.
    /// </summary>
    public async Task<ServiceResponse<IReadOnlyList<string>>> SearchImageIdsAsync(IReadOnlyList<string> albumIds,
        CancellationToken ct = default)
    {
        var assetIds = new List<string>();
        var hasMore = true;
        var currentRequest = 1;
        var overflow = false;

        var payload = new ImmichSearchRequest()
        {
            Filter = new SearchFilter()
            {
                AlbumIds = albumIds.Count > 0 ? new IdsFilter { Any = albumIds.ToList() } : null,
                Type = new EnumFilterAssetType()
                {
                    Eq = AssetTypeEnum.IMAGE
                }
            },
        };
        while (hasMore)
        {
            if (currentRequest++ > _maxRequests)
            {
                overflow = true;
                break;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, "api/search/metadata");
            request.Content = JsonContent.Create(payload, options: RequestJson);

            var next = await SendJsonAsync<ImmichSearchResponse>(request, ct);
            if (next.Success)
            {
                assetIds.AddRange(next.Data?.Assets.Items.Select(s => s.Id) ?? []);
                hasMore = next.Data?.Assets.NextCursor != null;
                payload.Cursor = next.Data?.Assets.NextCursor;
            }
            else
            {
                return ServiceResponse.Fail<IReadOnlyList<string>>(next.StatusCode, next.Message);
            }
        }

        var res = ServiceResponse.Ok<IReadOnlyList<string>>(assetIds);
        if (overflow)
            res.Message = $"Hit the {_maxRequests} page limit, using the {assetIds.Count} photos found so far";
        return res;
    }

    /// <summary>
    /// One photo's date, place and description for the info overlay (and the preview on the Display step).
    /// The date is localDateTime, the wall-clock time where it was taken, falling back to fileCreatedAt.
    /// </summary>
    public async Task<ServiceResponse<ImmichAssetInfo>> GetAssetInfoAsync(string id, CancellationToken ct = default)
    {
        if (Guid.TryParse(id, out Guid guid))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"api/assets/{guid}");
            var res = await SendJsonAsync<ImmichGetAssetInfoResponse>(request, ct);
            return res.Map<ImmichAssetInfo>(v =>
            {
                var exif = v.ExifInfo;
                return new ImmichAssetInfo(v.LocalDateTime ?? v.FileCreatedAt, exif?.City, exif?.State,
                    exif?.Country, exif?.Description);
            });
        }

        return ServiceResponse.Fail<ImmichAssetInfo>(HttpStatusCode.BadRequest, "Invalid id");
    }

    /// <summary>
    /// Starts streaming the preview-size JPEG for a photo. ResponseHeadersRead means it comes back as soon as the
    /// headers land, so the image streams through to the tablet instead of being loaded into memory first.
    ///
    /// The response is handed back as-is and NOT disposed here, the caller owns it. Immich being down comes back as
    /// 502/504, so the frame knows to try again later instead of dropping the photo.
    /// </summary>
    public async Task<HttpResponseMessage> GetPreviewAsync(string id, CancellationToken ct = default)
    {
        if (Guid.TryParse(id, out var guid))
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"api/assets/{guid}/thumbnail?size=preview");
                var res = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                return res;
            }
            catch (HttpRequestException)
            {
                return new HttpResponseMessage(HttpStatusCode.BadGateway);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return new HttpResponseMessage(HttpStatusCode.GatewayTimeout);
            }
            catch (InvalidOperationException)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable); // not set up yet
            }
        }

        return new HttpResponseMessage()
        {
            StatusCode = HttpStatusCode.BadRequest,
            ReasonPhrase = "Invalid id"
        };
    }

    /// <summary>
    /// Sends the request and reads the JSON into T, with every failure coming back as a Fail instead of an
    /// exception:
    ///   - Immich answered with an error: that status code, plus Immich's body
    ///   - couldn't connect / timed out: 0
    ///   - nothing saved yet (ImmichAuthHandler throws InvalidOperationException): 503
    ///   - answered with something that isn't JSON: 200
    /// The caller cancelling still throws, on purpose.
    /// </summary>
    private async Task<ServiceResponse<T>> SendJsonAsync<T>(HttpRequestMessage request, CancellationToken ct)
        where T : class
    {
        try
        {
            using var response = await _client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(ct);
                return ServiceResponse.Fail<T>(response.StatusCode,
                    $"Immich returned {(int)response.StatusCode} {response.ReasonPhrase}: {detail}");
            }

            var data = await response.Content.ReadFromJsonAsync<T>(ct);
            return data is null
                ? ServiceResponse.Fail<T>(HttpStatusCode.OK, "The server answered with an empty response")
                : ServiceResponse.Ok(data);
        }
        catch (HttpRequestException e)
        {
            return ServiceResponse.Fail<T>(e.StatusCode ?? 0, $"Couldn't reach Immich: {e.Message}");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return ServiceResponse.Fail<T>(0, "The server timed out");
        }
        catch (InvalidOperationException e)
        {
            return ServiceResponse.Fail<T>(HttpStatusCode.ServiceUnavailable, e.Message);
        }
        catch (JsonException e)
        {
            return ServiceResponse.Fail<T>(HttpStatusCode.OK, $"Not an Immich response: {e.Message}");
        }
    }
}
