using System.Globalization;
using System.Net;
using SSR_Frameinator.Core.Calendar;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Core.Display;
using SSR_Frameinator.Core.Dto;
using SSR_Frameinator.Core.Services;
using SSR_Frameinator.Contracts.Frame;

namespace SSR_Frameinator.Core.Assets;

/// <summary>What the frame page and its <c>/frame/*</c> endpoints need: the next photo, and its image.</summary>
public sealed class FrameService(
    IPhotoPool pool,
    PhotoFetchService photos,
    IOptionsMonitor<DisplayOptions> displayOptions,
    CalendarService calendars,
    TimeProvider time,
    ILogger<FrameService> logger)
{
    /// <summary>
    /// The next photo with its details and the current display settings, or null when there's nothing to show
    /// (not set up, empty albums, or Immich unreachable before the first pool was built).
    /// </summary>
    public async Task<NextAssetResponse?> GetNextAsync(CancellationToken ct = default)
    {
        if (await pool.NextAsync(ct) is not { } id)
        {
            return null;
        }

        var display = displayOptions.CurrentValue.ToSettings();
        AssetDetails? details = null;

        // Only ask Immich for details when an info line is on. A failure here never blocks the photo:
        // it's just shown without its info.
        if (display.WantsDetails)
        {
            var asset = await photos.GetAssetAsync(id, ct);
            if (asset is { Success: true, Data: not null })
            {
                details = AssetDetailsMapper.Map(asset.Data, display);
            }
            else
            {
                logger.LogDebug("No details for asset {AssetId}: {Message}", id, asset.Message);
            }
        }

        return new NextAssetResponse(id, details, display);
    }

    /// <summary>The current display settings (for a frame that has no photo yet: clock and calendar still work).</summary>
    public DisplaySettings GetDisplay() => displayOptions.CurrentValue.ToSettings();

    /// <summary>
    /// The calendar overlay's pages for a frame in the given time zone and language, or null when the calendar is
    /// switched off. Never throws for calendar problems: a calendar that can't be read just contributes nothing.
    /// </summary>
    public async Task<CalendarPages?> GetCalendarAsync(TimeZoneInfo timeZone, CultureInfo culture, CancellationToken ct = default)
    {
        var display = displayOptions.CurrentValue.ToSettings();
        if (!display.ShowCalendar)
        {
            return null;
        }

        var occurrences = await calendars.GetOccurrencesAsync(ct);
        var feeds = calendars.Feeds.ToDictionary(f => f.Id);
        var pages = CalendarAgendaBuilder.BuildPages(occurrences, feeds, display, timeZone, culture, time.GetUtcNow());
        return new CalendarPages(pages, display.CalendarRotateSeconds);
    }

    /// <summary>
    /// Starts streaming a photo's preview image. The caller disposes the response (after streaming it).
    /// Photos outside the pool are refused (404). A photo Immich says is gone is dropped from the pool so it isn't
    /// picked again.
    /// </summary>
    public async Task<HttpResponseMessage> OpenImageAsync(string id, CancellationToken ct = default)
    {
        // Only photos the frame was given (from the chosen albums): the API key may see the whole library, and
        // this endpoint must not turn into a way to fetch any of it by ID.
        if (!await pool.IsAllowedAsync(id, ct))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var response = await photos.GetPreviewAsync(new GetPreviewRequest { Id = id }, ct);

        if (!response.IsSuccessStatusCode)
        {
            // Immich answers 400 ("Not found or no asset.view access") or 404 for assets that were deleted or
            // are no longer visible to this key. Either way it can't be shown, so stop serving it.
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
            {
                pool.Remove(id);
            }

            logger.LogWarning("Preview for asset {AssetId} failed with {Status}", id, (int)response.StatusCode);
        }

        return response;
    }
}
