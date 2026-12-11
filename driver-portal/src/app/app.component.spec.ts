import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { AppComponent } from './app.component';
import { DriverContextStore } from './core/auth/driver-context.store';

describe('Driver Portal AppComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('should show single MHE selector, auto-fetch factory/type/config upon selection, and check in', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();

    const bootReq = httpMock.expectOne((r) => r.url.endsWith('/open/bootstrap'));
    bootReq.flush({
      authRequired: false,
      factories: [
        { id: 'f-pt', code: 'PT', name: 'PT', centerLatitude: 40.69, centerLongitude: -89.58 },
        { id: 'f-ri', code: 'RI', name: 'RI', centerLatitude: 40.69, centerLongitude: -89.58 }
      ],
      drivers: [],
      mheTypes: [
        { id: 't-pt-bopt', factoryId: 'f-pt', code: 'BOPT', name: 'BOPT', iconKey: 'pallet-truck' },
        { id: 't-ri-hr', factoryId: 'f-ri', code: 'HIGH_REACH', name: 'High Reach', iconKey: 'reach-truck' }
      ],
      mheAssets: [
        {
          id: 'a-8784',
          factoryId: 'f-pt',
          factoryCode: 'PT',
          factoryName: 'PT',
          mheTypeId: 't-pt-bopt',
          mheTypeCode: 'BOPT',
          mheTypeName: 'BOPT',
          assetNumber: '8784',
          capacityKg: 2000,
          operationalStatus: 'OPERATIONAL',
          availabilityStatus: 'AVAILABLE',
          attributes: {
            assignedTo: 'Aravinthasamy Ganesan',
            supervisor: 'Rajkumar Durairaj',
            bay: 'WH',
            make: 'Toyota',
            machineModel: 'LWE2000',
            capacityName: '2 Ton',
            movingType: 'Electric',
            deviceImei: '860848080001234',
            inTime: '07:45',
            outTime: '16:15'
          }
        },
        {
          id: 'a-wk15682',
          factoryId: 'f-ri',
          factoryCode: 'RI',
          factoryName: 'RI',
          mheTypeId: 't-ri-hr',
          mheTypeCode: 'HIGH_REACH',
          mheTypeName: 'High Reach',
          assetNumber: 'WK15682',
          capacityKg: 2000,
          operationalStatus: 'OPERATIONAL',
          availabilityStatus: 'AVAILABLE',
          attributes: {
            assignedTo: 'Dakshinamoorthi Dharuman',
            supervisor: 'Divakar Nallagungala',
            bay: 'BAY 2',
            make: 'Linde',
            machineModel: 'R20S-BATTERY',
            capacityName: '2 Ton',
            movingType: 'Electric',
            deviceImei: '860848080926174',
            inTime: '07:45',
            outTime: '16:15'
          }
        }
      ]
    });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('input[type="password"]')).toBeNull();
    expect(el.textContent).not.toContain('Driver Device Context Required');
    expect(el.textContent).not.toContain('1. Select Factory');
    expect(el.textContent).toContain('Select MHE Equipment');

    const selectEl = el.querySelector('#mheNumberSelect') as HTMLSelectElement;
    expect(selectEl).not.toBeNull();
    const optTexts = Array.from(selectEl.options).map((o) => o.text.trim());
    expect(optTexts).toContain('8784');
    expect(optTexts).toContain('WK15682');

    // Selecting WK15682 fetches and displays Factory (RI), Type (High Reach), Make/Model, Operator, Bay, IMEI
    fixture.componentInstance.selectAssetById('a-wk15682');
    fixture.detectChanges();

    expect(el.textContent).toContain('Fetched Equipment Configuration');
    expect(el.textContent).toContain('RI');
    expect(el.textContent).toContain('High Reach');
    expect(el.textContent).toContain('Dakshinamoorthi Dharuman');
    expect(el.textContent).toContain('Linde R20S-BATTERY');
    expect(el.textContent).toContain('860848080926174');

    const proceedBtn = el.querySelector('.proceed-btn') as HTMLButtonElement;
    expect(proceedBtn.disabled).toBeFalse();
    proceedBtn.click();

    const checkInReq = httpMock.expectOne((r) => r.url.endsWith('/open/driver-checkin'));
    expect(checkInReq.request.body.mheAssetId).toBe('a-wk15682');
    checkInReq.flush({
      factoryId: 'f-ri',
      factoryCode: 'RI',
      factoryName: 'RI',
      driverId: 'drv-wk15682',
      driverCode: 'OP-WK15682',
      displayName: 'Dakshinamoorthi Dharuman',
      mheAssetId: 'a-wk15682',
      mheNumber: 'WK15682',
      mheTypeId: 't-ri-hr',
      mheTypeCode: 'HIGH_REACH',
      mheTypeName: 'High Reach'
    });
    fixture.detectChanges();

    const store = TestBed.inject(DriverContextStore);
    expect(store.hasActiveShiftSelection()).toBeTrue();
    expect(store.checkedInEquipment()?.mheNumber).toBe('WK15682');
    expect(el.textContent).toContain('MHE #WK15682');
  });

  it('should support re-enabling device context gate when authRequired is enabled', () => {
    const store = TestBed.inject(DriverContextStore);
    store.setAuthRequired(true);
    store.clear();
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Driver Device Context Required');

    fixture.componentInstance.tokenDraft = 'signed-dev-driver-token-123';
    fixture.componentInstance.applyToken();
    fixture.detectChanges();

    expect(store.isProvisioned()).toBeTrue();
    expect(store.token()).toBe('signed-dev-driver-token-123');
  });
});
