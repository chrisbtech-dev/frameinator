namespace SSR_Frameinator.Core.Services;

/// <summary>The shuffled set of photos the frame cycles through.</summary>
public interface IPhotoPool
{
    /// <summary>
    /// The next asset ID to show, or null when there's nothing to show
    /// (Immich not set up, the selected albums have no images, or Immich can't be reached yet).
    /// </summary>
    Task<string?> NextAsync(CancellationToken ct = default);

    /// <summary>A random photo from the pool <em>without</em> advancing the rotation (for previews). Null if empty.</summary>
    Task<string?> SampleAsync(CancellationToken ct = default);

    /// <summary>Drops an asset that turned out to be gone (e.g. its preview returned 404).</summary>
    void Remove(string assetId);

    /// <summary>
    /// Whether the frame may show this asset: it's in the pool, or was handed out recently (so a frame can still go
    /// back to photos from before an album change). The image proxy serves nothing else.
    /// </summary>
    Task<bool> IsAllowedAsync(string assetId, CancellationToken ct = default);

    PhotoPoolStatus GetStatus();
}

/// <param name="Count">Photos in the pool.</param>
/// <param name="Served">Photos shown so far in the current cycle.</param>
/// <param name="BuiltAt">When the pool was last (re)built from Immich, or null if it hasn't been yet.</param>
public sealed record PhotoPoolStatus(int Count, int Served, DateTimeOffset? BuiltAt);
