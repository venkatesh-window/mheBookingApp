using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MHE.Application.Common;
using MHE.Application.Modules.Factories;
using MHE.Application.Modules.Integrations;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;
using MHE.Infrastructure.Security;

namespace MHE.Infrastructure.Integrations;

public sealed class OidcExternalIdentityService : IEnterpriseIdentityService
{
    private readonly IOptions<EnterpriseAuthOptions> _authOptions;
    private readonly IOptions<ContextAuthOptions> _contextOptions;
    private readonly MheDbContext _db;
    private readonly IProvisioningRepository _provisioningRepo;
    private readonly IContextTokenService _contextTokenService;
    private readonly IMemoryCache _cache;
    private readonly HttpClient _httpClient;
    private readonly IHostEnvironment _env;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;
    private readonly ILogger<OidcExternalIdentityService> _logger;
    private readonly JsonWebTokenHandler _jwtHandler = new();

    public OidcExternalIdentityService(
        IOptions<EnterpriseAuthOptions> authOptions,
        IOptions<ContextAuthOptions> contextOptions,
        MheDbContext db,
        IProvisioningRepository provisioningRepo,
        IContextTokenService contextTokenService,
        IMemoryCache cache,
        HttpClient httpClient,
        IHostEnvironment env,
        IClock clock,
        IAuditLogger audit,
        ILogger<OidcExternalIdentityService> logger)
    {
        _authOptions = authOptions;
        _contextOptions = contextOptions;
        _db = db;
        _provisioningRepo = provisioningRepo;
        _contextTokenService = contextTokenService;
        _cache = cache;
        _httpClient = httpClient;
        _env = env;
        _clock = clock;
        _audit = audit;
        _logger = logger;
    }

    public EnterpriseAuthStatusDto GetStatus()
    {
        var cfg = _authOptions.Value;
        return new EnterpriseAuthStatusDto(
            cfg.Enabled,
            cfg.PreserveNoLoginPortals,
            cfg.ProviderName,
            string.IsNullOrWhiteSpace(cfg.Authority) ? string.Empty : cfg.Authority,
            string.IsNullOrWhiteSpace(cfg.Audience) ? string.Empty : cfg.Audience,
            !string.IsNullOrWhiteSpace(cfg.JwksUri) || !string.IsNullOrWhiteSpace(cfg.Authority),
            new Dictionary<string, string>(cfg.RoleMappings, StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(cfg.FactoryCodeMappings, StringComparer.OrdinalIgnoreCase));
    }

    public async Task<EnterpriseResolvedIdentityDto> ValidateExternalTokenAsync(
        string rawJwt,
        CancellationToken ct = default)
    {
        var cfg = _authOptions.Value;
        if (!cfg.Enabled)
        {
            throw new AppDomainException(
                "ENTERPRISE_OIDC_DISABLED",
                "Enterprise OIDC/OAuth2 authentication is currently disabled on this deployment.",
                403);
        }

        if (string.IsNullOrWhiteSpace(rawJwt))
            throw new AppDomainException("MISSING_ENTERPRISE_TOKEN", "Enterprise bearer token is required.", 401);

        var parameters = await BuildValidationParametersAsync(cfg, ct);
        var result = await _jwtHandler.ValidateTokenAsync(rawJwt, parameters);
        if (!result.IsValid || result.ClaimsIdentity is null)
        {
            var reason = result.Exception?.Message ?? "Invalid external JWT token.";
            _logger.LogWarning("Enterprise OIDC token validation failed: {Reason}", reason);
            throw new AppDomainException("INVALID_ENTERPRISE_TOKEN", $"Enterprise token rejected: {reason}", 401);
        }

        var identity = result.ClaimsIdentity;
        var subject = ReadFirstClaim(identity, cfg.SubjectClaim, "sub", ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(subject))
            throw new AppDomainException("MISSING_ENTERPRISE_SUBJECT", "Enterprise token does not contain a subject claim.", 401);

        var externalPlantCode = ReadFirstClaim(identity, cfg.FactoryCodeClaim, "plant_code", "factory_code");
        var roles = ReadRoleValues(identity, cfg.RoleClaim);
        var driverCode = ReadFirstClaim(identity, cfg.DriverCodeClaim, "driver_code");
        var email = ReadFirstClaim(identity, cfg.EmailClaim, "email", ClaimTypes.Email);
        var displayName = ReadFirstClaim(identity, cfg.DisplayNameClaim, "name", ClaimTypes.Name) ?? subject;
        var department = ReadFirstClaim(identity, cfg.DepartmentClaim, "department");

        var resolved = await ResolveClaimsAgainstDatabaseAsync(
            cfg,
            subject,
            externalPlantCode,
            roles,
            driverCode,
            email,
            displayName,
            department,
            ct);

        var existingMapping = await _db.ExternalIdentityMappings
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                m => m.FactoryId == resolved.FactoryId
                     && m.ProviderName == cfg.ProviderName
                     && m.ExternalSubject == subject,
                ct);

        if (existingMapping is not null && !existingMapping.IsActive)
        {
            await _audit.LogAsync(
                resolved.FactoryId,
                ActorType.FactoryAdmin,
                subject,
                "ENTERPRISE_IDENTITY_DISABLED_REJECTED",
                "ExternalIdentityMapping",
                existingMapping.Id.ToString(),
                outcome: "FORBIDDEN",
                ct: ct);

            throw new AppDomainException(
                "ENTERPRISE_IDENTITY_DISABLED",
                "This enterprise identity has been deactivated by employee directory sync.",
                403);
        }

        return resolved;
    }

