using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using SSR_Frameinator.Contracts.Frame;
using SSR_Frameinator.Core.Calendar;

namespace SSR_Frameinator.Core.Settings;

/// <summary>
/// Reads and writes data/settings.json, the file the setup page saves to. It's loaded as a configuration
/// source (see Program.cs), so after a save the normal IOptions machinery picks the values up.
/// The API key and calendar links are encrypted with Data Protection, whose keys live next to this file in data/keys:
/// that keeps them unreadable in a copy of settings.json alone, not from someone with the whole data folder.
/// The setup PIN is stored as a one-way hash.
/// </summary>
public sealed class SettingsStore(string path, IDataProtectionProvider dataProtection)
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly IDataProtector _protector = dataProtection.CreateProtector("SSR_Frameinator.Immich.ApiKey.v1");
    private readonly IDataProtector _pinProtector = dataProtection.CreateProtector("SSR_Frameinator.Setup.Pin.v1");
    private readonly IDataProtector _calendarProtector = dataProtection.CreateProtector("SSR_Frameinator.Calendar.Url.v1");
    private readonly SemaphoreSlim _lock = new(1, 1);

    public string Path => path;

    /// <summary>Saves the connection. Changing the server clears the album selection (those IDs belong to the old server).</summary>
    public Task SaveConnectionAsync(string serverUrl, string apiKey, CancellationToken cancellationToken = default) =>
        UpdateImmichSectionAsync(immich =>
        {
            var previousUrl = immich["ServerUrl"]?.GetValue<string>();
            if (!string.Equals(previousUrl, serverUrl, StringComparison.OrdinalIgnoreCase))
            {
                immich.Remove("AlbumIds");
            }

            immich["ServerUrl"] = serverUrl;
            immich["ApiKeyProtected"] = _protector.Protect(apiKey);
        }, cancellationToken);

    public Task SaveAlbumsAsync(IReadOnlyList<string> albumIds, CancellationToken cancellationToken = default) =>
        UpdateImmichSectionAsync(immich =>
        {
            immich["AlbumIds"] = new JsonArray(albumIds.Select(id => (JsonNode)JsonValue.Create(id)!).ToArray());
        }, cancellationToken);

    /// <summary>Saves how often the albums are checked for new photos (minutes, clamped to 15 min–24 h).</summary>
    public Task SavePhotoRefreshAsync(int minutes, CancellationToken cancellationToken = default) =>
        UpdateImmichSectionAsync(immich =>
        {
            immich["RefreshMinutes"] = Immich.ImmichOptions.ClampRefreshMinutes(minutes);
        }, cancellationToken);

    public Task SaveDisplayAsync(DisplaySettings display, CancellationToken cancellationToken = default)
    {
        var settings = display.Normalized(); // interval and text sizes clamped on save

        return UpdateSectionAsync("Display", section =>
        {
            section.Remove("ShowPeople"); // option removed; don't leave a stale key behind
            section["ShowDate"] = settings.ShowDate;
            section["ShowLocation"] = settings.ShowLocation;
            section["ShowDescription"] = settings.ShowDescription;
            section["MotionEffect"] = settings.MotionEffect;
            section["IntervalSeconds"] = settings.IntervalSeconds;
            section["ShowClock"] = settings.ShowClock;
            section["BlurBackground"] = settings.BlurBackground;
            section["InfoCorner"] = settings.InfoCorner.ToString();
            section["ClockCorner"] = settings.ClockCorner.ToString();
            section["InfoTextSize"] = settings.InfoTextSize;
            section["ClockTimeSize"] = settings.ClockTimeSize;
            section["ClockDateSize"] = settings.ClockDateSize;
            section["ShowCalendar"] = settings.ShowCalendar;
            section["CalendarCorner"] = settings.CalendarCorner.ToString();
            section["CalendarDays"] = settings.CalendarDays;
            section["CalendarMaxEvents"] = settings.CalendarMaxEvents;
            section["CalendarTextSize"] = settings.CalendarTextSize;
            section["CalendarShowTime"] = settings.CalendarShowTime;
            section["CalendarShowEndTime"] = settings.CalendarShowEndTime;
            section["CalendarShowLocation"] = settings.CalendarShowLocation;
            section["CalendarShowName"] = settings.CalendarShowName;
            section["CalendarShowColor"] = settings.CalendarShowColor;
            section["CalendarShowAllDay"] = settings.CalendarShowAllDay;
            section["CalendarRotate"] = settings.CalendarRotate;
            section["CalendarRotateSeconds"] = settings.CalendarRotateSeconds;
        }, cancellationToken);
    }

    /// <summary>Replaces the list of calendars. Each link is a secret (it gives read access), so it's stored encrypted.</summary>
    public Task SaveCalendarFeedsAsync(IReadOnlyList<CalendarFeed> feeds, CancellationToken cancellationToken = default) =>
        UpdateSectionAsync("Calendar", section =>
        {
            section["Feeds"] = new JsonArray(feeds.Select(feed => (JsonNode)new JsonObject
            {
                ["Id"] = feed.Id,
                ["Name"] = feed.Name,
                ["Color"] = feed.Color,
                ["UrlProtected"] = _calendarProtector.Protect(feed.Url),
            }).ToArray());
        }, cancellationToken);

    /// <summary>Decrypts a saved calendar link; null if it can't be decrypted.</summary>
    public string? UnprotectCalendarUrl(string? protectedValue) => TryUnprotect(_calendarProtector, protectedValue);

    /// <summary>
    /// Saves the generated setup PIN's one-way hash (and drops the encrypted form older versions saved).
    /// A PIN set via configuration is never written here.
    /// </summary>
    public Task SavePinHashAsync(string hash, CancellationToken cancellationToken = default) =>
        UpdateSectionAsync("Setup", section =>
        {
            section.Remove("PinProtected");
            section["PinHash"] = hash;
        }, cancellationToken);

    /// <summary>Decrypts a saved key. Returns null instead of throwing if it can't (e.g. data/keys was lost).</summary>
    public string? Unprotect(string? protectedValue) => TryUnprotect(_protector, protectedValue);

    /// <summary>Decrypts a setup PIN saved by v0.3 or earlier (to convert it to a hash); null if there isn't one or it can't be decrypted.</summary>
    public string? UnprotectPin(string? protectedValue) => TryUnprotect(_pinProtector, protectedValue);

    private static string? TryUnprotect(IDataProtector protector, string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        try
        {
            return protector.Unprotect(protectedValue);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private Task UpdateImmichSectionAsync(Action<JsonObject> update, CancellationToken cancellationToken) =>
        UpdateSectionAsync("Immich", update, cancellationToken);

    private async Task UpdateSectionAsync(string sectionName, Action<JsonObject> update, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            // Read-modify-write so sections this call doesn't touch are kept.
            var root = await ReadRootAsync(cancellationToken);
            if (root[sectionName] is not JsonObject section)
            {
                section = new JsonObject();
                root[sectionName] = section;
            }

            update(section);

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, root.ToJsonString(WriteOptions), cancellationToken);
            File.Move(temp, path, overwrite: true); // a crash mid-write never leaves half a file
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<JsonObject> ReadRootAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return new JsonObject();
        }

        try
        {
            var text = await File.ReadAllTextAsync(path, cancellationToken);
            return JsonNode.Parse(text) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            // A hand-edited, broken file shouldn't block saving; it gets replaced.
            return new JsonObject();
        }
    }
}
