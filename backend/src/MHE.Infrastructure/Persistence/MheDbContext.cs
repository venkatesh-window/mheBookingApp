using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using MHE.Application.Common;
using MHE.Domain.Common;
using MHE.Domain.Entities;

namespace MHE.Infrastructure.Persistence;

public sealed class MheDbContext : DbContext
{
    private readonly ICurrentFactoryContext? _factoryContext;

    public MheDbContext(
        DbContextOptions<MheDbContext> options,
        ICurrentFactoryContext? factoryContext = null)
        : base(options)
    {
        _factoryContext = factoryContext;
    }

    public bool HasActiveFactoryScope => _factoryContext?.HasFactoryScope == true;
    public Guid ScopedFactoryId => _factoryContext?.FactoryId ?? Guid.Empty;

    public DbSet<Factory> Factories => Set<Factory>();
    public DbSet<FactoryDispatchConfig> FactoryDispatchConfigs => Set<FactoryDispatchConfig>();
    public DbSet<ProvisionedContext> ProvisionedContexts => Set<ProvisionedContext>();
    public DbSet<DataImportJob> DataImportJobs => Set<DataImportJob>();
    public DbSet<FactoryLocation> FactoryLocations => Set<FactoryLocation>();
    public DbSet<FactoryRoadNode> FactoryRoadNodes => Set<FactoryRoadNode>();
    public DbSet<FactoryRoadEdge> FactoryRoadEdges => Set<FactoryRoadEdge>();
    public DbSet<MheType> MheTypes => Set<MheType>();
    public DbSet<MheAsset> MheAssets => Set<MheAsset>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<DriverFactoryAssignment> DriverFactoryAssignments => Set<DriverFactoryAssignment>();
    public DbSet<DriverAvailability> DriverAvailabilities => Set<DriverAvailability>();
    public DbSet<DriverQualification> DriverQualifications => Set<DriverQualification>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<BookingLocation> BookingLocations => Set<BookingLocation>();
    public DbSet<BookingAssignment> BookingAssignments => Set<BookingAssignment>();
    public DbSet<BookingStatusHistory> BookingStatusHistories => Set<BookingStatusHistory>();
    public DbSet<BookingDriverNotification> BookingDriverNotifications => Set<BookingDriverNotification>();
    public DbSet<TrackingSession> TrackingSessions => Set<TrackingSession>();
    public DbSet<DriverLocation> DriverLocations => Set<DriverLocation>();
    public DbSet<Route> Routes => Set<Route>();
    public DbSet<DeliveryOtp> DeliveryOtps => Set<DeliveryOtp>();
    public DbSet<DeliveryVerification> DeliveryVerifications => Set<DeliveryVerification>();
    public DbSet<DelayReport> DelayReports => Set<DelayReport>();
    public DbSet<RouteDeviationEvent> RouteDeviationEvents => Set<RouteDeviationEvent>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<OperationalAlert> OperationalAlerts => Set<OperationalAlert>();
    public DbSet<PilotFeedback> PilotFeedbacks => Set<PilotFeedback>();
    public DbSet<ExternalIdentityMapping> ExternalIdentityMappings => Set<ExternalIdentityMapping>();
    public DbSet<IntegrationSyncRun> IntegrationSyncRuns => Set<IntegrationSyncRun>();
    public DbSet<IntegrationDeadLetter> IntegrationDeadLetters => Set<IntegrationDeadLetter>();
    public DbSet<IntegrationCheckpoint> IntegrationCheckpoints => Set<IntegrationCheckpoint>();
    public DbSet<NotificationDeliveryLog> NotificationDeliveryLogs => Set<NotificationDeliveryLog>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MheDbContext).Assembly);

        // Enforce factory tenant isolation automatically when a request carries a factory context scope.
        modelBuilder.Entity<FactoryDispatchConfig>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<ProvisionedContext>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<DataImportJob>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<FactoryLocation>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<FactoryRoadNode>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<FactoryRoadEdge>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<MheType>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<MheAsset>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<DriverFactoryAssignment>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<DriverAvailability>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<DriverQualification>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<Booking>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<BookingLocation>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<BookingAssignment>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<BookingStatusHistory>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<BookingDriverNotification>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<TrackingSession>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<DriverLocation>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<Route>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<DeliveryOtp>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<DeliveryVerification>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<DelayReport>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<RouteDeviationEvent>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<Notification>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<OperationalAlert>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<PilotFeedback>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<ExternalIdentityMapping>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<NotificationDeliveryLog>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<AuditLog>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
        modelBuilder.Entity<IdempotencyRecord>().HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        if (HasActiveFactoryScope)
        {
            foreach (var entry in ChangeTracker.Entries<IFactoryOwnedEntity>())
            {
                if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                    && entry.Entity.FactoryId != ScopedFactoryId)
                {
                    throw new AppDomainException(
                        "CROSS_FACTORY_WRITE_DENIED",
                        $"Blocked cross-factory write on {entry.Entity.GetType().Name} (Entity FactoryId={entry.Entity.FactoryId}, Authorized={ScopedFactoryId}).",
                        403);
                }
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}

public sealed class MheDbContextFactory : IDesignTimeDbContextFactory<MheDbContext>
{
    public MheDbContext CreateDbContext(string[] args)
    {
        var conn = Environment.GetEnvironmentVariable("MHE_DESIGNTIME_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=mhe_booking;Username=postgres";

        var builder = new DbContextOptionsBuilder<MheDbContext>();
        builder.UseNpgsql(conn, npgsql => npgsql.MigrationsAssembly(typeof(MheDbContext).Assembly.FullName));
        return new MheDbContext(builder.Options);
    }
}
