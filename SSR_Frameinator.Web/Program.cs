using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Core;
using SSR_Frameinator.Core.Dev;
using SSR_Frameinator.Web;
using SSR_Frameinator.Web.Access;
using SSR_Frameinator.Web.Components;
using SSR_Frameinator.Web.Frame;

// Container HEALTHCHECK runs "dotnet SSR_Frameinator.Web.dll --healthcheck" (no curl in the runtime image).
if (await Extensions.RunHealthCheckIfRequestedAsync(args) is { } healthExitCode)
{
    return healthExitCode;
}

// Forgot the setup PIN: "docker compose exec frameinator dotnet SSR_Frameinator.Web.dll --reset-pin" prints a new one.
if (await FrameinatorCore.ResetPinIfRequestedAsync(args) is { } resetExitCode)
{
    return resetExitCode;
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Frameinator itself (SSR_Frameinator.Core): settings in data/, Data Protection, the Immich clients, the photo
// pool, the setup PIN, and the services the pages call in-process.
builder.AddFrameinatorCore();

// Optional access key for exposing Frameinator outside the home network (env Access__Key). Off when empty.
builder.Services.AddOptions<AccessOptions>().BindConfiguration("Access");

// Behind a reverse proxy (e.g. Nginx Proxy Manager): take the visitor's real address and scheme from
// X-Forwarded-For/-Proto, but only from proxies on the local network and only the last hop, so a visitor can't
// fake a local address through the proxy. The visitor's address decides whether /setup is reachable
// (SetupNetworkMiddleware) and whose wrong PINs count; the scheme makes the access-key cookie Secure over HTTPS.
// PostConfigure, because ASPNETCORE_FORWARDEDHEADERS_ENABLED (in older compose files) would otherwise trust anyone.
builder.Services.PostConfigure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    foreach (var range in LocalNetwork.Ranges)
    {
        options.KnownIPNetworks.Add(range);
    }
});
var forwardedHeadersFromEnvironment =
    string.Equals(builder.Configuration["ForwardedHeaders_Enabled"], "true", StringComparison.OrdinalIgnoreCase);

var app = builder.Build();

// The ASPNETCORE_FORWARDEDHEADERS_ENABLED variable already adds this middleware (with the options above); adding
// it twice would let a second, untrusted hop through.
if (!forwardedHeadersFromEnvironment)
{
    app.UseForwardedHeaders();
}

app.Logger.LogInformation("Frameinator {Version}", AppVersion.Display);

await app.InitializeFrameinatorCoreAsync();

var access = app.Services.GetRequiredService<IOptions<AccessOptions>>().Value;
if (access.Enabled && access.Key.Trim().Length < AccessOptions.RecommendedMinLength)
{
    app.Logger.LogWarning(
        "The access key is shorter than {Length} characters, which is easy to guess. Use a long random one, e.g. `openssl rand -hex 16`.",
        AccessOptions.RecommendedMinLength);
}

app.MapDefaultEndpoints();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

// Before everything else: with an access key set, nothing but health checks and static files gets through
// without it (the frame, its photos, the setup page and Blazor's connection all need it).
app.UseMiddleware<AccessKeyMiddleware>();

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

// The setup page only exists for the local network unless Setup__AllowRemote is on (a plain "not found" otherwise).
app.UseMiddleware<SetupNetworkMiddleware>();

// The frame (not /setup) may be shown inside other pages, e.g. an iCUE web widget.
app.UseMiddleware<FrameEmbeddingMiddleware>();
// No HTTPS redirection/HSTS: the kiosk tablet hits this over plain HTTP on the LAN,
// and an old iPad can't be made to trust a self-signed or dev cert easily.

app.UseAntiforgery();

app.MapStaticAssets();
app.MapFrameEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

if (app.Environment.IsDevelopment())
{
    app.MapFrameinatorDevEndpoints(); // /dev/immich/*, /dev/pool: for Rider's HTTP client
}

app.Run();
return 0;
