using System.Globalization;
using System.Text.RegularExpressions;
using SSR_Frameinator.Contracts.Frame;

namespace SSR_Frameinator.Web.Frame;

/// <summary>
/// One photo as frame.js receives it from <c>frame/next</c> (the page embeds the first one the same way).
/// Everything is pre-formatted here so the ES5 script only has to drop strings into the page.
/// </summary>
/// <param name="Src">Relative image URL (proxied through this app).</param>
/// <param name="Info">Overlay lines, or null when there's nothing to show.</param>
/// <param name="V">Display settings version; the frame reloads itself when this changes.</param>
public sealed record FrameSlide(string Src, FrameInfo? Info, string V)
{
    public static FrameSlide From(NextAssetResponse next, CultureInfo culture) =>
        new(FrameEndpoints.ImagePath(next.Id), FrameInfo.From(next.Details, culture), next.Display.ToVersion());
}

/// <summary>Display-ready overlay lines. Null lines are hidden.</summary>
public sealed record FrameInfo(string? Date, string? Location, string? Description)
{
    public static FrameInfo? From(AssetDetails? details, CultureInfo culture)
    {
        if (details is null || details.IsEmpty)
        {
            return null;
        }

        return new FrameInfo(
            details.TakenOn?.ToString(DatePattern(culture), culture),
            details.Location,
            details.Description);
    }

    /// <summary>
    /// The culture's long date without the weekday: "July 14, 2025" (en-US), "14 July 2025" (en-GB),
    /// "14. Juli 2025" (de).
    /// </summary>
    private static string DatePattern(CultureInfo culture) =>
        Regex.Replace(culture.DateTimeFormat.LongDatePattern, @"dddd[,\s]*", "").Trim(' ', ',');
}

public static class FrameCulture
{
    /// <summary>The tablet's preferred language from Accept-Language, so dates read naturally on that device.</summary>
    public static CultureInfo FromRequest(HttpRequest request)
    {
        var languages = request.GetTypedHeaders().AcceptLanguage
            .OrderByDescending(language => language.Quality ?? 1);

        foreach (var language in languages)
        {
            try
            {
                return CultureInfo.GetCultureInfo(language.Value.ToString());
            }
            catch (CultureNotFoundException)
            {
                // Try the next one.
            }
        }

        try
        {
            return CultureInfo.GetCultureInfo("en-US");
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture; // globalization-invariant mode (e.g. some containers)
        }
    }
}
