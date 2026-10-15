namespace SSR_Frameinator.Contracts.Setup;

// Request/response types shared by Web (setup page) and Api (/setup endpoints).
// These never carry the API key back to the browser: it only travels Web -> Api on test/save.

/// <summary>GET /setup/status</summary>
/// <param name="Configured">A server URL and a usable API key are available.</param>
/// <param name="ServerUrl">The Immich URL in use, or null when not configured.</param>
/// <param name="SavedBySetup">True when the connection came from the setup page; false when it came from
/// environment/appsettings (e.g. Aspire parameters).</param>
/// <param name="AlbumIds">Albums currently selected for the frame. Empty means the default pool.</param>
/// <param name="Locked">Setup has been done, so changing anything needs the setup PIN.</param>
public sealed record SetupStatusResponse(
    bool Configured,
    string? ServerUrl,
    bool SavedBySetup,
    IReadOnlyList<string> AlbumIds,
    bool Locked = false);

/// <summary>Body for POST /setup/test and POST /setup/connection.</summary>
public sealed record SetupConnectionRequest(string ServerUrl, string ApiKey);

/// <summary>Result of testing (and optionally saving) a connection.</summary>
/// <param name="SetupPin">
/// Only on the very first successful save: the generated setup PIN, shown once so the person who set the frame
/// up can write it down. (It's also printed in the API's logs at every start.)
/// </param>
public sealed record SetupTestResponse(
    bool Ok,
    string Message,
    string? Version = null,
    string? KeyName = null,
    IReadOnlyList<string>? MissingPermissions = null,
    string? SetupPin = null)
{
    public static SetupTestResponse Failed(string message) => new(false, message);
}

/// <summary>Body for POST /setup/unlock.</summary>
public sealed record SetupUnlockRequest(string Pin);

/// <summary>Result of POST /setup/unlock. Always 200; <see cref="Ok"/> says whether the PIN was right.</summary>
public sealed record SetupUnlockResponse(bool Ok, string Message);

/// <summary>One album as shown in the setup picker.</summary>
public sealed record AlbumSummary(string Id, string Name, int AssetCount, bool Shared);

/// <summary>GET /setup/albums</summary>
public sealed record SetupAlbumsResponse(IReadOnlyList<AlbumSummary> Albums, IReadOnlyList<string> SelectedIds);

/// <summary>Body for PUT /setup/albums. An empty list means "use the default pool".</summary>
public sealed record AlbumSelectionRequest(IReadOnlyList<string> AlbumIds);

/// <summary>
/// A calendar added on the setup page. The link itself is a secret (anyone with it can read the calendar), so it's
/// never sent back to the page: only the site it comes from.
/// </summary>
/// <param name="Source">Where the link points, e.g. "calendar.google.com".</param>
/// <param name="Status">The last refresh's outcome, e.g. "12 upcoming events" or an error to fix.</param>
public sealed record CalendarFeedSummary(string Id, string Name, string Color, string Source, string? Status = null, bool Ok = true);

/// <summary>Result of testing (and optionally adding) a calendar link.</summary>
public sealed record CalendarTestResponse(bool Ok, string Message, int EventCount = 0);
