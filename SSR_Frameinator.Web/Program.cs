using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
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

// Data Protection keys (used for the setup page's antiforgery tokens and Blazor circuits) are kept in data/,
// so a container restart doesn't invalidate open setup pages. In Docker, mount a volume here.
var dataDir = builder.Configuration["DataPath"] ?? Path.Combine(builder.Environment.ContentRootPath, "data");
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "keys")))
    .SetApplicationName("SSR_Frameinator.Web");

// Resolved via service discovery: Aspire injects the API's address in development; in Docker it's
// services__api__http__0=http://api:8080. Prefers https, falls back to http.
builder.Services.AddHttpClient<ApiClient>(client => client.BaseAddress = new Uri("https+http://api"));

// Optional access key for exposing Frameinator outside the home network (env Access__Key). Off when empty.
builder.Services.AddOptions<AccessOptions>().BindConfiguration("Access");

var app = builder.Build();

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

app.Run();
return 0;
