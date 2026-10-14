namespace SSR_Frameinator.Contracts.Setup;

// Request/response types shared by Web (setup page) and Api (/setup endpoints).
// These never carry the API key back to the browser: it only travels Web -> Api on test/save.

/// <summary>GET /setup/status</summary>
/// <param name="Configured">A server URL and a usable API key are available.</param>
/// <param name="ServerUrl">The Immich URL in use, or null when not configured.</param>
/// <param name="SavedBySetup">True when the connection came from the setup page; false when it came from
/// environment/appsettings (e.g. Aspire parameters).</param>
/// <param name="AlbumIds">Albums currently selected for the frame. Empty means the default pool.</param>
public sealed record SetupStatusResponse(
    bool Configured,
    string? ServerUrl,
    bool SavedBySetup,
    IReadOnlyList<string> AlbumIds);

/// <summary>Body for POST /setup/test and POST /setup/connection.</summary>
public sealed record SetupConnectionRequest(string ServerUrl, string ApiKey);

/// <summary>Result of testing (and optionally saving) a connection.</summary>
public sealed record SetupTestResponse(
    bool Ok,
    string Message,
    string? Version = null,
    string? KeyName = null,
    IReadOnlyList<string>? MissingPermissions = null)
{
    public static SetupTestResponse Failed(string message) => new(false, message);
}

/// <summary>One album as shown in the setup picker.</summary>
public sealed record AlbumSummary(string Id, string Name, int AssetCount, bool Shared);

/// <summary>GET /setup/albums</summary>
public sealed record SetupAlbumsResponse(IReadOnlyList<AlbumSummary> Albums, IReadOnlyList<string> SelectedIds);

/// <summary>Body for PUT /setup/albums. An empty list means "use the default pool".</summary>
public sealed record AlbumSelectionRequest(IReadOnlyList<string> AlbumIds);
