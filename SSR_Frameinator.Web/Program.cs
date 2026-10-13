using SSR_Frameinator.Web.Components;
using SSR_Frameinator.Web.Frame;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Resolved via Aspire service discovery; prefers https, falls back to http.
builder.Services.AddHttpClient<ApiClient>(client => client.BaseAddress = new Uri("https+http://api"));

// Coerce at the boundary: missing or silly values fall back to defaults instead of throwing.
builder.Services.AddOptions<FrameOptions>()
    .BindConfiguration("Frame")
    .PostConfigure(options =>
    {
        if (options.IntervalSeconds < FrameOptions.MinIntervalSeconds)
        {
            options.IntervalSeconds = FrameOptions.DefaultIntervalSeconds;
        }
    });

var app = builder.Build();

app.MapDefaultEndpoints();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
// No HTTPS redirection/HSTS: the kiosk tablet hits this over plain HTTP on the LAN,
// and an old iPad can't be made to trust a self-signed or dev cert easily.

app.UseAntiforgery();

app.MapStaticAssets();
app.MapFrameEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
