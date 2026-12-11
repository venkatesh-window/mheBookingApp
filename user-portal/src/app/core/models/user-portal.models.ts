export type BookingType = 'IMMEDIATE' | 'SCHEDULED';

export type BookingStatus =
  | 'CREATED'
  | 'SEARCHING_FOR_DRIVER'
  | 'DRIVER_NOT_FOUND'
  | 'ACCEPTED'
  | 'EN_ROUTE_TO_PICKUP'
  | 'ARRIVED_AT_PICKUP'
  | 'OTP_PENDING'
  | 'PICKUP_VERIFIED'
  | 'EN_ROUTE_TO_DESTINATION'
  | 'ARRIVED_AT_DESTINATION'
  | 'COMPLETED'
  | 'CANCELLED'
  | 'EXPIRED'
  | 'FAILED';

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

export interface FactoryContext {
  factoryId: string;
  factoryCode: string;
  factoryName: string;
  timezone: string;
  centerLatitude: number;
  centerLongitude: number;
  geofenceRadiusMeters: number;
  geofencePolygonGeoJson?: string | null;
  contextType: string;
  driverId?: string | null;
  deviceOrStationCode?: string | null;
  dispatchConfig: FactoryDispatchConfig;
}

export interface FactoryLocation {
  id: string;
  code: string;
  name: string;
  locationType: string;
  zoneName: string;
  latitude: number;
  longitude: number;
  localX?: number | null;
  localY?: number | null;
  isPickupAllowed: boolean;
  isDropAllowed: boolean;
}

export interface FactoryRoadSegment {
  id: string;
  edgeCode: string;
  roadType: string;
  startLatitude: number;
  startLongitude: number;
  endLatitude: number;
  endLongitude: number;
}

export interface MheTypeSummary {
  id: string;
  code: string;
  name: string;
  description: string;
  minCapacityKg: number;
  maxCapacityKg: number;
  defaultSpeedMps: number;
  iconKey: string;
  specsJson?: string | null;
  totalOperationalUnits: number;
  currentlyAvailableUnits: number;
}

export interface BookingLocationInput {
  factoryLocationId: string | null;
  label: string;
  latitude: number;
  longitude: number;
}

export interface CreateBookingRequest {
  mheTypeId: string;
  requiredCapacityKg: number | null;
  bookingType: BookingType;
  scheduledStartAt: string | null;
  estimatedDurationMinutes: number;
  requestedStationLabel?: string | null;
  pickup: BookingLocationInput;
  drop: BookingLocationInput;
  notes?: string | null;
}

export interface SearchingAvailableVehicle {
  assetNumber: string;
  mheTypeName: string;
  latitude: number;
  longitude: number;
  distanceFromPickupMeters: number;
}

export interface ScheduledAvailableVehicle {
  assetId: string;
  assetNumber: string;
  mheTypeId: string;
  mheTypeCode: string;
  mheTypeName: string;
  capacityKg: number;
}

export interface ScheduledAvailabilityResponse {
  windowStartUtc: string;
  windowEndUtc: string;
  totalMatchingOperationalVehicles: number;
  allocatedBookingsInWindow: number;
  unassignedScheduledBookingsInWindow: number;
  netAvailableVehicleCount: number;
  qualifiedDriversCount: number;
  canSchedule: boolean;
  summaryMessage: string;
  availableVehicles: ScheduledAvailableVehicle[];
}

export interface BookingLocation {
  role: 'PICKUP' | 'DROP';
  factoryLocationId?: string | null;
  label: string;
  latitude: number;
  longitude: number;
}

export interface AllocatedMheSummary {
  assetId: string;
  assetNumber: string;
  mheTypeCode: string;
  mheTypeName: string;
  capacityKg: number;
}

export interface AssignedDriverSummary {
  driverId: string;
  driverCode: string;
  displayName: string;
  currentLatitude?: number | null;
  currentLongitude?: number | null;
  lastLocationAt?: string | null;
}

export interface RouteSummary {
  legType: string;
  totalDistanceMeters: number;
  estimatedDurationSeconds: number;
  polyline: number[][];
  nodeIds: string[];
  isAvailable: boolean;
  unavailableReason?: string | null;
  routeId?: string | null;
  edgeIds?: string[];
  startNodeId?: string | null;
  destinationNodeId?: string | null;
  algorithmIdentifier?: string;
  calculatedAtUtc?: string | null;
  routeStatus?: string;
}

