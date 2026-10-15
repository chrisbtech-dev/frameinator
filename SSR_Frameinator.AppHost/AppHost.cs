var builder = DistributedApplication.CreateBuilder(args);

// var immichUrl = builder.AddParameter("immich-url");
// var immichKey = builder.AddParameter("immich-api-key", secret: true);

// One app: the Web project hosts everything (SSR_Frameinator.Core runs in-process).
builder.AddProject<Projects.SSR_Frameinator_Web>("web")
    // .WithEnvironment("Immich__ServerUrl", immichUrl)
    // .WithEnvironment("Immich__ApiKey", immichKey)
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health");

builder.Build().Run();
