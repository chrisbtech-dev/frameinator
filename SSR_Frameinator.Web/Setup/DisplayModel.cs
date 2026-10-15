using SSR_Frameinator.Contracts.Frame;
using SSR_Frameinator.Core.Calendar;

namespace SSR_Frameinator.Web.Setup;

/// <summary>Editable copy of <see cref="DisplaySettings"/> for the setup page's Display step.</summary>
public sealed class DisplayModel
{
    public bool ShowDate { get; set; }
    public bool ShowLocation { get; set; }
    public bool ShowDescription { get; set; }
    public bool MotionEffect { get; set; }
    public int IntervalSeconds { get; set; }
    public bool ShowClock { get; set; }
    public bool BlurBackground { get; set; }
    public FrameCorner InfoCorner { get; set; }
    public FrameCorner ClockCorner { get; set; }
    public int InfoTextSize { get; set; }
    public int ClockTimeSize { get; set; }
    public int ClockDateSize { get; set; }
    public bool ShowCalendar { get; set; }
    public FrameCorner CalendarCorner { get; set; }
    public int CalendarDays { get; set; }
    public int CalendarMaxEvents { get; set; }
    public int CalendarTextSize { get; set; }
    public bool CalendarShowTime { get; set; }
    public bool CalendarShowEndTime { get; set; }
    public bool CalendarShowLocation { get; set; }
    public bool CalendarShowName { get; set; }
    public bool CalendarShowColor { get; set; }
    public bool CalendarShowAllDay { get; set; }
    public bool CalendarRotate { get; set; }
    public int CalendarRotateSeconds { get; set; }

    public static DisplayModel From(DisplaySettings settings) => new()
    {
        ShowDate = settings.ShowDate,
        ShowLocation = settings.ShowLocation,
        ShowDescription = settings.ShowDescription,
        MotionEffect = settings.MotionEffect,
        IntervalSeconds = settings.IntervalSeconds,
        ShowClock = settings.ShowClock,
        BlurBackground = settings.BlurBackground,
        InfoCorner = settings.InfoCorner,
        ClockCorner = settings.ClockCorner,
        InfoTextSize = settings.InfoTextSize,
        ClockTimeSize = settings.ClockTimeSize,
        ClockDateSize = settings.ClockDateSize,
        ShowCalendar = settings.ShowCalendar,
        CalendarCorner = settings.CalendarCorner,
        CalendarDays = settings.CalendarDays,
        CalendarMaxEvents = settings.CalendarMaxEvents,
        CalendarTextSize = settings.CalendarTextSize,
        CalendarShowTime = settings.CalendarShowTime,
        CalendarShowEndTime = settings.CalendarShowEndTime,
        CalendarShowLocation = settings.CalendarShowLocation,
        CalendarShowName = settings.CalendarShowName,
        CalendarShowColor = settings.CalendarShowColor,
        CalendarShowAllDay = settings.CalendarShowAllDay,
        CalendarRotate = settings.CalendarRotate,
        CalendarRotateSeconds = settings.CalendarRotateSeconds,
    };

    public DisplaySettings ToSettings() => new DisplaySettings(
        ShowDate,
        ShowLocation,
        ShowDescription,
        MotionEffect,
        IntervalSeconds,
        ShowClock,
        BlurBackground,
        InfoCorner,
        ClockCorner,
        InfoTextSize,
        ClockTimeSize,
        ClockDateSize,
        ShowCalendar,
        CalendarCorner,
        CalendarDays,
        CalendarMaxEvents,
        CalendarTextSize,
        CalendarShowTime,
        CalendarShowEndTime,
        CalendarShowLocation,
        CalendarShowName,
        CalendarShowColor,
        CalendarShowAllDay,
        CalendarRotate,
        CalendarRotateSeconds).Normalized();

    /// <summary>Choices for how long each page of events stays up.</summary>
    public static IReadOnlyList<(int Seconds, string Label)> CalendarRotateOptions { get; } =
    [
        (5, "5 seconds"),
        (10, "10 seconds"),
        (15, "15 seconds"),
        (30, "30 seconds"),
        (60, "1 minute"),
    ];

    /// <summary>Choices for "days ahead".</summary>
    public static IReadOnlyList<(int Days, string Label)> CalendarDayOptions { get; } =
    [
        (1, "Today only"),
        (2, "Today and tomorrow"),
        (3, "3 days"),
        (5, "5 days"),
        (7, "A week"),
        (14, "Two weeks"),
    ];

    /// <summary>Labels for the corner pickers.</summary>
    public static IReadOnlyList<(FrameCorner Corner, string Label)> CornerOptions { get; } =
    [
        (FrameCorner.TopLeft, "Top left"),
        (FrameCorner.TopRight, "Top right"),
        (FrameCorner.BottomLeft, "Bottom left"),
        (FrameCorner.BottomRight, "Bottom right"),
    ];

    /// <summary>Applies the (unsaved) toggles to a photo's full details, exactly as the frame would.</summary>
    public AssetDetails Filter(AssetDetails all) => new(
        ShowDate ? all.TakenOn : null,
        ShowLocation ? all.Location : null,
        ShowDescription ? all.Description : null);
}

/// <summary>What the preview shows before any real photo is available (or if Immich can't be reached).</summary>
public static class SamplePreview
{
    public const string ImagePath = "preview-sample.svg";

    public static AssetDetails Details { get; } = new(
        new DateOnly(2025, 7, 14),
        "Asheville, North Carolina, United States",
        "Sunset from the overlook");

    private const string SampleFeedId = "sample";

    /// <summary>Calendars and events shown in the preview when no calendar has been added (or nothing is coming up).</summary>
    public static IReadOnlyDictionary<string, CalendarFeed> Calendars { get; } = new Dictionary<string, CalendarFeed>
    {
        [SampleFeedId] = new(SampleFeedId, "Family", "#4285f4", ""),
        [SampleFeedId + "2"] = new(SampleFeedId + "2", "Work", "#34a853", ""),
    };

    /// <summary>A few made-up events around now, in the given time zone.</summary>
    public static IReadOnlyList<CalendarOccurrence> CalendarEvents(DateTimeOffset now, TimeZoneInfo timeZone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime);

        CalendarOccurrence At(string feed, string title, string? location, int day, int hour, int minutes, int length)
        {
            var local = today.AddDays(day).ToDateTime(new TimeOnly(hour, minutes));
            var start = new DateTimeOffset(local, timeZone.GetUtcOffset(local));
            return new CalendarOccurrence(feed, title, location, false, start, start.AddMinutes(length),
                today.AddDays(day), today.AddDays(day));
        }

        CalendarOccurrence AllDay(string feed, string title, int day) =>
            new(feed, title, null, true, now, now, today.AddDays(day), today.AddDays(day + 1));

        // Today's sample starts at the next full hour, so it's still upcoming whenever the page is opened.
        var soon = now.AddMinutes(60 - TimeZoneInfo.ConvertTime(now, timeZone).Minute);

        return
        [
            AllDay(SampleFeedId, "Grandma's birthday", 0),
            new CalendarOccurrence(SampleFeedId, "Soccer practice", "Riverside Park", false, soon, soon.AddMinutes(90), today, today),
            At(SampleFeedId + "2", "Team meeting", "Conference room B", 1, 9, 30, 60),
            At(SampleFeedId, "Dentist", "Main St Dental", 1, 15, 0, 45),
            At(SampleFeedId, "Pizza night", null, 2, 18, 0, 120),
            AllDay(SampleFeedId + "2", "Office closed", 4),
        ];
    }
}
