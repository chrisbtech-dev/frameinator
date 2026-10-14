var builder = DistributedApplication.CreateBuilder(args);

// var immichUrl = builder.AddParameter("immich-url");
// var immichKey = builder.AddParameter("immich-api-key", secret: true);

var api = builder.AddProject<Projects.SSR_Frameinator_Api>("api")
    // .WithEnvironment("Immich__ServerUrl", immichUrl)
    // .WithEnvironment("Immich__ApiKey", immichKey)
    .WithHttpHealthCheck("/health");


builder.AddProject<Projects.SSR_Frameinator_Web>("web")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