export interface RouteDetails {
  routeId: string;
  factoryId: string;
  bookingId: string;
  legType: string;
  routeVersion: number;
  startNodeId?: string | null;
  destinationNodeId?: string | null;
  nodeIds: string[];
  edgeIds: string[];
  polyline: number[][];
  totalDistanceMeters: number;
  estimatedDurationSeconds: number;
  calculatedAtUtc: string;
  algorithmIdentifier: string;
  routeStatus: string;
  isAvailable: boolean;
  unavailableReason?: string | null;
}

export interface BookingStatusHistory {
  previousStatus?: string | null;
  newStatus: string;
  actorType: string;
  actorId: string;
  reason?: string | null;
  occurredAt: string;
}

export interface BookingResponse {
  bookingId: string;
  bookingReference: string;
  factoryId: string;
  status: BookingStatus;
  bookingType: BookingType;
  isScheduled: boolean;
  scheduledStartAt?: string | null;
  estimatedDurationMinutes: number;
  scheduledReleaseAt?: string | null;
  mheTypeId: string;
  mheTypeCode: string;
  mheTypeName: string;
  requiredCapacityKg?: number | null;
  requestedStationLabel: string;
  dispatchAttemptNumber: number;
  currentSearchRadiusMeters: number;
  maxSearchRadiusMeters: number;
  expansionIntervalSeconds: number;
  dispatchStartedAt?: string | null;
  nextRadiusExpansionAt?: string | null;
  eligibleDriversNotifiedCount: number;
  pickup: BookingLocation;
  drop: BookingLocation;
  allocatedMheAsset?: AllocatedMheSummary | null;
  assignedDriver?: AssignedDriverSummary | null;
  activeRoute?: RouteSummary | null;
  pickupOtpForUserOnly?: string | null;
  pickupOtpExpiresAtUtc?: string | null;
  pickupOtpResendAvailableAtUtc?: string | null;
  arrivedAtPickupAt?: string | null;
  arrivedAtDestinationAt?: string | null;
  driverDeliverySubmittedAt?: string | null;
  awaitingEmployeeDeliveryConfirmation?: boolean;
  acceptedAt?: string | null;
  pickupVerifiedAt?: string | null;
  completedAt?: string | null;
  createdAt: string;
  history: BookingStatusHistory[];
}

export interface BookingSearchProgress {
  bookingId: string;
  bookingReference: string;
  status: BookingStatus;
  currentSearchRadiusMeters: number;
  maxSearchRadiusMeters: number;
  expansionIntervalSeconds: number;
  nextExpansionAtUtc?: string | null;
  eligibleDriversNotifiedCount: number;
}

export interface DriverLocationUpdated {
  bookingId: string;
  driverId: string;
  latitude: number;
  longitude: number;
  matchedEdgeId?: string | null;
  remainingDistanceMeters?: number | null;
  etaSeconds?: number | null;
  lastUpdatedAtUtc: string;
  isStale: boolean;
  connectivityStatus: string;
  accuracyMeters?: number | null;
  speedMps?: number | null;
  headingDeg?: number | null;
  estimatedArrivalAtUtc?: string | null;
  etaStatus?: string;
  etaConfidence?: string;
  activeRouteId?: string | null;
  rawLatitude?: number | null;
  rawLongitude?: number | null;
  filteredLatitude?: number | null;
  filteredLongitude?: number | null;
  matchedLatitude?: number | null;
  matchedLongitude?: number | null;
  mapMatchConfidence?: number | null;
  processingMode?: string;
}

export interface TrackingSnapshot {
  bookingId: string;
  driverId: string;
  bookingStatus: BookingStatus;
  driverLatitude?: number | null;
  driverLongitude?: number | null;
  lastLocationAtUtc?: string | null;
  isStale: boolean;
  connectivityStatus: string;
  activeRoute?: RouteSummary | null;
  accuracyMeters?: number | null;
  speedMps?: number | null;
  headingDeg?: number | null;
  remainingDistanceMeters?: number | null;
  etaSeconds?: number | null;
  estimatedArrivalAtUtc?: string | null;
  etaStatus?: string;
  etaConfidence?: string;
  matchedEdgeId?: string | null;
  consecutiveDeviationCount?: number;
  rawLatitude?: number | null;
  rawLongitude?: number | null;
  filteredLatitude?: number | null;
  filteredLongitude?: number | null;
  matchedLatitude?: number | null;
  matchedLongitude?: number | null;
  mapMatchConfidence?: number | null;
  processingMode?: string;
}

