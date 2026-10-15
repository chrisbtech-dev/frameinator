using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Core.Immich;

namespace SSR_Frameinator.Core.Services;

/// <summary>
/// Shuffle-bag of asset IDs: every photo is shown once before any repeats, then the bag is reshuffled
/// (never starting with the photo that was just shown).
///
/// The pool is built lazily from <see cref="IAssetSource"/> and rebuilt when:
/// <list type="bullet">
/// <item>the album selection or server changes: callers wait for the new pool (old albums would be wrong);</item>
/// <item>it's older than the refresh interval (<see cref="ImmichOptions.RefreshMinutes"/>, set on the setup page):
/// the old pool keeps serving while a background refresh picks up added and removed photos;</item>
/// <item>the setup page asks for it (<see cref="RefreshNowAsync"/>).</item>
/// </list>
/// A refresh keeps the current cycle going: photos that weren't there before come next (shuffled among
/// themselves), then the rest of the cycle continues where it was, so nothing already seen repeats early.
/// If Immich can't be reached, the existing pool keeps being served and rebuilds back off for a minute,
/// so a down server never means a blank frame or a slow request on every poll.
/// </summary>
public sealed class PhotoPoolService : IPhotoPool
{
    public static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromMinutes(ImmichOptions.DefaultRefreshMinutes);
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(1);

    private readonly Func<IAssetSource> _sourceFactory;
    private readonly IOptionsMonitor<ImmichOptions> _options;
    private readonly ILogger<PhotoPoolService> _logger;
    private readonly TimeProvider _time;
    private readonly Random _random;
    private readonly TimeSpan? _refreshIntervalOverride; // tests; otherwise ImmichOptions.RefreshMinutes
    private string? _lastFailure;

    private readonly SemaphoreSlim _rebuildLock = new(1, 1); // one Immich search at a time
    private readonly Lock _gate = new();                      // guards everything below (and _random)

    // Frames keep a history of 50 photos each; this covers several frames going back after an album change.
    private const int RecentlyServedLimit = 500;
    private readonly HashSet<string> _recentlyServed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _recentlyServedOrder = new();

    private Pool? _pool;
    private string? _failedKey;
    private DateTimeOffset _retryAfter;
    private Task _backgroundRefresh = Task.CompletedTask;

    /// <param name="sourceFactory">
    /// Resolves the asset source per rebuild. A factory rather than an instance because this is a singleton and
    /// the real source is a typed HttpClient, which shouldn't be held for the app's lifetime.
    /// </param>
    public PhotoPoolService(
        Func<IAssetSource> sourceFactory,
        IOptionsMonitor<ImmichOptions> options,
        ILogger<PhotoPoolService> logger,
        TimeProvider? time = null,
        Random? random = null,
        TimeSpan? refreshInterval = null)
    {
        _sourceFactory = sourceFactory;
        _options = options;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        _random = random ?? new Random();
        _refreshIntervalOverride = refreshInterval;
    }

    private TimeSpan RefreshInterval => _refreshIntervalOverride ?? _options.CurrentValue.RefreshInterval;

    public async Task<PhotoPoolRefresh> RefreshNowAsync(CancellationToken ct = default)
    {
        var options = _options.CurrentValue;
        if (!options.IsConfigured)
        {
            return new PhotoPoolRefresh(false, "Connect to Immich first.");
        }

        var pool = await RebuildAsync(PoolKey(options), options.AlbumIds, ct, force: true);
        if (pool is null)
        {
            return new PhotoPoolRefresh(false, $"Couldn't check Immich: {_lastFailure ?? "unknown error"}");
        }

        var message = pool.Added switch
        {
            0 => $"Checked: {Photos(pool.Ids.Count)}, nothing new.",
            var added => $"Checked: {Photos(pool.Ids.Count)}, {added} new. The new ones are shown next.",
        };
        return new PhotoPoolRefresh(true, message, pool.Ids.Count, pool.Added);

        static string Photos(int count) => count == 1 ? "1 photo" : $"{count} photos";
    }

    /// <summary>The in-flight background refresh, if any. Lets tests wait for it.</summary>
    internal Task BackgroundRefresh
    {
        get
        {
            lock (_gate)
            {
                return _backgroundRefresh;
            }
        }
    }

    public async Task<string?> NextAsync(CancellationToken ct = default)
    {
        var pool = await GetPoolAsync(ct);
        return pool is null ? null : Take(pool);
    }

