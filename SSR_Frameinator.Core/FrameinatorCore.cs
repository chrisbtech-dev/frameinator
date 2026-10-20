using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Core.Assets;
using SSR_Frameinator.Core.Calendar;
using SSR_Frameinator.Core.Display;
using SSR_Frameinator.Core.Immich;
using SSR_Frameinator.Core.Services;
using SSR_Frameinator.Core.Settings;
using SSR_Frameinator.Core.Setup;

namespace SSR_Frameinator.Core;

/// <summary>Registers Frameinator's server-side services in the hosting (Web) app.</summary>
public static class FrameinatorCore
{
    /// <summary>
    /// Settings storage, Data Protection, the Immich clients, the photo pool, the setup PIN and the services the
    /// pages use (<see cref="SetupService"/>, <see cref="FrameService"/>).
    /// </summary>
    public static WebApplicationBuilder AddFrameinatorCore(this WebApplicationBuilder builder)
    {
        // ---- Persistent settings ------------------------------------------------------------------
        // data/ holds settings.json (written by the setup page) and the Data Protection keys that encrypt the
        // API key and PIN inside it (also used for the setup page's antiforgery tokens). In Docker, mount a
        // volume here; losing it means running setup again.
        var dataDir = builder.Configuration["DataPath"] ?? Path.Combine(builder.Environment.ContentRootPath, "data");
        var settingsPath = Path.Combine(dataDir, "settings.json");

        // Added last, so values saved by the setup page win over appsettings and environment variables
        // (env vars then act as the initial connection until setup saves one).
        builder.Configuration.AddJsonFile(settingsPath, optional: true, reloadOnChange: true);

        // The application name must stay "SSR_Frameinator": it's part of how saved secrets are encrypted.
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

        // Frame display settings (setup page step 3). All optional; ToSettings() clamps the numbers.
        builder.Services.AddOptions<DisplayOptions>().BindConfiguration("Display");

        // Setup PIN: once Frameinator is set up, changing settings needs it. A PIN set via configuration
        // (env Setup__Pin) wins; otherwise a generated one is saved in settings.json as a one-way hash.
        builder.Services.AddOptions<SetupOptions>().BindConfiguration("Setup");
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<SetupPinGuard>();
        builder.Services.AddHttpContextAccessor(); // SetupService: which device a PIN attempt comes from

        // ---- Immich clients -----------------------------------------------------------------------
        // The app only uses the interfaces in Immich/ImmichContracts.cs; PhotoFetchService and ImmichProbe implement them.
        // Saved-settings client: ImmichAuthHandler points it at the current server and adds the key per request.
        builder.Services.AddTransient<ImmichAuthHandler>();
        builder.Services.AddHttpClient<IImmichClient, PhotoFetchService>(client => client.BaseAddress = ImmichAuthHandler.PlaceholderBase)
            .AddHttpMessageHandler<ImmichAuthHandler>();
        builder.Services.AddTransient<IAssetSource>(sp => sp.GetRequiredService<IImmichClient>());

        // Probe client for the setup page's Test button: tests values that aren't saved yet. No retries, so a
        // wrong address fails in seconds instead of after the standard resilience handler's backoff.
        // RemoveAllResilienceHandlers is marked experimental (EXTEXP0001) but is the supported way to opt one
        // client out of the resilience handler that AddServiceDefaults adds to every HttpClient.
#pragma warning disable EXTEXP0001
        builder.Services.AddHttpClient<IImmichProbe, ImmichProbe>(client => client.Timeout = TimeSpan.FromSeconds(10))
            .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

        // ---- Photo pool ---------------------------------------------------------------------------
        // Singleton: one shuffle-bag shared by every frame. It resolves the asset source per rebuild
        // (the source is a typed HttpClient, which shouldn't be captured for the app's lifetime).
        builder.Services.AddSingleton<IPhotoPool>(sp => new PhotoPoolService(
            () => sp.GetRequiredService<IAssetSource>(),
            sp.GetRequiredService<IOptionsMonitor<ImmichOptions>>(),
            sp.GetRequiredService<ILogger<PhotoPoolService>>()));

        // ---- Calendar ------------------------------------------------------------------------------
        // Calendars added on the setup page (links stored encrypted). Links that can't be decrypted are dropped.
        builder.Services.AddOptions<CalendarOptions>()
            .BindConfiguration("Calendar")
            .PostConfigure<SettingsStore>((options, store) =>
            {
                options.Feeds = (options.Feeds ?? [])
                    .Select(feed =>
                    {
                        feed.Url = store.UnprotectCalendarUrl(feed.UrlProtected) ?? "";
                        return feed;
                    })
                    .Where(feed => feed.Id.Length > 0 && feed.Url.Length > 0)
                    .ToList();
            });

        // Calendar downloads: no retries (a refresh just tries again later) and a short timeout. Calendars are
        // public internet hosts, unlike Immich, so this is its own client.
#pragma warning disable EXTEXP0001
        builder.Services.AddHttpClient(CalendarService.HttpClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(20);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Frameinator/1.0");
            })
            .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        builder.Services.AddSingleton<CalendarService>();

        // ---- What the pages use -------------------------------------------------------------------
        builder.Services.AddScoped<SetupService>();
        builder.Services.AddScoped<FrameService>();

        return builder;
    }

    /// <summary>
    /// Before the first request: converts an older encrypted PIN to a hash, and creates a PIN when Immich was
    /// configured through the environment (both print the PIN once). See <see cref="SetupPinGuard.EnsurePinAsync"/>.
    /// </summary>
    public static async Task InitializeFrameinatorCoreAsync(this WebApplication app)
    {
        await app.Services.GetRequiredService<SetupPinGuard>().EnsurePinAsync();
    }

    /// <summary>
    /// <c>dotnet SSR_Frameinator.Web.dll --reset-pin</c> (e.g. <c>docker compose exec frameinator ...</c>): replaces
    /// the generated setup PIN with a new one and prints it. The running app picks it up from settings.json on its
    /// own. Returns the process exit code, or null when the argument wasn't given.
    /// </summary>
    public static async Task<int?> ResetPinIfRequestedAsync(string[] args)
    {
        if (!args.Contains("--reset-pin", StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        var configuration = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .AddCommandLine(args.Where(a => !a.Equals("--reset-pin", StringComparison.OrdinalIgnoreCase)).ToArray())
            .Build();

        if (!string.IsNullOrWhiteSpace(configuration["Setup:Pin"]))
        {
            Console.WriteLine("The setup PIN is set by configuration (Setup__Pin). Change it there instead.");
            return 1;
        }

        var dataDir = configuration["DataPath"] ?? Path.Combine(Directory.GetCurrentDirectory(), "data");
        var settingsPath = Path.Combine(dataDir, "settings.json");

        // Only the PIN hash is written, so no Data Protection keys are needed (the ephemeral provider is never used).
        var store = new SettingsStore(settingsPath, new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        var pin = SetupPinGuard.NewPin();
        await store.SavePinHashAsync(PinHasher.Hash(pin));

        Console.WriteLine($"New setup PIN: {pin}");
        Console.WriteLine($"Saved to {settingsPath}. Frameinator picks it up within a few seconds; no restart needed.");
        return 0;
    }
}
