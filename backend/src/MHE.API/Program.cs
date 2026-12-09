using System.Threading.RateLimiting;
using Asp.Versioning;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Serilog;
using Serilog.Formatting.Compact;
using MHE.API.Hubs;
using MHE.API.Middleware;
using MHE.Application.Modules.Integrations;
using MHE.Application.Modules.Notifications;
using MHE.Domain.Enums;
using MHE.Infrastructure;
using MHE.Infrastructure.BackgroundJobs;
using MHE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var renderPort = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(renderPort))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{renderPort.Trim()}");
}

builder.Host.UseSerilog((ctx, services, cfg) =>
{
    cfg.ReadFrom.Configuration(ctx.Configuration)
       .Enrich.FromLogContext()
       .Enrich.WithProperty("Application", "Caterpillar.MHE.Backend")
       .WriteTo.Console(new CompactJsonFormatter());
});

var disableWorkers = builder.Configuration.GetValue<bool>("DisableBackgroundWorkers");
builder.Services.AddMheInfrastructure(builder.Configuration, registerBackgroundWorkers: !disableWorkers);

builder.Services.AddScoped<IRealtimeNotifier, SignalRRealtimeNotifier>();

var signalRBuilder = builder.Services.AddSignalR(opts =>
{
    opts.EnableDetailedErrors = builder.Environment.IsDevelopment();
});

var redisConnection = builder.Configuration["Redis:ConnectionString"];
var redisEnabled = builder.Configuration.GetValue<bool>("Redis:Enabled");
if (redisEnabled && !string.IsNullOrWhiteSpace(redisConnection))
{
    signalRBuilder.AddStackExchangeRedis(redisConnection);
}

builder.Services.AddControllers()
    .AddJsonOptions(opts =>
    {
        opts.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    });

builder.Services.AddApiVersioning(opts =>
{
    opts.DefaultApiVersion = new ApiVersion(1, 0);
    opts.AssumeDefaultVersionWhenUnspecified = true;
    opts.ReportApiVersions = true;
}).AddApiExplorer(opts =>
{
    opts.GroupNameFormat = "'v'VVV";
    opts.SubstituteApiVersionInUrl = true;
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(opts =>
{
    opts.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Caterpillar Industrial MHE Booking & Dispatch API",
        Version = "v1",
        Description = "Centralized ASP.NET Core .NET 10 Modular Monolith API serving User Portal and Driver Portal."
    });
});

var configuredOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? Array.Empty<string>();
var csvOrigins = (builder.Configuration["Cors:AllowedOriginsCsv"] ?? string.Empty)
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

var allowedOrigins = configuredOrigins
    .Concat(csvOrigins)
    .Select(o => o.Trim().TrimEnd('/'))
    .Where(o => !string.IsNullOrWhiteSpace(o))
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();

if (allowedOrigins.Length == 0)
{
    allowedOrigins = ["http://localhost:4200", "http://localhost:4201"];
}

builder.Services.AddCors(opts =>
{
    opts.AddPolicy("MhePortals", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

builder.Services.AddRateLimiter(opts =>
{
    opts.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    opts.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/problem+json";
        await ctx.HttpContext.Response.WriteAsJsonAsync(new
        {
            status = 429,
            title = "RATE_LIMIT_EXCEEDED",
            detail = "Too many requests sent in a short window. Retry shortly."
        }, ct);
    };

    opts.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpCtx =>
    {
        var key = httpCtx.User.FindFirst("provisioned_context_id")?.Value
                  ?? httpCtx.Connection.RemoteIpAddress?.ToString()
                  ?? "anonymous";
        return RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = 300,
            Window = TimeSpan.FromSeconds(10),
            SegmentsPerWindow = 5,
            QueueLimit = 20,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        });
    });

    opts.AddPolicy("otp-verify", httpCtx =>
    {
        var actor = httpCtx.User.FindFirst("driver_id")?.Value
                    ?? httpCtx.User.FindFirst("provisioned_context_id")?.Value
                    ?? httpCtx.Connection.RemoteIpAddress?.ToString()
                    ?? "anonymous";
        var bookingId = httpCtx.Request.RouteValues["bookingId"]?.ToString() ?? "none";
        return RateLimitPartition.GetFixedWindowLimiter($"otp-verify:{actor}:{bookingId}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });

    opts.AddPolicy("otp-resend", httpCtx =>
    {
        var actor = httpCtx.User.FindFirst("provisioned_context_id")?.Value
                    ?? httpCtx.Connection.RemoteIpAddress?.ToString()
                    ?? "anonymous";
        var bookingId = httpCtx.Request.RouteValues["bookingId"]?.ToString() ?? "none";
        return RateLimitPartition.GetFixedWindowLimiter($"otp-resend:{actor}:{bookingId}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
});

builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy("API responsive"), tags: ["live"])
    .AddNpgSql(
        sp => PostgresConnectionHelper.ResolveConnectionString(sp.GetRequiredService<IConfiguration>()),
        name: "postgresql",
        tags: ["ready"])
    .AddCheck<DispatchAndIntegrationHealthCheck>("dispatch_and_integrations", tags: ["ready"]);

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "MHE API v1");
    });
}

app.UseCors("MhePortals");
app.UseMiddleware<FactoryContextAuthorizationMiddleware>();
app.UseRateLimiter();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live")
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});
app.MapHealthChecks("/health");

app.MapControllers();
app.MapHub<BookingHub>("/hubs/booking");
app.MapHub<DriverHub>("/hubs/driver");
app.MapHub<TrackingHub>("/hubs/tracking");

if (app.Configuration.GetValue<bool>("Database:AutoMigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<MheDbContext>();
    await db.Database.MigrateAsync();

    if (app.Configuration.GetValue<bool>("Database:SeedDefaultCatalogOnStartup"))
    {
        await MheCatalogSeeder.SeedAsync(db);
    }
}
else if (app.Configuration.GetValue<bool>("Database:SeedDefaultCatalogOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<MheDbContext>();
    await MheCatalogSeeder.SeedAsync(db);
}

app.Run();

public partial class Program;
