using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Core.Assets;
using SSR_Frameinator.Core.Calendar;
using SSR_Frameinator.Core.Display;
using SSR_Frameinator.Core.Immich;
using SSR_Frameinator.Core.Services;
using SSR_Frameinator.Core.Settings;
using SSR_Frameinator.Contracts.Frame;
using SSR_Frameinator.Contracts.Setup;

namespace SSR_Frameinator.Core.Setup;

/// <summary>
/// Everything behind the setup page, called in-process by the page (there are no setup HTTP endpoints).
/// Once Frameinator is set up, anything that changes settings or reads Immich data needs the setup PIN:
/// each such method takes it and checks it with <see cref="SetupPinGuard"/> (same rules and lockout as before).
/// Only the status, the display settings and unlocking work without it.
/// </summary>
public sealed class SetupService(
    IOptionsMonitor<ImmichOptions> immichOptions,
    IOptionsMonitor<DisplayOptions> displayOptions,
    SetupPinGuard guard,
    SettingsStore store,
    ImmichProbe probe,
    PhotoFetchService photos,
    IPhotoPool pool,
    CalendarService calendars,
    IHttpContextAccessor httpContextAccessor,
    IConfiguration configuration)
{
    private const int MaxAlbums = 200;
    private const int PreviewAttempts = 5;
    private const string TooManyAttempts = "Too many wrong PINs from this device. Wait a while and try again.";

    // Which device is calling (its network address, as seen through a trusted reverse proxy), for the PIN guard's
    // per-device limit. This service is scoped to one setup page connection, so it's read once.
    private readonly string _client = httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private string Client => _client;

    // ---- Open (no PIN) ------------------------------------------------------------------------

    public SetupStatusResponse GetStatus()
    {
        var current = immichOptions.CurrentValue;
        return new SetupStatusResponse(
            current.IsConfigured,
            current.IsConfigured ? current.ServerUrl : null,
            SavedBySetup: current.ApiKeyProtected.Length > 0,
            current.AlbumIds,
            Locked: guard.IsLocked);
    }

    /// <summary>Display settings don't need Immich, so they're readable before (or without) a connection.</summary>
    public DisplaySettings GetDisplay() => displayOptions.CurrentValue.ToSettings();

    /// <summary>Checks a PIN without changing anything; the page then passes it to the other methods.</summary>
    public SetupUnlockResponse Unlock(string? pin)
    {
        if (!guard.IsLocked)
        {
            return new SetupUnlockResponse(true, "Setup isn't locked.");
        }

        return guard.Check(pin, Client) switch
        {
            PinCheck.Ok => new SetupUnlockResponse(true, "Unlocked."),
            PinCheck.TooManyAttempts => new SetupUnlockResponse(false, TooManyAttempts),
            _ => new SetupUnlockResponse(false, "That PIN isn't right."),
        };
    }

    // ---- Need the PIN once set up ---------------------------------------------------------------

    /// <summary>Tests a connection without saving anything.</summary>
    public async Task<SetupTestResponse> TestConnectionAsync(string? pin, SetupConnectionRequest request, CancellationToken ct = default)
    {
        if (Authorize(pin) is { } denied)
        {
            return SetupTestResponse.Failed(denied);
        }

        return TryNormalize(request, out var serverUrl, out var apiKey, out var invalid)
            ? await RunTestAsync(serverUrl, apiKey, ct)
            : invalid!;
    }

    /// <summary>Tests the connection again, then saves it if the test passes.</summary>
    public async Task<SetupTestResponse> SaveConnectionAsync(string? pin, SetupConnectionRequest request, CancellationToken ct = default)
    {
        if (Authorize(pin) is { } denied)
        {
            return SetupTestResponse.Failed(denied);
        }

        if (!TryNormalize(request, out var serverUrl, out var apiKey, out var invalid))
        {
            return invalid!;
        }

        var test = await RunTestAsync(serverUrl, apiKey, ct);
        if (!test.Ok)
        {
            return test;
        }

        var firstSetup = !guard.IsLocked;
        await store.SaveConnectionAsync(serverUrl, apiKey, ct);
        ReloadNow();

        // The very first save is when setup becomes locked: create the PIN and hand it to the person doing it,
        // once, so they can write it down. Only its hash is kept. (A PIN chosen via Setup__Pin locks from the start.)
        var newPin = firstSetup ? await guard.CreatePinAsync(ct) : null;

        return test with { Message = $"Saved. {test.Message}", SetupPin = newPin };
    }

    /// <summary>Albums visible to the saved connection, plus the current selection; or an error message.</summary>
    public async Task<(SetupAlbumsResponse? Albums, string? Error)> GetAlbumsAsync(string? pin, CancellationToken ct = default)
    {
        if (Authorize(pin) is { } denied)
        {
            return (null, denied);
        }

        if (!immichOptions.CurrentValue.IsConfigured)
        {
            return (null, "Connect to Immich first.");
        }

        var result = await photos.GetAlbumsAsync(ct);
        if (!result.Success || result.Data is null)
        {
            return (null, result.Message);
        }

        var albums = result.Data.Albums
            .Select(a => new AlbumSummary(a.Id, a.AlbumName, a.AssetCount, a.Shared))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return (new SetupAlbumsResponse(albums, immichOptions.CurrentValue.AlbumIds), null);
    }

    /// <summary>Saves the album selection (empty = the default pool). Returns null on success, otherwise an error.</summary>
    public async Task<string?> SaveAlbumsAsync(string? pin, IReadOnlyList<string>? albumIds, CancellationToken ct = default)
    {
        if (Authorize(pin) is { } denied)
        {
            return denied;
        }

        if (!immichOptions.CurrentValue.IsConfigured)
        {
            return "Connect to Immich first.";
        }

        var ids = (albumIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (ids.Count > MaxAlbums || ids.Any(id => !Guid.TryParse(id, out _)))
        {
            return "Album IDs must be Immich album UUIDs.";
        }

        await store.SaveAlbumsAsync(ids, ct);
        ReloadNow();
        return null;
    }

    /// <summary>How often the albums are checked for new photos, in minutes.</summary>
    public int GetPhotoRefreshMinutes() => ImmichOptions.ClampRefreshMinutes(immichOptions.CurrentValue.RefreshMinutes);

    /// <summary>The photo pool's size and when it was last checked, for step 2.</summary>
    public PhotoPoolStatus GetPhotoPoolStatus() => pool.GetStatus();

    /// <summary>Saves how often to check the albums (clamped to 15 min–24 h). Returns null on success, otherwise an error.</summary>
    public async Task<string?> SavePhotoRefreshAsync(string? pin, int minutes, CancellationToken ct = default)
    {
        if (Authorize(pin) is { } denied)
        {
            return denied;
        }

        await store.SavePhotoRefreshAsync(minutes, ct);
        ReloadNow();
        return null;
    }

    /// <summary>Checks the albums for new photos right away; the new ones are shown next.</summary>
    public async Task<PhotoPoolRefresh> RefreshPhotosAsync(string? pin, CancellationToken ct = default) =>
        Authorize(pin) is { } denied
            ? new PhotoPoolRefresh(false, denied)
            : await pool.RefreshNowAsync(ct);

    /// <summary>Saves display settings (interval and text sizes are clamped). Returns null on success, otherwise an error.</summary>
    public async Task<string?> SaveDisplayAsync(string? pin, DisplaySettings settings, CancellationToken ct = default)
    {
        if (Authorize(pin) is { } denied)
        {
            return denied;
        }

        await store.SaveDisplayAsync(settings, ct);
        ReloadNow();
        return null;
    }

    /// <summary>
    /// A real photo for the Display step's preview, with all its details (the page applies the unsaved toggles).
    /// Tries a few random photos and keeps the one with the most details (a date and a location show the overlay
    /// off best). Null = no photo (or no PIN); the page then shows its bundled sample.
    /// </summary>
    public async Task<DisplayPreviewResponse?> GetPreviewAsync(string? pin, CancellationToken ct = default)
    {
        if (Authorize(pin) is not null)
        {
            return null;
        }

        var everything = DisplaySettings.Default with { ShowDate = true, ShowLocation = true, ShowDescription = true };
        DisplayPreviewResponse? best = null;
        var bestScore = -1;

        for (var attempt = 0; attempt < PreviewAttempts; attempt++)
        {
            if (await pool.SampleAsync(ct) is not { } id)
            {
                break;
            }

            var asset = await photos.GetAssetAsync(id, ct);
            var details = asset is { Success: true, Data: not null }
                ? AssetDetailsMapper.Map(asset.Data, everything)
                : new AssetDetails(null, null, null);

            var score = (details.TakenOn is null ? 0 : 1)
                + (details.Location is null ? 0 : 2)
                + (details.Description is null ? 0 : 1);

            if (score > bestScore)
            {
                best = new DisplayPreviewResponse(id, details);
                bestScore = score;
            }

            if (score >= 3) // has a date and a location: good enough
            {
                break;
            }
        }

        return best;
    }

    // ---- Calendars ------------------------------------------------------------------------------

    /// <summary>The calendars added so far (names, colours, where they point; never the links), with their status.</summary>
    public (IReadOnlyList<CalendarFeedSummary>? Feeds, string? Error) GetCalendars(string? pin) =>
        Authorize(pin) is { } denied ? (null, denied) : (calendars.GetSummaries(), null);

    /// <summary>
    /// Upcoming events from every calendar, for the Display step's preview (the page lays them out with the
    /// unsaved settings). Empty without the PIN.
    /// </summary>
    public async Task<(IReadOnlyList<CalendarOccurrence> Occurrences, IReadOnlyDictionary<string, CalendarFeed> Feeds)>
        GetCalendarEventsAsync(string? pin, CancellationToken ct = default)
    {
        if (Authorize(pin) is not null)
        {
            return ([], new Dictionary<string, CalendarFeed>());
        }

        var occurrences = await calendars.GetOccurrencesAsync(ct);
        return (occurrences, calendars.Feeds.ToDictionary(f => f.Id));
    }

    /// <summary>Downloads and reads a calendar link without saving it.</summary>
    public async Task<CalendarTestResponse> TestCalendarAsync(string? pin, string? url, CancellationToken ct = default)
    {
        if (Authorize(pin) is { } denied)
        {
            return new CalendarTestResponse(false, denied);
        }

        return CalendarFeeds.NormalizeUrl(url) is { } normalized
            ? await calendars.TestAsync(normalized, ct)
            : new CalendarTestResponse(false, InvalidCalendarUrl);
    }

    /// <summary>Tests a calendar link again and adds it if it works.</summary>
    public async Task<CalendarTestResponse> AddCalendarAsync(string? pin, string? name, string? url, string? color, CancellationToken ct = default)
    {
        if (Authorize(pin) is { } denied)
        {
            return new CalendarTestResponse(false, denied);
        }

        if (CalendarFeeds.NormalizeUrl(url) is not { } normalized)
        {
            return new CalendarTestResponse(false, InvalidCalendarUrl);
        }

        var feeds = calendars.Feeds.ToList();
        if (feeds.Count >= CalendarFeeds.MaxFeeds)
        {
            return new CalendarTestResponse(false, $"That's the most calendars Frameinator takes ({CalendarFeeds.MaxFeeds}).");
        }

        if (feeds.Any(f => string.Equals(f.Url, normalized, StringComparison.Ordinal)))
        {
            return new CalendarTestResponse(false, "That calendar has already been added.");
        }

        var test = await calendars.TestAsync(normalized, ct);
        if (!test.Ok)
        {
            return test;
        }

        var feedName = CleanCalendarName(name) ?? $"Calendar {feeds.Count + 1}";
        feeds.Add(new CalendarFeed(Guid.NewGuid().ToString("N"), feedName, CalendarFeeds.NormalizeColor(color), normalized));
        await store.SaveCalendarFeedsAsync(feeds, ct);
        ReloadNow();

        return test with { Message = $"Added \"{feedName}\". {test.Message}" };
    }

    /// <summary>Renames or recolours a calendar. Returns null on success, otherwise an error.</summary>
    public async Task<string?> UpdateCalendarAsync(string? pin, string id, string? name, string? color, CancellationToken ct = default)
    {
        if (Authorize(pin) is { } denied)
        {
            return denied;
        }

        var feeds = calendars.Feeds.ToList();
        var index = feeds.FindIndex(f => f.Id == id);
        if (index < 0)
        {
            return "That calendar no longer exists.";
        }

        feeds[index] = feeds[index] with
        {
            Name = CleanCalendarName(name) ?? feeds[index].Name,
            Color = CalendarFeeds.NormalizeColor(color),
        };
        await store.SaveCalendarFeedsAsync(feeds, ct);
        ReloadNow();
        return null;
    }

    /// <summary>Removes a calendar. Returns null on success, otherwise an error.</summary>
    public async Task<string?> RemoveCalendarAsync(string? pin, string id, CancellationToken ct = default)
    {
        if (Authorize(pin) is { } denied)
        {
            return denied;
        }

        var feeds = calendars.Feeds.Where(f => f.Id != id).ToList();
        await store.SaveCalendarFeedsAsync(feeds, ct);
        calendars.Forget(id);
        ReloadNow();
        return null;
    }

    private const string InvalidCalendarUrl =
        "Paste the calendar's full iCal link, starting with https:// (or webcal:// from iCloud).";

    private static string? CleanCalendarName(string? name)
    {
        var value = (name ?? "").Trim();
        return value.Length == 0 ? null : value.Length > CalendarFeeds.MaxNameLength ? value[..CalendarFeeds.MaxNameLength] : value;
    }

    // ---- Helpers --------------------------------------------------------------------------------

    /// <summary>Null when the call may go ahead; otherwise the message to show.</summary>
    private string? Authorize(string? pin)
    {
        if (!guard.IsLocked)
        {
            return null; // first-time setup: nothing to protect yet
        }

        return guard.Check(pin, Client) switch
        {
            PinCheck.Ok => null,
            PinCheck.TooManyAttempts => TooManyAttempts,
            _ => "Setup is locked. Enter the setup PIN.",
        };
    }

    /// <summary>Ping -> version -> key check, stopping at the first failure with a message a person can act on.</summary>
    private async Task<SetupTestResponse> RunTestAsync(string serverUrl, string apiKey, CancellationToken ct)
    {
        // 1. Is it reachable, and is it Immich?
        var ping = await TryAsync(() => probe.PingAsync(serverUrl, ct), ct);
        if (ping.Error is not null)
        {
            return SetupTestResponse.Failed(ping.Error.StatusCode is null
                ? $"Couldn't reach {serverUrl}. Check the address and that Immich is running.{LoopbackHint(serverUrl)}"
                : $"{serverUrl} answered with HTTP {ping.Error.StatusCode}. Is this your Immich server's address (usually port 2283)?");
        }

        if (ping.Value?.Res != "pong")
        {
            return SetupTestResponse.Failed($"{serverUrl} answered, but not like an Immich server.");
        }

        // 2. Which version? (Doesn't need the key.)
        var version = await TryAsync(() => probe.GetVersionAsync(serverUrl, ct), ct);
        var versionText = version.Value?.ToString();

        // 3. Is the key valid, and does it have what the frame needs?
        var key = await TryAsync(() => probe.GetKeyInfoAsync(serverUrl, apiKey, ct), ct);
        if (key.Error is not null)
        {
            return SetupTestResponse.Failed(key.Error.StatusCode == (int)HttpStatusCode.Unauthorized
                ? "Immich rejected the API key. Check it was copied completely and hasn't been deleted."
                : $"Couldn't check the API key ({key.Error.Message}).") with { Version = versionText };
        }

        List<string> granted = key.Value?.Permissions ?? [];
        List<string> missing = granted.Contains("all")
            ? []
            : ImmichProbe.RequiredPermissions.Except(granted).ToList();

        var connectedTo = versionText is null ? "Immich" : $"Immich v{versionText}";
        if (missing.Count > 0)
        {
            return new SetupTestResponse(
                false,
                $"Connected to {connectedTo}, but the API key is missing: {string.Join(", ", missing)}. "
                + "Edit the key's permissions in Immich (Account Settings → API Keys) and test again.",
                versionText,
                key.Value?.Name,
                missing);
        }

        return new SetupTestResponse(
            true,
            $"Connected to {connectedTo} using the key \"{key.Value?.Name}\".",
            versionText,
            key.Value?.Name,
            []);
    }

    private sealed record StepError(int? StatusCode, string Message);

    private readonly record struct StepResult<T>(T? Value, StepError? Error);

    /// <summary>Runs one probe call, turning network/HTTP/JSON failures into a <see cref="StepError"/>.</summary>
    private static async Task<StepResult<T>> TryAsync<T>(Func<Task<T?>> call, CancellationToken ct)
    {
        try
        {
            return new StepResult<T>(await call(), null);
        }
        catch (HttpRequestException ex)
        {
            return new StepResult<T>(default, new StepError((int?)ex.StatusCode, ex.Message));
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new StepResult<T>(default, new StepError(null, "timed out"));
        }
        catch (JsonException ex)
        {
            // Something answered with a non-JSON page (another web app on that port, a login portal...).
            return new StepResult<T>(default, new StepError(200, ex.Message));
        }
    }

    private static bool TryNormalize(
        SetupConnectionRequest request,
        out string serverUrl,
        out string apiKey,
        out SetupTestResponse? invalid)
    {
        serverUrl = ImmichOptions.NormalizeServerUrl(request.ServerUrl);
        apiKey = (request.ApiKey ?? "").Trim();
        invalid = null;

        if (!ImmichOptions.IsValidServerUrl(serverUrl))
        {
            invalid = SetupTestResponse.Failed("Enter a full address starting with http:// or https://, e.g. http://192.168.1.50:2283");
        }
        else if (apiKey.Length == 0)
        {
            invalid = SetupTestResponse.Failed("Enter an API key.");
        }

        return invalid is null;
    }

    /// <summary>
    /// The most common Docker mistake: "localhost" inside a container is the container itself, not the server.
    /// </summary>
    private static string LoopbackHint(string serverUrl) =>
        Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri) && uri.IsLoopback
            ? " If Frameinator runs in Docker, \"localhost\" means the Frameinator container itself: use your Immich server's network address instead (e.g. http://192.168.1.50:2283)."
            : "";

    /// <summary>
    /// Re-reads configuration immediately so the very next call (e.g. loading albums right after saving the
    /// connection) sees the new values, instead of waiting for the file watcher.
    /// </summary>
    private void ReloadNow() => (configuration as IConfigurationRoot)?.Reload();
}
