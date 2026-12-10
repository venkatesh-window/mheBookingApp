using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MHE.Application.Common;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Analytics;
using MHE.Application.Modules.Assignment;
using MHE.Application.Modules.Bookings;
using MHE.Application.Modules.Dispatch;
using MHE.Application.Modules.Drivers;
using MHE.Application.Modules.Factories;
using MHE.Application.Modules.Imports;
using MHE.Application.Modules.Integrations;
using MHE.Application.Modules.Mhe;
using MHE.Application.Modules.Routing;
using MHE.Application.Modules.Tracking;
using MHE.Application.Modules.Validation;
using MHE.Application.Modules.Verification;
using MHE.Domain.Enums;
using MHE.Domain.Routing;
using MHE.Domain.Tracking;
using MHE.Infrastructure.BackgroundJobs;
using MHE.Infrastructure.Integrations;
using MHE.Infrastructure.Integrations.Sandbox;
using MHE.Infrastructure.Persistence;
using MHE.Infrastructure.Repositories;
using MHE.Infrastructure.Security;

namespace MHE.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddMheInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool registerBackgroundWorkers = true)
    {
        services.Configure<ContextAuthOptions>(opts =>
        {
            var sec = configuration.GetSection(ContextAuthOptions.SectionName);
            opts.SigningKey = sec[nameof(ContextAuthOptions.SigningKey)] ?? string.Empty;
            opts.KeyId = sec[nameof(ContextAuthOptions.KeyId)] ?? "mhe-ctx-v1";
            opts.AdminBootstrapKey = sec[nameof(ContextAuthOptions.AdminBootstrapKey)] ?? string.Empty;
            if (int.TryParse(sec[nameof(ContextAuthOptions.DefaultTokenHours)], out var hours))
                opts.DefaultTokenHours = hours;
            if (bool.TryParse(sec[nameof(ContextAuthOptions.RequireAuthentication)], out var requireAuth))
                opts.RequireAuthentication = requireAuth;
        });
        services.AddOptions<DispatchOptions>()
            .Configure<IConfiguration>((opts, cfg) =>
            {
                var sec = cfg.GetSection(DispatchOptions.SectionName);
                if (bool.TryParse(sec[nameof(DispatchOptions.UnlimitedSearchUntilAccepted)], out var unlimited))
                    opts.UnlimitedSearchUntilAccepted = unlimited;
            });
        services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DispatchOptions>>().Value);

        services.AddOptions<ContextAuthOptions>()
            .Configure<IConfiguration>((opts, cfg) =>
            {
                var sec = cfg.GetSection(ContextAuthOptions.SectionName);
                if (!string.IsNullOrWhiteSpace(sec[nameof(ContextAuthOptions.SigningKey)]))
                    opts.SigningKey = sec[nameof(ContextAuthOptions.SigningKey)]!;
                if (!string.IsNullOrWhiteSpace(sec[nameof(ContextAuthOptions.KeyId)]))
                    opts.KeyId = sec[nameof(ContextAuthOptions.KeyId)]!;
                if (!string.IsNullOrWhiteSpace(sec[nameof(ContextAuthOptions.AdminBootstrapKey)]))
                    opts.AdminBootstrapKey = sec[nameof(ContextAuthOptions.AdminBootstrapKey)]!;
                if (bool.TryParse(sec[nameof(ContextAuthOptions.RequireAuthentication)], out var requireAuth))
                    opts.RequireAuthentication = requireAuth;
            });

        services.AddOptions<TrackingOptions>()
            .Configure<IConfiguration>((opts, cfg) =>
            {
                var sec = cfg.GetSection(TrackingOptions.SectionName);
                if (double.TryParse(sec[nameof(TrackingOptions.MinBroadcastIntervalSeconds)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var minB))
                    opts.MinBroadcastIntervalSeconds = minB;
                if (double.TryParse(sec[nameof(TrackingOptions.RouteDeviationCooldownSeconds)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cooldown))
                    opts.RouteDeviationCooldownSeconds = cooldown;
                if (double.TryParse(sec[nameof(TrackingOptions.MaxAccuracyForDeviationMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var maxAccDev))
                    opts.MaxAccuracyForDeviationMeters = maxAccDev;
                if (double.TryParse(sec[nameof(TrackingOptions.MaxAcceptedAccuracyMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var maxAcc))
                    opts.MaxAcceptedAccuracyMeters = maxAcc;
                if (double.TryParse(sec[nameof(TrackingOptions.PoorAccuracyWarningMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var poorWarn))
                    opts.PoorAccuracyWarningMeters = poorWarn;
                if (double.TryParse(sec[nameof(TrackingOptions.UnreliableAccuracyCutoffMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var unreliable))
                    opts.UnreliableAccuracyCutoffMeters = unreliable;
                if (double.TryParse(sec[nameof(TrackingOptions.ArrivalProximityMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var arrProx))
                    opts.ArrivalProximityMeters = arrProx;
                if (int.TryParse(sec[nameof(TrackingOptions.LocationRetentionDays)], out var retDays))
                    opts.LocationRetentionDays = retDays;
                if (bool.TryParse(sec[nameof(TrackingOptions.EnableKalmanFilter)], out var enableKf))
                    opts.EnableKalmanFilter = enableKf;
                if (bool.TryParse(sec[nameof(TrackingOptions.EnableHmmViterbiMapMatching)], out var enableHmm))
                    opts.EnableHmmViterbiMapMatching = enableHmm;
                if (double.TryParse(sec[nameof(TrackingOptions.KalmanProcessNoiseAccelMps2)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var kfQ))
                    opts.KalmanProcessNoiseAccelMps2 = kfQ;
                if (double.TryParse(sec[nameof(TrackingOptions.KalmanMinMeasurementStdMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var kfMinR))
                    opts.KalmanMinMeasurementStdMeters = kfMinR;
                if (double.TryParse(sec[nameof(TrackingOptions.KalmanMaxMeasurementStdMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var kfMaxR))
                    opts.KalmanMaxMeasurementStdMeters = kfMaxR;
                if (double.TryParse(sec[nameof(TrackingOptions.KalmanResetTimeoutSeconds)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var kfReset))
                    opts.KalmanResetTimeoutSeconds = kfReset;
                if (double.TryParse(sec[nameof(TrackingOptions.HmmCandidateRadiusMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hmmCand))
                    opts.HmmCandidateRadiusMeters = hmmCand;
                if (double.TryParse(sec[nameof(TrackingOptions.HmmMaxSnapDistanceMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hmmMax))
                    opts.HmmMaxSnapDistanceMeters = hmmMax;
                if (double.TryParse(sec[nameof(TrackingOptions.HmmSigmaZMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hmmSigma))
                    opts.HmmSigmaZMeters = hmmSigma;
                if (double.TryParse(sec[nameof(TrackingOptions.HmmBetaMeters)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hmmBeta))
                    opts.HmmBetaMeters = hmmBeta;
                if (int.TryParse(sec[nameof(TrackingOptions.HmmViterbiWindowSize)], out var hmmWin))
                    opts.HmmViterbiWindowSize = hmmWin;
                if (double.TryParse(sec[nameof(TrackingOptions.HmmLowConfidenceThreshold)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hmmLow))
                    opts.HmmLowConfidenceThreshold = hmmLow;
            });
        services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<TrackingOptions>>().Value);

        services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            var requireAuth = !bool.TryParse(
                cfg[$"{ContextAuthOptions.SectionName}:{nameof(ContextAuthOptions.RequireAuthentication)}"],
                out var parsedRequireAuth) || parsedRequireAuth;
            var pepper = cfg["Otp:Pepper"];
            if (string.IsNullOrWhiteSpace(pepper))
            {
                var signingKey = cfg[$"{ContextAuthOptions.SectionName}:{nameof(ContextAuthOptions.SigningKey)}"];
                if (!string.IsNullOrWhiteSpace(signingKey))
                {
                    pepper = signingKey;
                }
                else if (!requireAuth)
                {
                    pepper = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                }
                else
                {
                    throw new InvalidOperationException("Otp:Pepper or ContextAuth:SigningKey must be configured.");
                }
            }
            return new OtpSecurityOptions { Pepper = pepper };
        });

        services.AddMemoryCache();

        services.AddDbContext<MheDbContext>((sp, options) =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            var connStr = PostgresConnectionHelper.ResolveConnectionString(cfg);
            options.UseNpgsql(connStr, npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(MheDbContext).Assembly.FullName);
                npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
            });
        });

        services.AddScoped<CurrentFactoryContext>();
        services.AddScoped<ICurrentFactoryContext>(sp => sp.GetRequiredService<CurrentFactoryContext>());

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IContextTokenService, HmacContextTokenService>();
        services.AddSingleton<IOtpCryptoService, OtpCryptoService>();
        services.AddSingleton<IOtpDisplayVault, OtpDisplayVault>();
        services.AddSingleton<IDispatchWakeupSignal, DispatchWakeupSignal>();
        services.AddSingleton<IPostGisCapabilityProbe, PostGisCapabilityProbe>();

        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddScoped<IIdempotencyService, IdempotencyService>();
        services.AddScoped<AdminAccessGuard>();

        services.AddScoped<IFactoryRepository, FactoryRepository>();
        services.AddScoped<IProvisioningRepository, ProvisioningRepository>();
        services.AddScoped<IMheRepository, MheRepository>();
        services.AddScoped<IDriverRepository, DriverRepository>();
        services.AddScoped<IBookingRepository, BookingRepository>();
        services.AddScoped<IDispatchRepository, DispatchRepository>();
        services.AddScoped<IAtomicBookingAcceptanceRepository, AtomicBookingAcceptanceRepository>();
        services.AddScoped<IVerificationRepository, VerificationRepository>();
        services.AddScoped<IOperationalAlertRepository, OperationalAlertRepository>();
        services.AddScoped<IAdminOperationsRepository, AdminOperationsRepository>();
        services.AddScoped<IFactoryValidationRepository, ValidationAndPilotRepository>();
        services.AddScoped<IPilotFeedbackRepository, ValidationAndPilotRepository>();
        services.AddScoped<IFactoryRoadGraphRepository, FactoryRoadGraphRepository>();
        services.AddScoped<IImportPersistenceRepository, ImportPersistenceRepository>();
        services.AddScoped<ITrackingRepository, TrackingRepository>();
        services.AddScoped<IPersistedRouteTrackingReader>(sp => sp.GetRequiredService<ITrackingRepository>());
        services.AddScoped<IRouteRepository, RouteRepository>();

        // Domain Routing & Tracking Algorithms
        services.AddSingleton<IRoadNetworkSnapper, RoadNetworkSnapper>();
        services.AddSingleton<IAStarRoutingEngine, AStarRoutingEngine>();
        services.AddSingleton<IEtaCalculatorService, EtaCalculatorService>();
        services.AddSingleton<IRouteDeviationDetector, RouteDeviationDetector>();
        services.AddSingleton<ITrackingBroadcastThrottler, TrackingBroadcastThrottler>();
        services.AddSingleton<IKalmanGpsFilter, KalmanGpsFilter2D>();
        services.AddSingleton<IHmmMapMatcher, HmmMapMatcher>();
        services.AddSingleton<DriverTrackingPipelineService>();

        // Application Services
        services.AddScoped<FactoryQueryService>();
        services.AddScoped<MheCatalogService>();
        services.AddScoped<DriverOperationsService>();
        services.AddScoped<BookingService>();
        services.AddScoped<DynamicDispatchEngine>();
        services.AddScoped<AtomicBookingAcceptanceService>();
        services.AddScoped<IRoutingService, RoutingFoundationService>();
        services.AddScoped<BookingRoutingService>();
        services.AddScoped<DataImportService>();
        services.AddScoped<TrackingIngestionService>();
        services.AddScoped<PickupAndDeliveryService>();
        services.AddScoped<OperationalAlertService>();
        services.AddScoped<IOperationalAlertService>(sp => sp.GetRequiredService<OperationalAlertService>());
        services.AddScoped<AdminDashboardService>();
        services.AddScoped<AdminReportsService>();
        services.AddScoped<IOperationalIntelligenceRepository, OperationalIntelligenceRepository>();
        services.AddScoped<OperationalIntelligenceService>();
        services.AddScoped<AdminCrudService>();
        services.AddScoped<FactoryDatasetValidationService>();
        services.AddScoped<PilotFeedbackService>();

        // Phase 10: Enterprise Auth (OIDC/OAuth2) & Pluggable Integrations
        services.Configure<EnterpriseAuthOptions>(opts => BindEnterpriseAuthOptions(configuration.GetSection(EnterpriseAuthOptions.SectionName), opts));
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<EnterpriseAuthOptions>>().Value);

        services.Configure<EnterpriseIntegrationsOptions>(opts => BindEnterpriseIntegrationsOptions(configuration.GetSection(EnterpriseIntegrationsOptions.SectionName), opts));
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<EnterpriseIntegrationsOptions>>().Value);

        services.TryAddSingleton(_ => new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        }));

        services.AddSingleton<ICircuitBreakerRegistry, InMemoryCircuitBreakerRegistry>();
        services.AddScoped<IEnterpriseIntegrationRepository, EnterpriseIntegrationRepository>();
        services.AddScoped<IEnterpriseSyncApplier, EnterpriseSyncApplier>();
        services.AddScoped<IntegrationResilienceExecutor>();
        services.AddScoped<IEnterpriseIdentityService, OidcExternalIdentityService>();
        services.AddScoped<IEnterpriseNotificationDispatcher, NotificationDispatchService>();
        services.AddScoped<EnterpriseSyncOrchestrator>();

        services.AddScoped<IEmployeeDirectoryAdapter>(sp =>
        {
            var opts = sp.GetRequiredService<EnterpriseIntegrationsOptions>().EmployeeDirectory;
            return opts.Mode == EnterpriseProviderMode.SandboxMock
                ? new SandboxEmployeeDirectoryAdapter(Options.Create(sp.GetRequiredService<EnterpriseIntegrationsOptions>()), sp.GetRequiredService<IHostEnvironment>())
                : new HttpEmployeeDirectoryAdapter(sp.GetRequiredService<HttpClient>(), Options.Create(sp.GetRequiredService<EnterpriseIntegrationsOptions>()));
        });
        services.AddScoped<IDriverRosterAdapter>(sp =>
        {
            var opts = sp.GetRequiredService<EnterpriseIntegrationsOptions>().DriverRoster;
            return opts.Mode == EnterpriseProviderMode.SandboxMock
                ? new SandboxDriverRosterAdapter(Options.Create(sp.GetRequiredService<EnterpriseIntegrationsOptions>()), sp.GetRequiredService<IHostEnvironment>())
                : new HttpDriverRosterAdapter(sp.GetRequiredService<HttpClient>(), Options.Create(sp.GetRequiredService<EnterpriseIntegrationsOptions>()));
        });
        services.AddScoped<IMheInventoryAdapter>(sp =>
        {
            var opts = sp.GetRequiredService<EnterpriseIntegrationsOptions>().MheInventory;
            return opts.Mode == EnterpriseProviderMode.SandboxMock
                ? new SandboxMheInventoryAdapter(Options.Create(sp.GetRequiredService<EnterpriseIntegrationsOptions>()), sp.GetRequiredService<IHostEnvironment>())
                : new HttpMheInventoryAdapter(sp.GetRequiredService<HttpClient>(), Options.Create(sp.GetRequiredService<EnterpriseIntegrationsOptions>()));
        });
        services.AddScoped<IMaintenanceSystemAdapter>(sp =>
        {
            var opts = sp.GetRequiredService<EnterpriseIntegrationsOptions>().Maintenance;
            return opts.Mode == EnterpriseProviderMode.SandboxMock
                ? new SandboxMaintenanceSystemAdapter(Options.Create(sp.GetRequiredService<EnterpriseIntegrationsOptions>()), sp.GetRequiredService<IHostEnvironment>())
                : new HttpMaintenanceSystemAdapter(sp.GetRequiredService<HttpClient>(), Options.Create(sp.GetRequiredService<EnterpriseIntegrationsOptions>()));
        });

        foreach (var channel in new[] { NotificationChannelType.Email, NotificationChannelType.Sms, NotificationChannelType.EnterpriseWebhook })
        {
            var captured = channel;
            services.AddScoped<INotificationDeliveryChannel>(sp =>
            {
                var allOpts = sp.GetRequiredService<EnterpriseIntegrationsOptions>();
                if (allOpts.Notifications.Mode == EnterpriseProviderMode.SandboxMock)
                {
                    return new SandboxNotificationDeliveryChannel(
                        Options.Create(allOpts),
                        sp.GetRequiredService<IHostEnvironment>(),
                        captured,
                        sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SandboxNotificationDeliveryChannel>>());
                }

                return new HttpNotificationChannel(
                    sp.GetRequiredService<HttpClient>(),
                    Options.Create(allOpts),
                    captured);
            });
        }

        services.AddHostedService<ProductionSafetyValidatorHostedService>();
        services.AddSingleton<DispatchWorkerHeartbeat>();

        if (registerBackgroundWorkers)
        {
            services.AddHostedService<DynamicDispatchWorker>();
        }

        return services;
    }

    private static void BindEnterpriseAuthOptions(IConfigurationSection sec, EnterpriseAuthOptions opts)
    {
        if (bool.TryParse(sec[nameof(EnterpriseAuthOptions.Enabled)], out var enabled)) opts.Enabled = enabled;
        if (bool.TryParse(sec[nameof(EnterpriseAuthOptions.PreserveNoLoginPortals)], out var preserve)) opts.PreserveNoLoginPortals = preserve;
        opts.ProviderName = sec[nameof(EnterpriseAuthOptions.ProviderName)] ?? opts.ProviderName;
        opts.Authority = sec[nameof(EnterpriseAuthOptions.Authority)] ?? string.Empty;
        opts.Issuer = sec[nameof(EnterpriseAuthOptions.Issuer)] ?? string.Empty;
        opts.Audience = sec[nameof(EnterpriseAuthOptions.Audience)] ?? string.Empty;
        opts.JwksUri = sec[nameof(EnterpriseAuthOptions.JwksUri)] ?? string.Empty;
        if (bool.TryParse(sec[nameof(EnterpriseAuthOptions.AllowHs256TestKey)], out var allowHs)) opts.AllowHs256TestKey = allowHs;
        opts.TestSigningSecret = sec[nameof(EnterpriseAuthOptions.TestSigningSecret)] ?? string.Empty;
        if (int.TryParse(sec[nameof(EnterpriseAuthOptions.ClockSkewSeconds)], out var skew)) opts.ClockSkewSeconds = skew;
        if (int.TryParse(sec[nameof(EnterpriseAuthOptions.ExchangeTokenHours)], out var exHours)) opts.ExchangeTokenHours = exHours;
        opts.SubjectClaim = sec[nameof(EnterpriseAuthOptions.SubjectClaim)] ?? opts.SubjectClaim;
        opts.EmailClaim = sec[nameof(EnterpriseAuthOptions.EmailClaim)] ?? opts.EmailClaim;
        opts.DisplayNameClaim = sec[nameof(EnterpriseAuthOptions.DisplayNameClaim)] ?? opts.DisplayNameClaim;
        opts.RoleClaim = sec[nameof(EnterpriseAuthOptions.RoleClaim)] ?? opts.RoleClaim;
        opts.FactoryCodeClaim = sec[nameof(EnterpriseAuthOptions.FactoryCodeClaim)] ?? opts.FactoryCodeClaim;
        opts.DriverCodeClaim = sec[nameof(EnterpriseAuthOptions.DriverCodeClaim)] ?? opts.DriverCodeClaim;
        opts.DepartmentClaim = sec[nameof(EnterpriseAuthOptions.DepartmentClaim)] ?? opts.DepartmentClaim;
        opts.BadgeClaim = sec[nameof(EnterpriseAuthOptions.BadgeClaim)] ?? opts.BadgeClaim;

        foreach (var child in sec.GetSection(nameof(EnterpriseAuthOptions.RoleMappings)).GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(child.Value))
                opts.RoleMappings[child.Key] = child.Value;
        }
        foreach (var child in sec.GetSection(nameof(EnterpriseAuthOptions.FactoryCodeMappings)).GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(child.Value))
                opts.FactoryCodeMappings[child.Key] = child.Value;
        }
    }

    private static void BindEnterpriseIntegrationsOptions(IConfigurationSection sec, EnterpriseIntegrationsOptions opts)
    {
        BindEndpoint(sec.GetSection(nameof(EnterpriseIntegrationsOptions.EmployeeDirectory)), opts.EmployeeDirectory);
        BindEndpoint(sec.GetSection(nameof(EnterpriseIntegrationsOptions.DriverRoster)), opts.DriverRoster);
        BindEndpoint(sec.GetSection(nameof(EnterpriseIntegrationsOptions.MheInventory)), opts.MheInventory);
        BindEndpoint(sec.GetSection(nameof(EnterpriseIntegrationsOptions.Maintenance)), opts.Maintenance);

        var nSec = sec.GetSection(nameof(EnterpriseIntegrationsOptions.Notifications));
        if (Enum.TryParse<EnterpriseProviderMode>(nSec[nameof(NotificationIntegrationOptions.Mode)], true, out var nMode)) opts.Notifications.Mode = nMode;
        opts.Notifications.ProviderName = nSec[nameof(NotificationIntegrationOptions.ProviderName)] ?? opts.Notifications.ProviderName;
        if (bool.TryParse(nSec[nameof(NotificationIntegrationOptions.EmailEnabled)], out var em)) opts.Notifications.EmailEnabled = em;
        opts.Notifications.EmailGatewayUrl = nSec[nameof(NotificationIntegrationOptions.EmailGatewayUrl)] ?? string.Empty;
        if (bool.TryParse(nSec[nameof(NotificationIntegrationOptions.SmsEnabled)], out var sm)) opts.Notifications.SmsEnabled = sm;
        opts.Notifications.SmsGatewayUrl = nSec[nameof(NotificationIntegrationOptions.SmsGatewayUrl)] ?? string.Empty;
        if (bool.TryParse(nSec[nameof(NotificationIntegrationOptions.WebhookEnabled)], out var wh)) opts.Notifications.WebhookEnabled = wh;
        opts.Notifications.WebhookUrl = nSec[nameof(NotificationIntegrationOptions.WebhookUrl)] ?? string.Empty;
        opts.Notifications.AuthHeaderName = nSec[nameof(NotificationIntegrationOptions.AuthHeaderName)] ?? opts.Notifications.AuthHeaderName;
        opts.Notifications.ApiKey = nSec[nameof(NotificationIntegrationOptions.ApiKey)] ?? string.Empty;
        opts.Notifications.DefaultRecipientEmail = nSec[nameof(NotificationIntegrationOptions.DefaultRecipientEmail)] ?? opts.Notifications.DefaultRecipientEmail;
        opts.Notifications.DefaultSmsRecipient = nSec[nameof(NotificationIntegrationOptions.DefaultSmsRecipient)] ?? opts.Notifications.DefaultSmsRecipient;
        if (int.TryParse(nSec[nameof(NotificationIntegrationOptions.TimeoutSeconds)], out var nt)) opts.Notifications.TimeoutSeconds = nt;
        if (int.TryParse(nSec[nameof(NotificationIntegrationOptions.MaxRetries)], out var nr)) opts.Notifications.MaxRetries = nr;
        if (int.TryParse(nSec[nameof(NotificationIntegrationOptions.InitialBackoffMs)], out var nb)) opts.Notifications.InitialBackoffMs = nb;
        if (int.TryParse(nSec[nameof(NotificationIntegrationOptions.CircuitFailureThreshold)], out var ncf)) opts.Notifications.CircuitFailureThreshold = ncf;
        if (int.TryParse(nSec[nameof(NotificationIntegrationOptions.CircuitOpenSeconds)], out var nco)) opts.Notifications.CircuitOpenSeconds = nco;
    }

    private static void BindEndpoint(IConfigurationSection sec, IntegrationEndpointOptions ep)
    {
        if (Enum.TryParse<EnterpriseProviderMode>(sec[nameof(IntegrationEndpointOptions.Mode)], true, out var mode)) ep.Mode = mode;
        ep.ProviderName = sec[nameof(IntegrationEndpointOptions.ProviderName)] ?? ep.ProviderName;
        ep.BaseUrl = sec[nameof(IntegrationEndpointOptions.BaseUrl)] ?? string.Empty;
        ep.EndpointPath = sec[nameof(IntegrationEndpointOptions.EndpointPath)] ?? string.Empty;
        ep.AuthHeaderName = sec[nameof(IntegrationEndpointOptions.AuthHeaderName)] ?? ep.AuthHeaderName;
        ep.ApiKey = sec[nameof(IntegrationEndpointOptions.ApiKey)] ?? string.Empty;
        ep.BearerToken = sec[nameof(IntegrationEndpointOptions.BearerToken)] ?? string.Empty;
        if (int.TryParse(sec[nameof(IntegrationEndpointOptions.TimeoutSeconds)], out var t)) ep.TimeoutSeconds = t;
        if (int.TryParse(sec[nameof(IntegrationEndpointOptions.MaxRetries)], out var r)) ep.MaxRetries = r;
        if (int.TryParse(sec[nameof(IntegrationEndpointOptions.InitialBackoffMs)], out var b)) ep.InitialBackoffMs = b;
        if (int.TryParse(sec[nameof(IntegrationEndpointOptions.CircuitFailureThreshold)], out var cf)) ep.CircuitFailureThreshold = cf;
        if (int.TryParse(sec[nameof(IntegrationEndpointOptions.CircuitOpenSeconds)], out var co)) ep.CircuitOpenSeconds = co;
    }
}

public sealed class ProductionSafetyValidatorHostedService : IHostedService
{
    private readonly IHostEnvironment _env;
    private readonly EnterpriseAuthOptions _auth;
    private readonly EnterpriseIntegrationsOptions _integrations;
    private readonly IConfiguration? _config;
    private readonly ContextAuthOptions? _contextAuth;
    private readonly OtpSecurityOptions? _otpOptions;

    public ProductionSafetyValidatorHostedService(
        IHostEnvironment env,
        EnterpriseAuthOptions auth,
        EnterpriseIntegrationsOptions integrations,
        IConfiguration? config = null,
        IOptions<ContextAuthOptions>? contextAuth = null,
        OtpSecurityOptions? otpOptions = null)
    {
        _env = env;
        _auth = auth;
        _integrations = integrations;
        _config = config;
        _contextAuth = contextAuth?.Value;
        _otpOptions = otpOptions;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_env.IsProduction())
        {
            var requireAuth = _contextAuth?.RequireAuthentication ?? true;
            if (requireAuth && _contextAuth is not null)
            {
                if (string.IsNullOrWhiteSpace(_contextAuth.SigningKey) || _contextAuth.SigningKey.Length < 32)
                    throw new InvalidOperationException("PRODUCTION_GUARD: ContextAuth:SigningKey must be configured with >= 32 characters.");

                if (string.IsNullOrWhiteSpace(_contextAuth.AdminBootstrapKey) || _contextAuth.AdminBootstrapKey.Length < 16)
                    throw new InvalidOperationException("PRODUCTION_GUARD: ContextAuth:AdminBootstrapKey must be configured with >= 16 characters.");
            }

            if (requireAuth && _otpOptions is not null && (string.IsNullOrWhiteSpace(_otpOptions.Pepper) || _otpOptions.Pepper.Length < 16))
                throw new InvalidOperationException("PRODUCTION_GUARD: Otp:Pepper must be configured with >= 16 characters.");

            if (_config is not null)
            {
                var origins = _config.GetSection("Cors:AllowedOrigins")
                    .GetChildren()
                    .Select(c => c.Value)
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .Concat((_config["Cors:AllowedOriginsCsv"] ?? string.Empty)
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    .ToArray();
                if (origins.Any(o => o!.Trim() == "*"))
                    throw new InvalidOperationException("PRODUCTION_GUARD: Wildcard '*' CORS origin is forbidden in Production.");
            }

            if (_auth.AllowHs256TestKey)
                throw new InvalidOperationException("PRODUCTION_GUARD: EnterpriseAuth:AllowHs256TestKey cannot be enabled in Production.");

            if (_integrations.EmployeeDirectory.Mode == EnterpriseProviderMode.SandboxMock
                || _integrations.DriverRoster.Mode == EnterpriseProviderMode.SandboxMock
                || _integrations.MheInventory.Mode == EnterpriseProviderMode.SandboxMock
                || _integrations.Maintenance.Mode == EnterpriseProviderMode.SandboxMock
                || _integrations.Notifications.Mode == EnterpriseProviderMode.SandboxMock)
            {
                throw new InvalidOperationException("PRODUCTION_GUARD: SandboxMock integration providers are forbidden in Production.");
            }
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public static class PostgresConnectionHelper
{
    public static string ResolveConnectionString(IConfiguration configuration)
    {
        var raw = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(raw))
            raw = configuration["DATABASE_URL"];

        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException("ConnectionStrings:DefaultConnection or DATABASE_URL is required.");

        return NormalizeConnectionString(raw.Trim());
    }

    public static string NormalizeConnectionString(string raw)
    {
        if (!raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return raw;
        }

        var uri = new Uri(raw);
        var userInfo = uri.UserInfo.Split(':', 2);
        var username = userInfo.Length > 0 ? Uri.UnescapeDataString(userInfo[0]) : "postgres";
        var password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty;
        var database = uri.AbsolutePath.TrimStart('/');
        var isLocal = uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase);

        var csb = new Npgsql.NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = string.IsNullOrWhiteSpace(database) ? "postgres" : database,
            Username = username,
            Password = password,
            SslMode = isLocal ? Npgsql.SslMode.Prefer : Npgsql.SslMode.Require
        };

        return csb.ConnectionString;
    }
}
