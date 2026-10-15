using SSR_Frameinator.Core.Dto;

namespace SSR_Frameinator.Core.Services;

// Services/ImmichProbe.cs: tests values typed into the setup page, before they're saved
public sealed class ImmichProbe(HttpClient http)
{
    public static readonly string[] RequiredPermissions = ["album.read", "asset.read", "asset.view"];
    private static Uri Api(string serverUrl, string path) =>
        new(new Uri(serverUrl.Trim().TrimEnd('/') + "/"), "api/" + path);   // an absolute URL ignores BaseAddress

    public Task<PingResponse?> PingAsync(string serverUrl, CancellationToken ct) =>
        http.GetFromJsonAsync<PingResponse>(Api(serverUrl, "server/ping"), ct);

    public Task<GetVersionResponse?> GetVersionAsync(string serverUrl, CancellationToken ct) =>
        http.GetFromJsonAsync<GetVersionResponse>(Api(serverUrl, "server/version"), ct);

    public async Task<GetKeyInfoResponse?> GetKeyInfoAsync(string serverUrl, string apiKey, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Api(serverUrl, "api-keys/me"));
        request.Headers.Add("x-api-key", apiKey.Trim());
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();   // a 401 here means the key is invalid or revoked
        return await response.Content.ReadFromJsonAsync<GetKeyInfoResponse>(ct);
    }
}