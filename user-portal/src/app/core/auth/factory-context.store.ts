import { Injectable, computed, signal } from '@angular/core';
import { environment } from '../../../environments/environment';
import { FactoryContext } from '../models/user-portal.models';

declare global {
  interface Window {
    __MHE_PORTAL_CONFIG__?: {
      contextToken?: string;
      apiBaseUrl?: string;
      hubBaseUrl?: string;
      authRequired?: boolean;
    };
  }
}

export interface OpenFactorySummary {
  id: string;
  code: string;
  name: string;
}

@Injectable({ providedIn: 'root' })
export class FactoryContextStore {
  private readonly _authRequired = signal<boolean>(
    window.__MHE_PORTAL_CONFIG__?.authRequired ?? environment.authRequired ?? false
  );
  private readonly _token = signal<string>(this.resolveInitialToken());
  private readonly _selectedFactoryId = signal<string>(this.resolveInitialFactoryId());
  private readonly _availableFactories = signal<OpenFactorySummary[]>([]);
  private readonly _factory = signal<FactoryContext | null>(null);
  private readonly _loading = signal<boolean>(false);
  private readonly _error = signal<string | null>(null);
  private readonly _browserOnline = signal<boolean>(typeof navigator !== 'undefined' ? navigator.onLine : true);

  readonly authRequired = this._authRequired.asReadonly();
  readonly token = this._token.asReadonly();
  readonly selectedFactoryId = this._selectedFactoryId.asReadonly();
  readonly availableFactories = this._availableFactories.asReadonly();
  readonly factory = this._factory.asReadonly();
  readonly loading = this._loading.asReadonly();
  readonly error = this._error.asReadonly();
  readonly browserOnline = this._browserOnline.asReadonly();

  readonly isProvisioned = computed(() => !this._authRequired() || this._token().trim().length > 0);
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
    this._selectedFactoryId.set(ctx.factoryId);
    this._error.set(null);
  }

  setAvailableFactories(factories: OpenFactorySummary[]): void {
    this._availableFactories.set(factories);
    const currentId = this._selectedFactoryId();
    if (factories.length > 0 && (!currentId || !factories.some((f) => f.id === currentId))) {
      this.setSelectedFactoryId(factories[0].id);
    }
  }

  setSelectedFactoryId(factoryId: string): void {
    const clean = factoryId.trim();
    this._selectedFactoryId.set(clean);
    this._factory.set(null);
    this._error.set(null);
    try {
      if (clean) localStorage.setItem('cat_mhe_user_factory_id', clean);
      else localStorage.removeItem('cat_mhe_user_factory_id');
    } catch {
      // Storage unavailable
    }
  }

  setAuthRequired(value: boolean): void {
    this._authRequired.set(value);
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

  private resolveInitialFactoryId(): string {
    if (typeof window !== 'undefined') {
      const params = new URLSearchParams(window.location.search);
      const fromUrl = params.get('factoryId');
      if (fromUrl && fromUrl.trim().length > 0) {
        const clean = fromUrl.trim();
        try {
          localStorage.setItem('cat_mhe_user_factory_id', clean);
        } catch {
          // Ignore storage error
        }
        return clean;
      }
      try {
        return localStorage.getItem('cat_mhe_user_factory_id')?.trim() ?? '';
      } catch {
        return '';
      }
    }
    return '';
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