    public async Task<string?> SampleAsync(CancellationToken ct = default)
    {
        var pool = await GetPoolAsync(ct);
        if (pool is null)
        {
            return null;
        }

        lock (_gate)
        {
            // A random pick that doesn't advance the rotation, so previews never make the frames skip photos.
            if (pool.Ids.Count == 0)
            {
                return null;
            }

            var id = pool.Ids[_random.Next(pool.Ids.Count)];
            RememberServed(id);
            return id;
        }
    }

    public async Task<bool> IsAllowedAsync(string assetId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_recentlyServed.Contains(assetId))
            {
                return true;
            }
        }

        // E.g. right after a restart, before anything was handed out: the pool itself decides.
        var pool = await GetPoolAsync(ct);
        if (pool is null)
        {
            return false;
        }

        lock (_gate)
        {
            return pool.Ids.Contains(assetId, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Remembers handed-out IDs (bounded), so frames can go back through their history. Caller holds <see cref="_gate"/>.</summary>
    private void RememberServed(string id)
    {
        if (!_recentlyServed.Add(id))
        {
            return;
        }

        _recentlyServedOrder.Enqueue(id);
        while (_recentlyServedOrder.Count > RecentlyServedLimit)
        {
            _recentlyServed.Remove(_recentlyServedOrder.Dequeue());
        }
    }

    /// <summary>The pool for the current settings, (re)building it as needed. Null when there's nothing to serve.</summary>
    private async Task<Pool?> GetPoolAsync(CancellationToken ct)
    {
        var options = _options.CurrentValue;
        if (!options.IsConfigured)
        {
            return null;
        }

        var key = PoolKey(options);
        var pool = CurrentPool();

        if (pool?.Key != key)
        {
            // No pool yet, or it was built for other albums / another server: wait for the right one.
            // If that fails, an old pool is still better than a blank frame.
            pool = await RebuildAsync(key, options.AlbumIds, ct) ?? pool;
        }
        else if (IsExpired(pool))
        {
            // Right albums, just old: keep serving it while new photos are picked up in the background.
            StartBackgroundRefresh(key, options.AlbumIds);
        }

        return pool;
    }

    public void Remove(string assetId)
    {
        lock (_gate)
        {
            if (_pool is not { } pool)
            {
                return;
            }

            var index = pool.Ids.FindIndex(id => string.Equals(id, assetId, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                return;
            }

            pool.Ids.RemoveAt(index);
            if (index < pool.Position)
            {
                pool.Position--; // keep pointing at the same "next" photo
            }
        }
    }

    public PhotoPoolStatus GetStatus()
    {
        lock (_gate)
        {
            return _pool is null
                ? new PhotoPoolStatus(0, 0, null)
                : new PhotoPoolStatus(_pool.Ids.Count, _pool.Position, _pool.BuiltAt);
        }
    }

    /// <summary>
    /// Builds a new pool for <paramref name="key"/>; returns null if it couldn't (or is backing off).
    /// <paramref name="force"/> (the setup page's "Check now") skips the "already fresh" and back-off checks.
    /// </summary>
    private async Task<Pool?> RebuildAsync(string key, IReadOnlyList<string> albumIds, CancellationToken ct, bool force = false)
    {
        await _rebuildLock.WaitAsync(ct);
        try
        {
            lock (_gate)
            {
                // Another caller may have rebuilt this pool while we waited for the lock.
                if (!force && _pool is { } current && current.Key == key && !IsExpired(current))
                {
                    return current;
                }

                if (!force && _failedKey == key && _time.GetUtcNow() < _retryAfter)
                {
                    return null;
                }
            }

            var result = await _sourceFactory().SearchAlbumAssetAsync(albumIds, ct);
            if (!result.Success || result.Data is null)
            {
                _logger.LogWarning("Couldn't build the photo pool: {Message}", result.Message);
                lock (_gate)
                {
                    _failedKey = key;
                    _retryAfter = _time.GetUtcNow() + RetryAfterFailure;
                    _lastFailure = result.Message;
                }

                return null;
            }

            var ids = result.Data.AssetIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            Pool fresh;
            lock (_gate)
            {
                fresh = _pool is { } previous && previous.Key == key
                    ? Refreshed(previous, ids)          // same albums: keep the cycle going, new photos first
                    : Shuffled(key, ids);              // first build, or other albums: a fresh shuffle
                _pool = fresh;
                _failedKey = null;
                _lastFailure = null;
            }

            _logger.LogInformation("Photo pool built with {Count} photos ({Added} new)", ids.Count, fresh.Added);
            return fresh;
        }
        finally
        {
            _rebuildLock.Release();
        }
    }

    /// <summary>A new pool in random order. Caller holds <see cref="_gate"/>.</summary>
    private Pool Shuffled(string key, List<string> ids)
    {
        var pool = new Pool(key, ids, _time.GetUtcNow());
        Shuffle(pool.Ids, avoidFirst: null);
        return pool;
    }

    /// <summary>
    /// The same albums checked again: photos already shown this cycle stay "shown", photos that are new since the
    /// last check come next (shuffled among themselves), then the rest of the cycle in its existing order. Photos
    /// that are gone simply drop out. Caller holds <see cref="_gate"/>.
    /// </summary>
    private Pool Refreshed(Pool previous, List<string> ids)
    {
        var present = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        var known = new HashSet<string>(previous.Ids, StringComparer.OrdinalIgnoreCase);

        var shown = previous.Ids.Take(previous.Position).Where(present.Contains).ToList();
        var notYetShown = previous.Ids.Skip(previous.Position).Where(present.Contains).ToList();
        var added = ids.Where(id => !known.Contains(id)).ToList();
        _random.Shuffle(CollectionsMarshal.AsSpan(added));

        return new Pool(previous.Key, [.. shown, .. added, .. notYetShown], _time.GetUtcNow())
        {
            Position = shown.Count,
            LastServed = previous.LastServed,
            Added = added.Count,
        };
    }

    private void StartBackgroundRefresh(string key, IReadOnlyList<string> albumIds)
    {
        lock (_gate)
        {
            if (!_backgroundRefresh.IsCompleted)
            {
                return;
            }

            _backgroundRefresh = Task.Run(async () =>
            {
                try
                {
                    await RebuildAsync(key, albumIds, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Background photo pool refresh failed");
                }
            });
        }
    }

    private string? Take(Pool pool)
    {
        lock (_gate)
        {
            if (pool.Ids.Count == 0)
            {
                return null;
            }

            if (pool.Position >= pool.Ids.Count)
            {
                // Cycle finished: reshuffle for the next one.
                Shuffle(pool.Ids, avoidFirst: pool.LastServed);
                pool.Position = 0;
            }

            var id = pool.Ids[pool.Position++];
            pool.LastServed = id;
            RememberServed(id);
            return id;
        }
    }

    /// <summary>Shuffles in place. Caller holds <see cref="_gate"/> (Random isn't thread-safe).</summary>
    private void Shuffle(List<string> ids, string? avoidFirst)
    {
        _random.Shuffle(CollectionsMarshal.AsSpan(ids));

        // Don't show the same photo twice in a row across a reshuffle.
        if (avoidFirst is not null && ids.Count > 1 && string.Equals(ids[0], avoidFirst, StringComparison.OrdinalIgnoreCase))
        {
            var swapWith = _random.Next(1, ids.Count);
            (ids[0], ids[swapWith]) = (ids[swapWith], ids[0]);
        }
    }

    private Pool? CurrentPool()
    {
        lock (_gate)
        {
            return _pool;
        }
    }

    /// <summary>
    /// Due for a rebuild. An empty pool is retried after <see cref="RetryAfterFailure"/>, not the full interval, so
    /// photos added to a just-chosen empty album show up within a minute or so.
    /// </summary>
    private bool IsExpired(Pool pool) =>
        _time.GetUtcNow() - pool.BuiltAt >= (pool.Ids.Count == 0 ? RetryAfterFailure : RefreshInterval);

    /// <summary>Identifies what a pool was built for: changing the server or album selection changes the key.</summary>
    private static string PoolKey(ImmichOptions options) =>
        $"{options.ServerUrl}|{string.Join(',', options.AlbumIds.Order(StringComparer.OrdinalIgnoreCase))}"
            .ToLowerInvariant();

    private sealed class Pool(string key, List<string> ids, DateTimeOffset builtAt)
    {
        public string Key { get; } = key;
        public List<string> Ids { get; } = ids;
        public DateTimeOffset BuiltAt { get; } = builtAt;
        public int Position { get; set; }
        public string? LastServed { get; set; }

        /// <summary>How many photos this build found that the previous one (same albums) didn't have.</summary>
        public int Added { get; init; }
    }
}
