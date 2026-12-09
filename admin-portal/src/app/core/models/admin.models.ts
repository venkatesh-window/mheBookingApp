export type AdminRole =
  | 'SUPER_ADMIN'
  | 'FACTORY_ADMIN'
  | 'DISPATCH_OPERATOR'
  | 'FLEET_MANAGER'
  | 'READ_ONLY_AUDITOR';

export interface FactoryDispatchConfig {
  initialRadiusMeters: number;
  radiusIncrementMeters: number;
  expansionIntervalSeconds: number;
  maxRadiusMeters: number;
  scheduledReleaseLeadMinutes: number;
  scheduledBookingGraceMinutes: number;
  otpTtlSeconds: number;
  otpMaxAttempts: number;
  delayThresholdSeconds: number;
  routeDeviationThresholdMeters: number;
  routeDeviationConsecutivePoints: number;
  staleLocationThresholdSeconds: number;
  driverHeartbeatTtlSeconds: number;
  reNotifyAfterRejection: boolean;
  requireEmployeeDeliveryConfirmation: boolean;
  otpResendCooldownSeconds?: number;
  otpLockoutSeconds?: number;
  pickupGeofenceRadiusMeters?: number;
  deliveryGeofenceRadiusMeters?: number;
  arrivalMaxGpsAccuracyMeters?: number;
  arrivalMaxGpsAgeSeconds?: number;
}

export interface AdminDashboardSummary {
  factoryId: string;
  factoryCode: string;
  factoryName: string;
  generatedAtUtc: string;
  totalBookings24h: number;
  activeBookings: number;
  searchingBookings: number;
  completedBookings24h: number;
  cancelledOrFailedBookings24h: number;
  totalMheUnits: number;
  operationalMheUnits: number;
  availableMheUnits: number;
  allocatedOrInUseMheUnits: number;
  liveFleetUtilizationPercent: number;
  totalDrivers: number;
  onlineDrivers: number;
  onTripDrivers: number;
  openAlertsCount: number;
  criticalOpenAlertsCount: number;
  acknowledgedAlertsCount: number;
  routeDeviations24h: number;
  averageGpsPipelineLatencyMs?: number | null;
}

export interface FactoryLocation {
  id: string;
  code: string;
  name: string;
  locationType: string;
  zoneName: string;
  latitude: number;
  longitude: number;
  isPickupAllowed: boolean;
  isDropAllowed: boolean;
}

export interface LiveOperationsRoadNode {
  id: string;
  nodeCode: string;
  name: string;
  nodeType: string;
  latitude: number;
  longitude: number;
  isRestrictedZone: boolean;
}

export interface LiveOperationsRoadEdge {
  id: string;
  edgeCode: string;
  startNodeId: string;
  endNodeId: string;
  startLatitude: number;
  startLongitude: number;
  endLatitude: number;
  endLongitude: number;
  distanceMeters: number;
  speedLimitMps: number;
  isOneWay: boolean;
  roadStatus: string;
  isRestrictedZone: boolean;
}

export interface LiveOperationsMapMhe {
  driverId: string;
  driverCode: string;
  driverName: string;
  availabilityStatus: string;
  isOnline: boolean;
  mheAssetId?: string | null;
  mheAssetNumber?: string | null;
  mheTypeCode?: string | null;
  activeBookingId?: string | null;
  activeBookingReference?: string | null;
  latitude?: number | null;
  longitude?: number | null;
  mapMatchConfidence?: number | null;
  processingMode?: string | null;
  isGpsStale: boolean;
  lastLocationAtUtc?: string | null;
}

export interface LiveOperationsBooking {
  bookingId: string;
  bookingReference: string;
  status: string;
  mheTypeCode: string;
  pickup: { role: string; label: string; latitude: number; longitude: number };
  drop: { role: string; label: string; latitude: number; longitude: number };
  activeRoute?: { polyline: number[][]; legType: string; isAvailable: boolean } | null;
}

export interface OperationalAlert {
  id: string;
  factoryId: string;
  bookingId?: string | null;
  driverId?: string | null;
  mheAssetId?: string | null;
  edgeId?: string | null;
  alertType: string;
  severity: 'INFO' | 'WARNING' | 'CRITICAL' | string;
  status: 'OPEN' | 'ACKNOWLEDGED' | 'IN_PROGRESS' | 'RESOLVED' | string;
  deduplicationKey: string;
  title: string;
  message: string;
  occurrenceCount: number;
  acknowledgedBy?: string | null;
  acknowledgedAtUtc?: string | null;
  assignedOperator?: string | null;
  assignedAtUtc?: string | null;
  resolutionNotes?: string | null;
  resolvedBy?: string | null;
  resolvedAtUtc?: string | null;
  firstOccurredAtUtc: string;
  lastOccurredAtUtc: string;
}

