using System.Net;
using System.Text.Json;
using SSR_Frameinator.Core.Dto.ImmichDto;
using SSR_Frameinator.Core.Immich;

namespace SSR_Frameinator.Core.Services;

/// <summary>
/// The setup page's Test button. It checks the address and key someone typed in, before any of it gets saved.
///
/// Unlike PhotoFetchService there's no saved connection here, so every call gets the server address (and the key)
/// to try, builds an absolute URL from it (an absolute URL ignores the client's BaseAddress) and adds the key
/// header itself. The client has a 10 second timeout and no retries, so a wrong address fails quick.
///
/// SetupService runs ping -> version -> key and stops at the first failure.
/// </summary>
public sealed class ImmichProbe(HttpClient http) : IImmichProbe
{
    /// <summary>
    /// Is anything there, and is it Immich? Immich answers its ping with {"res":"pong"}. If something answers with
    /// valid JSON that isn't a pong, that's still a Success, Data is just false, so the setup page can say
    /// "that's not Immich" instead of "can't reach it".
    /// </summary>
    public async Task<ServiceResponse<bool>> PingAsync(string serverUrl, CancellationToken ct = default)
    {
        var route = serverUrl.TrimEnd('/') + "/api/server/ping";
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        var response = await SendJsonAsync<ImmichPingResponse>(request, ct);
        return response.Map(p => p.Res == "pong");
    }

    /// <summary>
    /// Grabs the server version as text, like "3.3.1" (with "-n" on the end for a prerelease). It's only used to
    /// say "Connected to Immich v3.3.1" so if it fails the test keeps going without it.
    /// </summary>
    public async Task<ServiceResponse<string>> GetVersionAsync(string serverUrl, CancellationToken ct = default)
    {
        var route = serverUrl.TrimEnd('/') + "/api/server/version";
        using var request = new HttpRequestMessage(HttpMethod.Get, route);

        var response = await SendJsonAsync<ImmichVersionResponse>(request, ct);

        return response.Map(v =>
        {
            var version = $"{v.Major}.{v.Minor}.{v.Patch}";
            return v.PreRelease is { } pre ? $"{version}-{pre}" : version;
        });
    }

    /// <summary>
    /// Asks Immich who this API key is (its name) and what it's allowed to do. A 401 means the key is wrong or got
    /// revoked. SetupService compares the permissions against IImmichProbe.RequiredPermissions.
    /// </summary>
    public async Task<ServiceResponse<ImmichKeyInfo>> GetKeyInfoAsync(string serverUrl, string apiKey,
        CancellationToken ct = default)
    {
        var route = serverUrl.TrimEnd('/') + "/api/api-keys/me";
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        request.Headers.Add("x-api-key", apiKey.Trim());
        var response = await SendJsonAsync<ImmichApiKeyResponse>(request, ct);
        return response.Map(v => new ImmichKeyInfo(v.Name, v.Permissions));
    }

    /// <summary>
    /// Sends the request and reads the JSON into T, turning everything that can go wrong into a Fail instead of an
    /// exception.
    ///   - Immich answered with an error: that status code
    ///   - couldn't connect / timed out: 0
    ///   - answered with something that isn't JSON (another app on that port, a login page...): 200
    /// The caller cancelling isn't caught, that still throws like it should.
    /// </summary>
    private async Task<ServiceResponse<T>> SendJsonAsync<T>(HttpRequestMessage request, CancellationToken ct)
        where T : class
    {
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return ServiceResponse.Fail<T>(response.StatusCode,
                    $"Immich returned {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            var data = await response.Content.ReadFromJsonAsync<T>(ct);
            return data is null
                ? ServiceResponse.Fail<T>(HttpStatusCode.OK, "The server answered with an empty response")
                : ServiceResponse.Ok(data);
        }
        catch (HttpRequestException e)
        {
            return ServiceResponse.Fail<T>(e.StatusCode ?? 0, e.Message);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return ServiceResponse.Fail<T>(0, "The server timed out");
        }
        catch (InvalidOperationException e)
        {
            // Not a full address (e.g. nothing saved yet when the dev endpoints call this), so there's nothing to reach.
            return ServiceResponse.Fail<T>(0, e.Message);
        }
        catch (JsonException e)
        {
            return ServiceResponse.Fail<T>(HttpStatusCode.OK, $"Not an Immich response: {e.Message}");
        }
    }
}
