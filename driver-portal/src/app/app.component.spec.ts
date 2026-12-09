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
        { id: 'f1', code: '1', name: 'Factory 1', centerLatitude: 40.69, centerLongitude: -89.58 },
        { id: 'f2', code: '2', name: 'Factory 2', centerLatitude: 40.71, centerLongitude: -89.58 }
      ],
      drivers: [],
      mheTypes: [
        { id: 't1-fl', factoryId: 'f1', code: 'FORKLIFT', name: 'Forklift', iconKey: 'forklift' },
        { id: 't2-op', factoryId: 'f2', code: 'ORDER_PICKER', name: 'Order Picker', iconKey: 'reach-truck' }
      ],
      mheAssets: [
        { id: 'a1', factoryId: 'f1', mheTypeId: 't1-fl', mheTypeCode: 'FORKLIFT', mheTypeName: 'Forklift', assetNumber: '12345', operationalStatus: 'OPERATIONAL', availabilityStatus: 'AVAILABLE' },
        { id: 'a2', factoryId: 'f2', mheTypeId: 't2-op', mheTypeCode: 'ORDER_PICKER', mheTypeName: 'Order Picker', assetNumber: '12357', operationalStatus: 'OPERATIONAL', availabilityStatus: 'AVAILABLE' }
      ]
    });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('input[type="password"]')).toBeNull();
    expect(el.textContent).not.toContain('Driver Device Context Required');
    expect(el.textContent).toContain('Select Factory & Equipment');
    expect(el.textContent).toContain('#12345');
    expect(el.textContent).not.toContain('#12357');

    // Switch to Factory 2 and verify MHE #12357 appears instead of #12345
    fixture.componentInstance.chooseFactory('f2');
    fixture.detectChanges();
    expect(el.textContent).toContain('#12357');
    expect(el.textContent).not.toContain('#12345');

    // Select MHE #12357 and click Proceed / Next ->
    const assetBtn = Array.from(el.querySelectorAll('.asset-card')).find((b) => b.textContent?.includes('#12357')) as HTMLButtonElement;
    assetBtn.click();
    fixture.detectChanges();

    const proceedBtn = el.querySelector('.proceed-btn') as HTMLButtonElement;
    expect(proceedBtn.disabled).toBeFalse();
    proceedBtn.click();

    const checkInReq = httpMock.expectOne((r) => r.url.endsWith('/open/driver-checkin'));
    expect(checkInReq.request.body.factoryId).toBe('f2');
    expect(checkInReq.request.body.mheAssetId).toBe('a2');
    checkInReq.flush({
      factoryId: 'f2',
      factoryCode: '2',
      factoryName: 'Factory 2',
      driverId: 'drv-12357',
      driverCode: 'OP-12357',
      displayName: 'Operator 12357',
      mheAssetId: 'a2',
      mheNumber: '12357',
      mheTypeId: 't2-op',
      mheTypeCode: 'ORDER_PICKER',
      mheTypeName: 'Order Picker'
    });
    fixture.detectChanges();

    const store = TestBed.inject(DriverContextStore);
    expect(store.hasActiveShiftSelection()).toBeTrue();
    expect(store.checkedInEquipment()?.mheNumber).toBe('12357');
    expect(el.textContent).toContain('MHE #12357');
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
