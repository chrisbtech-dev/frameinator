using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using IcalCalendar = Ical.Net.Calendar;

namespace SSR_Frameinator.Core.Calendar;

/// <summary>
/// One event occurrence (a repeating event becomes one per repeat).
/// Timed events have exact <see cref="Start"/>/<see cref="End"/> instants. All-day events are dates, not instants
/// (a birthday is the 16th wherever the frame is), so they use <see cref="StartDate"/> and the exclusive
/// <see cref="EndDate"/> instead.
/// </summary>
public sealed record CalendarOccurrence(
    string FeedId,
    string Title,
    string? Location,
    bool AllDay,
    DateTimeOffset Start,
    DateTimeOffset End,
    DateOnly StartDate,
    DateOnly EndDate);

/// <summary>Turns an ICS file into the occurrences inside a time window, using Ical.Net for the hard parts.</summary>
public static class IcsParser
{
    /// <summary>Safety valve for absurd files (e.g. an every-minute rule): more than this is cut off.</summary>
    public const int MaxOccurrences = 2000;

    /// <exception cref="FormatException">The text isn't a calendar.</exception>
    public static List<CalendarOccurrence> Parse(string ics, string feedId, DateTimeOffset from, DateTimeOffset to)
    {
        IcalCalendar? calendar;
        try
        {
            calendar = IcalCalendar.Load(ics);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new FormatException("That isn't a calendar (iCal/ICS) file.", ex);
        }

        if (calendar is null)
        {
            throw new FormatException("That isn't a calendar (iCal/ICS) file.");
        }

        // Start well before the window so events that began earlier but are still going (a week-long trip)
        // are included; they're filtered by their end below. Occurrences come sorted by start.
        var searchFrom = new CalDateTime(from.UtcDateTime.AddDays(-DisplayLookBackDays)); // a UTC DateTime: compared as UTC
        var result = new List<CalendarOccurrence>();

        foreach (var occurrence in calendar.GetOccurrences<CalendarEvent>(searchFrom)
                     .TakeWhile(o => o.Period.StartTime.AsUtc < to.UtcDateTime))
        {
            if (occurrence.Source is not CalendarEvent evt
                || string.Equals(evt.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var period = occurrence.Period;
            var start = period.StartTime;
            var end = period.EffectiveEndTime ?? start;
            var allDay = !start.HasTime;

            var item = allDay
                ? AllDayOccurrence(feedId, evt, start, end)
                : new CalendarOccurrence(
                    feedId,
                    Title(evt),
                    Clean(evt.Location),
                    AllDay: false,
                    new DateTimeOffset(start.AsUtc, TimeSpan.Zero),
                    new DateTimeOffset(end.AsUtc, TimeSpan.Zero),
                    DateOnly.FromDateTime(start.Value),
                    DateOnly.FromDateTime(end.Value));

            // Already over before the window starts.
            if (item.AllDay ? item.EndDate.ToDateTime(TimeOnly.MinValue) <= from.UtcDateTime.Date.AddDays(-1) : item.End <= from)
            {
                continue;
            }

            result.Add(item);
            if (result.Count >= MaxOccurrences)
            {
                break;
            }
        }

        return result;
    }

    // Look back this far for events that started earlier but haven't ended yet.
    private const int DisplayLookBackDays = 14;

    private static CalendarOccurrence AllDayOccurrence(string feedId, CalendarEvent evt, CalDateTime start, CalDateTime end)
    {
        var startDate = DateOnly.FromDateTime(start.Value);
        var endDate = DateOnly.FromDateTime(end.Value);
        if (endDate <= startDate)
        {
            endDate = startDate.AddDays(1); // DTEND missing or equal to DTSTART: a one-day event
        }

        var startUtc = new DateTimeOffset(startDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var endUtc = new DateTimeOffset(endDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return new CalendarOccurrence(feedId, Title(evt), Clean(evt.Location), AllDay: true, startUtc, endUtc, startDate, endDate);
    }

    private static string Title(CalendarEvent evt) => Clean(evt.Summary) ?? "(No title)";

    /// <summary>Single line, trimmed, null when empty. Titles and locations are user text: never trusted as markup.</summary>
    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var line = string.Join(' ', value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return line.Length > 200 ? line[..200] + "…" : line;
    }
}
