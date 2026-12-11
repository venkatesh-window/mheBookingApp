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

  it('should render Factory & MHE selector without login and filter MHE numbers per selected factory', () => {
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
        { id: 'a-8784', factoryId: 'f-pt', mheTypeId: 't-pt-bopt', mheTypeCode: 'BOPT', mheTypeName: 'BOPT', assetNumber: '8784', operationalStatus: 'OPERATIONAL', availabilityStatus: 'AVAILABLE' },
        { id: 'a-wk15682', factoryId: 'f-ri', mheTypeId: 't-ri-hr', mheTypeCode: 'HIGH_REACH', mheTypeName: 'High Reach', assetNumber: 'WK15682', operationalStatus: 'OPERATIONAL', availabilityStatus: 'AVAILABLE' }
      ]
    });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('input[type="password"]')).toBeNull();
    expect(el.textContent).not.toContain('Driver Device Context Required');
    expect(el.textContent).toContain('Select Factory & Equipment');
    expect(el.textContent).toContain('#8784');
    expect(el.textContent).not.toContain('#WK15682');

    // Switch to RI and verify WK15682 appears instead of #8784
    fixture.componentInstance.chooseFactory('f-ri');
    fixture.detectChanges();
    expect(el.textContent).toContain('#WK15682');
    expect(el.textContent).not.toContain('#8784');

    // Select WK15682 and click Proceed / Next ->
    const assetBtn = Array.from(el.querySelectorAll('.asset-card')).find((b) => b.textContent?.includes('#WK15682')) as HTMLButtonElement;
    assetBtn.click();
    fixture.detectChanges();

    const proceedBtn = el.querySelector('.proceed-btn') as HTMLButtonElement;
    expect(proceedBtn.disabled).toBeFalse();
    proceedBtn.click();

    const checkInReq = httpMock.expectOne((r) => r.url.endsWith('/open/driver-checkin'));
    expect(checkInReq.request.body.factoryId).toBe('f-ri');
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