export interface RouteUpdatedEvent {
  bookingId: string;
  factoryId: string;
  route: RouteDetails;
  triggerReason: string;
  occurredAtUtc: string;
}

export interface RouteDeviationDetectedEvent {
  bookingId: string;
  factoryId: string;
  driverId: string;
  eventType: string;
  deviationDistanceMeters: number;
  latitude: number;
  longitude: number;
  matchedEdgeId?: string | null;
  routeRecalculated: boolean;
  newRoute?: RouteSummary | null;
  detectedAtUtc: string;
}

export interface DriverLocationHistoryItem {
  locationId: string;
  clientPointId?: string | null;
  latitude: number;
  longitude: number;
  matchedEdgeId?: string | null;
  accuracyMeters?: number | null;
  speedMps?: number | null;
  headingDeg?: number | null;
  isOfflineSynced: boolean;
  clientTimestampUtc: string;
  receivedAtUtc: string;
  rawLatitude?: number | null;
  rawLongitude?: number | null;
  filteredLatitude?: number | null;
  filteredLongitude?: number | null;
  matchedLatitude?: number | null;
  matchedLongitude?: number | null;
  mapMatchConfidence?: number | null;
  processingMode?: string;
}

export interface OtpGeneratedEvent {
  bookingId: string;
  otpId?: string;
  otpCode: string;
  expiresAtUtc: string;
  resendAvailableAtUtc?: string;
  ttlSeconds?: number;
  resendCooldownSeconds?: number;
  generationSequence?: number;
}

export interface UserPickupOtpResponse {
  bookingId: string;
  bookingStatus: BookingStatus;
  otpAvailable: boolean;
  otpCode?: string | null;
  otpId?: string | null;
  expiresAtUtc?: string | null;
  remainingSeconds: number;
  resendCooldownRemainingSeconds: number;
  canResend: boolean;
  attemptsUsed: number;
  maxAttempts: number;
  isLocked: boolean;
  lockedUntilUtc?: string | null;
}

export interface PickupVerificationStatusChangedEvent {
  bookingId: string;
  bookingStatus: BookingStatus;
  otpPending: boolean;
  expiresAtUtc?: string | null;
  resendAvailableAtUtc?: string | null;
  attemptsUsed: number;
  attemptsRemaining: number;
  maxAttempts: number;
  isLocked: boolean;
  lockedUntilUtc?: string | null;
  pickupVerifiedAtUtc?: string | null;
  occurredAtUtc: string;
}

export interface PickupVerifiedEvent {
  bookingId: string;
  driverId: string;
  pickupVerifiedAtUtc: string;
  status: BookingStatus;
}

export interface DeliveryCompletionPendingEvent {
  bookingId: string;
  driverId: string;
  arrivedAtDestinationAtUtc: string;
  driverSubmittedAtUtc: string;
  message: string;
}

export interface DeliveryCompletionResponse {
  bookingId: string;
  status: BookingStatus;
  awaitingEmployeeConfirmation: boolean;
  arrivedAtDestinationAtUtc?: string | null;
  driverSubmittedAtUtc?: string | null;
  completedAtUtc?: string | null;
  confirmedByActor?: string | null;
  distanceToDropMeters?: number | null;
}

export interface DeliveryCompletedEvent {
  bookingId: string;
  driverId?: string;
  confirmedByActor?: string;
  completedAtUtc?: string;
  bookingReference?: string;
  mheAssetNumber?: string;
  driverName?: string;
  pickupVerifiedAtUtc?: string | null;
  deliveredAtUtc?: string;
  durationSeconds?: number;
}

export interface CreatePilotFeedbackRequest {
  category: string;
  severity: 'INFO' | 'WARNING' | 'CRITICAL';
  title: string;
  description: string;
  bookingReference?: string | null;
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
