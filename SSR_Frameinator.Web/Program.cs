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

var app = builder.Build();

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
