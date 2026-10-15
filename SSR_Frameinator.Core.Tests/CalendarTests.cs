using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using SSR_Frameinator.Contracts.Frame;
using SSR_Frameinator.Core.Calendar;
using SSR_Frameinator.Core.Settings;
using SSR_Frameinator.Core.Tests.Fakes;

namespace SSR_Frameinator.Core.Tests;

public sealed class IcsParserTests
{
    // Thursday 15 October 2026, 12:00 UTC.
    private static readonly DateTimeOffset Now = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Repeats_skip_excluded_dates_and_use_moved_occurrences()
    {
        var occurrences = Parse(Ics(
            """
            BEGIN:VEVENT
            UID:weekly
            SUMMARY:Standup
            DTSTART;TZID=America/Chicago:20261001T090000
            DTEND;TZID=America/Chicago:20261001T093000
            RRULE:FREQ=WEEKLY
            EXDATE;TZID=America/Chicago:20261022T090000
            END:VEVENT
            BEGIN:VEVENT
            UID:weekly
            RECURRENCE-ID;TZID=America/Chicago:20261029T090000
            SUMMARY:Standup (moved)
            DTSTART;TZID=America/Chicago:20261029T130000
            DTEND;TZID=America/Chicago:20261029T133000
            END:VEVENT
            """));

        var standups = occurrences.Where(o => o.Start >= Now).OrderBy(o => o.Start).ToList();

        // 09:00 CDT is 14:00 UTC (after Now); 22 Oct is excluded; 29 Oct was moved to the afternoon.
        Assert.Equal(new DateTimeOffset(2026, 10, 15, 14, 0, 0, TimeSpan.Zero), standups[0].Start);
        Assert.DoesNotContain(standups, o => o.Start.Date == new DateTime(2026, 10, 22));
        Assert.Contains(standups, o => o.Title == "Standup (moved)" && o.Start == new DateTimeOffset(2026, 10, 29, 18, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Windows_time_zone_names_from_Outlook_are_understood()
    {
        var occurrences = Parse(Ics(
            """
            BEGIN:VEVENT
            UID:outlook
            SUMMARY:Review
            DTSTART;TZID=Eastern Standard Time:20261016T100000
            DTEND;TZID=Eastern Standard Time:20261016T110000
            END:VEVENT
            """));

        Assert.Equal(new DateTimeOffset(2026, 10, 16, 14, 0, 0, TimeSpan.Zero), Assert.Single(occurrences).Start);
    }

    [Fact]
    public void All_day_events_are_dates_and_cancelled_events_are_left_out()
    {
        var occurrences = Parse(Ics(
            """
            BEGIN:VEVENT
            UID:trip
            SUMMARY:Trip
            DTSTART;VALUE=DATE:20261016
            DTEND;VALUE=DATE:20261019
            END:VEVENT
            BEGIN:VEVENT
            UID:gone
            SUMMARY:Cancelled thing
            STATUS:CANCELLED
            DTSTART:20261016T150000Z
            DTEND:20261016T160000Z
            END:VEVENT
            """));

        var trip = Assert.Single(occurrences);
        Assert.True(trip.AllDay);
        Assert.Equal(new DateOnly(2026, 10, 16), trip.StartDate);
        Assert.Equal(new DateOnly(2026, 10, 19), trip.EndDate);
    }

    [Fact]
    public void A_web_page_is_not_a_calendar()
    {
        Assert.Throws<FormatException>(() => IcsParser.Parse("<html><body>Sign in</body></html>", "f", Now, Now.AddDays(7)));
    }

    private static List<CalendarOccurrence> Parse(string ics) => IcsParser.Parse(ics, "f", Now, Now.AddDays(16));

    internal static string Ics(string events) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//test//EN\r\n"
        + events.Replace("\r\n", "\n").Replace("\n", "\r\n").Trim()
        + "\r\nEND:VCALENDAR\r\n";
}

public sealed class CalendarAgendaBuilderTests
{
    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");

    // Thursday 15 October 2026, 10:00 in Chicago (15:00 UTC).
    private static readonly DateTimeOffset Now = new(2026, 10, 15, 15, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    private static readonly Dictionary<string, CalendarFeed> Feeds = new()
    {
        ["home"] = new("home", "Family", "#4285f4", "https://example/home.ics"),
        ["work"] = new("work", "Work", "#34a853", "https://example/work.ics"),
    };

    private static readonly DisplaySettings On = DisplaySettings.Default with { ShowCalendar = true, CalendarDays = 7 };

    [Fact]
    public void Groups_by_day_in_the_frames_time_zone_and_drops_finished_events()
    {
        var agenda = Build(
        [
            Timed("home", "Breakfast", 2026, 10, 15, 13, 0, 30),   // 8:00 Chicago: over
            Timed("home", "Lunch", 2026, 10, 15, 17, 0, 60),       // 12:00 Chicago
            Timed("work", "Late call", 2026, 10, 16, 3, 0, 30),    // 22:00 Thursday in Chicago, Friday in UTC
            Timed("home", "Dinner", 2026, 10, 16, 23, 0, 60),      // 18:00 Friday
        ], On);

        Assert.Equal(["Today", "Tomorrow"], agenda.Days.Select(d => d.Label));
        Assert.Equal(["Lunch", "Late call"], agenda.Days[0].Items.Select(i => i.Title));
        Assert.Equal("12:00 PM", agenda.Days[0].Items[0].Time);
        Assert.Equal("10:00 PM", agenda.Days[0].Items[1].Time);
        Assert.Equal(["Dinner"], agenda.Days[1].Items.Select(i => i.Title));
    }

    [Fact]
    public void All_day_events_come_first_on_every_day_they_cover()
    {
        var agenda = Build(
        [
            Timed("home", "Lunch", 2026, 10, 15, 17, 0, 60),
            AllDay("home", "Trip", new DateOnly(2026, 10, 15), new DateOnly(2026, 10, 17)),
        ], On);

        Assert.Equal(["Trip", "Lunch"], agenda.Days[0].Items.Select(i => i.Title));
        Assert.Equal("All day", agenda.Days[0].Items[0].Time);
        Assert.Equal(["Trip"], agenda.Days[1].Items.Select(i => i.Title));
    }

    [Fact]
    public void Ongoing_events_from_an_earlier_day_show_until_when()
    {
        var agenda = Build([Timed("home", "Night shift", 2026, 10, 15, 3, 0, 14 * 60)], On); // 22:00 Wed - 12:00 Thu

        var item = Assert.Single(Assert.Single(agenda.Days).Items);
        Assert.Equal("Until 12:00 PM", item.Time);
    }

    [Fact]
    public void Respects_days_ahead_and_the_event_limit()
    {
        var occurrences = Enumerable.Range(0, 10)
            .Select(day => Timed("home", $"Event {day}", 2026, 10, 15 + day, 20, 0, 30))
            .ToList();

        var twoDays = Build(occurrences, On with { CalendarDays = 2 });
        Assert.Equal(2, twoDays.Days.Count);

        var limited = Build(occurrences, On with { CalendarMaxEvents = 3 });
        Assert.Equal(3, limited.Days.Sum(d => d.Items.Count));
    }

    [Fact]
    public void More_events_than_fit_are_split_into_pages_with_day_labels_repeated()
    {
        // Seven events on Friday (15:00 Chicago onward) and one on Saturday; three per page.
        var occurrences = Enumerable.Range(0, 7)
            .Select(i => Timed("home", $"Fri {i}", 2026, 10, 16, 20 + i / 2, (i % 2) * 30, 15))
            .Append(Timed("home", "Sat", 2026, 10, 17, 20, 0, 30))
            .ToList();

        var pages = CalendarAgendaBuilder.BuildPages(occurrences, Feeds, On with { CalendarMaxEvents = 3 }, Chicago, EnUs, Now);

        Assert.Equal(3, pages.Count);
        Assert.All(pages, p => Assert.Equal(3, p.PageCount));
        Assert.Equal([1, 2, 3], pages.Select(p => p.Page));
        Assert.Equal(["Fri 0", "Fri 1", "Fri 2"], pages[0].Days.SelectMany(d => d.Items).Select(i => i.Title));
        Assert.Equal(["Fri 6"], pages[2].Days[0].Items.Select(i => i.Title));
        Assert.Equal(["Tomorrow", "Saturday, October 17"], pages[2].Days.Select(d => d.Label));
        Assert.Equal("Tomorrow", pages[1].Days[0].Label); // Friday continues on page 2 under its own label
    }

    [Fact]
    public void Without_rotation_only_the_first_page_exists()
    {
        var occurrences = Enumerable.Range(0, 5)
            .Select(i => Timed("home", $"Event {i}", 2026, 10, 16, 20, i * 5, 5))
            .ToList();

        var pages = CalendarAgendaBuilder.BuildPages(occurrences, Feeds,
            On with { CalendarMaxEvents = 2, CalendarRotate = false }, Chicago, EnUs, Now);

        var page = Assert.Single(pages);
        Assert.Equal(1, page.PageCount);
        Assert.Equal(2, page.Days.Sum(d => d.Items.Count));
    }

    [Fact]
    public void No_events_is_one_empty_page()
    {
        var page = Assert.Single(CalendarAgendaBuilder.BuildPages([], Feeds, On, Chicago, EnUs, Now));
        Assert.Empty(page.Days);
    }

    [Fact]
    public void Fields_that_are_switched_off_are_left_out()
    {
        var occurrence = Timed("work", "Review", 2026, 10, 15, 18, 0, 60) with { Location = "Room 4" };

        var everything = Assert.Single(Build([occurrence], On with
        {
            CalendarShowEndTime = true, CalendarShowLocation = true, CalendarShowName = true, CalendarShowColor = true,
        }).Days[0].Items);
        Assert.Equal("1:00 PM – 2:00 PM", everything.Time);
        Assert.Equal("Room 4", everything.Location);
        Assert.Equal("Work", everything.Calendar);
        Assert.Equal("#34a853", everything.Color);

        var bare = Assert.Single(Build([occurrence], On with
        {
            CalendarShowTime = false, CalendarShowLocation = false, CalendarShowName = false, CalendarShowColor = false,
        }).Days[0].Items);
        Assert.Null(bare.Time);
        Assert.Null(bare.Location);
        Assert.Null(bare.Calendar);
        Assert.Null(bare.Color);
    }

    [Fact]
    public void All_day_events_can_be_hidden()
    {
        var agenda = Build([AllDay("home", "Holiday", new DateOnly(2026, 10, 15), new DateOnly(2026, 10, 16))],
            On with { CalendarShowAllDay = false });

        Assert.Empty(agenda.Days);
    }

    [Fact]
    public void Events_from_removed_calendars_are_ignored()
    {
        Assert.Empty(Build([Timed("gone", "Old", 2026, 10, 15, 18, 0, 60)], On).Days);
    }

    // Newer ICU versions put a narrow no-break space before AM/PM; compare with plain spaces.
    private static CalendarAgenda Build(IEnumerable<CalendarOccurrence> occurrences, DisplaySettings settings)
    {
        var agenda = CalendarAgendaBuilder.Build(occurrences, Feeds, settings, Chicago, EnUs, Now);
        return new CalendarAgenda(agenda.Days
            .Select(d => d with { Items = d.Items.Select(i => i with { Time = i.Time?.Replace('\u202F', ' ').Replace('\u00A0', ' ') }).ToList() })
            .ToList());
    }

    private static CalendarOccurrence Timed(string feed, string title, int y, int m, int d, int hourUtc, int minute, int minutes)
    {
        var start = new DateTimeOffset(y, m, d, hourUtc, minute, 0, TimeSpan.Zero);
        return new CalendarOccurrence(feed, title, null, false, start, start.AddMinutes(minutes),
            DateOnly.FromDateTime(start.UtcDateTime), DateOnly.FromDateTime(start.UtcDateTime));
    }

    private static CalendarOccurrence AllDay(string feed, string title, DateOnly start, DateOnly end) =>
        new(feed, title, null, true,
            new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            new DateTimeOffset(end.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            start, end);
}

public sealed class CalendarServiceTests
{
    private const string Url = "https://calendar.example/family.ics";
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));

    private static readonly string Ics = IcsParserTests.Ics(
        """
        BEGIN:VEVENT
        UID:1
        SUMMARY:Dentist
        DTSTART:20261016T150000Z
        DTEND:20261016T160000Z
        END:VEVENT
        """);

    [Fact]
    public async Task Downloads_once_then_serves_from_memory_until_the_refresh_is_due()
    {
        var handler = new StubHandler(_ => Calendar(Ics, etag: "\"v1\""));
        var service = Create(handler);

        Assert.Single(await service.GetOccurrencesAsync());
        Assert.Single(await service.GetOccurrencesAsync());
        Assert.Equal(1, handler.Calls);

        _time.Advance(CalendarService.RefreshEvery);
        await service.GetOccurrencesAsync();
        Assert.Equal(2, handler.Calls);
        Assert.Contains("\"v1\"", handler.Requests[1].Headers.IfNoneMatch.ToString()); // asks "has it changed?"
    }

    [Fact]
    public async Task Unchanged_and_failing_calendars_keep_their_events()
    {
        var responses = new Queue<HttpResponseMessage>(
        [
            Calendar(Ics, etag: "\"v1\""),
            new HttpResponseMessage(HttpStatusCode.NotModified),
            new HttpResponseMessage(HttpStatusCode.InternalServerError),
        ]);
        var service = Create(new StubHandler(_ => responses.Dequeue()));

        Assert.Single(await service.GetOccurrencesAsync());

        _time.Advance(CalendarService.RefreshEvery);
        Assert.Single(await service.GetOccurrencesAsync());          // 304: same events

        _time.Advance(CalendarService.RefreshEvery);
        Assert.Single(await service.GetOccurrencesAsync());          // 500: still the last good events
        Assert.False(Assert.Single(service.GetSummaries()).Ok);      // but the setup page shows the problem
    }

    [Fact]
    public async Task Test_explains_a_link_to_a_web_page()
    {
        var service = Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>Google Calendar</html>", Encoding.UTF8, "text/html"),
        }));

        var result = await service.TestAsync(Url);

        Assert.False(result.Ok);
        Assert.Contains("Secret address in iCal format", result.Message);
    }

