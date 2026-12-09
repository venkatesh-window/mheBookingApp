namespace MHE.Application.DTOs;

public sealed record ImportRowErrorDto(
    int RowNumber,
    string Identifier,
    string Field,
    string ErrorCode,
    string Message);

public sealed record ImportResultDto(
    Guid JobId,
    Guid FactoryId,
    string DatasetType,
    string Format,
    bool IsDryRun,
    string Status,
    int TotalRows,
    int AcceptedRows,
    int RejectedRows,
    IReadOnlyList<ImportRowErrorDto> Errors);

public sealed class FactoryImportRowDto
{
    public FactoryImportRowDto() { }
    public FactoryImportRowDto(
        string code,
        string name,
        string timezone,
        double centerLatitude,
        double centerLongitude,
        double geofenceRadiusMeters,
        string? geofencePolygonGeoJson,
        int? initialRadiusMeters,
        int? radiusIncrementMeters,
        int? expansionIntervalSeconds,
        int? maxRadiusMeters,
        bool? requireEmployeeDeliveryConfirmation)
    {
        Code = code;
        Name = name;
        Timezone = timezone;
        CenterLatitude = centerLatitude;
        CenterLongitude = centerLongitude;
        GeofenceRadiusMeters = geofenceRadiusMeters;
        GeofencePolygonGeoJson = geofencePolygonGeoJson;
        InitialRadiusMeters = initialRadiusMeters;
        RadiusIncrementMeters = radiusIncrementMeters;
        ExpansionIntervalSeconds = expansionIntervalSeconds;
        MaxRadiusMeters = maxRadiusMeters;
        RequireEmployeeDeliveryConfirmation = requireEmployeeDeliveryConfirmation;
    }

    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Timezone { get; set; } = "UTC";
    public double CenterLatitude { get; set; }
    public double CenterLongitude { get; set; }
    public double GeofenceRadiusMeters { get; set; }
    public string? GeofencePolygonGeoJson { get; set; }
    public int? InitialRadiusMeters { get; set; }
    public int? RadiusIncrementMeters { get; set; }
    public int? ExpansionIntervalSeconds { get; set; }
    public int? MaxRadiusMeters { get; set; }
    public bool? RequireEmployeeDeliveryConfirmation { get; set; }
}

public sealed class FactoryLocationImportRowDto
{
    public string FactoryCode { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string LocationType { get; set; } = string.Empty;
    public string ZoneName { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? LocalX { get; set; }
    public double? LocalY { get; set; }
    public bool IsPickupAllowed { get; set; } = true;
    public bool IsDropAllowed { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

public sealed class FactoryRoadNodeImportRowDto
{
    public string FactoryCode { get; set; } = string.Empty;
    public string NodeCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string NodeType { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? LocalX { get; set; }
    public double? LocalY { get; set; }
    public bool IsRestrictedZone { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class FactoryRoadEdgeImportRowDto
{
    public string FactoryCode { get; set; } = string.Empty;
    public string EdgeCode { get; set; } = string.Empty;
    public string StartNodeCode { get; set; } = string.Empty;
    public string EndNodeCode { get; set; } = string.Empty;
    public double DistanceMeters { get; set; }
    public string RoadType { get; set; } = string.Empty;
    public bool IsOneWay { get; set; }
    public string RoadStatus { get; set; } = string.Empty;
    public bool IsRestrictedZone { get; set; }
    public string? AllowedMheTypeCodesCsv { get; set; }
    public double? MaxWeightKg { get; set; }
    public double? MaxHeightMeters { get; set; }
    public double? MaxWidthMeters { get; set; }
    public double SpeedLimitMps { get; set; } = 3.5;
}

public sealed class MheTypeImportRowDto
{
    public string FactoryCode { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal MinCapacityKg { get; set; }
    public decimal MaxCapacityKg { get; set; }
    public double DefaultSpeedMps { get; set; } = 2.8;
    public string IconKey { get; set; } = "forklift";
    public string? SpecsJson { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class MheAssetImportRowDto
{
    public string FactoryCode { get; set; } = string.Empty;
    public string MheTypeCode { get; set; } = string.Empty;
    public string AssetNumber { get; set; } = string.Empty;
    public decimal CapacityKg { get; set; }
    public string OperationalStatus { get; set; } = string.Empty;
    public string AvailabilityStatus { get; set; } = string.Empty;
    public string? HomeLocationCode { get; set; }
    public double? LastLatitude { get; set; }
    public double? LastLongitude { get; set; }
    public string? AttributesJson { get; set; }
}

public sealed class DriverImportRowDto
{
    public string DriverCode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string BadgeNumber { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

public sealed class DriverFactoryAssignmentImportRowDto
{
    public string DriverCode { get; set; } = string.Empty;
    public string FactoryCode { get; set; } = string.Empty;
    public bool IsPrimary { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

public sealed class DriverQualificationImportRowDto
{
    public string DriverCode { get; set; } = string.Empty;
    public string FactoryCode { get; set; } = string.Empty;
    public string MheTypeCode { get; set; } = string.Empty;
    public string CertificationCode { get; set; } = string.Empty;
    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset? ValidUntil { get; set; }
    public bool IsActive { get; set; } = true;
}
