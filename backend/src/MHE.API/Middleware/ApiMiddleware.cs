using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MHE.Application.Common;
using MHE.Application.Modules.Factories;
using MHE.Application.Modules.Integrations;
using MHE.Domain.Common;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;
using MHE.Infrastructure.Security;

namespace MHE.API.Middleware;

public sealed class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-Id";
    private readonly RequestDelegate _next;

    public CorrelationIdMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[HeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(correlationId))
            correlationId = Guid.NewGuid().ToString("N");

        context.TraceIdentifier = correlationId;
        context.Response.Headers[HeaderName] = correlationId;
        await _next(context);
    }
}

public sealed class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;

    public GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (AppDomainException ex)
        {
            _logger.LogWarning(ex, "Domain error {ErrorCode}: {Message}", ex.Error.Code, ex.Error.Message);
            await WriteProblemAsync(context, ex.Error.HttpStatusCode, ex.Error.Code, ex.Error.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled server exception.");
            await WriteProblemAsync(context, 500, "INTERNAL_SERVER_ERROR", "An unexpected server error occurred.");
        }
    }

    private static async Task WriteProblemAsync(HttpContext context, int statusCode, string errorCode, string detail)
    {
        if (context.Response.HasStarted) return;

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = errorCode,
            Detail = detail,
            Instance = context.Request.Path
        };
        problem.Extensions["errorCode"] = errorCode;
        problem.Extensions["traceId"] = context.TraceIdentifier;

        await context.Response.WriteAsJsonAsync(problem);
    }
}

public sealed class FactoryContextAuthorizationMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<FactoryContextAuthorizationMiddleware> _logger;

    public FactoryContextAuthorizationMiddleware(
        RequestDelegate next,
        ILogger<FactoryContextAuthorizationMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(
        HttpContext context,
        CurrentFactoryContext currentContext,
        IContextTokenService tokenService,
        IProvisioningRepository provisioningRepo,
        IAuditLogger auditLogger,
        IOptions<ContextAuthOptions> authOptions,
        IOptions<EnterpriseAuthOptions> enterpriseAuthOptions,
        IEnterpriseIdentityService enterpriseIdentityService,
        MheDbContext db)
    {
        var path = context.Request.Path.Value ?? string.Empty;

        // Public health, OpenAPI UI, open bootstrap metadata, and enterprise auth status/exchange entrypoints
        if (path.StartsWith("/health", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/swagger", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/v1/open/bootstrap", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/v1/auth/enterprise/status", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/v1/auth/enterprise/exchange", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        // Allow CORS preflight
        if (HttpMethods.IsOptions(context.Request.Method))
        {
            await _next(context);
            return;
        }

        // Admin bootstrap authentication path (strictly for initial factory setup/import/token provisioning)
        var isAdminEndpoint = path.StartsWith("/api/v1/admin", StringComparison.OrdinalIgnoreCase);
        var bootstrapHeader = context.Request.Headers["X-Admin-Bootstrap-Key"].FirstOrDefault();
        var configuredBootstrap = authOptions.Value.AdminBootstrapKey;
        if (isAdminEndpoint
            && !string.IsNullOrWhiteSpace(bootstrapHeader)
            && !string.IsNullOrWhiteSpace(configuredBootstrap)
            && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(bootstrapHeader),
                Encoding.UTF8.GetBytes(configuredBootstrap)))
        {
            currentContext.SetBootstrapAdmin();
            context.User = BuildPrincipal(Guid.Empty, ContextType.FactoryAdmin, null, null, "ADMIN_BOOTSTRAP", AdminRole.SuperAdmin);
            await _next(context);
            return;
        }

        // Extract Bearer token or SignalR ?access_token=
        var rawToken = ExtractToken(context);
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            if (!authOptions.Value.RequireAuthentication)
            {
                var proceeded = await TryResolveOpenAccessContextAsync(context, path, isAdminEndpoint, db, currentContext);
                if (!proceeded) return;
                await _next(context);
                return;
            }

            await WriteUnauthorizedAsync(context, "MISSING_FACTORY_CONTEXT_TOKEN", "A provisioned factory-context token is required.");
            return;
        }

        if (!tokenService.TryValidateSignature(rawToken, out var payload, out var failureReason) || payload is null)
        {
            if (enterpriseAuthOptions.Value.Enabled && rawToken.Count(c => c == '.') == 2)
            {
                await HandleEnterpriseOidcBearerAsync(
                    context,
                    rawToken,
                    isAdminEndpoint,
                    currentContext,
                    auditLogger,
                    enterpriseIdentityService);
                return;
            }

            if (!authOptions.Value.RequireAuthentication)
            {
                var proceeded = await TryResolveOpenAccessContextAsync(context, path, isAdminEndpoint, db, currentContext);
                if (!proceeded) return;
                await _next(context);
                return;
            }

            await WriteUnauthorizedAsync(context, failureReason, "Invalid or tampered factory-context token.");
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (payload.ExpiresAtUtc.HasValue && payload.ExpiresAtUtc.Value <= now)
        {
            await WriteUnauthorizedAsync(context, "CONTEXT_TOKEN_EXPIRED", "Provisioned factory-context token has expired.");
            return;
        }

        var tokenHash = tokenService.ComputeTokenHash(rawToken);
        var dbContextRecord = await provisioningRepo.GetActiveContextByTokenHashAsync(tokenHash, context.RequestAborted);
        if (dbContextRecord is null
            || dbContextRecord.IsRevoked
            || dbContextRecord.FactoryId != payload.FactoryId
            || (dbContextRecord.ExpiresAt.HasValue && dbContextRecord.ExpiresAt.Value <= now))
        {
            await WriteUnauthorizedAsync(context, "CONTEXT_REVOKED_OR_UNKNOWN", "Provisioned context is revoked, expired, or unrecognized.");
            return;
        }

        // Never trust client-supplied factoryId overrides in headers or query parameters
        var suppliedFactoryHeader = context.Request.Headers["X-Factory-Id"].FirstOrDefault();
        var suppliedFactoryQuery = context.Request.Query["factoryId"].FirstOrDefault();
        var suppliedRaw = suppliedFactoryHeader ?? suppliedFactoryQuery;
        if (!string.IsNullOrWhiteSpace(suppliedRaw)
            && (!Guid.TryParse(suppliedRaw, out var suppliedGuid) || suppliedGuid != payload.FactoryId))
        {
            _logger.LogWarning(
                "Cross-factory access attempt blocked. TokenFactoryId={TokenFactoryId}, Supplied={Supplied}",
                payload.FactoryId,
                suppliedRaw);

            await auditLogger.LogAsync(
                payload.FactoryId,
                payload.ContextType == ContextType.DriverPortal ? ActorType.DriverPortal : ActorType.UserPortal,
                payload.DeviceOrStationCode,
                "CROSS_FACTORY_ACCESS_DENIED",
                "FactoryContext",
                suppliedRaw,
                outcome: "FORBIDDEN",
                correlationId: context.TraceIdentifier);

            context.Response.StatusCode = 403;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = 403,
                Title = "CROSS_FACTORY_ACCESS_DENIED",
                Detail = "Client-supplied factory identifier does not match your authorized factory context."
            });
            return;
        }

        if (isAdminEndpoint && payload.ContextType != ContextType.FactoryAdmin)
        {
            context.Response.StatusCode = 403;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = 403,
                Title = "ADMIN_CONTEXT_REQUIRED",
                Detail = "Factory administration privileges are required."
            });
            return;
        }

        var effectiveAdminRole = payload.ContextType == ContextType.FactoryAdmin
            ? (dbContextRecord.AdminRole ?? payload.AdminRole ?? AdminRole.FactoryAdmin)
            : (AdminRole?)null;

        currentContext.SetAuthorized(
            payload.FactoryId,
            payload.ContextType,
            payload.ProvisionedContextId,
            payload.DriverId,
            payload.DeviceOrStationCode,
            effectiveAdminRole);

        context.User = BuildPrincipal(
            payload.FactoryId,
            payload.ContextType,
            payload.ProvisionedContextId,
            payload.DriverId,
            payload.DeviceOrStationCode,
            effectiveAdminRole);

        await _next(context);
    }

    private async Task HandleEnterpriseOidcBearerAsync(
        HttpContext context,
        string rawJwt,
        bool isAdminEndpoint,
        CurrentFactoryContext currentContext,
        IAuditLogger auditLogger,
        IEnterpriseIdentityService enterpriseIdentityService)
    {
        try
        {
            var resolved = await enterpriseIdentityService.ValidateExternalTokenAsync(rawJwt, context.RequestAborted);
            if (!EnumFormatExtensions.TryParseSnake<ContextType>(resolved.ContextType, out var contextType))
            {
                await WriteUnauthorizedAsync(context, "INVALID_CONTEXT_MAPPING", "Resolved enterprise context type is invalid.");
                return;
            }

            AdminRole? adminRole = null;
            if (!string.IsNullOrWhiteSpace(resolved.AdminRole)
                && EnumFormatExtensions.TryParseSnake<AdminRole>(resolved.AdminRole, out var parsedRole))
            {
                adminRole = parsedRole;
            }

            var suppliedFactoryHeader = context.Request.Headers["X-Factory-Id"].FirstOrDefault();
            var suppliedFactoryQuery = context.Request.Query["factoryId"].FirstOrDefault();
            var suppliedRaw = suppliedFactoryHeader ?? suppliedFactoryQuery;
            if (!string.IsNullOrWhiteSpace(suppliedRaw)
                && (!Guid.TryParse(suppliedRaw, out var suppliedGuid) || suppliedGuid != resolved.FactoryId))
            {
                await auditLogger.LogAsync(
                    resolved.FactoryId,
                    contextType == ContextType.FactoryAdmin ? ActorType.FactoryAdmin : ActorType.UserPortal,
                    resolved.ExternalSubject,
                    "CROSS_FACTORY_ACCESS_DENIED",
                    "EnterpriseOidcToken",
                    suppliedRaw,
                    outcome: "FORBIDDEN",
                    correlationId: context.TraceIdentifier);

                context.Response.StatusCode = 403;
                context.Response.ContentType = "application/problem+json";
                await context.Response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = 403,
                    Title = "CROSS_FACTORY_ACCESS_DENIED",
                    Detail = "Client-supplied factory identifier does not match your mapped enterprise factory."
                });
                return;
            }

            if (isAdminEndpoint && contextType != ContextType.FactoryAdmin)
            {
                context.Response.StatusCode = 403;
                context.Response.ContentType = "application/problem+json";
                await context.Response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = 403,
                    Title = "ADMIN_CONTEXT_REQUIRED",
                    Detail = "Factory administration privileges are required."
                });
                return;
            }

            var stationCode = $"OIDC:{resolved.ExternalSubject}";
            currentContext.SetAuthorized(
                resolved.FactoryId,
                contextType,
                Guid.Empty,
                resolved.DriverId,
                stationCode,
                adminRole);

            context.User = BuildPrincipal(
                resolved.FactoryId,
                contextType,
                null,
                resolved.DriverId,
                stationCode,
                adminRole);

            await _next(context);
        }
        catch (AppDomainException ex)
        {
            context.Response.StatusCode = ex.Error.HttpStatusCode;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = ex.Error.HttpStatusCode,
                Title = ex.Error.Code,
                Detail = ex.Error.Message
            });
        }
    }

    private static string? ExtractToken(HttpContext context)
    {
        var auth = context.Request.Headers.Authorization.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return auth["Bearer ".Length..].Trim();

        if (context.Request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase))
        {
            var qs = context.Request.Query["access_token"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(qs))
                return qs.Trim();
        }

        return null;
    }

    private static ClaimsPrincipal BuildPrincipal(
        Guid factoryId,
        ContextType contextType,
        Guid? provisionedContextId,
        Guid? driverId,
        string deviceCode,
        AdminRole? adminRole = null)
    {
        var claims = new List<Claim>
        {
            new("factory_id", factoryId.ToString()),
            new("context_type", contextType.ToString()),
            new("device_code", deviceCode)
        };
        if (provisionedContextId.HasValue)
            claims.Add(new("provisioned_context_id", provisionedContextId.Value.ToString()));
        if (driverId.HasValue)
            claims.Add(new("driver_id", driverId.Value.ToString()));
        if (adminRole.HasValue)
            claims.Add(new("admin_role", adminRole.Value.ToString()));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "ProvisionedFactoryContext"));
    }

    private static async Task<bool> TryResolveOpenAccessContextAsync(
        HttpContext context,
        string path,
        bool isAdminEndpoint,
        MheDbContext db,
        CurrentFactoryContext currentContext)
    {
        var roleHeader = context.Request.Headers["X-Portal-Role"].FirstOrDefault()
            ?? context.Request.Query["portalRole"].FirstOrDefault();

        var isHub = path.StartsWith("/hubs", StringComparison.OrdinalIgnoreCase);
        ContextType effectiveType;
        if (isAdminEndpoint || path.StartsWith("/hubs/tracking", StringComparison.OrdinalIgnoreCase) || string.Equals(roleHeader, "FACTORY_ADMIN", StringComparison.OrdinalIgnoreCase))
        {
            effectiveType = ContextType.FactoryAdmin;
        }
        else if (path.StartsWith("/api/v1/driver", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/hubs/driver", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/tracking/location", StringComparison.OrdinalIgnoreCase)
            || string.Equals(roleHeader, "DRIVER_PORTAL", StringComparison.OrdinalIgnoreCase))
        {
            effectiveType = ContextType.DriverPortal;
        }
        else
        {
            effectiveType = ContextType.UserPortal;
        }

        var rawFactoryId = context.Request.Headers["X-Factory-Id"].FirstOrDefault()
            ?? context.Request.Query["factoryId"].FirstOrDefault();

        Guid resolvedFactoryId = Guid.Empty;
        if (Guid.TryParse(rawFactoryId, out var requestedFactoryId) && requestedFactoryId != Guid.Empty)
        {
            var exists = await db.Factories
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(f => f.Id == requestedFactoryId && f.IsActive, context.RequestAborted);
            if (exists) resolvedFactoryId = requestedFactoryId;
        }

        if (resolvedFactoryId == Guid.Empty)
        {
            resolvedFactoryId = await db.Factories
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(f => f.IsActive)
                .OrderBy(f => f.CreatedAt)
                .Select(f => f.Id)
                .FirstOrDefaultAsync(context.RequestAborted);
        }

        if (effectiveType == ContextType.FactoryAdmin)
        {
            var isFactoryManagement = path.StartsWith("/api/v1/admin/factories", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/api/v1/admin/system", StringComparison.OrdinalIgnoreCase);

            if (isFactoryManagement || resolvedFactoryId == Guid.Empty)
            {
                currentContext.SetBootstrapAdmin();
                context.User = BuildPrincipal(resolvedFactoryId, ContextType.FactoryAdmin, null, null, "OPEN_ADMIN", AdminRole.SuperAdmin);
            }
            else
            {
                currentContext.SetAuthorized(resolvedFactoryId, ContextType.FactoryAdmin, null, null, "OPEN_ADMIN", AdminRole.SuperAdmin);
                context.User = BuildPrincipal(resolvedFactoryId, ContextType.FactoryAdmin, null, null, "OPEN_ADMIN", AdminRole.SuperAdmin);
            }
            return true;
        }

        if (resolvedFactoryId == Guid.Empty)
        {
            if (isHub) return true;
            await WriteNotFoundContextAsync(context, "NO_ACTIVE_FACTORY", "No active factory exists yet. Import factory data into the backend database first.");
            return false;
        }

        if (effectiveType == ContextType.DriverPortal)
        {
            var rawDriverId = context.Request.Headers["X-Driver-Id"].FirstOrDefault()
                ?? context.Request.Query["driverId"].FirstOrDefault();

            Guid resolvedDriverId = Guid.Empty;
            if (Guid.TryParse(rawDriverId, out var requestedDriverId) && requestedDriverId != Guid.Empty)
            {
                var belongs = await db.DriverAvailabilities
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(d => d.FactoryId == resolvedFactoryId && d.DriverId == requestedDriverId && d.Driver.IsActive, context.RequestAborted);
                if (belongs) resolvedDriverId = requestedDriverId;
            }

            if (resolvedDriverId == Guid.Empty)
            {
                resolvedDriverId = await db.DriverAvailabilities
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(d => d.FactoryId == resolvedFactoryId && d.Driver.IsActive)
                    .OrderBy(d => d.Driver.DriverCode)
                    .Select(d => d.DriverId)
                    .FirstOrDefaultAsync(context.RequestAborted);
            }

            if (resolvedDriverId == Guid.Empty)
            {
                if (isHub) return true;
                await WriteNotFoundContextAsync(context, "NO_ACTIVE_DRIVER", "No active driver is registered for this factory yet. Import driver records into the backend database first.");
                return false;
            }

            currentContext.SetAuthorized(resolvedFactoryId, ContextType.DriverPortal, null, resolvedDriverId, "OPEN_DRIVER_PORTAL");
            context.User = BuildPrincipal(resolvedFactoryId, ContextType.DriverPortal, null, resolvedDriverId, "OPEN_DRIVER_PORTAL");
            return true;
        }

        currentContext.SetAuthorized(resolvedFactoryId, ContextType.UserPortal, null, null, "OPEN_USER_PORTAL");
        context.User = BuildPrincipal(resolvedFactoryId, ContextType.UserPortal, null, null, "OPEN_USER_PORTAL");
        return true;
    }

    private static async Task WriteNotFoundContextAsync(HttpContext context, string code, string detail)
    {
        context.Response.StatusCode = 404;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = 404,
            Title = code,
            Detail = detail
        });
    }

    private static async Task WriteUnauthorizedAsync(HttpContext context, string code, string detail)
    {
        context.Response.StatusCode = 401;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = 401,
            Title = code,
            Detail = detail
        });
    }
}
