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

  it('should render without a username/password login screen when unprovisioned', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('Equipment Request Portal');
    expect(compiled.textContent).toContain('Provisioned Factory Context Required');
    expect(compiled.querySelector('input[type="password"]')).toBeNull();
  });

  it('should persist and clear provisioned context token in FactoryContextStore', () => {
    const store = TestBed.inject(FactoryContextStore);
    store.setProvisionedToken('signed-demo-token');
    expect(store.isProvisioned()).toBeTrue();
    store.clearContext();
    expect(store.isProvisioned()).toBeFalse();
  });
});
