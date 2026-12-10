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
      factoryId: 'fac-1',
      factoryCode: '1',
      factoryName: 'Factory 1',
      timezone: 'UTC',
      centerLatitude: 40.6936,
      centerLongitude: -89.5890,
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
        code: 'F1-01',
        name: 'Pt ware house',
        locationType: 'WAREHOUSE',
        zoneName: 'Factory Yard',
        latitude: 40.6938,
        longitude: -89.5888,
        isPickupAllowed: true,
        isDropAllowed: true
      },
      {
        id: 'loc-2',
        code: 'F1-14',
        name: 'Sfo dock',
        locationType: 'DOCK',
        zoneName: 'Factory Yard',
        latitude: 40.6933,
        longitude: -89.5894,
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
        id: 'mhe-tug',
        code: 'TUGGER',
        name: 'Tugger',
        description: 'Tugger',
        minCapacityKg: 500,
        maxCapacityKg: 3500,
        defaultSpeedMps: 3.2,
        iconKey: 'forklift',
        totalOperationalUnits: 2,
        currentlyAvailableUnits: 2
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
    expect(cmp.orderedMheTypes().map((m) => m.name)).toEqual(['Forklift', 'Tugger']);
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
        { assetId: 'a1', assetNumber: '12345', mheTypeId: 'mhe-fl', mheTypeCode: 'FORKLIFT', mheTypeName: 'Forklift', capacityKg: 5000 },
        { assetId: 'a2', assetNumber: '12346', mheTypeId: 'mhe-fl', mheTypeCode: 'FORKLIFT', mheTypeName: 'Forklift', capacityKg: 5000 }
      ]
    });

    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('#12345');
    expect(el.textContent).toContain('#12346');
    expect(el.textContent).toContain('2 free slot(s)');
  });

  it('should preserve selected pickup, drop, and equipment category name when switching factory for vehicle search', () => {
    store.setAuthRequired(false);
    store.setAvailableFactories([
      { id: 'fac-1', code: '1', name: 'Factory 1' },
      { id: 'fac-2', code: '2', name: 'Factory 2' }
    ]);
    store.setSelectedFactoryId('fac-1');

    const fixture = TestBed.createComponent(HomeBookingComponent);
    fixture.detectChanges();
    flushInitialData();
    fixture.detectChanges();

    const cmp = fixture.componentInstance;
    cmp.onPickupSelect('loc-1'); // Pt ware house
    cmp.onDropSelect('loc-2');   // Sfo dock
    cmp.onMheSelect('mhe-tug');  // Tugger

    // Switch factory to Factory 2 (used only for vehicle lookup)
    cmp.onFactorySelect('fac-2');
    fixture.detectChanges();

    httpMock.expectOne((r) => r.url.endsWith('/factory/context')).flush({
      factoryId: 'fac-2',
      factoryCode: '2',
      factoryName: 'Factory 2',
      timezone: 'UTC',
      centerLatitude: 40.6936,
      centerLongitude: -89.5890,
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
        code: 'F2-01',
        name: 'Pt ware house',
        locationType: 'WAREHOUSE',
        zoneName: 'Factory Yard',
        latitude: 40.6938,
        longitude: -89.5888,
        isPickupAllowed: true,
        isDropAllowed: true
      },
      {
        id: 'fac2-loc-2',
        code: 'F2-14',
        name: 'Sfo dock',
        locationType: 'DOCK',
        zoneName: 'Factory Yard',
        latitude: 40.6933,
        longitude: -89.5894,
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
        maxCapacityKg: 5000,
        defaultSpeedMps: 3.5,
        iconKey: 'forklift',
        totalOperationalUnits: 2,
        currentlyAvailableUnits: 2
      },
      {
        id: 'fac2-mhe-tug',
        code: 'TUGGER',
        name: 'Tugger',
        description: 'Tugger',
        minCapacityKg: 500,
        maxCapacityKg: 3500,
        defaultSpeedMps: 3.2,
        iconKey: 'forklift',
        totalOperationalUnits: 2,
        currentlyAvailableUnits: 2
      }
    ]);

    fixture.detectChanges();
    expect(cmp.selectedPickup()?.label).toBe('Pt ware house');
    expect(cmp.selectedPickup()?.factoryLocationId).toBe('fac2-loc-1');
    expect(cmp.selectedDrop()?.label).toBe('Sfo dock');
    expect(cmp.selectedDrop()?.factoryLocationId).toBe('fac2-loc-2');
    expect(cmp.selectedMheId()).toBe('fac2-mhe-tug');
  });
});
