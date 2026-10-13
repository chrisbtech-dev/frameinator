var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

app.MapDefaultEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// ---------------------------------------------------------------------------------------
// PLACEHOLDERS — contract the Web app's frame relies on. Replace with the Immich-backed
// implementation (POST /api/search/random, GET /api/assets/{id}/thumbnail?size=preview).
//   GET /assets/next        -> { "id": "<asset id>" }   (404/503 when nothing to show)
//   GET /assets/{id}/image  -> image bytes, correct Content-Type
// ---------------------------------------------------------------------------------------
string[] placeholderColors = ["#2b4c7e", "#7e2b4c", "#2b7e5d", "#7e6a2b", "#4c2b7e"];

app.MapGet("/assets/next", () =>
    new { id = Random.Shared.Next(placeholderColors.Length).ToString() });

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
