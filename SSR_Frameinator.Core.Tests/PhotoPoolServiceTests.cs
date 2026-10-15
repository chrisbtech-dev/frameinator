using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using SSR_Frameinator.Core.Immich;
using SSR_Frameinator.Core.Services;
using SSR_Frameinator.Core.Tests.Fakes;

namespace SSR_Frameinator.Core.Tests;

public class PhotoPoolServiceTests
{
    private readonly FakeAssetSource _source = new();
    private readonly FakeTimeProvider _time = new();
    private readonly TestOptionsMonitor<ImmichOptions> _options = new(Configured());

    // ---- Basics -------------------------------------------------------------------------------

    [Fact]
    public async Task Returns_null_without_searching_when_Immich_is_not_set_up()
    {
        _options.CurrentValue = new ImmichOptions();
        var pool = CreatePool();

        Assert.Null(await pool.NextAsync());
        Assert.Equal(0, _source.Calls);
    }

    [Fact]
    public async Task Passes_the_selected_albums_to_the_search()
    {
        _options.CurrentValue = Configured("album-1", "album-2");
        _source.Ids = ["a"];
        var pool = CreatePool();

        await pool.NextAsync();

        Assert.Equal(["album-1", "album-2"], _source.LastAlbumIds);
    }

    [Fact]
    public async Task Searches_once_and_returns_null_when_the_albums_have_no_photos()
    {
        _source.Ids = [];
        var pool = CreatePool();

        Assert.Null(await pool.NextAsync());
        Assert.Null(await pool.NextAsync());
        Assert.Null(await pool.NextAsync());
        Assert.Equal(1, _source.Calls);
    }

    [Fact]
    public async Task An_empty_album_is_checked_again_after_a_minute_not_an_hour()
    {
        _source.Ids = [];
        var pool = CreatePool();
        Assert.Null(await pool.NextAsync());

        _source.Ids = ["a"]; // a photo is added to the album
        _time.Advance(PhotoPoolService.RetryAfterFailure);
        await pool.NextAsync(); // starts the background refresh
        await pool.BackgroundRefresh;

        Assert.Equal("a", await pool.NextAsync());
    }

    // ---- What the image proxy may serve -------------------------------------------------------

    [Fact]
    public async Task Only_photos_in_the_pool_are_allowed()
    {
        _source.Ids = ["a", "b"];
        var pool = CreatePool();

        Assert.True(await pool.IsAllowedAsync("a"));
        Assert.True(await pool.IsAllowedAsync("B")); // IDs compare case-insensitively
        Assert.False(await pool.IsAllowedAsync("some-other-photo-in-the-library"));
    }

    [Fact]
    public async Task Photos_already_handed_out_stay_allowed_after_the_albums_change()
    {
        _source.Ids = ["old"];
        var pool = CreatePool();
        Assert.Equal("old", await pool.NextAsync());

        _options.CurrentValue = Configured("another-album");
        _source.Ids = ["new"];
        Assert.Equal("new", await pool.NextAsync());

        Assert.True(await pool.IsAllowedAsync("old")); // the frame can still go back to it
    }

    // ---- Shuffle-bag behaviour ----------------------------------------------------------------

    [Fact]
    public async Task Shows_every_photo_once_before_repeating()
    {
        _source.Ids = ["a", "b", "c", "d", "e"];
        var pool = CreatePool();

        var served = await TakeAsync(pool, 5);

        Assert.Equal(_source.Ids.Order(), served.Order());
    }

    [Fact]
    public async Task The_first_cycle_is_shuffled_not_in_Immich_order()
    {
        // 20 photos: the chance a real shuffle comes out in the original order is 1 in 20! (effectively never).
        _source.Ids = Enumerable.Range(1, 20).Select(i => $"photo-{i:D2}").ToList();
        var pool = CreatePool();

        var served = await TakeAsync(pool, 20);

        Assert.NotEqual(_source.Ids, served);
        Assert.Equal(_source.Ids.Order(), served.Order());
    }

    [Fact]
    public async Task Every_cycle_contains_every_photo_and_never_repeats_back_to_back()
    {
        _source.Ids = ["a", "b", "c"];
        var pool = CreatePool();

        var served = await TakeAsync(pool, 300);

        for (var i = 1; i < served.Count; i++)
        {
            Assert.NotEqual(served[i - 1], served[i]);
        }

        foreach (var cycle in served.Chunk(3))
        {
            Assert.Equal(_source.Ids.Order(), cycle.Order());
        }

        Assert.Equal(1, _source.Calls); // reshuffling doesn't hit Immich
    }

    [Fact]
    public async Task A_single_photo_is_shown_every_time()
    {
        _source.Ids = ["only"];
        var pool = CreatePool();

        var served = await TakeAsync(pool, 4);

        Assert.All(served, id => Assert.Equal("only", id));
    }

    [Fact]
    public async Task Duplicate_ids_from_the_search_are_only_shown_once_per_cycle()
    {
        _source.Ids = ["a", "b", "a"];
        var pool = CreatePool();

        await pool.NextAsync();

        Assert.Equal(2, pool.GetStatus().Count);
    }

    [Fact]
    public async Task Sampling_for_a_preview_does_not_advance_the_rotation()
    {
        _source.Ids = ["a", "b", "c"];
        var pool = CreatePool();
        var first = await pool.NextAsync();

        for (var i = 0; i < 10; i++)
        {
            Assert.Contains(await pool.SampleAsync(), _source.Ids);
        }

        Assert.Equal(1, pool.GetStatus().Served);
        var rest = await TakeAsync(pool, 2);
        Assert.Equal(_source.Ids.Where(id => id != first).Order(), rest.Order()); // cycle still intact
    }

