using System.Text.Json.Serialization;

namespace SSR_Frameinator.Contracts.Frame;

/// <summary>Where an overlay item (photo info, clock, later the calendar) sits on the frame.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FrameCorner>))]
public enum FrameCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>
/// How the frame looks and behaves. Set on the setup page's Display step; sent to the frame with every photo
/// so tablets pick up changes without anyone touching them. Parameters after IntervalSeconds have defaults so
/// settings saved by older versions (and JSON missing them) still load; old keys that no longer exist
/// (e.g. ShowPeople) are simply ignored.
/// </summary>
/// <param name="InfoTextSize">Photo info text size, percent of normal (date taken, location, description scale together).</param>
/// <param name="ClockTimeSize">Clock time size, percent of normal.</param>
/// <param name="ClockDateSize">Clock date size, percent of normal.</param>
/// <param name="ShowCalendar">Show upcoming events from the calendars added on the setup page.</param>
/// <param name="CalendarDays">How many days ahead to show, today included.</param>
/// <param name="CalendarMaxEvents">At most this many events on screen at a time.</param>
/// <param name="CalendarTextSize">Calendar text size, percent of normal.</param>
/// <param name="CalendarShowTime">Show each event's start time ("All day" for all-day events).</param>
/// <param name="CalendarShowEndTime">Show the end time too ("3:00 – 4:00 PM").</param>
/// <param name="CalendarShowLocation">Show the event's location under its title.</param>
/// <param name="CalendarShowName">Show which calendar the event is from.</param>
/// <param name="CalendarShowColor">A dot in the calendar's colour before each event.</param>
/// <param name="CalendarShowAllDay">Include all-day events (birthdays, holidays...).</param>
/// <param name="CalendarRotate">
/// When there are more events than <paramref name="CalendarMaxEvents"/>, take turns showing them a page at a time
/// (otherwise only the first ones are shown).
/// </param>
/// <param name="CalendarRotateSeconds">How long each page of events stays up.</param>
public sealed record DisplaySettings(
    bool ShowDate,
    bool ShowLocation,
    bool ShowDescription,
    bool MotionEffect,
    int IntervalSeconds,
    bool ShowClock = false,
    bool BlurBackground = true,
    FrameCorner InfoCorner = FrameCorner.BottomRight,
    FrameCorner ClockCorner = FrameCorner.BottomLeft,
    int InfoTextSize = DisplaySettings.DefaultTextSize,
    int ClockTimeSize = DisplaySettings.DefaultTextSize,
    int ClockDateSize = DisplaySettings.DefaultTextSize,
    bool ShowCalendar = false,
    FrameCorner CalendarCorner = FrameCorner.TopRight,
    int CalendarDays = DisplaySettings.DefaultCalendarDays,
    int CalendarMaxEvents = DisplaySettings.DefaultCalendarMaxEvents,
    int CalendarTextSize = DisplaySettings.DefaultTextSize,
    bool CalendarShowTime = true,
    bool CalendarShowEndTime = false,
    bool CalendarShowLocation = false,
    bool CalendarShowName = false,
    bool CalendarShowColor = true,
    bool CalendarShowAllDay = true,
    bool CalendarRotate = true,
    int CalendarRotateSeconds = DisplaySettings.DefaultCalendarRotateSeconds)
{
    public const int DefaultIntervalSeconds = 30;
    public const int MinIntervalSeconds = 5;
    public const int MaxIntervalSeconds = 3600;

    public const int DefaultTextSize = 100;
    public const int MinTextSize = 50;
    public const int MaxTextSize = 250;

    public const int DefaultCalendarDays = 3;
    public const int MaxCalendarDays = 14;
    public const int DefaultCalendarMaxEvents = 6;
    public const int MaxCalendarMaxEvents = 20;
    public const int DefaultCalendarRotateSeconds = 10;
    public const int MinCalendarRotateSeconds = 3;
    public const int MaxCalendarRotateSeconds = 300;

    public static DisplaySettings Default { get; } = new(
        ShowDate: true,
        ShowLocation: true,
        ShowDescription: false,
        MotionEffect: true,
        IntervalSeconds: DefaultIntervalSeconds);

    /// <summary>True when any info line is switched on (so per-photo details are worth fetching).</summary>
    [JsonIgnore]
    public bool WantsDetails => ShowDate || ShowLocation || ShowDescription;

    /// <summary>Short fingerprint of these settings; the frame reloads itself when it changes.</summary>
    public string ToVersion() =>
        $"{(ShowDate ? 1 : 0)}{(ShowLocation ? 1 : 0)}{(ShowDescription ? 1 : 0)}"
        + $"{(MotionEffect ? 1 : 0)}{(ShowClock ? 1 : 0)}{(BlurBackground ? 1 : 0)}"
        + $"-{(int)InfoCorner}{(int)ClockCorner}-{IntervalSeconds}"
        + $"-{InfoTextSize}.{ClockTimeSize}.{ClockDateSize}"
        + $"-c{(ShowCalendar ? 1 : 0)}{(int)CalendarCorner}.{CalendarDays}.{CalendarMaxEvents}.{CalendarTextSize}."
        + $"{(CalendarShowTime ? 1 : 0)}{(CalendarShowEndTime ? 1 : 0)}{(CalendarShowLocation ? 1 : 0)}"
        + $"{(CalendarShowName ? 1 : 0)}{(CalendarShowColor ? 1 : 0)}{(CalendarShowAllDay ? 1 : 0)}"
        + $".r{(CalendarRotate ? 1 : 0)}.{CalendarRotateSeconds}";

    /// <summary>Brings an interval into range; zero/negative means "use the default".</summary>
    public static int ClampInterval(int seconds) =>
        seconds <= 0 ? DefaultIntervalSeconds : Math.Clamp(seconds, MinIntervalSeconds, MaxIntervalSeconds);

    /// <summary>Brings a text size (percent) into range; zero/negative means "use the default".</summary>
    public static int ClampTextSize(int percent) =>
        percent <= 0 ? DefaultTextSize : Math.Clamp(percent, MinTextSize, MaxTextSize);

    /// <summary>The same settings with every number brought into range.</summary>
    public DisplaySettings Normalized() => this with
    {
        IntervalSeconds = ClampInterval(IntervalSeconds),
        InfoTextSize = ClampTextSize(InfoTextSize),
        ClockTimeSize = ClampTextSize(ClockTimeSize),
        ClockDateSize = ClampTextSize(ClockDateSize),
        CalendarTextSize = ClampTextSize(CalendarTextSize),
        CalendarDays = CalendarDays <= 0 ? DefaultCalendarDays : Math.Clamp(CalendarDays, 1, MaxCalendarDays),
        CalendarMaxEvents = CalendarMaxEvents <= 0
            ? DefaultCalendarMaxEvents
            : Math.Clamp(CalendarMaxEvents, 1, MaxCalendarMaxEvents),
        CalendarRotateSeconds = CalendarRotateSeconds <= 0
            ? DefaultCalendarRotateSeconds
            : Math.Clamp(CalendarRotateSeconds, MinCalendarRotateSeconds, MaxCalendarRotateSeconds),
    };
}

