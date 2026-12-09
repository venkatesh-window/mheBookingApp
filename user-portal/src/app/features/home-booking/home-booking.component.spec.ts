import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { FactoryContextStore } from '../../core/auth/factory-context.store';
import { HomeBookingComponent } from './home-booking.component';

describe('HomeBookingComponent', () => {
  let httpMock: HttpTestingController;
  let store: FactoryContextStore;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [HomeBookingComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    store = TestBed.inject(FactoryContextStore);
    store.setProvisionedToken('test-user-token');
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
  });

  it('should load factory locations and MHE types and validate distinct pickup/drop', () => {
    const fixture = TestBed.createComponent(HomeBookingComponent);
    fixture.detectChanges();

    const ctxReq = httpMock.expectOne((r) => r.url.endsWith('/factory/context'));
    ctxReq.flush({
      factoryId: 'fac-1',
      factoryCode: 'TEST_FAC',
      factoryName: 'Test Plant',
      timezone: 'UTC',
      centerLatitude: 0,
      centerLongitude: 0,
      geofenceRadiusMeters: 1500,
      contextType: 'USER_PORTAL',
      dispatchConfig: {
        initialRadiusMeters: 100,
        radiusIncrementMeters: 100,
        expansionIntervalSeconds: 13,
        maxRadiusMeters: 1000,
        scheduledReleaseLeadMinutes: 15,
        scheduledBookingGraceMinutes: 30,
        otpTtlSeconds: 300,
        otpMaxAttempts: 5,
        delayThresholdSeconds: 180,
        routeDeviationThresholdMeters: 25,
        routeDeviationConsecutivePoints: 3,
        staleLocationThresholdSeconds: 30,
        driverHeartbeatTtlSeconds: 120,
        reNotifyAfterRejection: false,
        requireEmployeeDeliveryConfirmation: false
      }
    });

    const locReq = httpMock.expectOne((r) => r.url.endsWith('/factory/locations'));
    locReq.flush([
      {
        id: 'loc-1',
        code: 'D1',
        name: 'Dock 1',
        locationType: 'DOCK',
        zoneName: 'Zone A',
        latitude: 0.0005,
        longitude: 0.0005,
        isPickupAllowed: true,
        isDropAllowed: true
      },
      {
        id: 'loc-2',
        code: 'B2',
        name: 'Bay 2',
        locationType: 'BAY',
        zoneName: 'Zone B',
        latitude: 0.0015,
        longitude: 0.0015,
        isPickupAllowed: true,
        isDropAllowed: true
      }
    ]);

    const mheReq = httpMock.expectOne((r) => r.url.endsWith('/mhe/types'));
    mheReq.flush([
      {
        id: 'mhe-1',
        code: 'FL3T',
        name: 'Forklift 3T',
        description: 'Counterbalance lift',
        minCapacityKg: 1500,
        maxCapacityKg: 3000,
        defaultSpeedMps: 2.8,
        iconKey: 'forklift',
        totalOperationalUnits: 4,
        currentlyAvailableUnits: 2
      }
    ]);

    fixture.detectChanges();
    const cmp = fixture.componentInstance;
    expect(cmp.mheTypes().length).toBe(1);
    expect(cmp.locations().length).toBe(2);

    // Same location validation
    cmp.setPickupFromLocation(cmp.locations()[0]);
    cmp.setDropFromLocation(cmp.locations()[0]);
    expect(cmp.sameLocationError()).toBeTrue();

    // Distinct location
    cmp.setDropFromLocation(cmp.locations()[1]);
    expect(cmp.sameLocationError()).toBeFalse();
  });
});
