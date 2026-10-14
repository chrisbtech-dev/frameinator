using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Api.Assets;
using SSR_Frameinator.Api.Display;
using SSR_Frameinator.Api.Dto;
using SSR_Frameinator.Api.Immich;
using SSR_Frameinator.Api.Services;
using SSR_Frameinator.Api.Settings;
using SSR_Frameinator.Api.Setup;

// Container HEALTHCHECK runs "dotnet SSR_Frameinator.Api.dll --healthcheck" (no curl in the runtime image).
if (await Extensions.RunHealthCheckIfRequestedAsync(args) is { } healthExitCode)
{
    return healthExitCode;
}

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

// Frame display settings (setup page step 3). All optional; ToSettings() clamps the interval.
builder.Services.AddOptions<DisplayOptions>().BindConfiguration("Display");

// Setup PIN: once Frameinator is configured, changing settings needs it. A PIN set via configuration
// (env Setup__Pin) wins; otherwise a generated one is saved (encrypted) in settings.json.
builder.Services.AddOptions<SetupOptions>()
    .BindConfiguration("Setup")
    .PostConfigure<SettingsStore>((options, store) =>
    {
        var custom = (options.Pin ?? "").Trim();
        options.IsCustom = custom.Length > 0;
        options.EffectivePin = options.IsCustom ? custom : store.UnprotectPin(options.PinProtected) ?? "";
    });
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SetupPinGuard>();
builder.Services.AddScoped<SetupPinFilter>();

// ---- Immich clients -----------------------------------------------------------------------
// Saved-settings client: ImmichAuthHandler points it at the current server and adds the key per request.
builder.Services.AddTransient<ImmichAuthHandler>();
builder.Services.AddHttpClient<PhotoFetchService>(client => client.BaseAddress = ImmichAuthHandler.PlaceholderBase)
    .AddHttpMessageHandler<ImmichAuthHandler>();
builder.Services.AddTransient<IAssetSource>(sp => sp.GetRequiredService<PhotoFetchService>());

// ---- Photo pool ---------------------------------------------------------------------------
// Singleton: one shuffle-bag shared by every frame. It resolves the asset source per rebuild
// (the source is a typed HttpClient, which shouldn't be captured for the app's lifetime).
builder.Services.AddSingleton<IPhotoPool>(sp => new PhotoPoolService(
    () => sp.GetRequiredService<IAssetSource>(),
    sp.GetRequiredService<IOptionsMonitor<ImmichOptions>>(),
    sp.GetRequiredService<ILogger<PhotoPoolService>>()));

// Probe client for the setup page's Test button: tests values that aren't saved yet. No retries, so a
// wrong address fails in seconds instead of after the standard resilience handler's backoff.
// RemoveAllResilienceHandlers is marked experimental (EXTEXP0001) but is the supported way to opt one
// client out of the resilience handler that AddServiceDefaults adds to every HttpClient.
#pragma warning disable EXTEXP0001
builder.Services.AddHttpClient<ImmichProbe>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

var app = builder.Build();

// Make sure a setup PIN exists before the first request, and print it so whoever runs the server can find it
// (e.g. `docker compose logs api`).
var setupPin = app.Services.GetRequiredService<SetupPinGuard>();
await setupPin.EnsurePinAsync();
setupPin.LogPin();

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
    app.MapGet("/dev/immich/search", async (PhotoFetchService photos, IOptionsMonitor<ImmichOptions> options, CancellationToken ct) =>
    {
        var result = await photos.SearchAlbumAssetAsync(options.CurrentValue.AlbumIds, ct);
        return result.Success
            ? Results.Ok(new { count = result.Data!.AssetIds.Count, sample = result.Data.AssetIds.Take(5) })
            : Results.Problem(result.Message, statusCode: 502);
    });
    app.MapGet("/dev/immich/preview/{id}", async (string id, PhotoFetchService photos, HttpContext context, CancellationToken ct) =>
    {
        var response = await photos.GetPreviewAsync(new GetPreviewRequest(){Id = id}, ct);   // returns HttpResponseMessage (ResponseHeadersRead)
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            return Results.StatusCode(status);
        }

        context.Response.RegisterForDispose(response);
        return Results.Stream(await response.Content.ReadAsStreamAsync(ct),
            response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream");
    });
    app.MapGet("/dev/pool", (IPhotoPool pool) => pool.GetStatus());
    app.MapGet("/dev/pool/next", async (IPhotoPool pool, CancellationToken ct) =>
    {
        var id = await pool.NextAsync(ct);
        return id is null ? Results.NoContent() : Results.Ok(new { id, status = pool.GetStatus() });
    });
}

// No HTTPS redirection: the API is internal only (reached by the Web app over plain HTTP on the Docker network,
// or via Aspire in development), so a redirect would do nothing but log warnings.

app.MapSetupEndpoints();
app.MapAssetEndpoints();

app.Run();
return 0;