export interface LiveOperationsMap {
  factoryId: string;
  factoryCode: string;
  factoryName: string;
  centerLatitude: number;
  centerLongitude: number;
  geofenceRadiusMeters: number;
  geofencePolygonGeoJson?: string | null;
  locations: FactoryLocation[];
  roadNodes: LiveOperationsRoadNode[];
  roadEdges: LiveOperationsRoadEdge[];
  activeOperators: LiveOperationsMapMhe[];
  activeBookings: LiveOperationsBooking[];
  openAlerts: OperationalAlert[];
}

export interface AnalyticsAssetUtilization {
  assetId: string;
  assetNumber: string;
  mheTypeCode: string;
  assignedOperatingSeconds: number;
  availableWindowSeconds: number;
  utilizationPercent: number;
}

export interface AnalyticsDriverPerformance {
  driverId: string;
  driverCode: string;
  displayName: string;
  completedTrips: number;
  totalAssignedSeconds: number;
  deviationCount: number;
}

export interface AnalyticsReport {
  factoryId: string;
  fromUtc: string;
  toUtc: string;
  utilizationFormulaDescription: string;
  totalBookings: number;
  completedBookings: number;
  cancelledBookings: number;
  driverNotFoundBookings: number;
  completionRatePercent: number;
  averageDispatchSearchSeconds: number;
  averageTripDurationSeconds: number;
  overallMheUtilizationPercent: number;
  routeDeviationCount: number;
  otpLockoutCount: number;
  delayReportCount: number;
  averagePipelineLatencyMs?: number | null;
  assetUtilization: AnalyticsAssetUtilization[];
  driverPerformance: AnalyticsDriverPerformance[];
}

export interface AdminFactory {
  id: string;
  code: string;
  name: string;
  timezone: string;
  centerLatitude: number;
  centerLongitude: number;
  geofenceRadiusMeters: number;
  isActive: boolean;
  dispatchConfig: FactoryDispatchConfig;
  createdAtUtc: string;
}

export interface AdminMheType {
  id: string;
  factoryId: string;
  code: string;
  name: string;
  description: string;
  minCapacityKg: number;
  maxCapacityKg: number;
  defaultSpeedMps: number;
  iconKey: string;
  isActive: boolean;
}

export interface AdminMheAsset {
  id: string;
  factoryId: string;
  mheTypeId: string;
  mheTypeCode: string;
  assetNumber: string;
  capacityKg: number;
  operationalStatus: string;
  availabilityStatus: string;
  currentBookingId?: string | null;
}

export interface AdminDriver {
  driverId: string;
  driverCode: string;
  displayName: string;
  badgeNumber: string;
  isActive: boolean;
  factoryAssignmentActive: boolean;
  availabilityStatus: string;
  isOnline: boolean;
  qualifiedMheTypeCodes: string[];
}

export interface RoadNetworkValidation {
  factoryId: string;
  totalNodes: number;
  totalEdges: number;
  openEdges: number;
  disconnectedNodeCodes: string[];
  deadEndNodeCodes: string[];
  locationsFarFromRoadCodes: string[];
  isHealthy: boolean;
}

export interface ProvisionedContextSummary {
  id: string;
  factoryId: string;
  contextType: string;
  adminRole?: string | null;
  driverId?: string | null;
  deviceOrStationCode: string;
  tokenKeyId: string;
  isRevoked: boolean;
  expiresAtUtc?: string | null;
  createdAtUtc: string;
}

export interface AuditLogEntry {
  id: string;
  factoryId: string;
  actorType: string;
  actorId: string;
  action: string;
  entityType: string;
  entityId: string;
  outcome: string;
  metadataJson?: string | null;
  correlationId?: string | null;
  occurredAtUtc: string;
}

export interface SystemHealthMetrics {
  serviceStatus: string;
  timestampUtc: string;
  uptimeSeconds: number;
  databaseConnected: boolean;
  databaseProbeLatencyMs: number;
  postGisAvailable: boolean;
  redisEnabled: boolean;
  totalFactories: number;
  activeTrackingSessions: number;
  openOperationalAlerts: number;
  environmentName: string;
}

export interface DatasetValidationFinding {
  severity: 'ERROR' | 'WARNING' | string;
  category: string;
  code: string;
  entityType: string;
  entityCode: string;
  message: string;
}

