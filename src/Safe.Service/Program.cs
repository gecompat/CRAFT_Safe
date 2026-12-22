using System.Text.Json.Serialization;
using Safe.Service;

if (args is ["--check-contract"])
    return ContractChecks.Run();

try
{
    var settings = new Settings(Environment.GetEnvironmentVariable);
    var store = new Store(settings);
    var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
    {
        EnvironmentName = Environments.Production
    });
    builder.Logging.ClearProviders();
    builder.WebHost.ConfigureKestrel(options =>
    {
        options.AddServerHeader = false;
        options.Limits.MaxRequestBodySize = 1_048_576;
        options.Limits.MaxConcurrentConnections = 32;
    });
    builder.Services.ConfigureHttpJsonOptions(options =>
    {
        var json = options.SerializerOptions;
        json.PropertyNameCaseInsensitive = false;
        json.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        json.RespectRequiredConstructorParameters = true;
        json.RespectNullableAnnotations = true;
        json.AllowDuplicateProperties = false;
        json.MaxDepth = 5;
    });

    await using var app = builder.Build();
    app.UseRouting();
    app.Use(async (http, next) =>
    {
        http.Response.Headers.CacheControl = "no-store";
        try
        {
            var endpoint = http.GetEndpoint();
            var access = endpoint?.Metadata.GetMetadata<AccessPolicy>();
            if (endpoint?.Metadata.GetMetadata<Readiness>() is null &&
                (access is null || !settings.Authenticated(http.Request.Headers.Authorization.ToString(),
                    access.Role == Access.Administrator)))
            {
                http.Response.StatusCode = 401;
                return;
            }
            await next();
        }
        catch (BadHttpRequestException error) when (!http.Response.HasStarted)
        {
            http.Response.StatusCode = error.StatusCode;
        }
        catch when (!http.Response.HasStarted)
        {
            http.Response.StatusCode = 503;
        }
    });

    app.MapGet("/health/ready", store.Ready).WithMetadata(new Readiness());

    var admin = app.MapGroup("/v1").WithMetadata(new AccessPolicy(Access.Administrator));
    admin.MapPost("/devices/{device:guid}/admit", (HttpContext http, Guid device) =>
        store.Run(http, session => session.Admit(device)));
    admin.MapPost("/devices/{device:guid}/revoke", (HttpContext http, Guid device) =>
        store.Run(http, session => session.Revoke(device)));
    admin.MapPost("/witness/available", (HttpContext http, Witness input) =>
        store.Run(http, session => session.SetWitness(input.Available), toggle: true));
    admin.MapGet("/backup", Task<IResult> (HttpContext http) =>
        store.Run(http, session => session.Export()));
    admin.MapPost("/restore", (HttpContext http, Backup input) =>
        store.Run(http, session => session.Import(input)));

    var client = app.MapGroup("/v1").WithMetadata(new AccessPolicy(Access.Device));
    client.MapPut("/records/{id:guid}", (HttpContext http, Guid id, WriteRecord input) =>
        store.Run(http, session => session.Put(id, input)));
    client.MapDelete("/records/{id:guid}", (HttpContext http, Guid id, int expectedRevision) =>
        store.Run(http, session => session.Delete(id, expectedRevision)));
    client.MapPost("/records/{id:guid}/request", (HttpContext http, Guid id, Retrieval input) =>
        store.Run(http, session => session.Request(id, input.Restored)));
    client.MapPost("/requests/{requestId:guid}/approve", (HttpContext http, Guid requestId) =>
        store.Run(http, session => session.Advance(requestId, consume: false)));
    client.MapPost("/requests/{requestId:guid}/consume", (HttpContext http, Guid requestId) =>
        store.Run(http, session => session.Advance(requestId, consume: true)));

    await store.Initialize();
    await app.RunAsync();
    return 0;
}
catch
{
    Console.Error.WriteLine("Synthetic service unavailable.");
    return 1;
}

internal sealed class Readiness;