    public async Task<EnterpriseTokenExchangeResponseDto> ExchangeExternalTokenAsync(
        string rawJwt,
        string? deviceOrStationCode,
        CancellationToken ct = default)
    {
        var cfg = _authOptions.Value;
        var identity = await ValidateExternalTokenAsync(rawJwt, ct);
        var now = _clock.UtcNow;

        if (!EnumFormatExtensions.TryParseSnake<ContextType>(identity.ContextType, out var contextType))
            throw new AppDomainException("INVALID_CONTEXT_MAPPING", "Resolved context type is invalid.", 403);

        AdminRole? adminRole = null;
        if (!string.IsNullOrWhiteSpace(identity.AdminRole)
            && EnumFormatExtensions.TryParseSnake<AdminRole>(identity.AdminRole, out var parsedRole))
        {
            adminRole = parsedRole;
        }

        var mapping = await _db.ExternalIdentityMappings
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                m => m.FactoryId == identity.FactoryId
                     && m.ProviderName == cfg.ProviderName
                     && m.ExternalSubject == identity.ExternalSubject,
                ct);

        if (mapping is null)
        {
            mapping = new ExternalIdentityMapping
            {
                FactoryId = identity.FactoryId,
                ProviderName = cfg.ProviderName,
                ExternalSubject = identity.ExternalSubject,
                ExternalEmail = identity.Email,
                DisplayName = identity.DisplayName,
                ExternalRole = identity.AdminRole ?? identity.ContextType,
                MappedContextType = contextType,
                MappedAdminRole = adminRole,
                MappedDriverId = identity.DriverId,
                DepartmentCode = identity.DepartmentCode,
                IsActive = true,
                LastAuthenticatedAt = now,
                CreatedAt = now,
                UpdatedAt = now
            };
            _db.ExternalIdentityMappings.Add(mapping);
        }
        else
        {
            mapping.ExternalEmail = identity.Email;
            mapping.DisplayName = identity.DisplayName;
            mapping.MappedContextType = contextType;
            mapping.MappedAdminRole = adminRole;
            mapping.MappedDriverId = identity.DriverId;
            mapping.DepartmentCode = identity.DepartmentCode;
            mapping.LastAuthenticatedAt = now;
            mapping.UpdatedAt = now;
        }

        var contextId = Guid.NewGuid();
        var stationCode = string.IsNullOrWhiteSpace(deviceOrStationCode)
            ? $"OIDC:{identity.ExternalSubject}"
            : deviceOrStationCode.Trim();
        var expiresAt = now.AddHours(Math.Clamp(cfg.ExchangeTokenHours, 1, 72));

        var payload = new TokenPayload(
            contextId,
            identity.FactoryId,
            contextType,
            identity.DriverId,
            stationCode,
            _contextOptions.Value.KeyId,
            now,
            expiresAt,
            adminRole);

        var signedToken = _contextTokenService.IssueSignedToken(payload);
        var tokenHash = _contextTokenService.ComputeTokenHash(signedToken);

        await _provisioningRepo.AddContextAsync(new ProvisionedContext
        {
            Id = contextId,
            FactoryId = identity.FactoryId,
            ContextType = contextType,
            AdminRole = adminRole,
            DriverId = identity.DriverId,
            DeviceOrStationCode = stationCode,
            TokenKeyId = _contextOptions.Value.KeyId,
            TokenHash = tokenHash,
            IsRevoked = false,
            ExpiresAt = expiresAt,
            CreatedAt = now
        }, ct);

        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync(
            identity.FactoryId,
            contextType == ContextType.DriverPortal ? ActorType.DriverPortal
                : contextType == ContextType.FactoryAdmin ? ActorType.FactoryAdmin
                : ActorType.UserPortal,
            identity.ExternalSubject,
            "ENTERPRISE_OIDC_EXCHANGE",
            "ProvisionedContext",
            contextId.ToString(),
            metadata: new
            {
                provider = cfg.ProviderName,
                contextType = contextType.ToSnakeUpper(),
                adminRole = adminRole?.ToSnakeUpper(),
                identity.DriverId
            },
            ct: ct);