export interface FactoryDatasetValidationReport {
  factoryId: string;
  factoryCode: string;
  factoryName: string;
  isPilot: boolean;
  generatedAtUtc: string;
  isReadyForOperations: boolean;
  errorsCount: number;
  warningsCount: number;
  totalLocations: number;
  pickupLocations: number;
  dropLocations: number;
  totalRoadNodes: number;
  totalRoadEdges: number;
  openRoadEdges: number;
  connectedComponentCount: number;
  disconnectedNodeCount: number;
  activeMheTypes: number;
  operationalMheAssets: number;
  qualifiedActiveDrivers: number;
  findings: DatasetValidationFinding[];
}

export interface PilotFeedbackItem {
  id: string;
  factoryId: string;
  bookingId?: string | null;
  bookingReference?: string | null;
  source: string;
  category: string;
  severity: string;
  status: string;
  reporterActorId: string;
  title: string;
  description: string;
  environmentLabel: string;
  resolutionNotes?: string | null;
  reviewedBy?: string | null;
  reviewedAtUtc?: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface EnterpriseAuthStatus {
  oidcEnabled: boolean;
  preserveNoLoginPortals: boolean;
  providerName: string;
  authorityConfigured: string;
  audienceConfigured: string;
  jwksConfigured: boolean;
  roleMappings: Record<string, string>;
  factoryCodeMappings: Record<string, string>;
}

export interface IntegrationDomainStatus {
  domain: string;
  providerMode: string;
  providerName: string;
  isConfigured: boolean;
  circuitState: string;
  consecutiveFailures: number;
  circuitOpenedUntilUtc?: string | null;
  lastSuccessfulSyncAtUtc?: string | null;
  lastRunStatus?: string | null;
  lastRunAtUtc?: string | null;
  pendingDeadLetters: number;
}

export interface EnterpriseIntegrationsOverview {
  environmentName: string;
  authStatus: EnterpriseAuthStatus;
  domains: IntegrationDomainStatus[];
  totalPendingDeadLetters: number;
}

export interface IntegrationSyncRun {
  id: string;
  factoryId: string;
  domain: string;
  providerName: string;
  providerMode: string;
  syncMode: string;
  status: string;
  correlationId: string;
  idempotencyKey: string;
  recordsFetched: number;
  recordsApplied: number;
  recordsSkippedConflict: number;
  recordsFailed: number;
  watermarkBeforeUtc?: string | null;
  watermarkAfterUtc?: string | null;
  errorMessage?: string | null;
  triggeredBy: string;
  startedAt: string;
  completedAt?: string | null;
}

export interface IntegrationDeadLetter {
  id: string;
  factoryId?: string | null;
  domain: string;
  operationName: string;
  idempotencyKey: string;
  correlationId: string;
  errorCode: string;
  errorMessage: string;
  attemptCount: number;
  maxRetries: number;
  status: string;
  nextRetryAt?: string | null;
  lastAttemptAt: string;
  resolvedAt?: string | null;
  createdAt: string;
}

export interface NotificationDeliveryLog {
  id: string;
  factoryId: string;
  bookingId?: string | null;
  channel: string;
  providerName: string;
  templateKey: string;
  recipientAddress: string;
  subject: string;
  bodyPreview: string;
  idempotencyKey: string;
  status: string;
  attemptCount: number;
  errorMessage?: string | null;
  createdAt: string;
  deliveredAt?: string | null;
}

export interface ExternalIdentityMapping {
  id: string;
  factoryId: string;
  providerName: string;
  externalSubject: string;
  externalEmail?: string | null;
  displayName?: string | null;
  externalRole?: string | null;
  mappedContextType: string;
  mappedAdminRole?: string | null;
  mappedDriverId?: string | null;
  departmentCode?: string | null;
  isActive: boolean;
  lastAuthenticatedAt?: string | null;
  updatedAt: string;
}

export interface ClaimMappingPreviewResult {
  isValid: boolean;
  resolvedContextType?: string | null;
  resolvedAdminRole?: string | null;
  resolvedFactoryCode?: string | null;
  resolvedFactoryId?: string | null;
  resolvedDriverId?: string | null;
  message: string;
}

export interface HourlyBucket {
  hourUtc: number;
  count: number;
  utilizationOrSharePercent: number;
}

export interface NamedCount {
  label: string;
  count: number;
  sharePercent: number;
}

export interface AssetUtilizationDetail {
  assetId: string;
  assetNumber: string;
  mheTypeCode: string;
  currentOperationalStatus: string;
  assignedEnRouteSeconds: number;
  operatingLoadedSeconds: number;
  idleAvailableSeconds: number;
  maintenanceUnavailableSeconds: number;
  utilizationPercent: number;
  isUnderutilized: boolean;
}

export interface DispatchAdvisory {
  advisoryId: string;
  title: string;
  rationale: string;
  evidenceSummary: string;
  currentInitialRadiusMeters: number;
  suggestedInitialRadiusMeters: number;
  currentExpansionIntervalSeconds: number;
  suggestedExpansionIntervalSeconds: number;
  requiresAdminApproval: boolean;
}

export interface OperationalRecommendation {
  recommendationCode: string;
  severity: string;
  category: string;
  title: string;
  rationale: string;
  evidenceFormula: string;
  suggestedAction: string;
}

export interface OperationalIntelligenceReport {
  factoryId: string;
  fromUtc: string;
  toUtc: string;
  filteredMheTypeId?: string | null;
  utilizationFormula: string;
  utilization: {
    totalAssets: number;
    operationalAssets: number;
    windowSeconds: number;
    totalAssignedEnRouteSeconds: number;
    totalOperatingLoadedSeconds: number;
    totalIdleAvailableSeconds: number;
    totalMaintenanceUnavailableSeconds: number;
    fleetUtilizationPercent: number;
    peakUtilizationHours: HourlyBucket[];
    underutilizedAssets: AssetUtilizationDetail[];
    assetDetails: AssetUtilizationDetail[];
  };
  driverWorkload: {
    activeDrivers: number;
    workloadBalanceCv: number;
    balanceClassification: string;
    drivers: Array<{
      driverId: string;
      driverCode: string;
      displayName: string;
      completedTrips: number;
      activeTripMinutes: number;
      avgDispatchResponseSeconds: number;
      deviationCount: number;
      reliableGpsRatePercent: number;
      workloadSharePercent: number;
    }>;
  };
  demandPatterns: {
    peakDemandHourUtc?: number | null;
    peakHourCount: number;
    averageScheduledLeadMinutes: number;
    hourlyDemand: HourlyBucket[];
    dayOfWeekDemand: NamedCount[];
    topZones: NamedCount[];
    categoryBreakdown: NamedCount[];
  };
  dispatchEfficiency: {
    totalBookingsConsidered: number;
    cancelledBookingsExcluded: number;
    avgDispatchLatencySeconds: number;
    p95DispatchLatencySeconds: number;
    attempt1AcceptedCount: number;
    attempt2PlusAcceptedCount: number;
    attempt2PlusRatePercent: number;
    noDriverFoundCount: number;
    noDriverFoundRatePercent: number;
    offerAcceptanceRatePercent: number;
    advisories: DispatchAdvisory[];
  };
  routeAnalytics: {
    analyzedTrips: number;
    excludedTripsInsufficientGps: number;
    excludedLowQualityGpsSamples: number;
    plannedTotalDistanceMeters: number;
    actualCleanDistanceMeters: number;
    distanceVariancePercent: number;
    deviationHotspots: Array<{ edgeCode: string; roadType: string; deviationCount: number }>;
    topVarianceTrips: Array<{
      bookingId: string;
      bookingReference: string;
      plannedDistanceMeters: number;
      actualCleanDistanceMeters: number;
      variancePercent: number;
      cleanSamplesUsed: number;
      excludedGpsSamples: number;
    }>;
  };
  recommendations: OperationalRecommendation[];
  dataQuality: {
    cancelledBookingsExcluded: number;
    incompleteTimestampBookingsExcluded: number;
    corruptAccuracyGpsExcluded: number;
    lowConfidenceMapMatchExcluded: number;
    teleportGpsSegmentsExcluded: number;
    totalCleanGpsSamplesAnalyzed: number;
    notes: string[];
  };
}

export interface DemandForecastReport {
  factoryId: string;
  historyDays: number;
  totalHistoricalBookings: number;
  activeDayBuckets: number;
  status: string;
  statusReason: string;
  trainBuckets: number;
  holdoutBuckets: number;
  baselineModelName: string;
  baselineMae?: number | null;
  baselineRmse?: number | null;
  seasonalModelName: string;
  seasonalMae?: number | null;
  seasonalRmse?: number | null;
  forecastHorizonHours: number;
  forecast: Array<{
    bucketStartUtc: string;
    predictedBookings: number;
    lowerBound: number;
    upperBound: number;
  }>;
}
