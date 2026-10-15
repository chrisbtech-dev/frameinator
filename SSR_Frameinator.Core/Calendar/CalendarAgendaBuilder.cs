using System.Globalization;
using SSR_Frameinator.Contracts.Frame;

namespace SSR_Frameinator.Core.Calendar;

/// <summary>
/// Lays occurrences out the way the frame shows them: Today / Tomorrow / weekday, all-day events first, already
/// finished events left out, at most <see cref="DisplaySettings.CalendarMaxEvents"/> in total. Used for the frame
/// (in the tablet's time zone and language) and for the setup page's preview, so they always agree.
/// </summary>
public static class CalendarAgendaBuilder
{
    public static CalendarAgenda Build(
        IEnumerable<CalendarOccurrence> occurrences,
        IReadOnlyDictionary<string, CalendarFeed> feeds,
        DisplaySettings settings,
        TimeZoneInfo timeZone,
        CultureInfo culture,
        DateTimeOffset now)
    {
        settings = settings.Normalized();
        var localNow = TimeZoneInfo.ConvertTime(now, timeZone);
        var today = DateOnly.FromDateTime(localNow.DateTime);

        // Each timed occurrence's local start/end, worked out once.
        var items = occurrences
            .Where(o => feeds.ContainsKey(o.FeedId))
            .Where(o => settings.CalendarShowAllDay || !o.AllDay)
            .Select(o => (Occurrence: o,
                LocalStart: TimeZoneInfo.ConvertTime(o.Start, timeZone),
                LocalEnd: TimeZoneInfo.ConvertTime(o.End, timeZone)))
            .ToList();

        var days = new List<CalendarAgendaDay>();
        var remaining = settings.CalendarMaxEvents;

        for (var offset = 0; offset < settings.CalendarDays && remaining > 0; offset++)
        {
            var date = today.AddDays(offset);
            var onDay = items
                .Where(i => i.Occurrence.AllDay
                    ? i.Occurrence.StartDate <= date && date < i.Occurrence.EndDate
                    : ShowsOn(i.LocalStart, i.LocalEnd, date, offset == 0, localNow))
                .OrderBy(i => i.Occurrence.AllDay ? 0 : 1)
                .ThenBy(i => i.Occurrence.Start)
                .ThenBy(i => i.Occurrence.Title, StringComparer.CurrentCultureIgnoreCase)
                .Take(remaining)
                .Select(i => Item(i.Occurrence, i.LocalStart, i.LocalEnd, date, feeds[i.Occurrence.FeedId], settings, culture))
                .ToList();

            if (onDay.Count == 0)
            {
                continue;
            }

            remaining -= onDay.Count;
            days.Add(new CalendarAgendaDay(DayLabel(offset, date, culture), onDay));
        }

        return new CalendarAgenda(days);
    }

    /// <summary>
    /// A timed event shows on the day it starts. Today also shows anything still going that started earlier
    /// (an overnight event), and leaves out what has already finished.
    /// </summary>
    private static bool ShowsOn(DateTimeOffset localStart, DateTimeOffset localEnd, DateOnly date, bool isToday, DateTimeOffset localNow)
    {
        var startDate = DateOnly.FromDateTime(localStart.DateTime);
        if (isToday)
        {
            return localEnd > localNow && startDate <= date;
        }

        return startDate == date;
    }

    private static CalendarAgendaItem Item(
        CalendarOccurrence occurrence,
        DateTimeOffset localStart,
        DateTimeOffset localEnd,
        DateOnly date,
        CalendarFeed feed,
        DisplaySettings settings,
        CultureInfo culture)
    {
        string? time = null;
        if (settings.CalendarShowTime)
        {
            if (occurrence.AllDay)
            {
                time = "All day";
            }
            else if (DateOnly.FromDateTime(localStart.DateTime) < date)
            {
                time = $"Until {localEnd.ToString("t", culture)}"; // started on an earlier day
            }
            else
            {
                time = settings.CalendarShowEndTime && localEnd > localStart
                    ? $"{localStart.ToString("t", culture)} – {localEnd.ToString("t", culture)}"
                    : localStart.ToString("t", culture);
            }
        }

        return new CalendarAgendaItem(
            time,
            occurrence.Title,
            settings.CalendarShowLocation ? occurrence.Location : null,
            settings.CalendarShowName ? feed.Name : null,
            settings.CalendarShowColor ? CalendarFeeds.NormalizeColor(feed.Color) : null);
    }

    private static string DayLabel(int offset, DateOnly date, CultureInfo culture) => offset switch
    {
        0 => "Today",
        1 => "Tomorrow",
        _ => $"{date.ToString("dddd", culture)}, {date.ToString(culture.DateTimeFormat.MonthDayPattern, culture)}",
    };
}
