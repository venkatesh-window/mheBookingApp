import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { UserPortalApiService } from '../../core/api/user-portal-api.service';
import { FactoryContextStore } from '../../core/auth/factory-context.store';
import {
  BookingResponse,
  DeliveryCompletedEvent,
  DeliveryCompletionPendingEvent,
  DriverLocationUpdated,
  OtpGeneratedEvent,
  PickupVerificationStatusChangedEvent,
  PickupVerifiedEvent,
  RouteDetails,
  RouteDeviationDetectedEvent,
  RouteUpdatedEvent,
  TrackingSnapshot
} from '../../core/models/user-portal.models';
import { UserSignalRService } from '../../core/realtime/user-signalr.service';
import { FactoryMapComponent } from '../../shared/components/factory-map.component';
import { LiveTrackingComponent } from './live-tracking.component';

describe('LiveTrackingComponent (Phase 5)', () => {
  let fixture: ComponentFixture<LiveTrackingComponent>;
  let apiSpy: jasmine.SpyObj<UserPortalApiService>;
  let loc$: Subject<DriverLocationUpdated>;
  let routeUpdated$: Subject<RouteUpdatedEvent>;
  let deviation$: Subject<RouteDeviationDetectedEvent>;
  let connState = signal<'disconnected' | 'connecting' | 'connected' | 'reconnecting'>('connected');

  const bookingId = '11111111-1111-1111-1111-111111111111';
  const sampleBooking: BookingResponse = {
    bookingId,
    bookingReference: 'CAT-TEST-500',
    factoryId: '22222222-2222-2222-2222-222222222222',
    status: 'ACCEPTED',
    bookingType: 'IMMEDIATE',
    isScheduled: false,
    mheTypeId: '55555555-5555-5555-5555-555555555555',
    mheTypeCode: 'FL_3T',
    mheTypeName: 'Forklift 3T',
    estimatedDurationMinutes: 30,
    requestedStationLabel: 'LINE-1',
    dispatchAttemptNumber: 1,
    currentSearchRadiusMeters: 100,
    maxSearchRadiusMeters: 500,
    expansionIntervalSeconds: 13,
    eligibleDriversNotifiedCount: 1,
    pickup: { role: 'PICKUP', label: 'Dock A', latitude: 22.002, longitude: 72.0 },
    drop: { role: 'DROP', label: 'Bay B', latitude: 22.003, longitude: 72.0 },
    allocatedMheAsset: {
      assetId: '33333333-3333-3333-3333-333333333333',
      assetNumber: 'MHE-500',
      mheTypeCode: 'FL_3T',
      mheTypeName: 'Forklift 3T',
      capacityKg: 3000
    },
    assignedDriver: {
      driverId: '44444444-4444-4444-4444-444444444444',
      driverCode: 'DRV-500',
      displayName: 'Operator Phase5',
      currentLatitude: 22.0,
      currentLongitude: 72.0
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
    createdAt: '2026-12-08T10:00:00Z',
    history: []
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
    loc$ = new Subject();
    routeUpdated$ = new Subject();
    deviation$ = new Subject();
    connState = signal<'disconnected' | 'connecting' | 'connected' | 'reconnecting'>('connected');

    apiSpy = jasmine.createSpyObj<UserPortalApiService>('UserPortalApiService', [
      'getBooking',
      'getBookingTracking',
      'getFactoryLocations',
      'getFactoryRoads',
      'recalculateRoute',
      'reportIssue',
      'cancelBooking',
      'getPickupOtp',
      'resendPickupOtp',
      'confirmDelivery'
    ]);
    apiSpy.getBooking.and.returnValue(of(sampleBooking));
    apiSpy.getBookingTracking.and.returnValue(of(sampleSnapshot));
    apiSpy.getFactoryLocations.and.returnValue(of([
      {
        id: 'loc-bay7',
        code: 'FPT-35',
        name: 'Bay-7',
        locationType: 'BAY',
        zoneName: 'Factory Yard',
        latitude: 13.097053,
        longitude: 79.903855,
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
    apiSpy.cancelBooking.and.returnValue(of({
      ...sampleBooking,
      status: 'CANCELLED',
      history: [{ newStatus: 'CANCELLED', actorType: 'USER_PORTAL', actorId: 'open', reason: 'Cancelled from UI test', occurredAt: '2026-12-08T10:02:00Z' }]
    }));
    apiSpy.reportIssue.and.returnValue(of({ bookingId, status: 'RECORDED' }));
    apiSpy.getPickupOtp.and.returnValue(of({
      bookingId,
      bookingStatus: 'OTP_PENDING',
      otpAvailable: true,
      otpCode: '654321',
      remainingSeconds: 295,
      resendCooldownRemainingSeconds: 0,
      canResend: true,
      attemptsUsed: 0,
      maxAttempts: 5,
      isLocked: false
    }));
    apiSpy.resendPickupOtp.and.returnValue(of({
      bookingId,
      bookingStatus: 'OTP_PENDING',
      otpAvailable: true,
      otpCode: '777888',
      remainingSeconds: 300,
      resendCooldownRemainingSeconds: 30,
      canResend: false,
      attemptsUsed: 0,
      maxAttempts: 5,
      isLocked: false
    }));
    apiSpy.confirmDelivery.and.returnValue(of({
      bookingId,
      status: 'COMPLETED',
      awaitingEmployeeConfirmation: false,
      completedAtUtc: '2026-12-08T10:15:00Z',
      confirmedByActor: 'USER_PORTAL:KIOSK-1'
    }));

    const mockSignalR = {
      connectionState: connState.asReadonly(),
      driverLocationUpdated$: loc$,
      routeUpdated$: routeUpdated$,
      routeDeviationDetected$: deviation$,
      otpGenerated$: new Subject<OtpGeneratedEvent>(),
      pickupVerificationStatus$: new Subject<PickupVerificationStatusChangedEvent>(),
      pickupVerified$: new Subject<PickupVerifiedEvent>(),
      destinationRouteAvailable$: new Subject<RouteDetails>(),
      deliveryCompletionPending$: new Subject<DeliveryCompletionPendingEvent>(),
      deliveryCompleted$: new Subject<DeliveryCompletedEvent>(),
      statusChanged$: new Subject(),
      subscribeBooking: () => Promise.resolve(),
      unsubscribeBooking: () => Promise.resolve()
    };

    await TestBed.configureTestingModule({
      imports: [LiveTrackingComponent],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ id: bookingId }) } } },
        { provide: UserPortalApiService, useValue: apiSpy },
        { provide: UserSignalRService, useValue: mockSignalR }
      ]
    }).compileComponents();

    const store = TestBed.inject(FactoryContextStore);
    store.setProvisionedToken('test-user-token');

    fixture = TestBed.createComponent(LiveTrackingComponent);
    fixture.detectChanges();
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('initializes Leaflet map with route polyline, reuses persistent driver marker, and updates ETA', () => {
    const mapComp = fixture.debugElement.query(By.directive(FactoryMapComponent)).componentInstance as FactoryMapComponent;
    expect(mapComp.hasDriverMarkerInstance).toBeTrue();
    expect(mapComp.currentDriverMarkerLatLng?.lat).toBeCloseTo(22.0, 4);

    loc$.next({
      bookingId,
      driverId: '44444444-4444-4444-4444-444444444444',
      latitude: 22.0012,
      longitude: 72.0001,
      remainingDistanceMeters: 88,
      etaSeconds: 30,
      lastUpdatedAtUtc: '2026-12-08T10:01:44Z',
      isStale: false,
      connectivityStatus: 'ONLINE',
      headingDeg: 0,
      etaStatus: 'ON_TRACK',
      etaConfidence: 'HIGH',
      estimatedArrivalAtUtc: '2026-12-08T10:02:14Z',
      rawLatitude: 22.0014,
      rawLongitude: 72.0005,
      matchedLatitude: 22.0012,
      matchedLongitude: 72.0001,
      mapMatchConfidence: 0.92,
      processingMode: 'KALMAN_HMM_VITERBI'
    });
    fixture.detectChanges();

    expect(mapComp.currentDriverMarkerLatLng?.lat).toBeCloseTo(22.0012, 4);
    const text = (fixture.nativeElement as HTMLElement).textContent || '';
    expect(text).toContain('88 m');
    expect(text).toContain('30 sec');
    expect(text).toContain('Driver approaching pickup');
    expect(text).toContain('KALMAN_HMM_VITERBI (92%)');
  });

  it('renders deviation alert and updates route polyline on RouteUpdated and handles NO_VALID_ROUTE cleanly', () => {
    deviation$.next({
      bookingId,
      factoryId: sampleBooking.factoryId,
      driverId: '44444444-4444-4444-4444-444444444444',
      eventType: 'OFF_ROUTE',
      deviationDistanceMeters: 55,
      latitude: 22.001,
      longitude: 72.001,
      routeRecalculated: true,
      detectedAtUtc: '2026-12-08T10:01:50Z',
      newRoute: {
        legType: 'LEG_TO_PICKUP',
        totalDistanceMeters: 180,
        estimatedDurationSeconds: 50,
        polyline: [
          [22.001, 72.001],
          [22.002, 72.0]
        ],
        nodeIds: ['ne', 'n3'],
        isAvailable: true,
        unavailableReason: null
      }
    });
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent || '';
    expect(text).toContain('Route deviation detected');
    expect(text).toContain('automatically recalculated');
    expect(fixture.componentInstance.activeRoute()?.totalDistanceMeters).toBe(180);

    // SignalR reconnection status reflection + explicit NO_VALID_ROUTE warning
    connState.set('reconnecting');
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

    const updatedText = (fixture.nativeElement as HTMLElement).textContent || '';
    expect(updatedText).toContain('reconnecting');
    expect(updatedText).toContain('NO_VALID_ROUTE');
  });

  it('displays live Pickup OTP, supports Resend OTP, switches to LEG_TO_DESTINATION, and confirms employee delivery', () => {
    const otpSubj = TestBed.inject(UserSignalRService).otpGenerated$ as Subject<OtpGeneratedEvent>;
    const destRouteSubj = TestBed.inject(UserSignalRService).destinationRouteAvailable$ as Subject<RouteDetails>;

    fixture.componentInstance.booking.set({ ...sampleBooking, status: 'OTP_PENDING' });
    otpSubj.next({
      bookingId,
      otpCode: '482910',
      expiresAtUtc: new Date(Date.now() + 180_000).toISOString(),
      resendAvailableAtUtc: new Date(Date.now() - 1000).toISOString()
    });
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('482910');

    fixture.componentInstance.resendOtp();
    fixture.detectChanges();
    expect(apiSpy.resendPickupOtp).toHaveBeenCalledWith(bookingId);
    expect(fixture.componentInstance.otpCode()).toBe('777888');

    destRouteSubj.next({
      routeId: 'route-dest-1',
      factoryId: sampleBooking.factoryId,
      bookingId,
      legType: 'LEG_TO_DESTINATION',
      routeVersion: 1,
      nodeIds: ['n3', 'n4'],
      edgeIds: ['e34'],
      polyline: [[22.002, 72.0], [22.003, 72.0]],
      totalDistanceMeters: 111.2,
      estimatedDurationSeconds: 28,
      calculatedAtUtc: '2026-12-08T10:10:00Z',
      algorithmIdentifier: 'ASTAR_HAVERSINE_V1',
      routeStatus: 'VALID',
      isAvailable: true
    });
    fixture.detectChanges();
    expect(fixture.componentInstance.activeRoute()?.legType).toBe('LEG_TO_DESTINATION');

    fixture.componentInstance.booking.set({
      ...sampleBooking,
      status: 'ARRIVED_AT_DESTINATION',
      awaitingEmployeeDeliveryConfirmation: true
    });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Confirm Delivery Received');

    fixture.componentInstance.confirmDelivery();
    fixture.detectChanges();
    expect(apiSpy.confirmDelivery).toHaveBeenCalledWith(bookingId, undefined);
    expect(fixture.componentInstance.deliveryCompleted()?.confirmedByActor).toBe('USER_PORTAL:KIOSK-1');
  });

  it('displays Uber-style operator/category/locations and allows cancelling ride or reporting an issue', () => {
    const el = fixture.nativeElement as HTMLElement;
    const text = el.textContent || '';
    expect(text).toContain('Category');
    expect(text).toContain('Forklift 3T');
    expect(text).toContain('Operator');
    expect(text).toContain('Operator Phase5 (DRV-500)');
    expect(text).toContain('Dock A');
    expect(text).toContain('Bay B');
    expect(text).toContain('Cancel Ride');
    expect(text).toContain('Estimated Arrival Time');
    expect(text).not.toContain('Remaining Distance');

    // Stale GPS flag should not display clunky "Unavailable / Stale" or "temporarily unavailable" text
    fixture.componentInstance.latestSnapshot.set({
      ...sampleSnapshot,
      isStale: true,
      etaSeconds: null,
      estimatedArrivalAtUtc: null,
      etaStatus: 'STALE_LOCATION',
      etaConfidence: 'UNAVAILABLE',
      processingMode: 'KALMAN_ONLY',
      mapMatchConfidence: 0
    });
    fixture.detectChanges();
    const staleText = (fixture.nativeElement as HTMLElement).textContent || '';
    expect(staleText).not.toContain('Driver location temporarily unavailable');
    expect(staleText).not.toContain('Unavailable / Stale');
    expect(staleText).not.toContain('KALMAN_ONLY (0%)');
    expect(staleText).not.toContain('ETA UNAVAILABLE');
    expect(staleText).toContain('Driver approaching pickup');

    // Open cancel ride panel and confirm cancellation
    fixture.componentInstance.openCancelConfirm();
    fixture.componentInstance.cancelReason.set('Cancelled from UI test');
    fixture.componentInstance.confirmCancelBooking();
    fixture.detectChanges();

    expect(apiSpy.cancelBooking).toHaveBeenCalledWith(bookingId, 'Cancelled from UI test');
    expect(fixture.componentInstance.booking()?.status).toBe('CANCELLED');
    expect((fixture.nativeElement as HTMLElement).textContent || '').toContain('Ride cancelled');

    // Report operational issue works cleanly
    fixture.componentInstance.reportForm.patchValue({ category: 'DRIVER_LATE', description: 'Waiting at dock' });
    fixture.componentInstance.submitReport();
    fixture.detectChanges();
    expect(apiSpy.reportIssue).toHaveBeenCalledWith(bookingId, 'DRIVER_LATE', 'Waiting at dock');
  });
});
