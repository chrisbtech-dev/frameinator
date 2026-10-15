using System.Text.RegularExpressions;

namespace SSR_Frameinator.Core.Calendar;

/// <summary>
/// The "Calendar" section of settings.json: the calendars added on the setup page. Each link is stored encrypted
/// (<see cref="CalendarFeedOptions.UrlProtected"/>) and decrypted into <see cref="CalendarFeedOptions.Url"/> when
/// options are built; a feed whose link can't be decrypted (data/keys lost) is dropped.
/// </summary>
public sealed class CalendarOptions
{
    public List<CalendarFeedOptions> Feeds { get; set; } = [];
}

public sealed class CalendarFeedOptions
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "";
    public string UrlProtected { get; set; } = "";

    /// <summary>Decrypted link; never written to settings.json.</summary>
    public string Url { get; set; } = "";
}

/// <summary>A calendar link with its name and colour, as the rest of the app uses it.</summary>
public sealed record CalendarFeed(string Id, string Name, string Color, string Url);

/// <summary>Calendar colours offered on the setup page (Google Calendar-like), and link helpers.</summary>
public static partial class CalendarFeeds
{
    public const int MaxFeeds = 20;
    public const int MaxNameLength = 60;

    public static IReadOnlyList<string> Palette { get; } =
        ["#4285f4", "#34a853", "#fbbc04", "#ea4335", "#a142f4", "#24c1e0", "#f06292", "#ff8a00"];

    /// <summary>A colour as #rrggbb, or the palette's first colour (so nothing odd ever reaches the page's CSS).</summary>
    public static string NormalizeColor(string? color) =>
        color is not null && HexColor().IsMatch(color.Trim()) ? color.Trim().ToLowerInvariant() : Palette[0];

    /// <summary>
    /// Cleans up a pasted link: trims it and turns iCloud's <c>webcal://</c> into <c>https://</c>.
    /// Returns null when it isn't an http(s) link.
    /// </summary>
    public static string? NormalizeUrl(string? url)
    {
        var value = (url ?? "").Trim();
        if (value.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
        {
            value = "https://" + value["webcal://".Length..];
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
               && uri.Host.Length > 0
            ? uri.ToString()
            : null;
    }

    /// <summary>The link's host, shown on the setup page instead of the (secret) link itself.</summary>
    public static string Source(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : "";

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();
}