/// <summary>
/// One screenful of the calendar overlay: days in order, each with its events. Every string is already formatted
/// for the frame's language and time zone, so frame.js only drops text into the page. Fields that are switched
/// off are null. A day that doesn't fit on one page continues on the next, with its label repeated.
/// </summary>
/// <param name="Page">This page's number, from 1.</param>
/// <param name="PageCount">How many pages there are (1 = no rotation, no page dots).</param>
public sealed record CalendarAgenda(IReadOnlyList<CalendarAgendaDay> Days, int Page = 1, int PageCount = 1)
{
    public static CalendarAgenda Empty { get; } = new([]);
}

/// <summary>What <c>GET frame/calendar</c> returns: the pages to take turns through, and how long each stays up.</summary>
public sealed record CalendarPages(IReadOnlyList<CalendarAgenda> Pages, int Seconds);

/// <param name="Label">"Today", "Tomorrow", or e.g. "Thursday, October 16".</param>
public sealed record CalendarAgendaDay(string Label, IReadOnlyList<CalendarAgendaItem> Items);

/// <param name="Time">"3:00 PM", "3:00 – 4:00 PM" or "All day".</param>
/// <param name="Color">The calendar's colour as #rrggbb.</param>
public sealed record CalendarAgendaItem(string? Time, string Title, string? Location, string? Calendar, string? Color);

/// <summary>Per-photo details for the info overlay. Fields that are switched off (or unknown) are null.</summary>
/// <param name="TakenOn">Local calendar date the photo was taken.</param>
/// <param name="Location">e.g. "Asheville, North Carolina, United States of America".</param>
/// <param name="Description">The photo's description/caption in Immich.</param>
public sealed record AssetDetails(
    DateOnly? TakenOn,
    string? Location,
    string? Description)
{
    [JsonIgnore]
    public bool IsEmpty => TakenOn is null && Location is null && Description is null;
}

/// <summary>GET /assets/next on the Api: the photo to show next, its details, and the current display settings.</summary>
public sealed record NextAssetResponse(string Id, AssetDetails? Details, DisplaySettings Display);

/// <summary>
/// GET /setup/preview on the Api: a real photo for the setup page's preview, with <em>all</em> its details
/// (the page applies the unsaved toggles itself). 204 when there's no photo to use; the page then shows a sample.
/// </summary>
public sealed record DisplayPreviewResponse(string AssetId, AssetDetails Details);
