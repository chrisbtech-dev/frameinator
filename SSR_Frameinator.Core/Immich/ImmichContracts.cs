using SSR_Frameinator.Contracts.Setup;

namespace SSR_Frameinator.Core.Immich;

// This is the line between the app and Immich. The setup page, the frame, the photo pool and the previews only
// ever talk to Immich through these interfaces, and they get the app's own types back, never Immich's JSON.
// If Immich changes its API, the DTOs and the two services below are the only places that should have to change.
//
//   IImmichClient + IAssetSource  ->  Services/PhotoFetchService.cs  (the saved connection, ImmichAuthHandler adds
//                                     the server address and API key to every request)
//   IImmichProbe                  ->  Services/ImmichProbe.cs        (the setup page's Test button, for values that
//                                     aren't saved yet, so the address and key get passed in)
//
// Failures don't throw, they come back as Success = false with a Message a person can act on. StatusCode is
// Immich's HTTP status when it answered, and 0 when we couldn't reach it at all. The setup page words its
// messages differently for those two, so keep that straight.

/// <summary>Where the photo pool gets its photos from.</summary>
public interface IAssetSource
{
    /// <summary>
    /// The IDs of every image (not video) in the given albums, or the key user's whole timeline when the list is
    /// empty. Immich pages its results, so this keeps asking until there aren't any more pages.
    /// </summary>
    Task<ServiceResponse<IReadOnlyList<string>>> SearchImageIdsAsync(IReadOnlyList<string> albumIds, CancellationToken ct = default);
}

/// <summary>Immich, through the connection saved on the setup page.</summary>
public interface IImmichClient : IAssetSource
{
    /// <summary>Albums the key's user owns or has been shared, for the album picker. Needs album.read.</summary>
    Task<ServiceResponse<IReadOnlyList<AlbumSummary>>> GetAlbumsAsync(CancellationToken ct = default);

    /// <summary>One photo's details for the info overlay (date, place, description). Needs asset.read.</summary>
    Task<ServiceResponse<ImmichAssetInfo>> GetAssetInfoAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Starts streaming a photo's preview-size JPEG. Hands back Immich's raw response so the bytes go straight
    /// through to the tablet, and the caller disposes it. Failures are a response with a status code (400 for a bad
    /// id, 502 when Immich is unreachable...), not an exception. Needs asset.view.
    /// </summary>
    Task<HttpResponseMessage> GetPreviewAsync(string id, CancellationToken ct = default);
}

/// <summary>Checks the values typed into the setup page before they're saved (no retries, fails fast).</summary>
public interface IImmichProbe
{
    /// <summary>The API key permissions the frame needs.</summary>
    static readonly IReadOnlyList<string> RequiredPermissions = ["album.read", "asset.read", "asset.view"];

    /// <summary>
    /// Data = true when the server answers Immich's ping with "pong". Success = true with Data = false means
    /// something answered, it just wasn't Immich. No API key needed.
    /// </summary>
    Task<ServiceResponse<bool>> PingAsync(string serverUrl, CancellationToken ct = default);

    /// <summary>The server's version as text, e.g. "3.3.1". No API key needed.</summary>
    Task<ServiceResponse<string>> GetVersionAsync(string serverUrl, CancellationToken ct = default);

    /// <summary>The API key's name and permissions (a 401 from Immich means the key is wrong or revoked).</summary>
    Task<ServiceResponse<ImmichKeyInfo>> GetKeyInfoAsync(string serverUrl, string apiKey, CancellationToken ct = default);
}

/// <summary>What the info overlay needs from one asset. Anything Immich doesn't know is null.</summary>
/// <param name="TakenAt">
/// When the photo was taken, in the local time where it was taken (only the date part gets shown).
/// </param>
public sealed record ImmichAssetInfo(
    DateTime? TakenAt,
    string? City,
    string? State,
    string? Country,
    string? Description);

/// <param name="Permissions">e.g. ["album.read", "asset.read"], or ["all"] for a key with every permission.</param>
public sealed record ImmichKeyInfo(string Name, IReadOnlyList<string> Permissions);