        return new EnterpriseTokenExchangeResponseDto(contextId, signedToken, expiresAt, identity);
    }

    public async Task<ClaimMappingPreviewResultDto> PreviewClaimMappingAsync(
        ClaimMappingPreviewRequestDto request,
        CancellationToken ct = default)
    {
        var cfg = _authOptions.Value;
        try
        {
            var mapped = await ResolveClaimsAgainstDatabaseAsync(
                cfg,
                "PREVIEW",
                request.ExternalPlantCode,
                string.IsNullOrWhiteSpace(request.ExternalRole) ? Array.Empty<string>() : new[] { request.ExternalRole },
                request.DriverCode,
                null,
                "Preview",
                null,
                ct);

            return new ClaimMappingPreviewResultDto(
                true,
                mapped.ContextType,
                mapped.AdminRole,
                mapped.FactoryCode,
                mapped.FactoryId,
                mapped.DriverId,
                "Claim mapping resolves to a valid authorized factory context.");
        }
        catch (AppDomainException ex)
        {
            return new ClaimMappingPreviewResultDto(false, null, null, null, null, null, ex.Message);
        }
    }

    public async Task RevokeEnterpriseSessionAsync(Guid provisionedContextId, CancellationToken ct = default)
    {
        var record = await _provisioningRepo.GetContextByIdAsync(provisionedContextId, ct)
            ?? throw new AppDomainException("CONTEXT_NOT_FOUND", "Session context was not found.", 404);

        await _provisioningRepo.RevokeContextAsync(record.FactoryId, record.Id, ct);
        await _audit.LogAsync(
            record.FactoryId,
            record.ContextType == ContextType.FactoryAdmin ? ActorType.FactoryAdmin : ActorType.UserPortal,
            record.DeviceOrStationCode,
            "ENTERPRISE_SESSION_REVOKED",
            "ProvisionedContext",
            record.Id.ToString(),
            ct: ct);
    }

    private async Task<EnterpriseResolvedIdentityDto> ResolveClaimsAgainstDatabaseAsync(
        EnterpriseAuthOptions cfg,
        string subject,
        string? externalPlantCode,
        IReadOnlyList<string> externalRoles,
        string? driverCode,
        string? email,
        string? displayName,
        string? department,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(externalPlantCode))
            throw new AppDomainException("MISSING_PLANT_CLAIM", $"Enterprise token is missing plant claim '{cfg.FactoryCodeClaim}'.", 403);

        var normalizedPlant = externalPlantCode.Trim();
        var internalFactoryCode = (cfg.FactoryCodeMappings.TryGetValue(normalizedPlant, out var mappedCode)
            ? mappedCode
            : normalizedPlant).Trim().ToUpperInvariant();

        var factory = await _db.Factories
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Code == internalFactoryCode && f.IsActive, ct);

        if (factory is null)
        {
            throw new AppDomainException(
                "UNMAPPED_FACTORY_CODE",
                $"External plant code '{externalPlantCode}' is not mapped to an active factory.",
                403);
        }

        string? mappedTarget = null;
        foreach (var rawRole in externalRoles)
        {
            if (cfg.RoleMappings.TryGetValue(rawRole, out var candidate))
            {
                mappedTarget = candidate;
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(mappedTarget))
        {
            throw new AppDomainException(
                "UNMAPPED_ENTERPRISE_ROLE",
                $"External roles [{string.Join(", ", externalRoles)}] do not map to an authorized MHE role.",
                403);
        }

        var normalizedTarget = mappedTarget.Trim().ToUpperInvariant();
        ContextType contextType;
        AdminRole? adminRole = null;
        Guid? driverId = null;

        if (normalizedTarget == "USER_PORTAL")
        {
            contextType = ContextType.UserPortal;
        }
        else if (normalizedTarget == "DRIVER_PORTAL")
        {
            contextType = ContextType.DriverPortal;
            if (string.IsNullOrWhiteSpace(driverCode))
                throw new AppDomainException("MISSING_DRIVER_CLAIM", "Driver portal access requires a valid driver_code claim.", 403);

            var driver = await _db.Drivers
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.DriverCode == driverCode.Trim() && d.IsActive, ct);

            if (driver is null)
                throw new AppDomainException("UNMAPPED_ENTERPRISE_DRIVER", $"Driver '{driverCode}' does not exist or is inactive.", 403);

            var assigned = await _db.DriverFactoryAssignments
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(a => a.FactoryId == factory.Id && a.DriverId == driver.Id && a.IsActive, ct);

            if (!assigned)
                throw new AppDomainException("DRIVER_NOT_ASSIGNED_TO_FACTORY", $"Driver '{driverCode}' is not assigned to factory '{factory.Code}'.", 403);

            driverId = driver.Id;
        }
        else if (EnumFormatExtensions.TryParseSnake<AdminRole>(normalizedTarget, out var parsedAdminRole))
        {
            contextType = ContextType.FactoryAdmin;
            adminRole = parsedAdminRole;
        }
        else
        {
            throw new AppDomainException("INVALID_ROLE_MAPPING", $"Configured internal role mapping '{mappedTarget}' is unknown.", 403);
        }

        return new EnterpriseResolvedIdentityDto(
            subject,
            cfg.ProviderName,
            factory.Id,
            factory.Code,
            contextType.ToSnakeUpper(),
            adminRole?.ToSnakeUpper(),
            driverId,
            displayName,
            email,
            department);
    }

    private async Task<TokenValidationParameters> BuildValidationParametersAsync(
        EnterpriseAuthOptions cfg,
        CancellationToken ct)
    {
        var keys = new List<SecurityKey>();

        if (cfg.AllowHs256TestKey)
        {
            if (_env.IsProduction())
            {
                throw new InvalidOperationException("AllowHs256TestKey is strictly forbidden in Production.");
            }

            if (!string.IsNullOrWhiteSpace(cfg.TestSigningSecret))
            {
                keys.Add(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(cfg.TestSigningSecret)));
            }
        }

        var jwksKeys = await GetJwksKeysIfConfiguredAsync(cfg, ct);
        keys.AddRange(jwksKeys);

        if (keys.Count == 0)
        {
            throw new AppDomainException(
                "OIDC_SIGNING_KEYS_UNAVAILABLE",
                "No OIDC JWKS keys or signing configuration is available.",
                503);
        }

        return new TokenValidationParameters
        {
            ValidateIssuer = !string.IsNullOrWhiteSpace(cfg.Issuer),
            ValidIssuer = cfg.Issuer,
            ValidateAudience = !string.IsNullOrWhiteSpace(cfg.Audience),
            ValidAudience = cfg.Audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(Math.Clamp(cfg.ClockSkewSeconds, 0, 300)),
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = keys
        };
    }

    private async Task<IList<SecurityKey>> GetJwksKeysIfConfiguredAsync(EnterpriseAuthOptions cfg, CancellationToken ct)
    {
        var jwksUri = cfg.JwksUri;
        if (string.IsNullOrWhiteSpace(jwksUri) && !string.IsNullOrWhiteSpace(cfg.Authority))
        {
            var authorityBase = cfg.Authority.TrimEnd('/');
            var discoveryUrl = $"{authorityBase}/.well-known/openid-configuration";
            try
            {
                var doc = await _httpClient.GetStringAsync(discoveryUrl, ct);
                using var json = JsonDocument.Parse(doc);
                if (json.RootElement.TryGetProperty("jwks_uri", out var prop))
                {
                    jwksUri = prop.GetString() ?? string.Empty;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load OIDC discovery metadata from {Url}.", discoveryUrl);
            }
        }

        if (string.IsNullOrWhiteSpace(jwksUri))
            return Array.Empty<SecurityKey>();

        var cacheKey = $"oidc:jwks:{jwksUri}";
        if (_cache.TryGetValue<IList<SecurityKey>>(cacheKey, out var cached) && cached is not null)
            return cached;

        var jwksJson = await _httpClient.GetStringAsync(jwksUri, ct);
        var jwks = new JsonWebKeySet(jwksJson);
        var signingKeys = jwks.GetSigningKeys();
        _cache.Set(cacheKey, signingKeys, TimeSpan.FromMinutes(15));
        return signingKeys;
    }

    private static string? ReadFirstClaim(ClaimsIdentity identity, params string[] names)
    {
        foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            var val = identity.FindFirst(name)?.Value;
            if (!string.IsNullOrWhiteSpace(val))
                return val;
        }
        return null;
    }

    private static IReadOnlyList<string> ReadRoleValues(ClaimsIdentity identity, string configuredClaim)
    {
        var roles = new List<string>();
        foreach (var claim in identity.Claims.Where(c =>
            string.Equals(c.Type, configuredClaim, StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.Type, "roles", StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.Type, "role", StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.Type, ClaimTypes.Role, StringComparison.OrdinalIgnoreCase)))
        {
            var raw = claim.Value?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            if (raw.StartsWith("["))
            {
                try
                {
                    var arr = JsonSerializer.Deserialize<string[]>(raw);
                    if (arr is not null)
                        roles.AddRange(arr.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()));
                    continue;
                }
                catch { /* fall back to literal */ }
            }

            roles.Add(raw);
        }
        return roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
