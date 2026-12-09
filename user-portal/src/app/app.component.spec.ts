import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { AppComponent } from './app.component';
import { FactoryContextStore } from './core/auth/factory-context.store';

describe('User Portal AppComponent', () => {
  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();
  });

  it('should open directly in no-auth mode without any login or context token gate', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('Equipment Request Portal');
    expect(compiled.textContent).not.toContain('Provisioned Factory Context Required');
    expect(compiled.querySelector('input[type="password"]')).toBeNull();
  });

  it('should support re-enabling provisioned context gate when authRequired is enabled', () => {
    const store = TestBed.inject(FactoryContextStore);
    store.setAuthRequired(true);
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Provisioned Factory Context Required');

    store.setProvisionedToken('signed-demo-token');
    expect(store.isProvisioned()).toBeTrue();
    store.clearContext();
    expect(store.isProvisioned()).toBeFalse();
  });
});
