import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { of, Subject } from 'rxjs';
import { UserPortalApiService } from '../../core/api/user-portal-api.service';
import { FactoryContextStore } from '../../core/auth/factory-context.store';
import {
  BookingResponse,
  BookingSearchProgress,
  SearchingAvailableVehicle
} from '../../core/models/user-portal.models';
import { UserSignalRService } from '../../core/realtime/user-signalr.service';
import { DispatchSearchComponent } from './dispatch-search.component';

describe('DispatchSearchComponent (Uber/Rapido Search UI)', () => {
  const bookingId = '11111111-1111-1111-1111-111111111111';
  let apiSpy: jasmine.SpyObj<UserPortalApiService>;
  let searchProgress$: Subject<BookingSearchProgress>;
  let bookingAccepted$: Subject<BookingResponse>;
  let statusChanged$: Subject<{ bookingId: string; previousStatus?: string | null; newStatus: string; occurredAtUtc: string; reason?: string | null }>;

  const sampleSearching: BookingResponse = {
    bookingId,
    bookingReference: 'CAT-TEST-900',
    factoryId: '22222222-2222-2222-2222-222222222222',
    status: 'SEARCHING_FOR_DRIVER',
    bookingType: 'IMMEDIATE',
    isScheduled: false,
    mheTypeId: 'mhe-fl',
    mheTypeCode: 'FORKLIFT',
    mheTypeName: 'Forklift',
    estimatedDurationMinutes: 30,
    requestedStationLabel: 'USER_PORTAL',
    dispatchAttemptNumber: 1,
    currentSearchRadiusMeters: 200,
    maxSearchRadiusMeters: 2000,
    expansionIntervalSeconds: 13,
    eligibleDriversNotifiedCount: 1,
    pickup: { role: 'PICKUP', label: 'LSC-3', latitude: 13.098146, longitude: 79.903448 },
    drop: { role: 'DROP', label: 'RI LSC1 DOCK', latitude: 13.094099, longitude: 79.90589 },
    createdAt: '2026-12-10T05:00:00Z',
    history: []
  };

  const sampleVehicles: SearchingAvailableVehicle[] = [
    {
      assetNumber: 'WK15661',
      mheTypeName: 'Forklift',
      latitude: 13.099269,
      longitude: 79.903978,
      distanceFromPickupMeters: 105
    }
  ];

  beforeEach(async () => {
    localStorage.clear();
    searchProgress$ = new Subject();
    bookingAccepted$ = new Subject();
    statusChanged$ = new Subject();

    apiSpy = jasmine.createSpyObj<UserPortalApiService>('UserPortalApiService', [
      'getBooking',
      'getAvailableVehicles',
      'getFactoryLocations',
      'getFactoryRoads',
      'cancelBooking',
      'retryBooking'
    ]);
    apiSpy.getBooking.and.returnValue(of(sampleSearching));
    apiSpy.getAvailableVehicles.and.returnValue(of(sampleVehicles));
    apiSpy.getFactoryLocations.and.returnValue(of([
      {
        id: 'loc-lsc3',
        code: 'FPT-45',
        name: 'LSC-3',
        locationType: 'WAREHOUSE',
        zoneName: 'Factory Yard',
        latitude: 13.098146,
        longitude: 79.903448,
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
    apiSpy.cancelBooking.and.returnValue(of({ ...sampleSearching, status: 'CANCELLED' }));

    const signalrMock = {
      connectionState: signal<'connected'>('connected'),
      searchProgress$: searchProgress$.asObservable(),
      bookingAccepted$: bookingAccepted$.asObservable(),
      statusChanged$: statusChanged$.asObservable(),
      subscribeBooking: jasmine.createSpy('subscribeBooking').and.resolveTo(),
      unsubscribeBooking: jasmine.createSpy('unsubscribeBooking').and.resolveTo()
    };

    await TestBed.configureTestingModule({
      imports: [DispatchSearchComponent],
      providers: [
        provideRouter([]),
        { provide: UserPortalApiService, useValue: apiSpy },
        { provide: UserSignalRService, useValue: signalrMock },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: bookingId }) } }
        }
      ]
    }).compileComponents();

    const store = TestBed.inject(FactoryContextStore);
    store.setProvisionedToken('open-user');
  });

  it('should show pickup, drop, radar map and live available vehicles without backend internals', () => {
    const fixture = TestBed.createComponent(DispatchSearchComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('LSC-3');
    expect(el.textContent).toContain('RI LSC1 DOCK');
    expect(el.textContent).toContain('Forklift');
    expect(el.textContent).toContain('1 available vehicle(s) shown on map');
    expect(el.querySelector('app-factory-map')).not.toBeNull();
    expect(el.querySelector('.mhe-radar-wave')).not.toBeNull();
    expect(el.textContent).not.toContain('Dispatch Attempt');
    expect(el.textContent).not.toContain('Eligible Drivers Notified');
    expect(el.textContent).not.toContain('Coverage Radius');

    const router = TestBed.inject(Router);
    const navSpy = spyOn(router, 'navigate');
    bookingAccepted$.next({ ...sampleSearching, status: 'ACCEPTED' });
    expect(navSpy).toHaveBeenCalledWith(['/bookings', bookingId, 'track']);
  });
});
