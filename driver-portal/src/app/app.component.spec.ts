import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { AppComponent } from './app.component';
import { DriverContextStore } from './core/auth/driver-context.store';

describe('Driver Portal AppComponent', () => {
  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('should open directly in no-auth mode without requiring a context token screen', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;

    expect(fixture.componentInstance).toBeTruthy();
    expect(el.querySelector('input[type="password"]')).toBeNull();
    expect(el.textContent).not.toContain('Driver Device Context Required');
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
