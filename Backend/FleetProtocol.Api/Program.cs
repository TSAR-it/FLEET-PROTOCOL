using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using FleetProtocol.Api;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var token = Required("FLEET_API_TOKEN");
if (token.Length < 32 || token.Any(char.IsWhiteSpace))
    throw new InvalidOperationException(
        "FLEET_API_TOKEN must contain at least 32 characters and no whitespace."
    );
var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));

var database = new NpgsqlConnectionStringBuilder
{
    Host = builder.Configuration["POSTGRES_HOST"] ?? "localhost",
    Port = builder.Configuration.GetValue("POSTGRES_PORT", 5432),
    Database = "fleet",
    Username = "fleet",
    Password = Required("POSTGRES_PASSWORD"),
    Timeout = 3,
    CommandTimeout = 5,
    MaxPoolSize = 12,
};

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 8192);
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(database.ConnectionString));
builder.Services.AddSingleton<RunStore>();
builder.Services.AddSingleton<CampaignStore>();
builder.Services.AddProblemDetails();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddConcurrencyLimiter("run", limiter =>
    {
        limiter.PermitLimit = 4;
        limiter.QueueLimit = 0;
    });
});

await using var app = builder.Build();
var store = app.Services.GetRequiredService<RunStore>();
await store.MigrateAsync(app.Lifetime.ApplicationStopping);

app.UseExceptionHandler();
app.Use(
    async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            string header = context.Request.Headers.Authorization.ToString();
            if (
                !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                || !CryptographicOperations.FixedTimeEquals(
                    tokenHash,
                    SHA256.HashData(Encoding.UTF8.GetBytes(header[7..]))
                )
            )
            {
                context.Response.Headers.WWWAuthenticate = "Bearer";
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
        }

        try
        {
            await next(context);
        }
        catch (NpgsqlException) when (!context.Response.HasStarted)
        {
            await Results
                .Problem(statusCode: 503, title: "Database unavailable")
                .ExecuteAsync(context);
        }
    }
);
app.UseRateLimiter();

app.MapGet("/health/live", () => Results.Ok());
app.MapGet("/health/ready", async (CancellationToken cancellationToken) =>
    await store.IsReadyAsync(cancellationToken) ? Results.Ok() : Results.StatusCode(503)
);

var runs = app.MapGroup("/api/v1/runs");
runs.MapPost("", async (RunRequest input, CancellationToken cancellationToken) =>
    {
        if (input.RequestId == Guid.Empty || string.IsNullOrWhiteSpace(input.ScenarioId))
            return Results.BadRequest();

        var existing = await store.FindRequestAsync(input.RequestId, cancellationToken);
        if (existing is not null)
            return ForExisting(existing, input.ScenarioId);

        if (!RangeRecorder.Supports(input.ScenarioId))
            return Results.BadRequest();

        var run = RangeRecorder.Run(input.RequestId, input.ScenarioId, cancellationToken);
        if (await store.TrySaveAsync(run, cancellationToken))
            return Results.Created($"/api/v1/runs/{run.Summary.Id}", run.Summary);

        existing = await store.FindRequestAsync(input.RequestId, cancellationToken);
        return existing is null ? Results.StatusCode(503) : ForExisting(existing, input.ScenarioId);
    })
    .RequireRateLimiting("run");
runs.MapGet("/{id:guid}", async (Guid id, CancellationToken cancellationToken) =>
    await store.FindAsync(id, cancellationToken) is { } run ? Results.Ok(run) : Results.NotFound()
);
runs.MapGet("/{id:guid}/replay", async (Guid id, CancellationToken cancellationToken) =>
    await store.FindReplayAsync(id, cancellationToken) is { } replay
        ? Results.Text(replay, "application/json")
        : Results.NotFound()
);

var campaigns = app.MapGroup("/api/v1/campaigns");
campaigns.MapPut(
    "/{id:guid}",
    async (Guid id, CampaignStore campaignStore, CancellationToken cancellationToken) =>
        id == Guid.Empty
            ? Results.BadRequest()
            : Results.Ok(await campaignStore.CreateAsync(id, cancellationToken))
);
campaigns.MapGet(
    "/{id:guid}",
    async (Guid id, CampaignStore campaignStore, CancellationToken cancellationToken) =>
        await campaignStore.FindAsync(id, cancellationToken) is { } campaign
            ? Results.Ok(campaign)
            : Results.NotFound()
);
campaigns
    .MapPost(
        "/{id:guid}/orders",
        async (
            Guid id,
            CampaignOrder order,
            CampaignStore campaignStore,
            CancellationToken cancellationToken
        ) =>
            order.RequestId == Guid.Empty || order.ExpectedRevision < 0
                ? Results.BadRequest()
                : await campaignStore.ApplyAsync(id, order, cancellationToken)
    )
    .RequireRateLimiting("run");

await app.RunAsync();

string Required(string key) =>
    !string.IsNullOrWhiteSpace(builder.Configuration[key])
        ? builder.Configuration[key]!
        : throw new InvalidOperationException($"Set {key} before starting the API.");

static IResult ForExisting(RunSummary run, string scenarioId) =>
    run.ScenarioId == scenarioId ? Results.Ok(run) : Results.Conflict();
