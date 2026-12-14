import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { DriverPortalApiService } from '../../core/api/driver-portal-api.service';
import { DriverContextStore } from '../../core/auth/driver-context.store';
import {
  DeliveryCompletedEvent,
  DeliveryCompletionPendingEvent,
  DriverActiveBooking,
  DriverLocationUpdated,
  PickupVerificationStatusChangedEvent,
  PickupVerifiedEvent,
  RouteDetails,
  RouteDeviationDetectedEvent,
  RouteUpdatedEvent,
  TrackingSnapshot
} from '../../core/models/driver-portal.models';
import { OfflineGpsQueueService } from '../../core/offline/offline-gps-queue.service';
import { DriverSignalRService } from '../../core/realtime/driver-signalr.service';
import { DriverMapComponent } from '../../shared/components/driver-map.component';
import { ActiveTripComponent } from './active-trip.component';

describe('ActiveTripComponent (Phase 5)', () => {
  let fixture: ComponentFixture<ActiveTripComponent>;
  let apiSpy: jasmine.SpyObj<DriverPortalApiService>;
  let routeUpdated$: Subject<RouteUpdatedEvent>;
  let deviation$: Subject<RouteDeviationDetectedEvent>;
  let bufferedCountSig = signal(0);

  const bookingId = '11111111-1111-1111-1111-111111111111';
  const sampleBooking: DriverActiveBooking = {
    bookingId,
    bookingReference: 'CAT-DRV-500',
    factoryId: '22222222-2222-2222-2222-222222222222',
    status: 'ACCEPTED',
    mheTypeId: '55555555-5555-5555-5555-555555555555',
    mheTypeCode: 'FL_3T',
    mheTypeName: 'Forklift 3T',
    pickup: { role: 'PICKUP', label: 'Pickup N3', latitude: 22.002, longitude: 72.0 },
    drop: { role: 'DROP', label: 'Drop N4', latitude: 22.003, longitude: 72.0 },
    allocatedMheAsset: {
      assetId: '33333333-3333-3333-3333-333333333333',
      assetNumber: 'MHE-500',
      mheTypeCode: 'FL_3T',
      mheTypeName: 'Forklift 3T',
      capacityKg: 3000
    },
    activeRoute: {
      legType: 'LEG_TO_PICKUP',
      totalDistanceMeters: 222,
      estimatedDurationSeconds: 74,
      polyline: [
        [22.0, 72.0],
        [22.001, 72.0],
        [22.002, 72.0]
      ],
      nodeIds: ['n1', 'n2', 'n3'],
      isAvailable: true,
      unavailableReason: null,
      algorithmIdentifier: 'ASTAR_HAVERSINE_V1',
      routeStatus: 'VALID'
    },
    createdAt: '2026-12-08T10:00:00Z'
  };

  const sampleSnapshot: TrackingSnapshot = {
    bookingId,
    driverId: '44444444-4444-4444-4444-444444444444',
    bookingStatus: 'ACCEPTED',
    driverLatitude: 22.0,
    driverLongitude: 72.0,
    lastLocationAtUtc: '2026-12-08T10:01:00Z',
    isStale: false,
    connectivityStatus: 'ONLINE',
    activeRoute: sampleBooking.activeRoute,
    remainingDistanceMeters: 222,
    etaSeconds: 74,
    estimatedArrivalAtUtc: '2026-12-08T10:02:14Z',
    etaStatus: 'ON_TRACK',
    etaConfidence: 'HIGH'
  };

  beforeEach(async () => {
    localStorage.clear();
    routeUpdated$ = new Subject();
    deviation$ = new Subject();
    bufferedCountSig = signal(0);

    apiSpy = jasmine.createSpyObj<DriverPortalApiService>('DriverPortalApiService', [
      'getProfile',
      'getFactoryLocations',
      'getFactoryRoads',
      'getBookingForTrip',
      'getTrackingLatest',
      'recalculateRoute',
      'reportIssue',
      'startPickupRoute',
      'arriveAtPickup',
      'verifyPickupOtp',
      'arriveAtDestination',
      'completeDelivery'
    ]);
    apiSpy.getFactoryLocations.and.returnValue(of([
      {
        id: 'loc-pt-wh',
        factoryId: sampleBooking.factoryId,
        code: 'FPT-27',
        name: 'PT Warehouse',
        locationType: 'WAREHOUSE',
        zoneName: 'Factory Yard',
        latitude: 13.099269,
        longitude: 79.903978,
        isPickupAllowed: true,
        isDropAllowed: true
      }
    ]));
    apiSpy.getFactoryRoads.and.returnValue(of([
      {
        id: 'road-1',
        edgeCode: 'FPT-RE-R01-S01',
        roadType: 'MAIN_AISLE',
        startLatitude: 13.09375,
        startLongitude: 79.907552,
        endLatitude: 13.093761,
        endLongitude: 79.906844
      }
    ]));
    apiSpy.getProfile.and.returnValue(of({
      driverId: '44444444-4444-4444-4444-444444444444',
      driverCode: 'DRV-500',
      displayName: 'Operator Phase5',
      badgeNumber: 'B-500',
      factoryId: sampleBooking.factoryId,
      factoryName: 'CAT Plant',
      availabilityStatus: 'AVAILABLE',
      isOnline: true,
      qualifiedMheTypeCodes: ['FL_3T'],
      recentAssignments: []
    }));
    apiSpy.getBookingForTrip.and.returnValue(of(sampleBooking));
    apiSpy.getTrackingLatest.and.returnValue(of(sampleSnapshot));
    apiSpy.arriveAtPickup.and.returnValue(of({
      bookingId,
      status: 'OTP_PENDING',
      distanceToPickupMeters: 4.5,
      arrivedAtPickupAtUtc: '2026-12-08T10:03:00Z',
      otpExpiresAtUtc: '2026-12-08T10:08:00Z',
      otpResendAvailableAtUtc: '2026-12-08T10:03:30Z',
      attemptsRemaining: 5,
      maxAttempts: 5
    }));
    apiSpy.verifyPickupOtp.and.returnValue(of({
      bookingId,
      status: 'EN_ROUTE_TO_DESTINATION',
      pickupVerifiedAtUtc: '2026-12-08T10:04:00Z',
      routeState: 'ACTIVE',
      destinationRoute: {
        routeId: 'dest-route-1',
        factoryId: sampleBooking.factoryId,
        bookingId,
        legType: 'LEG_TO_DESTINATION',
        routeVersion: 1,
        nodeIds: ['n3', 'n4'],
        edgeIds: ['e34'],
        polyline: [[22.002, 72.0], [22.003, 72.0]],
        totalDistanceMeters: 111.2,
        estimatedDurationSeconds: 28,
        calculatedAtUtc: '2026-12-08T10:04:00Z',
        algorithmIdentifier: 'ASTAR_HAVERSINE_V1',
        routeStatus: 'VALID',
        isAvailable: true
      }
    }));

    const mockSignalR = {
      connectionState: () => 'connected' as const,
      bookingStatusChanged$: new Subject(),
      driverLocationUpdated$: new Subject<DriverLocationUpdated>(),
      routeUpdated$: routeUpdated$,
      routeDeviationDetected$: deviation$,
      pickupVerificationStatus$: new Subject<PickupVerificationStatusChangedEvent>(),
      pickupVerified$: new Subject<PickupVerifiedEvent>(),
      destinationRouteAvailable$: new Subject<RouteDetails>(),
      deliveryCompletionPending$: new Subject<DeliveryCompletionPendingEvent>(),
      deliveryCompleted$: new Subject<DeliveryCompletedEvent>(),
      ensureConnected: () => Promise.resolve()
    };

    const mockOfflineQueue = {
      bufferedCount: bufferedCountSig.asReadonly(),
      syncing: () => false,
      lastSyncMessage: () => null,
      refreshCount: () => Promise.resolve(),
      flushPendingQueue: () => Promise.resolve(null),
      sendOrBufferGps: () => Promise.resolve({ buffered: true })
    };

    await TestBed.configureTestingModule({
      imports: [ActiveTripComponent],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ bookingId }) } } },
        { provide: DriverPortalApiService, useValue: apiSpy },
        { provide: DriverSignalRService, useValue: mockSignalR },
        { provide: OfflineGpsQueueService, useValue: mockOfflineQueue }
      ]
    }).compileComponents();

    const store = TestBed.inject(DriverContextStore);
    store.setProvisionedToken('driver-test-token');

    fixture = TestBed.createComponent(ActiveTripComponent);
    fixture.detectChanges();
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('initializes navigation map with persistent driver marker, A* route, and updates offline count badge', () => {
    const mapComp = fixture.debugElement.query(By.directive(DriverMapComponent)).componentInstance as DriverMapComponent;
    expect(mapComp.hasDriverMarkerInstance).toBeTrue();
    expect(mapComp.currentDriverMarkerLatLng?.lat).toBeCloseTo(22.0, 4);
    expect(mapComp.locations().length).toBe(1);
    expect(mapComp.roads().length).toBe(1);

    bufferedCountSig.set(3);
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent || '';
    expect(text).toContain('Buffered Points: 3');
    expect(text).toContain('A* Route Active');
    expect(text).toContain('Pickup Location');
    expect(text).toContain('Drop Location');
    expect(text).toContain('Shortest Route to Pickup');
    expect(text).toContain('20m Geofence');
    expect(text).toContain('Arrived at Pickup (Trigger OTP)');
    expect(text).not.toContain('Start Route to Pickup');
    expect(text).not.toContain('Report Route Block or Delay');
    expect(text).not.toContain('Live GPS Telemetry');
    expect(text).not.toContain('Recalculate Route');
    expect(text).not.toContain('Allocated MHE Asset');
    expect(text).not.toContain('Navigation & ETA');
  });

  it('handles GPS permission denial explicitly without fabricating coordinates and shows no-route state cleanly', () => {
    const mockGeo = {
      watchPosition: (_ok: PositionCallback, err: PositionErrorCallback) => {
        err({ code: 1, message: 'User denied Geolocation', PERMISSION_DENIED: 1, POSITION_UNAVAILABLE: 2, TIMEOUT: 3 });
        return 99;
      },
      clearWatch: () => undefined
    };
    spyOnProperty(navigator, 'geolocation', 'get').and.returnValue(mockGeo as unknown as Geolocation);

    fixture.componentInstance.simulationActive.set(false);
    fixture.componentInstance.liveLat.set(null);
    fixture.componentInstance.liveLon.set(null);
    fixture.componentInstance.startGpsWatch();
    fixture.detectChanges();

    expect(fixture.componentInstance.gpsWatchStatus()).toBe('PERMISSION_DENIED');
    expect(fixture.componentInstance.liveLat()).toBeNull();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Location permission denied');

    fixture.componentInstance.activeRoute.set({
      legType: 'LEG_TO_PICKUP',
      totalDistanceMeters: 0,
      estimatedDurationSeconds: 0,
      polyline: [],
      nodeIds: [],
      isAvailable: false,
      unavailableReason: 'NO_VALID_ROUTE'
    });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('NO_VALID_ROUTE');
  });

  it('shows route deviation alert and updates route polyline dynamically on RouteUpdated', () => {
    deviation$.next({
      bookingId,
      factoryId: sampleBooking.factoryId,
      driverId: '44444444-4444-4444-4444-444444444444',
      eventType: 'OFF_ROUTE',
      deviationDistanceMeters: 62,
      latitude: 22.001,
      longitude: 72.001,
      routeRecalculated: true,
      detectedAtUtc: '2026-12-08T10:02:00Z'
    });
    routeUpdated$.next({
      bookingId,
      factoryId: sampleBooking.factoryId,
      triggerReason: 'ROUTE_DEVIATION_DETECTED',
      occurredAtUtc: '2026-12-08T10:02:00Z',
      route: {
        routeId: '66666666-6666-6666-6666-666666666666',
        factoryId: sampleBooking.factoryId,
        bookingId,
        legType: 'LEG_TO_PICKUP',
        routeVersion: 2,
        nodeIds: ['ne', 'n3'],
        edgeIds: ['ee3'],
        polyline: [
          [22.001, 72.0012],
          [22.002, 72.0]
        ],
        totalDistanceMeters: 166,
        estimatedDurationSeconds: 55,
        calculatedAtUtc: '2026-12-08T10:02:00Z',
        algorithmIdentifier: 'ASTAR_HAVERSINE_V1',
        routeStatus: 'RECALCULATED',
        isAvailable: true
      }
    });
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent || '';
    expect(text).toContain('Off-route deviation');
    expect(fixture.componentInstance.activeRoute()?.totalDistanceMeters).toBe(166);
  });

  it('supports touch OTP keypad, enforces online requirement for OTP/delivery, and activates LEG_TO_DESTINATION', () => {
    fixture.componentInstance.booking.set({ ...sampleBooking, status: 'OTP_PENDING' });
    fixture.detectChanges();

    ['1', '2', '3', '4', '5', '6'].forEach((k) => fixture.componentInstance.pressKeypad(k));
    expect(fixture.componentInstance.otpInput()).toBe('123456');
    fixture.componentInstance.pressKeypad('Del');
    expect(fixture.componentInstance.otpInput()).toBe('12345');
    fixture.componentInstance.pressKeypad('9');
    expect(fixture.componentInstance.otpInput()).toBe('123459');

    // Offline guard disables verification API call
    const store = TestBed.inject(DriverContextStore);
    const onlineSpy = spyOn(store, 'browserOnline').and.returnValue(false);
    fixture.detectChanges();
    fixture.componentInstance.submitOtpVerification();
    expect(apiSpy.verifyPickupOtp).not.toHaveBeenCalled();

    // Online verify invokes backend and switches map route to LEG_TO_DESTINATION
    onlineSpy.and.returnValue(true);
    apiSpy.getBookingForTrip.and.returnValue(of({
      ...sampleBooking,
      status: 'EN_ROUTE_TO_DESTINATION',
      pickupVerifiedAt: '2026-12-08T10:04:00Z'
    }));
    fixture.componentInstance.submitOtpVerification();
    fixture.detectChanges();

    expect(apiSpy.verifyPickupOtp).toHaveBeenCalled();
    expect(fixture.componentInstance.activeRoute()?.legType).toBe('LEG_TO_DESTINATION');
    expect(fixture.componentInstance.otpInput()).toBe('');

    const locSubj = TestBed.inject(DriverSignalRService).driverLocationUpdated$ as Subject<DriverLocationUpdated>;
    locSubj.next({
      bookingId,
      driverId: '44444444-4444-4444-4444-444444444444',
      latitude: 22.0025,
      longitude: 72.0,
      lastUpdatedAtUtc: '2026-12-08T10:05:00Z',
      isStale: false,
      connectivityStatus: 'ONLINE',
      matchedLatitude: 22.0025,
      matchedLongitude: 72.0,
      mapMatchConfidence: 0.91,
      processingMode: 'KALMAN_HMM_VITERBI'
    });
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent || '';
    expect(text).toContain('Shortest Route: Pickup to Drop Location');
    expect(text).toContain('Complete Delivery');
    expect(text).toContain('KALMAN_HMM_VITERBI');
    expect(text).not.toContain('Arrived at Drop Location');
    expect(text).not.toContain('Send Sample Point');
    expect(text).not.toContain('Manual Yard GPS Sample');
  });

  it('simulates MHE traveling vertex-by-vertex along A* LEG_TO_PICKUP and LEG_TO_DESTINATION without Kalman echo backtracking', async () => {
    const cmp = fixture.componentInstance;
    const queue = TestBed.inject(OfflineGpsQueueService);
    const sendSpy = spyOn(queue, 'sendOrBufferGps').and.resolveTo({ buffered: false });

    // Road polyline starting ~54m south of Pickup N3 with intermediate corner
    cmp.booking.set({ ...sampleBooking, status: 'EN_ROUTE_TO_PICKUP' });
    cmp.activeRoute.set({
      legType: 'LEG_TO_PICKUP',
      totalDistanceMeters: 54,
      estimatedDurationSeconds: 18,
      polyline: [
        [22.0015, 72.0],
        [22.00175, 72.0001],
        [22.002, 72.0]
      ],
      nodeIds: ['n1', 'n2', 'n3'],
      isAvailable: true,
      unavailableReason: null,
      routeId: 'sim-pickup-route',
      algorithmIdentifier: 'ASTAR_HAVERSINE_V1',
      routeStatus: 'VALID'
    });

    await cmp.stepSimulatedRouteGps();
    const firstLat = cmp.liveLat()!;
    expect(firstLat).toBeGreaterThan(22.0015);

    // Server Kalman echo slightly behind simulated vehicle must NOT pull simulation backwards
    const locSubj = TestBed.inject(DriverSignalRService).driverLocationUpdated$ as Subject<DriverLocationUpdated>;
    locSubj.next({
      bookingId,
      driverId: '44444444-4444-4444-4444-444444444444',
      latitude: 22.0014,
      longitude: 72.0,
      lastUpdatedAtUtc: '2026-12-08T10:01:00Z',
      isStale: false,
      connectivityStatus: 'ONLINE'
    });
    expect(cmp.liveLat()).toBe(firstLat);

    // Finish pickup leg into 20m Pickup Geofence
    for (let i = 0; i < 6; i++) {
      await cmp.stepSimulatedRouteGps();
    }
    fixture.detectChanges();
    expect(cmp.liveLat()).toBeCloseTo(22.002, 4);
    expect(cmp.simProgressText()).toContain('Simulated MHE inside 20m Pickup Geofence');

    // Switch to LEG_TO_DESTINATION -> simulated MHE resets to Pickup and travels into 20m Drop Geofence
    cmp.booking.set({ ...sampleBooking, status: 'EN_ROUTE_TO_DESTINATION' });
    cmp.activeRoute.set({
      legType: 'LEG_TO_DESTINATION',
      totalDistanceMeters: 111,
      estimatedDurationSeconds: 28,
      polyline: [
        [22.002, 72.0],
        [22.0025, 72.0001],
        [22.003, 72.0]
      ],
      nodeIds: ['n3', 'n3b', 'n4'],
      isAvailable: true,
      unavailableReason: null,
      routeId: 'sim-dest-route',
      algorithmIdentifier: 'ASTAR_HAVERSINE_V1',
      routeStatus: 'VALID'
    });

    await cmp.stepSimulatedRouteGps();
    expect(cmp.liveLat()).toBeGreaterThan(22.002);
    expect(cmp.liveLat()).toBeLessThan(22.003);

    for (let i = 0; i < 8; i++) {
      await cmp.stepSimulatedRouteGps();
    }
    fixture.detectChanges();
    expect(cmp.liveLat()).toBeCloseTo(22.003, 4);
    expect(cmp.simProgressText()).toContain('Simulated MHE inside 20m Drop Geofence');
    expect(sendSpy).toHaveBeenCalled();
  });
});
