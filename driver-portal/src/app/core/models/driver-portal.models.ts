import { EquipmentAttributes } from '../auth/driver-context.store';

export type DriverAvailabilityStatus = 'AVAILABLE' | 'ON_TRIP' | 'ON_BREAK' | 'OFFLINE';

export interface DriverFactoryLocation {
  id: string;
  factoryId: string;
  code: string;
  name: string;
  locationType: string;
  zoneName: string;
  latitude: number;
  longitude: number;
  isPickupAllowed: boolean;
  isDropAllowed: boolean;
}

export interface DriverRoadSegment {
  id: string;
  edgeCode: string;
  roadType: string;
  startLatitude: number;
  startLongitude: number;
  endLatitude: number;
  endLongitude: number;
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
  bookingStatus: string;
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

export interface DriverBookingSummary {
  bookingId: string;
  bookingReference: string;
  status: string;
  mheTypeName: string;
  allocatedMheAssetNumber?: string | null;
  pickup: BookingLocation;
  drop: BookingLocation;
  createdAt: string;
  acceptedAt?: string | null;
  completedAt?: string | null;
}

export interface DriverActiveBooking {
  bookingId: string;
  bookingReference: string;
  factoryId: string;
  status: string;
  mheTypeId: string;
  mheTypeCode: string;
  mheTypeName: string;
  requiredCapacityKg?: number | null;
  pickup: BookingLocation;
  drop: BookingLocation;
  allocatedMheAsset?: AllocatedMheSummary | null;
  activeRoute?: RouteSummary | null;
  acceptedAt?: string | null;
  arrivedAtPickupAt?: string | null;
  pickupVerifiedAt?: string | null;
  arrivedAtDestinationAt?: string | null;
  driverDeliverySubmittedAt?: string | null;
  awaitingEmployeeDeliveryConfirmation?: boolean;
  completedAt?: string | null;
  createdAt: string;
}

export interface DriverProfile {
  driverId: string;
  driverCode: string;
  displayName: string;
  badgeNumber: string;
  factoryId: string;
  factoryName: string;
  availabilityStatus: DriverAvailabilityStatus;
  isOnline: boolean;
  currentLatitude?: number | null;
  currentLongitude?: number | null;
  lastLocationAt?: string | null;
  lastHeartbeatAt?: string | null;
  qualifiedMheTypeCodes: string[];
  assignedMheAsset?: {
    assetId: string;
    assetNumber: string;
    mheTypeId: string;
    mheTypeCode: string;
    mheTypeName: string;
    capacityKg: number;
    operationalStatus: string;
    availabilityStatus: string;
    attributes?: EquipmentAttributes | null;
  } | null;
  activeBooking?: DriverActiveBooking | null;
  recentAssignments: DriverBookingSummary[];
}

export interface IncomingBookingRequest {
  bookingId: string;
  bookingReference: string;
  factoryId: string;
  mheTypeId: string;
  mheTypeCode: string;
  mheTypeName: string;
  requiredCapacityKg?: number | null;
  pickup: BookingLocation;
  drop: BookingLocation;
  approximateDistanceMeters: number;
  notifiedAtRadiusMeters: number;
  requestedAtUtc: string;
  offerExpiresAtUtc?: string | null;
}

export interface AcceptBookingResponse {
  bookingId: string;
  bookingReference: string;
  status: string;
  allocatedMheAsset: AllocatedMheSummary;
  pickup: BookingLocation;
  drop: BookingLocation;
  routeToPickup?: RouteSummary | null;
  acceptedAtUtc: string;
}

export interface RecordLocationRequest {
  pointId: string;
  bookingId: string | null;
  latitude: number;
  longitude: number;
  accuracyMeters: number | null;
  speedMps: number | null;
  headingDeg: number | null;
  clientTimestampUtc: string;
}

export interface BatchLocationSyncResponse {
  acceptedCount: number;
  duplicateCount: number;
  rejectedCount: number;
  latestAcceptedTimestampUtc?: string | null;
}

export interface DriverArrivalRequest {
  latitude: number;
  longitude: number;
  accuracyMeters: number;
  clientTimestampUtc: string;
  mheAssetId?: string | null;
}

export interface ArriveAtPickupResponse {
  bookingId: string;
  status: string;
  distanceToPickupMeters: number;
  arrivedAtPickupAtUtc: string;
  otpExpiresAtUtc: string;
  otpResendAvailableAtUtc: string;
  attemptsRemaining: number;
  maxAttempts: number;
}

export interface VerifyPickupOtpRequest {
  otpCode: string;
  latitude?: number | null;
  longitude?: number | null;
  accuracyMeters?: number | null;
  clientTimestampUtc?: string | null;
}

export interface VerifyPickupOtpResponse {
  bookingId: string;
  status: string;
  pickupVerifiedAtUtc: string;
  destinationRoute?: RouteDetails | null;
  routeState: string;
}

export interface ArriveAtDestinationResponse {
  bookingId: string;
  status: string;
  distanceToDropMeters: number;
  arrivedAtDestinationAtUtc: string;
  requireEmployeeDeliveryConfirmation: boolean;
}

export interface CompleteDeliveryRequest {
  latitude: number;
  longitude: number;
  accuracyMeters: number;
  clientTimestampUtc: string;
  mheAssetId?: string | null;
  completionNotes?: string | null;
}

export interface DeliveryCompletionResponse {
  bookingId: string;
  status: string;
  awaitingEmployeeConfirmation: boolean;
  arrivedAtDestinationAtUtc?: string | null;
  driverSubmittedAtUtc?: string | null;
  completedAtUtc?: string | null;
  confirmedByActor?: string | null;
  distanceToDropMeters?: number | null;
}

export interface PickupVerificationStatusChangedEvent {
  bookingId: string;
  bookingStatus: string;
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
  status: string;
}

export interface DeliveryCompletionPendingEvent {
  bookingId: string;
  driverId: string;
  arrivedAtDestinationAtUtc: string;
  driverSubmittedAtUtc: string;
  message: string;
}

export interface DeliveryCompletedEvent {
  bookingId: string;
  driverId: string;
  confirmedByActor: string;
  completedAtUtc: string;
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
  bookingReference?: string | null;
  source: string;
  category: string;
  severity: string;
  status: string;
  title: string;
  description: string;
  createdAtUtc: string;
}
