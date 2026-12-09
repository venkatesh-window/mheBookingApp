import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AppComponent } from './app.component';
import { DriverContextStore } from './core/auth/driver-context.store';

describe('Driver Portal AppComponent', () => {
  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [provideRouter([])]
    }).compileComponents();
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('should create the driver portal shell without a username/password login form', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;

    expect(fixture.componentInstance).toBeTruthy();
    expect(el.querySelector('input[type="password"]')).toBeNull();
    expect(el.textContent).toContain('Driver Device Context Required');
  });

  it('should store a provisioned context token when applied', () => {
    const store = TestBed.inject(DriverContextStore);
    store.clear();
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();

    fixture.componentInstance.tokenDraft = 'signed-dev-driver-token-123';
    fixture.componentInstance.applyToken();
    fixture.detectChanges();

    expect(store.isProvisioned()).toBeTrue();
    expect(store.token()).toBe('signed-dev-driver-token-123');
  });
});
