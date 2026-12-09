import { Injectable, computed, signal } from '@angular/core';
import { environment } from '../../../environments/environment';
import { FactoryContext } from '../models/user-portal.models';

declare global {
  interface Window {
    __MHE_PORTAL_CONFIG__?: {
      contextToken?: string;
      apiBaseUrl?: string;
      hubBaseUrl?: string;
    };
  }
}

@Injectable({ providedIn: 'root' })
export class FactoryContextStore {
  private readonly _token = signal<string>(this.resolveInitialToken());
  private readonly _factory = signal<FactoryContext | null>(null);
  private readonly _loading = signal<boolean>(false);
  private readonly _error = signal<string | null>(null);
  private readonly _browserOnline = signal<boolean>(typeof navigator !== 'undefined' ? navigator.onLine : true);

  readonly token = this._token.asReadonly();
  readonly factory = this._factory.asReadonly();
  readonly loading = this._loading.asReadonly();
  readonly error = this._error.asReadonly();
  readonly browserOnline = this._browserOnline.asReadonly();

  readonly isProvisioned = computed(() => this._token().trim().length > 0);
  readonly apiBaseUrl = computed(() => window.__MHE_PORTAL_CONFIG__?.apiBaseUrl || environment.apiBaseUrl);
  readonly hubBaseUrl = computed(() => window.__MHE_PORTAL_CONFIG__?.hubBaseUrl || environment.hubBaseUrl);

  constructor() {
    if (typeof window !== 'undefined') {
      window.addEventListener('online', () => this._browserOnline.set(true));
      window.addEventListener('offline', () => this._browserOnline.set(false));
    }
  }

  setProvisionedToken(rawToken: string): void {
    const trimmed = rawToken.trim();
    this._token.set(trimmed);
    this._error.set(null);
    try {
      if (trimmed) {
        localStorage.setItem(environment.contextTokenStorageKey, trimmed);
      } else {
        localStorage.removeItem(environment.contextTokenStorageKey);
      }
    } catch {
      // Storage unavailable
    }
  }

  setFactoryContext(ctx: FactoryContext): void {
    this._factory.set(ctx);
    this._error.set(null);
  }

  setLoading(value: boolean): void {
    this._loading.set(value);
  }

  setError(message: string | null): void {
    this._error.set(message);
  }

  clearContext(): void {
    this._factory.set(null);
    this.setProvisionedToken('');
  }

  private resolveInitialToken(): string {
    if (typeof window !== 'undefined') {
      const params = new URLSearchParams(window.location.search);
      const fromUrl = params.get('contextToken');
      if (fromUrl && fromUrl.trim().length > 0) {
        const clean = fromUrl.trim();
        try {
          localStorage.setItem(environment.contextTokenStorageKey, clean);
          params.delete('contextToken');
          const nextSearch = params.toString();
          const cleanUrl = `${window.location.pathname}${nextSearch ? '?' + nextSearch : ''}${window.location.hash}`;
          window.history.replaceState({}, document.title, cleanUrl);
        } catch {
          // Ignore storage/history failure
        }
        return clean;
      }

      const runtimeToken = window.__MHE_PORTAL_CONFIG__?.contextToken;
      if (runtimeToken && runtimeToken.trim().length > 0) {
        return runtimeToken.trim();
      }

      try {
        const stored = localStorage.getItem(environment.contextTokenStorageKey);
        if (stored && stored.trim().length > 0) {
          return stored.trim();
        }
      } catch {
        // Ignore storage failure
      }
    }
    return environment.defaultProvisionedToken || '';
  }
}
