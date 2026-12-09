using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MHE.Application.Modules.Integrations;
using MHE.Domain.Enums;

namespace MHE.Infrastructure.Integrations.Sandbox;

/// <summary>
/// SANDBOX / TEST-ONLY adapters clearly isolated from production builds/environments.
/// Throws immediately if instantiated or configured in Production.
/// </summary>
public static class SandboxEnvironmentGuard
{
    public static void EnsureNonProduction(IHostEnvironment env, string adapterName)
    {
        if (env.IsProduction())
        {
            throw new InvalidOperationException(
                $"SANDBOX_ADAPTER_FORBIDDEN_IN_PRODUCTION: '{adapterName}' cannot be activated in Production environment.");
        }
    }
}

public sealed class SandboxEmployeeDirectoryAdapter : IEmployeeDirectoryAdapter
{
    private readonly IOptions<EnterpriseIntegrationsOptions> _options;

    public SandboxEmployeeDirectoryAdapter(IOptions<EnterpriseIntegrationsOptions> options, IHostEnvironment env)
    {
        SandboxEnvironmentGuard.EnsureNonProduction(env, nameof(SandboxEmployeeDirectoryAdapter));
        _options = options;
    }

    public EnterpriseProviderMode Mode => _options.Value.EmployeeDirectory.Mode;
    public string ProviderName => "SANDBOX_MOCK_EMPLOYEE_DIRECTORY";

    public Task<IReadOnlyList<ExternalEmployeeRecord>> FetchEmployeesAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default)
    {
        IReadOnlyList<ExternalEmployeeRecord> rows = new[]
        {
            new ExternalEmployeeRecord(
                $"sandbox-emp-{factoryCode.ToLowerInvariant()}-01",
                factoryCode,
                "Sandbox Line Coordinator",
                $"coordinator.{factoryCode.ToLowerInvariant()}@sandbox.local",
                "CAT_EMPLOYEE",
                "ASSEMBLY",
                $"SB-{factoryCode}-001",
                true,
                DateTimeOffset.UtcNow),
            new ExternalEmployeeRecord(
                $"sandbox-ops-{factoryCode.ToLowerInvariant()}-01",
                factoryCode,
                "Sandbox Dispatch Supervisor",
                $"dispatch.{factoryCode.ToLowerInvariant()}@sandbox.local",
                "CAT_DISPATCH_OPERATOR",
                "LOGISTICS",
                $"SB-{factoryCode}-002",
                true,
                DateTimeOffset.UtcNow)
        };
        return Task.FromResult(rows);
    }
}

public sealed class SandboxDriverRosterAdapter : IDriverRosterAdapter
{
    private readonly IOptions<EnterpriseIntegrationsOptions> _options;

    public SandboxDriverRosterAdapter(IOptions<EnterpriseIntegrationsOptions> options, IHostEnvironment env)
    {
        SandboxEnvironmentGuard.EnsureNonProduction(env, nameof(SandboxDriverRosterAdapter));
        _options = options;
    }

    public EnterpriseProviderMode Mode => _options.Value.DriverRoster.Mode;
    public string ProviderName => "SANDBOX_MOCK_DRIVER_ROSTER";

    public Task<IReadOnlyList<ExternalDriverRecord>> FetchDriversAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        IReadOnlyList<ExternalDriverRecord> rows = new[]
        {
            new ExternalDriverRecord(
                "DRV-SB-101",
                factoryCode,
                "Sandbox Qualified Driver",
                "SB-BADGE-101",
                true,
                true,
                new[]
                {
                    new ExternalDriverCertificationRecord("FORKLIFT_5T", "SANDBOX-CERT-FL5T", now.AddMonths(-2), now.AddYears(1), true)
                },
                now)
        };
        return Task.FromResult(rows);
    }
}

public sealed class SandboxMheInventoryAdapter : IMheInventoryAdapter
{
    private readonly IOptions<EnterpriseIntegrationsOptions> _options;

    public SandboxMheInventoryAdapter(IOptions<EnterpriseIntegrationsOptions> options, IHostEnvironment env)
    {
        SandboxEnvironmentGuard.EnsureNonProduction(env, nameof(SandboxMheInventoryAdapter));
        _options = options;
    }

    public EnterpriseProviderMode Mode => _options.Value.MheInventory.Mode;
    public string ProviderName => "SANDBOX_MOCK_MHE_INVENTORY";

    public Task<IReadOnlyList<ExternalMheAssetRecord>> FetchAssetsAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default)
    {
        IReadOnlyList<ExternalMheAssetRecord> rows = new[]
        {
            new ExternalMheAssetRecord(
                "MHE-SB-01",
                factoryCode,
                "FORKLIFT_5T",
                5000m,
                null,
                MheOperationalStatus.Operational,
                false,
                DateTimeOffset.UtcNow)
        };
        return Task.FromResult(rows);
    }
}

public sealed class SandboxMaintenanceSystemAdapter : IMaintenanceSystemAdapter
{
    private readonly IOptions<EnterpriseIntegrationsOptions> _options;

    public SandboxMaintenanceSystemAdapter(IOptions<EnterpriseIntegrationsOptions> options, IHostEnvironment env)
    {
        SandboxEnvironmentGuard.EnsureNonProduction(env, nameof(SandboxMaintenanceSystemAdapter));
        _options = options;
    }

    public EnterpriseProviderMode Mode => _options.Value.Maintenance.Mode;
    public string ProviderName => "SANDBOX_MOCK_MAINTENANCE";

    public Task<IReadOnlyList<ExternalMaintenanceEventRecord>> FetchMaintenanceEventsAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default)
    {
        IReadOnlyList<ExternalMaintenanceEventRecord> rows = Array.Empty<ExternalMaintenanceEventRecord>();
        return Task.FromResult(rows);
    }
}

public sealed class SandboxNotificationDeliveryChannel : INotificationDeliveryChannel
{
    private readonly IOptions<EnterpriseIntegrationsOptions> _options;
    private readonly ILogger<SandboxNotificationDeliveryChannel> _logger;

    public SandboxNotificationDeliveryChannel(
        IOptions<EnterpriseIntegrationsOptions> options,
        IHostEnvironment env,
        NotificationChannelType channelType,
        ILogger<SandboxNotificationDeliveryChannel> logger)
    {
        SandboxEnvironmentGuard.EnsureNonProduction(env, nameof(SandboxNotificationDeliveryChannel));
        _options = options;
        ChannelType = channelType;
        _logger = logger;
    }

    public NotificationChannelType ChannelType { get; }
    public EnterpriseProviderMode Mode => _options.Value.Notifications.Mode;
    public string ProviderName => $"SANDBOX_MOCK_{ChannelType.ToSnakeUpper()}";
    public bool IsEnabled => _options.Value.Notifications.Mode == EnterpriseProviderMode.SandboxMock;

    public Task SendAsync(
        NotificationChannelType channel,
        string recipient,
        string subject,
        string body,
        NotificationDispatchRequest request,
        CancellationToken ct = default)
    {
        _logger.LogInformation(
            "[SANDBOX NOTIFICATION] Channel={Channel} Recipient={Recipient} Subject={Subject}",
            channel, recipient, subject);
        return Task.CompletedTask;
    }
}