    // ---- Removing photos ----------------------------------------------------------------------

    [Fact]
    public async Task A_removed_photo_is_not_shown_again()
    {
        _source.Ids = ["a", "b", "c"];
        var pool = CreatePool();
        var first = await pool.NextAsync();
        var gone = _source.Ids.First(id => id != first);

        pool.Remove(gone);
        var served = await TakeAsync(pool, 20);

        Assert.DoesNotContain(gone, served);
    }

    [Fact]
    public async Task Removing_an_already_shown_photo_still_shows_the_rest_of_the_cycle()
    {
        _source.Ids = ["a", "b", "c", "d"];
        var pool = CreatePool();
        var first = await pool.NextAsync();

        pool.Remove(first!);
        var rest = await TakeAsync(pool, 3);

        Assert.Equal(_source.Ids.Where(id => id != first).Order(), rest.Order());
    }

    // ---- Rebuilding ---------------------------------------------------------------------------

    [Fact]
    public async Task Rebuilds_straight_away_when_the_album_selection_changes()
    {
        _source.Ids = ["a", "b"];
        var pool = CreatePool();
        await pool.NextAsync();

        _options.CurrentValue = Configured("new-album");
        _source.Ids = ["x"];

        Assert.Equal("x", await pool.NextAsync());
        Assert.Equal(2, _source.Calls);
        Assert.Equal(["new-album"], _source.LastAlbumIds);
    }

    [Fact]
    public async Task Concurrent_first_requests_search_only_once()
    {
        _source.Ids = ["a", "b", "c"];
        _source.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pool = CreatePool();

        var requests = Enumerable.Range(0, 10).Select(_ => pool.NextAsync()).ToArray();
        _source.Gate.SetResult();
        var served = await Task.WhenAll(requests);

        Assert.Equal(1, _source.Calls);
        Assert.All(served, Assert.NotNull);
    }

    [Fact]
    public async Task After_the_refresh_interval_it_keeps_serving_while_new_photos_load_in_the_background()
    {
        _source.Ids = ["a", "b"];
        var pool = CreatePool();
        await pool.NextAsync();

        _source.Ids = ["a", "b", "new"];
        _time.Advance(PhotoPoolService.DefaultRefreshInterval + TimeSpan.FromMinutes(1));

        var servedDuringRefresh = await pool.NextAsync();
        await pool.BackgroundRefresh;

        Assert.Contains(servedDuringRefresh, new[] { "a", "b" }); // from the old pool
        Assert.Equal(2, _source.Calls);
        Assert.Equal(3, pool.GetStatus().Count);                  // the new photo is in now
    }

    // ---- Immich unavailable -------------------------------------------------------------------

    [Fact]
    public async Task Keeps_serving_the_existing_pool_when_a_refresh_fails()
    {
        _source.Ids = ["a", "b"];
        var pool = CreatePool();
        await pool.NextAsync();

        _source.Fail = true;
        _time.Advance(PhotoPoolService.DefaultRefreshInterval + TimeSpan.FromMinutes(1));
        await pool.NextAsync();
        await pool.BackgroundRefresh;

        Assert.NotNull(await pool.NextAsync());
        Assert.Equal(2, pool.GetStatus().Count);
    }

    [Fact]
    public async Task Keeps_serving_the_old_albums_if_the_new_selection_cant_be_loaded()
    {
        _source.Ids = ["a"];
        var pool = CreatePool();
        await pool.NextAsync();

        _options.CurrentValue = Configured("new-album");
        _source.Fail = true;

        Assert.Equal("a", await pool.NextAsync()); // better than a blank frame
    }

    [Fact]
    public async Task Backs_off_after_a_failed_build_instead_of_searching_on_every_request()
    {
        _source.Fail = true;
        var pool = CreatePool();

        Assert.Null(await pool.NextAsync());
        Assert.Null(await pool.NextAsync());
        Assert.Equal(1, _source.Calls);

        _time.Advance(PhotoPoolService.RetryAfterFailure);
        _source.Fail = false;
        _source.Ids = ["a"];

        Assert.Equal("a", await pool.NextAsync());
        Assert.Equal(2, _source.Calls);
    }

    [Fact]
    public async Task A_failure_for_one_selection_doesnt_delay_a_different_one()
    {
        _source.Fail = true;
        var pool = CreatePool();
        Assert.Null(await pool.NextAsync());

        _options.CurrentValue = Configured("fixed-album");
        _source.Fail = false;
        _source.Ids = ["a"];

        Assert.Equal("a", await pool.NextAsync());
    }

    // ---- Helpers ------------------------------------------------------------------------------

    private PhotoPoolService CreatePool() =>
        new(() => _source, _options, NullLogger<PhotoPoolService>.Instance, _time, new Random(1234));

    private static ImmichOptions Configured(params string[] albumIds) => new()
    {
        ServerUrl = "http://immich.local:2283",
        ApiKey = "test-key",
        AlbumIds = [.. albumIds],
    };

    private static async Task<List<string>> TakeAsync(PhotoPoolService pool, int count)
    {
        var served = new List<string>();
        for (var i = 0; i < count; i++)
        {
            served.Add(await pool.NextAsync() ?? throw new InvalidOperationException("Pool returned null"));
        }

        return served;
    }
}
