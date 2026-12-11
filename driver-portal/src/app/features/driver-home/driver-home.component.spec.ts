import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of, Subject } from 'rxjs';
import { DriverPortalApiService } from '../../core/api/driver-portal-api.service';
import { DriverContextStore } from '../../core/auth/driver-context.store';
import {
  DriverProfile,
  IncomingBookingRequest
} from '../../core/models/driver-portal.models';
import { OfflineGpsQueueService } from '../../core/offline/offline-gps-queue.service';
import { DriverSignalRService } from '../../core/realtime/driver-signalr.service';
import { DriverHomeComponent } from './driver-home.component';

describe('DriverHomeComponent', () => {
  let fixture: ComponentFixture<DriverHomeComponent>;
  let apiSpy: jasmine.SpyObj<DriverPortalApiService>;
  let newOffer$: Subject<IncomingBookingRequest>;
  let offerClosed$: Subject<{ bookingId: string; reason: string }>;
  let bookingStatusChanged$: Subject<{ bookingId: string; previousStatus?: string | null; newStatus: string; occurredAtUtc: string; reason?: string | null }>;
  let router: Router;

  const sampleProfile: DriverProfile = {
    driverId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    driverCode: 'SAMPLE-DRV-01',
    displayName: 'Test Operator One',
    badgeNumber: 'BADGE-01',
    factoryId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
    factoryName: 'Sample Plant A',
    availabilityStatus: 'AVAILABLE',
    isOnline: true,
    currentLatitude: 40.6936,
    currentLongitude: -89.589,
    qualifiedMheTypeCodes: ['FL-3T'],
    assignedMheAsset: null,
    activeBooking: null,
    recentAssignments: []
  };

  const sampleOffer: IncomingBookingRequest = {
    bookingId: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
    bookingReference: 'CAT-TEST-001',
    factoryId: sampleProfile.factoryId,
    mheTypeId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
    mheTypeCode: 'FL-3T',
    mheTypeName: 'Electric Forklift 3T',
    requiredCapacityKg: 2500,
    pickup: { role: 'PICKUP', label: 'Bay A1', latitude: 40.6936, longitude: -89.589 },
    drop: { role: 'DROP', label: 'Line B4', latitude: 40.6942, longitude: -89.5881 },
    approximateDistanceMeters: 85,
    notifiedAtRadiusMeters: 100,
    requestedAtUtc: '2026-12-08T10:00:00Z'
  };

  beforeEach(async () => {
    localStorage.clear();
    newOffer$ = new Subject();
    offerClosed$ = new Subject();
    bookingStatusChanged$ = new Subject();

    apiSpy = jasmine.createSpyObj<DriverPortalApiService>('DriverPortalApiService', [
      'getProfile',
      'getPendingRequests',
      'updateAvailability',
      'acceptBooking',
      'rejectBooking'
    ]);
    apiSpy.getProfile.and.returnValue(of(sampleProfile));
    apiSpy.getPendingRequests.and.returnValue(of([]));

    const mockSignalR = {
      connectionState: () => 'connected',
      newBookingRequest$: newOffer$,
      bookingOfferClosed$: offerClosed$,
      bookingStatusChanged$: bookingStatusChanged$,
      ensureConnected: () => Promise.resolve(),
      sendHeartbeat: () => Promise.resolve(),
      disconnect: () => Promise.resolve()
    };

    const mockOfflineQueue = {
      bufferedCount: () => 0,
      syncing: () => false,
      lastSyncMessage: () => null,
      refreshCount: () => Promise.resolve(),
      flushPendingQueue: () => Promise.resolve(null),
      sendOrBufferGps: () => Promise.resolve({ buffered: false })
    };

    await TestBed.configureTestingModule({
      imports: [DriverHomeComponent],
      providers: [
        provideRouter([]),
        { provide: DriverPortalApiService, useValue: apiSpy },
        { provide: DriverSignalRService, useValue: mockSignalR },
        { provide: OfflineGpsQueueService, useValue: mockOfflineQueue }
      ]
    }).compileComponents();

    const store = TestBed.inject(DriverContextStore);
    store.setProvisionedToken('signed-driver-token');
    router = TestBed.inject(Router);
    spyOn(router, 'navigate').and.returnValue(Promise.resolve(true));

    fixture = TestBed.createComponent(DriverHomeComponent);
    fixture.detectChanges();
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('displays live SignalR dispatch offers and removes them on BookingOfferClosed', () => {
    newOffer$.next(sampleOffer);
    fixture.detectChanges();

    const textWithOffer = (fixture.nativeElement as HTMLElement).textContent || '';
    expect(textWithOffer).toContain('CAT-TEST-001');
    expect(textWithOffer).toContain('Bay A1');

    offerClosed$.next({ bookingId: sampleOffer.bookingId, reason: 'ACCEPTED_BY_OTHER_DRIVER' });
    fixture.detectChanges();

    expect(fixture.componentInstance.pendingRequests().length).toBe(0);
  });

  it('claims a booking via atomic accept endpoint and navigates to active trip view', () => {
    apiSpy.acceptBooking.and.returnValue(
      of({
        bookingId: sampleOffer.bookingId,
        bookingReference: sampleOffer.bookingReference,
        status: 'DRIVER_ASSIGNED',
        allocatedMheAsset: {
          assetId: 'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee',
          assetNumber: 'MHE-001',
          mheTypeCode: 'FL-3T',
          mheTypeName: 'Electric Forklift 3T',
          capacityKg: 3000
        },
        pickup: sampleOffer.pickup,
        drop: sampleOffer.drop,
        acceptedAtUtc: '2026-12-08T10:00:15Z'
      })
    );

    newOffer$.next(sampleOffer);
    fixture.detectChanges();

    fixture.componentInstance.acceptOffer(sampleOffer);
    expect(apiSpy.acceptBooking).toHaveBeenCalledWith(sampleOffer.bookingId);
    expect(router.navigate).toHaveBeenCalledWith(['/trip', sampleOffer.bookingId]);
  });

  it('keeps home screen simple without manual GPS ping inputs and preserves core sections', () => {
    const text = (fixture.nativeElement as HTMLElement).textContent || '';
    expect(text).toContain('Provisioned Operator');
    expect(text).toContain('Test Operator One');
    expect(text).toContain('Incoming Booking Requests');
    expect(text).toContain('Recent Assignments');
    expect(text).not.toContain('Report Yard / App Feedback');
    expect(text).not.toContain('Auto-simulated yard GPS active');
    expect(text).not.toContain('ON_BREAK');
    expect(text).not.toContain('Send GPS Ping');
    expect(text).not.toContain('Allow Browser GPS');
  });
});
