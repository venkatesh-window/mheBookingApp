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

  function flushInitialData(): void {
    const ctxReq = httpMock.expectOne((r) => r.url.endsWith('/factory/context'));
    ctxReq.flush({
      factoryId: 'fac-pt',
      factoryCode: 'PT',
      factoryName: 'PT',
      timezone: 'UTC',
      centerLatitude: 13.09715,
      centerLongitude: 79.90455,
      geofenceRadiusMeters: 2500,
      contextType: 'USER_PORTAL',
      dispatchConfig: {
        initialRadiusMeters: 100,
        radiusIncrementMeters: 100,
        expansionIntervalSeconds: 13,
        maxRadiusMeters: 2000,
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
        code: 'FPT-27',
        name: 'PT Warehouse',
        locationType: 'WAREHOUSE',
        zoneName: 'Factory Yard',
        latitude: 13.099269,
        longitude: 79.903978,
        isPickupAllowed: true,
        isDropAllowed: true
      },
      {
        id: 'loc-2',
        code: 'FPT-15',
        name: 'SFO DOCK',
        locationType: 'DOCK',
        zoneName: 'Factory Yard',
        latitude: 13.099096,
        longitude: 79.904663,
        isPickupAllowed: true,
        isDropAllowed: true
      }
    ]);

    const mheReq = httpMock.expectOne((r) => r.url.endsWith('/mhe/types'));
    mheReq.flush([
      {
        id: 'mhe-fl',
        code: 'FORKLIFT',
        name: 'Forklift',
        description: 'Forklift',
        minCapacityKg: 1000,
        maxCapacityKg: 5000,
        defaultSpeedMps: 3.5,
        iconKey: 'forklift',
        totalOperationalUnits: 2,
        currentlyAvailableUnits: 2
      },
      {
        id: 'mhe-bopt',
        code: 'BOPT',
        name: 'BOPT',
        description: 'BOPT',
        minCapacityKg: 500,
        maxCapacityKg: 3000,
        defaultSpeedMps: 2.5,
        iconKey: 'pallet-truck',
        totalOperationalUnits: 5,
        currentlyAvailableUnits: 5
      }
    ]);
  }

  it('should render dropdowns only (no map, GPS buttons, cards, or requesting station) and validate distinct places', () => {
    const fixture = TestBed.createComponent(HomeBookingComponent);
    fixture.detectChanges();
    flushInitialData();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('app-factory-map')).toBeNull();
    expect(el.textContent).not.toContain('Pick Pickup on Map');
    expect(el.textContent).not.toContain('Pick Drop on Map');
    expect(el.textContent).not.toContain('Use My GPS');
    expect(el.textContent).not.toContain('Requesting Station');
    expect(el.querySelector('#mheCategory')).not.toBeNull();
    expect(el.querySelector('#pickupLocation')).not.toBeNull();
    expect(el.querySelector('#dropLocation')).not.toBeNull();
    expect(el.textContent).toContain('Book Now');
    expect(el.textContent).not.toContain('Book Immediately');

    const cmp = fixture.componentInstance;
    expect(cmp.orderedMheTypes().map((m) => m.name)).toEqual(['Forklift', 'BOPT']);
    expect(cmp.locations().length).toBe(2);

    // Same location validation
    cmp.onPickupSelect('loc-1');
    cmp.onDropSelect('loc-1');
    expect(cmp.sameLocationError()).toBeTrue();

    // Distinct location
    cmp.onDropSelect('loc-2');
    expect(cmp.sameLocationError()).toBeFalse();
  });

  it('should search available vehicles with no conflicting bookings for Schedule Later', () => {
    const fixture = TestBed.createComponent(HomeBookingComponent);
    fixture.detectChanges();
    flushInitialData();
    fixture.detectChanges();

    const cmp = fixture.componentInstance;
    cmp.setBookingType('SCHEDULED');

    const future = new Date(Date.now() + 3 * 60 * 60 * 1000);
    const pad = (n: number) => String(n).padStart(2, '0');
    const localVal = `${future.getFullYear()}-${pad(future.getMonth() + 1)}-${pad(future.getDate())}T${pad(future.getHours())}:${pad(future.getMinutes())}`;
    cmp.form.patchValue({ scheduledStartLocal: localVal, estimatedDurationMinutes: 45 });
    cmp.searchScheduledVehicles(true);

    const availReq = httpMock.expectOne((r) => r.url.endsWith('/mhe/availability'));
    expect(availReq.request.params.get('durationMinutes')).toBe('45');
    expect(availReq.request.params.get('mheTypeId')).toBe('mhe-fl');
    availReq.flush({
      windowStartUtc: future.toISOString(),
      windowEndUtc: new Date(future.getTime() + 45 * 60000).toISOString(),
      totalMatchingOperationalVehicles: 2,
      allocatedBookingsInWindow: 0,
      unassignedScheduledBookingsInWindow: 0,
      netAvailableVehicleCount: 2,
      qualifiedDriversCount: 2,
      canSchedule: true,
      summaryMessage: '2 slot(s) free with no conflicting bookings during the scheduled window.',
      availableVehicles: [
        { assetId: 'a1', assetNumber: 'WK15661', mheTypeId: 'mhe-fl', mheTypeCode: 'FORKLIFT', mheTypeName: 'Forklift', capacityKg: 3000 },
        { assetId: 'a2', assetNumber: '24439', mheTypeId: 'mhe-fl', mheTypeCode: 'FORKLIFT', mheTypeName: 'Forklift', capacityKg: 3000 }
      ]
    });

    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('#WK15661');
    expect(el.textContent).toContain('#24439');
    expect(el.textContent).toContain('2 free slot(s)');
  });

  it('should preserve selected pickup, drop, and equipment category name when switching factory for vehicle search', () => {
    store.setAuthRequired(false);
    store.setAvailableFactories([
      { id: 'fac-pt', code: 'PT', name: 'PT' },
      { id: 'fac-ri', code: 'RI', name: 'RI' }
    ]);
    store.setSelectedFactoryId('fac-pt');

    const fixture = TestBed.createComponent(HomeBookingComponent);
    fixture.detectChanges();
    flushInitialData();
    fixture.detectChanges();

    const cmp = fixture.componentInstance;
    cmp.onPickupSelect('loc-1'); // Pt ware house
    cmp.onDropSelect('loc-2');   // Sfo dock
    cmp.onMheSelect('mhe-bopt'); // BOPT

    // Switch factory to RI (used only for vehicle lookup)
    cmp.onFactorySelect('fac-ri');
    fixture.detectChanges();

    httpMock.expectOne((r) => r.url.endsWith('/factory/context')).flush({
      factoryId: 'fac-ri',
      factoryCode: 'RI',
      factoryName: 'RI',
      timezone: 'UTC',
      centerLatitude: 13.09715,
      centerLongitude: 79.90455,
      geofenceRadiusMeters: 5000,
      contextType: 'USER_PORTAL',
      dispatchConfig: {
        initialRadiusMeters: 100,
        radiusIncrementMeters: 100,
        expansionIntervalSeconds: 13,
        maxRadiusMeters: 2000,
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

    httpMock.expectOne((r) => r.url.endsWith('/factory/locations')).flush([
      {
        id: 'fac2-loc-1',
        code: 'FRI-27',
        name: 'PT Warehouse',
        locationType: 'WAREHOUSE',
        zoneName: 'Factory Yard',
        latitude: 13.099269,
        longitude: 79.903978,
        isPickupAllowed: true,
        isDropAllowed: true
      },
      {
        id: 'fac2-loc-2',
        code: 'FRI-15',
        name: 'SFO DOCK',
        locationType: 'DOCK',
        zoneName: 'Factory Yard',
        latitude: 13.099096,
        longitude: 79.904663,
        isPickupAllowed: true,
        isDropAllowed: true
      }
    ]);

    httpMock.expectOne((r) => r.url.endsWith('/mhe/types')).flush([
      {
        id: 'fac2-mhe-fl',
        code: 'FORKLIFT',
        name: 'Forklift',
        description: 'Forklift',
        minCapacityKg: 1000,
        maxCapacityKg: 10000,
        defaultSpeedMps: 3.5,
        iconKey: 'forklift',
        totalOperationalUnits: 22,
        currentlyAvailableUnits: 22
      },
      {
        id: 'fac2-mhe-bopt',
        code: 'BOPT',
        name: 'BOPT',
        description: 'BOPT',
        minCapacityKg: 500,
        maxCapacityKg: 3000,
        defaultSpeedMps: 2.5,
        iconKey: 'pallet-truck',
        totalOperationalUnits: 6,
        currentlyAvailableUnits: 6
      }
    ]);

    fixture.detectChanges();
    expect(cmp.selectedPickup()?.label).toBe('PT Warehouse');
    expect(cmp.selectedPickup()?.factoryLocationId).toBe('fac2-loc-1');
    expect(cmp.selectedDrop()?.label).toBe('SFO DOCK');
    expect(cmp.selectedDrop()?.factoryLocationId).toBe('fac2-loc-2');
    expect(cmp.selectedMheId()).toBe('fac2-mhe-bopt');
  });
});
