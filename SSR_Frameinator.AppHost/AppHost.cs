var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddProject<Projects.SSR_Frameinator_Api>("api")
    .WithHttpHealthCheck("/health");

builder.AddProject<Projects.SSR_Frameinator_Web>("web")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
