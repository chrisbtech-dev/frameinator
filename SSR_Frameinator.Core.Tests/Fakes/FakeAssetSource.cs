using SSR_Frameinator.Core;
using SSR_Frameinator.Core.Immich;

namespace SSR_Frameinator.Core.Tests.Fakes;

/// <summary>Stands in for Immich: returns <see cref="Ids"/> (or a failure) and records how it was called.</summary>
internal sealed class FakeAssetSource : IAssetSource
{
    private int _calls;

    public List<string> Ids { get; set; } = [];

    /// <summary>When true, searches fail the way an unreachable server is reported.</summary>
    public bool Fail { get; set; }

    /// <summary>When set, searches wait for it to complete; lets tests hold a search "in flight".</summary>
    public TaskCompletionSource? Gate { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public IReadOnlyList<string>? LastAlbumIds { get; private set; }

    public async Task<ServiceResponse<IReadOnlyList<string>>> SearchImageIdsAsync(
        IReadOnlyList<string> albumIds, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _calls);
        LastAlbumIds = albumIds.ToList();

        if (Gate is not null)
        {
            await Gate.Task;
        }

        return Fail
            ? new ServiceResponse<IReadOnlyList<string>> { Success = false, Message = "Couldn't reach the server" }
            : new ServiceResponse<IReadOnlyList<string>> { Success = true, Data = [.. Ids] };
    }
}
