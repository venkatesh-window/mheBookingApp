using MHE.Application.Common;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Admin;

public sealed class AdminAccessGuard
{
    private readonly ICurrentFactoryContext _context;
    private readonly IAuditLogger _audit;

    public AdminAccessGuard(ICurrentFactoryContext context, IAuditLogger audit)
    {
        _context = context;
        _audit = audit;
    }

    public async Task<Guid> AuthorizeAndResolveFactoryAsync(
        Guid? requestedFactoryId,
        string operationName,
        CancellationToken ct,
        params AdminRole[] allowedRoles)
    {
        if (!_context.IsAuthenticated || _context.ContextType != ContextType.FactoryAdmin)
        {
            throw new AppDomainException("ADMIN_CONTEXT_REQUIRED", "Factory administrator credentials are required.", 403);
        }

        var role = _context.AdminRole ?? AdminRole.FactoryAdmin;
        if (allowedRoles.Length > 0 && !allowedRoles.Contains(role))
        {
            if (_context.HasFactoryScope)
            {
                await _audit.LogAsync(
                    _context.FactoryId,
                    ActorType.FactoryAdmin,
                    _context.DeviceOrStationCode ?? role.ToSnakeUpper(),
                    "ADMIN_ROLE_DENIED",
                    "AdminEndpoint",
                    operationName,
                    outcome: "FORBIDDEN",
                    metadata: new { role = role.ToSnakeUpper(), allowed = allowedRoles.Select(r => r.ToSnakeUpper()).ToArray() },
                    ct: ct);
            }

            throw new AppDomainException(
                "INSUFFICIENT_ADMIN_ROLE",
                $"Admin role '{role.ToSnakeUpper()}' is not permitted to perform '{operationName}'.",
                403);
        }

        if (_context.HasFactoryScope)
        {
            if (requestedFactoryId.HasValue && requestedFactoryId.Value != Guid.Empty && requestedFactoryId.Value != _context.FactoryId)
            {
                throw new AppDomainException("CROSS_FACTORY_ACCESS_DENIED", "Cannot access resources belonging to another factory.", 403);
            }
            return _context.FactoryId;
        }

        // Unscoped bootstrap / SUPER_ADMIN key path
        if (!requestedFactoryId.HasValue || requestedFactoryId.Value == Guid.Empty)
            throw new AppDomainException("FACTORY_ID_REQUIRED", "Query/route factoryId is required for unscoped Super Admin access.", 400);

        return requestedFactoryId.Value;
    }

    public async Task EnsureSuperAdminOrFactoryAdminAsync(Guid? targetFactoryId, string operationName, CancellationToken ct)
    {
        _ = await AuthorizeAndResolveFactoryAsync(
            targetFactoryId,
            operationName,
            ct,
            AdminRole.SuperAdmin,
            AdminRole.FactoryAdmin);
    }

    public async Task EnsureRoleOnlyAsync(string operationName, CancellationToken ct, params AdminRole[] allowedRoles)
    {
        if (!_context.IsAuthenticated || _context.ContextType != ContextType.FactoryAdmin)
            throw new AppDomainException("ADMIN_CONTEXT_REQUIRED", "Factory administrator credentials are required.", 403);

        var role = _context.AdminRole ?? AdminRole.FactoryAdmin;
        if (allowedRoles.Length > 0 && !allowedRoles.Contains(role))
        {
            if (_context.HasFactoryScope)
            {
                await _audit.LogAsync(
                    _context.FactoryId,
                    ActorType.FactoryAdmin,
                    _context.DeviceOrStationCode ?? role.ToSnakeUpper(),
                    "ADMIN_ROLE_DENIED",
                    "AdminEndpoint",
                    operationName,
                    outcome: "FORBIDDEN",
                    metadata: new { role = role.ToSnakeUpper() },
                    ct: ct);
            }

            throw new AppDomainException(
                "INSUFFICIENT_ADMIN_ROLE",
                $"Admin role '{role.ToSnakeUpper()}' is not permitted to perform '{operationName}'.",
                403);
        }
    }

    public string CurrentActorLabel =>
        $"{(_context.AdminRole ?? AdminRole.FactoryAdmin).ToSnakeUpper()}:{_context.DeviceOrStationCode ?? "ADMIN"}";
}
