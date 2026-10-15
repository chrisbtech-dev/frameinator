using SSR_Frameinator.Core;
using SSR_Frameinator.Core.Dto;
using SSR_Frameinator.Core.Services;

namespace SSR_Frameinator.Core.Tests.Fakes;

/// <summary>Stands in for Immich: returns <see cref="Ids"/> (or a failure) and records how it was called.</summary>
internal sealed class FakeAssetSource : IAssetSource
{
    private int _calls;

    public List<string> Ids { get; set; } = [];

    /// <summary>When true, searches fail the way PhotoFetchService reports an unreachable server.</summary>
    public bool Fail { get; set; }

    /// <summary>When set, searches wait for it to complete; lets tests hold a search "in flight".</summary>
    public TaskCompletionSource? Gate { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public IReadOnlyList<string>? LastAlbumIds { get; private set; }

    public async Task<ServiceResponse<SearchAlbumAssetResponse>> SearchAlbumAssetAsync(
        IReadOnlyList<string> albumIds, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _calls);
        LastAlbumIds = albumIds.ToList();

        if (Gate is not null)
        {
            await Gate.Task;
        }

        return Fail
            ? new ServiceResponse<SearchAlbumAssetResponse> { Success = false, Message = "Couldn't reach the server" }
            : new ServiceResponse<SearchAlbumAssetResponse>
            {
                Success = true,
                Data = new SearchAlbumAssetResponse { AssetIds = [.. Ids] },
            };
    }
}
