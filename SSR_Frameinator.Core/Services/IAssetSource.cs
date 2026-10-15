using SSR_Frameinator.Core.Dto;

namespace SSR_Frameinator.Core.Services;

/// <summary>
/// Where the photo pool gets asset IDs from. Implemented by <see cref="PhotoFetchService"/>;
/// faked in tests so pool behaviour can be checked without an Immich server.
/// </summary>
public interface IAssetSource
{
    /// <summary>All image asset IDs in the given albums, or in the whole library when the list is empty.</summary>
    Task<ServiceResponse<SearchAlbumAssetResponse>> SearchAlbumAssetAsync(
        IReadOnlyList<string> albumIds, CancellationToken ct = default);
}