    [Fact]
    public async Task Test_counts_upcoming_events()
    {
        var result = await Create(new StubHandler(_ => Calendar(Ics))).TestAsync(Url);

        Assert.True(result.Ok);
        Assert.Equal(1, result.EventCount);
    }

    [Theory]
    [InlineData("webcal://p01-caldav.icloud.com/published/2/abc", "https://p01-caldav.icloud.com/published/2/abc")]
    [InlineData("  https://calendar.google.com/calendar/ical/x/private-y/basic.ics ", "https://calendar.google.com/calendar/ical/x/private-y/basic.ics")]
    [InlineData("calendar.google.com/basic.ics", null)]
    [InlineData("ftp://example.com/a.ics", null)]
    public void Links_are_cleaned_up(string input, string? expected)
    {
        Assert.Equal(expected, CalendarFeeds.NormalizeUrl(input));
    }

    [Fact]
    public async Task Links_are_stored_encrypted()
    {
        var dir = Path.Combine(Path.GetTempPath(), "frameinator-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            var store = new SettingsStore(path, new EphemeralDataProtectionProvider());

            await store.SaveCalendarFeedsAsync([new CalendarFeed("1", "Family", "#4285f4", Url)]);

            var json = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("calendar.example", json);
            var saved = System.Text.Json.Nodes.JsonNode.Parse(json)!["Calendar"]!["Feeds"]![0]!["UrlProtected"]!.GetValue<string>();
            Assert.Equal(Url, store.UnprotectCalendarUrl(saved));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private CalendarService Create(StubHandler handler) => new(
        new StubHttpClientFactory(handler),
        new TestOptionsMonitor<CalendarOptions>(new CalendarOptions
        {
            Feeds = [new CalendarFeedOptions { Id = "home", Name = "Family", Color = "#4285f4", Url = Url }],
        }),
        _time,
        NullLogger<CalendarService>.Instance);

    private static HttpResponseMessage Calendar(string ics, string? etag = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ics, Encoding.UTF8, "text/calendar") };
        if (etag is not null)
        {
            response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(etag);
        }

        return response;
    }
}
