// Shared API & SignalR Contract Specification (v1) for User Portal & Driver Portal
// Each Angular 19 workspace maintains its own independent typed interfaces aligned with these backend contracts.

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

export interface FactoryDispatchConfigContract {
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
}

export interface FactoryContextContract {
  factoryId: string;
  factoryCode: string;
  factoryName: string;
  timezone: string;
  centerLatitude: number;
  centerLongitude: number;
  geofenceRadiusMeters: number;
  geofencePolygonGeoJson?: string | null;
  contextType: 'USER_PORTAL' | 'DRIVER_PORTAL' | 'FACTORY_ADMIN';
  driverId?: string | null;
  deviceOrStationCode?: string | null;
  dispatchConfig: FactoryDispatchConfigContract;
}

export interface FactoryLocationContract {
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

export interface MheTypeSummaryContract {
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

export interface BookingLocationInputContract {
  factoryLocationId: string | null;
  label: string;
  latitude: number;
  longitude: number;
}

export interface CreateBookingRequestContract {
  mheTypeId: string;
  requiredCapacityKg: number | null;
  bookingType: BookingType;
  scheduledStartAt: string | null;
  estimatedDurationMinutes: number;
  requestedStationLabel?: string | null;
  pickup: BookingLocationInputContract;
  drop: BookingLocationInputContract;
  notes?: string | null;
}

export interface ScheduledAvailableVehicleContract {
  assetId: string;
  assetNumber: string;
  mheTypeId: string;
  mheTypeCode: string;
  mheTypeName: string;
  capacityKg: number;
}

export interface ScheduledAvailabilityResponseContract {
  windowStartUtc: string;
  windowEndUtc: string;
  totalMatchingOperationalVehicles: number;
  allocatedBookingsInWindow: number;
  unassignedScheduledBookingsInWindow: number;
  netAvailableVehicleCount: number;
  qualifiedDriversCount: number;
  canSchedule: boolean;
  summaryMessage: string;
  availableVehicles: ScheduledAvailableVehicleContract[];
}

export interface BookingLocationContract {
  role: 'PICKUP' | 'DROP';
  factoryLocationId?: string | null;
  label: string;
  latitude: number;
  longitude: number;
}

export interface AllocatedMheSummaryContract {
  assetId: string;
  assetNumber: string;
  mheTypeCode: string;
  mheTypeName: string;
  capacityKg: number;
}

export interface AssignedDriverSummaryContract {
  driverId: string;
  driverCode: string;
  displayName: string;
  currentLatitude?: number | null;
  currentLongitude?: number | null;
  lastLocationAt?: string | null;
}

export interface RouteSummaryContract {
  legType: string;
  totalDistanceMeters: number;
  estimatedDurationSeconds: number;
  polyline: number[][];
  nodeIds: string[];
  isAvailable: boolean;
  unavailableReason?: string | null;
}

export interface BookingStatusHistoryContract {
  previousStatus?: string | null;
  newStatus: string;
  actorType: string;
  actorId: string;
  reason?: string | null;
  occurredAt: string;
}

export interface BookingResponseContract {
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
  pickup: BookingLocationContract;
  drop: BookingLocationContract;
  allocatedMheAsset?: AllocatedMheSummaryContract | null;
  assignedDriver?: AssignedDriverSummaryContract | null;
  activeRoute?: RouteSummaryContract | null;
  pickupOtpForUserOnly?: string | null;
  acceptedAt?: string | null;
  pickupVerifiedAt?: string | null;
  completedAt?: string | null;
  createdAt: string;
  history: BookingStatusHistoryContract[];
}

export interface BookingSearchProgressContract {
  bookingId: string;
  bookingReference: string;
  status: BookingStatus;
  currentSearchRadiusMeters: number;
  maxSearchRadiusMeters: number;
  expansionIntervalSeconds: number;
  nextExpansionAtUtc?: string | null;
  eligibleDriversNotifiedCount: number;
}

export interface SearchingAvailableVehicleContract {
  assetNumber: string;
  mheTypeName: string;
  latitude: number;
  longitude: number;
  distanceFromPickupMeters: number;
}

export interface DriverProfileContract {
  driverId: string;
  driverCode: string;
  displayName: string;
  badgeNumber: string;
  factoryId: string;
  factoryName: string;
  availabilityStatus: 'AVAILABLE' | 'ON_TRIP' | 'ON_BREAK' | 'OFFLINE';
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
  } | null;
  activeBooking?: BookingResponseContract | null;
  recentAssignments: {
    bookingId: string;
    bookingReference: string;
    status: BookingStatus;
    mheTypeName: string;
    allocatedMheAssetNumber?: string | null;
    pickup: BookingLocationContract;
    drop: BookingLocationContract;
    createdAt: string;
    acceptedAt?: string | null;
    completedAt?: string | null;
  }[];
}

export interface IncomingBookingRequestContract {
  bookingId: string;
  bookingReference: string;
  factoryId: string;
  mheTypeId: string;
  mheTypeCode: string;
  mheTypeName: string;
  requiredCapacityKg?: number | null;
  pickup: BookingLocationContract;
  drop: BookingLocationContract;
  approximateDistanceMeters: number;
  notifiedAtRadiusMeters: number;
  requestedAtUtc: string;
  offerExpiresAtUtc?: string | null;
}

export interface AcceptBookingResponseContract {
  bookingId: string;
  bookingReference: string;
  status: BookingStatus;
  allocatedMheAsset: AllocatedMheSummaryContract;
  pickup: BookingLocationContract;
  drop: BookingLocationContract;
  routeToPickup?: RouteSummaryContract | null;
  acceptedAtUtc: string;
}

export interface RecordLocationRequestContract {
  pointId: string;
  bookingId: string | null;
  latitude: number;
  longitude: number;
  accuracyMeters: number | null;
  speedMps: number | null;
  headingDeg: number | null;
  clientTimestampUtc: string;
}
