using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Api.Immich;
using SSR_Frameinator.Api.Services;
using SSR_Frameinator.Api.Settings;
using SSR_Frameinator.Api.Setup;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// ---- Persistent settings ------------------------------------------------------------------
// data/ holds settings.json (written by the setup page) and the Data Protection keys that encrypt
// the API key inside it. In Docker, mount a volume here; losing it means running setup again.
var dataDir = builder.Configuration["DataPath"] ?? Path.Combine(builder.Environment.ContentRootPath, "data");
var settingsPath = Path.Combine(dataDir, "settings.json");

// Added last, so values saved by the setup page win over appsettings and environment variables
// (env vars / Aspire parameters then act as the initial connection until setup saves one).
builder.Configuration.AddJsonFile(settingsPath, optional: true, reloadOnChange: true);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "keys")))
    .SetApplicationName("SSR_Frameinator");

builder.Services.AddSingleton(sp => new SettingsStore(settingsPath, sp.GetRequiredService<IDataProtectionProvider>()));

builder.Services.AddOptions<ImmichOptions>()
    .BindConfiguration("Immich")
    .PostConfigure<SettingsStore>((options, store) =>
    {
        // Coerce at the boundary: nothing downstream should see nulls or a half-usable URL.
        options.ServerUrl = ImmichOptions.NormalizeServerUrl(options.ServerUrl);
        if (!ImmichOptions.IsValidServerUrl(options.ServerUrl))
        {
            options.ServerUrl = "";
        }

        // A key saved by the setup page wins; if it can't be decrypted (data/keys lost), fall back to
        // a plain-text key from the environment, or to "not configured".
        var savedKey = store.Unprotect(options.ApiKeyProtected);
        options.ApiKey = (savedKey ?? options.ApiKey ?? "").Trim();
        options.AlbumIds ??= [];
    });

// ---- Immich clients -----------------------------------------------------------------------
// Saved-settings client: ImmichAuthHandler points it at the current server and adds the key per request.
builder.Services.AddTransient<ImmichAuthHandler>();
builder.Services.AddHttpClient<PhotoFetchService>(client => client.BaseAddress = ImmichAuthHandler.PlaceholderBase)
    .AddHttpMessageHandler<ImmichAuthHandler>();

// Probe client for the setup page's Test button: tests values that aren't saved yet. No retries, so a
// wrong address fails in seconds instead of after the standard resilience handler's backoff.
// RemoveAllResilienceHandlers is marked experimental (EXTEXP0001) but is the supported way to opt one
// client out of the resilience handler that AddServiceDefaults adds to every HttpClient.
#pragma warning disable EXTEXP0001
builder.Services.AddHttpClient<ImmichProbe>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

var app = builder.Build();

app.MapDefaultEndpoints();

if (app.Environment.IsDevelopment())
{
    
    app.MapOpenApi();
    app.MapGet("/dev/immich/ping", async (PhotoFetchService photos, CancellationToken ct) =>
    {
        var result = await photos.PingAsync(ct);
        return result.Success ? Results.Ok(result.Data) : Results.Problem(result.Message, statusCode: 502);
    });
    app.MapGet("/dev/immich/version", async (PhotoFetchService photos, CancellationToken ct) =>
    {
        var result = await photos.GetVersionAsync(ct);
        return result.Success ? Results.Ok(result.Data) : Results.Problem(result.Message, statusCode: 502);
    });
    app.MapGet("/dev/immich/key", async (ImmichProbe probe, IOptionsMonitor<ImmichOptions> options, CancellationToken ct) =>
    {
        // Options, not raw config: a key saved by the setup page is only in config encrypted.
        var serverUrl = options.CurrentValue.ServerUrl;
        var apiKey = options.CurrentValue.ApiKey;
        if (string.IsNullOrWhiteSpace(serverUrl) || string.IsNullOrWhiteSpace(apiKey))
        {
            return Results.Problem("Immich:ServerUrl or Immich:ApiKey isn't set.", statusCode: 500);
        }

        try
        {
            var key = await probe.GetKeyInfoAsync(serverUrl, apiKey, ct);
            List<string> granted = key?.Permissions ?? [];
            string[] missing = granted.Contains("all")
                ? []
                : ImmichProbe.RequiredPermissions.Except(granted).ToArray();

            return Results.Ok(new { key?.Name, granted, missing });
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            return Results.Problem("Immich rejected the API key (invalid or revoked).", statusCode: 502);
        }
        catch (HttpRequestException ex)
        {
            return Results.Problem(ex.StatusCode is null
                ? $"Couldn't reach the server: {ex.Message}"
                : $"Immich returned {(int)ex.StatusCode}.", statusCode: 502);
        }
    });
}

app.UseHttpsRedirection();

app.MapSetupEndpoints();

// ---------------------------------------------------------------------------------------
// PLACEHOLDERS — contract the Web app's frame relies on. Replace with the Immich-backed
// implementation (POST /api/search/random, GET /api/assets/{id}/thumbnail?size=preview).
//   GET /assets/next        -> { "id": "<asset id>" }   (204 when nothing to show, e.g. not set up)
//   GET /assets/{id}/image  -> image bytes, correct Content-Type
// ---------------------------------------------------------------------------------------
string[] placeholderColors = ["#2b4c7e", "#7e2b4c", "#2b7e5d", "#7e6a2b", "#4c2b7e"];

app.MapGet("/assets/next", (IOptionsMonitor<ImmichOptions> options) =>
    options.CurrentValue.IsConfigured
        ? Results.Ok(new { id = Random.Shared.Next(placeholderColors.Length).ToString() })
        // 204, not 503: "nothing to show yet" is expected before setup, and 5xx would make the
        // Web app's resilience handler retry and log warnings on every frame poll.
        : Results.NoContent());

app.MapGet("/assets/{id}/image", (string id) =>
{
    var color = int.TryParse(id, out var i) && i >= 0 && i < placeholderColors.Length
        ? placeholderColors[i]
        : "#333333";
    var svg = $"""
        <svg xmlns="http://www.w3.org/2000/svg" width="1600" height="1200" viewBox="0 0 1600 1200">
          <rect width="1600" height="1200" fill="{color}"/>
          <text x="800" y="620" font-family="sans-serif" font-size="72" fill="#fff" text-anchor="middle">Placeholder {id}</text>
        </svg>
        """;
    return Results.Text(svg, "image/svg+xml");
});

app.Run();