using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Contracts.Frame;
using SSR_Frameinator.Contracts.Setup;

namespace SSR_Frameinator.Core.Calendar;

/// <summary>
/// Downloads the calendars added on the setup page and keeps their upcoming events in memory, shared by every
/// frame. Each calendar is refreshed at most every <see cref="RefreshEvery"/>, in the background: frames get the
/// last good copy straight away, and a calendar that fails keeps showing what it had (or nothing). It never
/// affects photos. Unchanged calendars aren't downloaded again (ETag / Last-Modified).
/// </summary>
public sealed class CalendarService(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<CalendarOptions> options,
    TimeProvider time,
    ILogger<CalendarService> logger)
{
    public const string HttpClientName = "calendar";

    public static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(2);
    private const long MaxBytes = 20 * 1024 * 1024; // years of history in a busy Google calendar is a few MB
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(60);
    private const int WindowDays = DisplaySettings.MaxCalendarDays + 2;

    private readonly ConcurrentDictionary<string, FeedState> _states = new();

    /// <summary>The calendars currently configured (those whose link could be decrypted).</summary>
    public IReadOnlyList<CalendarFeed> Feeds =>
        options.CurrentValue.Feeds
            .Where(f => f.Id.Length > 0 && f.Url.Length > 0)
            .Select(f => new CalendarFeed(f.Id, f.Name, CalendarFeeds.NormalizeColor(f.Color), f.Url))
            .ToList();

    /// <summary>
    /// Upcoming occurrences from every calendar. Waits only for calendars that have never been loaded (the first
    /// request after a start or after adding one); stale ones refresh in the background.
    /// </summary>
    public async Task<IReadOnlyList<CalendarOccurrence>> GetOccurrencesAsync(CancellationToken ct = default)
    {
        var feeds = Feeds;
        foreach (var gone in _states.Keys.Except(feeds.Select(f => f.Id)).ToList())
        {
            _states.TryRemove(gone, out _);
        }

        await Task.WhenAll(feeds.Select(feed => EnsureFreshAsync(feed, ct)));

        return feeds
            .SelectMany(feed => _states.TryGetValue(feed.Id, out var state) ? state.Occurrences : [])
            .ToList();
    }

    /// <summary>How each calendar's last refresh went, for the setup page.</summary>
    public IReadOnlyList<CalendarFeedSummary> GetSummaries()
    {
        var now = time.GetUtcNow();
        return Feeds.Select(feed =>
        {
            if (!_states.TryGetValue(feed.Id, out var state) || state.LastAttempt is null)
            {
                return new CalendarFeedSummary(feed.Id, feed.Name, feed.Color, CalendarFeeds.Source(feed.Url));
            }

            var upcoming = state.Occurrences.Count(o => o.End > now && o.Start < now.AddDays(DisplaySettings.MaxCalendarDays));
            return state.Error is null
                ? new CalendarFeedSummary(feed.Id, feed.Name, feed.Color, CalendarFeeds.Source(feed.Url), CountText(upcoming))
                : new CalendarFeedSummary(feed.Id, feed.Name, feed.Color, CalendarFeeds.Source(feed.Url), state.Error, Ok: false);
        }).ToList();
    }

    /// <summary>Downloads and reads a link without saving anything (the setup page's Test button).</summary>
    public async Task<CalendarTestResponse> TestAsync(string url, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        var fetched = await FetchAsync(url, etag: null, lastModified: null, ct);
        if (fetched.Error is not null)
        {
            return new CalendarTestResponse(false, fetched.Error);
        }

        try
        {
            var occurrences = IcsParser.Parse(fetched.Text!, "test", now, now.AddDays(DisplaySettings.MaxCalendarDays));
            var upcoming = occurrences.Count(o => o.End > now);
            return new CalendarTestResponse(true, $"Found {CountText(upcoming)} in the next two weeks.", upcoming);
        }
        catch (FormatException ex)
        {
            return new CalendarTestResponse(false, NotACalendar(ex.Message));
        }
    }

    /// <summary>Forgets a calendar's cached copy (after its link changed or it was removed).</summary>
    public void Forget(string feedId) => _states.TryRemove(feedId, out _);

    // ---- Refreshing -------------------------------------------------------------------------------

    private sealed class FeedState(string url)
    {
        public string Url { get; } = url;
        public readonly object Gate = new();
        public Task? Refreshing;
        public IReadOnlyList<CalendarOccurrence> Occurrences = [];
        public string? Text;
        public string? ETag;
        public DateTimeOffset? LastModified;
        public DateTimeOffset? LastAttempt;
        public DateTimeOffset? LastSuccess;
        public string? Error;
    }

    private async Task EnsureFreshAsync(CalendarFeed feed, CancellationToken ct)
    {
        var state = _states.AddOrUpdate(
            feed.Id,
            _ => new FeedState(feed.Url),
            (_, existing) => existing.Url == feed.Url ? existing : new FeedState(feed.Url)); // link changed: start over

        var now = time.GetUtcNow();
        Task refresh;
        lock (state.Gate)
        {
            var due = state.LastAttempt is null
                || now - state.LastAttempt >= (state.Error is null ? RefreshEvery : RetryAfterFailure);
            if (state.Refreshing is { IsCompleted: false })
            {
                refresh = state.Refreshing;
            }
            else if (due)
            {
                // Not tied to this request's cancellation: other frames are waiting for the same refresh.
                state.Refreshing = refresh = RefreshAsync(feed, state);
            }
            else
            {
                return;
            }
        }

        if (state.LastSuccess is null && state.Error is null)
        {
            // Never loaded: worth waiting for (bounded by the HTTP timeout).
            try
            {
                await refresh.WaitAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // RefreshAsync records its own errors.
            }
        }
    }

    private async Task RefreshAsync(CalendarFeed feed, FeedState state)
    {
        var now = time.GetUtcNow();
        state.LastAttempt = now;
        try
        {
            var fetched = await FetchAsync(feed.Url, state.ETag, state.LastModified, CancellationToken.None);
            if (fetched.Error is not null)
            {
                Fail(feed, state, fetched.Error);
                return;
            }

            if (!fetched.NotModified)
            {
                state.Text = fetched.Text;
                state.ETag = fetched.ETag;
                state.LastModified = fetched.LastModified;
            }

            // Parsed again even when unchanged, so the window moves along with the clock.
            state.Occurrences = IcsParser.Parse(state.Text ?? "", feed.Id, now, now.AddDays(WindowDays));
            state.LastSuccess = now;
            state.Error = null;
            logger.LogDebug("Calendar {Name}: {Count} occurrences ({Change})", feed.Name, state.Occurrences.Count,
                fetched.NotModified ? "unchanged" : "downloaded");
        }
        catch (FormatException ex)
        {
            Fail(feed, state, NotACalendar(ex.Message));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Calendar {Name} couldn't be refreshed", feed.Name);
            Fail(feed, state, "Couldn't read this calendar.");
        }
    }

    private void Fail(CalendarFeed feed, FeedState state, string error)
    {
        // Keep the last good events: a short outage shouldn't empty the frame's calendar.
        state.Error = error;
        logger.LogWarning("Calendar {Name} ({Source}): {Error}", feed.Name, CalendarFeeds.Source(feed.Url), error);
    }

    // ---- Downloading ------------------------------------------------------------------------------

    private sealed record Fetched(string? Text, string? ETag, DateTimeOffset? LastModified, bool NotModified, string? Error);

    private async Task<Fetched> FetchAsync(string url, string? etag, DateTimeOffset? lastModified, CancellationToken callerToken)
    {
        var host = CalendarFeeds.Source(url);

        // The HttpClient's own timeout only covers the response headers; this also covers reading the body, so a
        // server that sends it very slowly can't hold a refresh (and with it, that calendar's updates) forever.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        timeout.CancelAfter(DownloadTimeout);
        var ct = timeout.Token;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("text/calendar, */*;q=0.5");
            if (etag is not null && EntityTagHeaderValue.TryParse(etag, out var tag))
            {
                request.Headers.IfNoneMatch.Add(tag);
            }

            if (lastModified is not null)
            {
                request.Headers.IfModifiedSince = lastModified;
            }

            var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return new Fetched(null, etag, lastModified, NotModified: true, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                return Failed(StatusMessage(response.StatusCode, host));
            }

            if (response.Content.Headers.ContentLength > MaxBytes)
            {
                return Failed(TooLarge);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > MaxBytes)
                {
                    return Failed(TooLarge);
                }

                buffer.Write(chunk, 0, read);
            }

            var text = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            {
                // Usually a web page: a calendar's sharing/embed page instead of its iCal link, or a sign-in page.
                return Failed(NotACalendar(null));
            }

            return new Fetched(
                text,
                response.Headers.ETag?.ToString(),
                response.Content.Headers.LastModified,
                NotModified: false,
                null);
        }
        catch (OperationCanceledException) when (!callerToken.IsCancellationRequested)
        {
            return Failed($"{host} didn't answer in time.");
        }
        catch (HttpRequestException)
        {
            return Failed($"Couldn't reach {host}. Check the link and that this server can reach the internet.");
        }

        static Fetched Failed(string error) => new(null, null, null, false, error);
    }

    private const string TooLarge = "That calendar is too large to read (over 20 MB).";

    private static string StatusMessage(HttpStatusCode status, string host) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            $"{host} refused the link (HTTP {(int)status}). For Google Calendar, use the \"Secret address in iCal format\"; "
            + "the public address only works for public calendars.",
        HttpStatusCode.NotFound or HttpStatusCode.Gone =>
            $"{host} says this calendar doesn't exist (HTTP {(int)status}). The link may have been reset; copy it again.",
        _ => $"{host} answered with HTTP {(int)status}.",
    };

    private static string NotACalendar(string? detail) =>
        "That link doesn't lead to a calendar (iCal/ICS) file. "
        + "For Google Calendar, copy the \"Secret address in iCal format\" from the calendar's settings, not its web link.";

    private static string CountText(int count) => count == 1 ? "1 upcoming event" : $"{count} upcoming events";
}
