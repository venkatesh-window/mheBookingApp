import { Injectable, computed, signal } from '@angular/core';
import { environment } from '../../../environments/environment';
import { AdminFactory, AdminRole } from '../models/admin.models';

interface DecodedTokenClaims {
  factoryId?: string;
  contextType?: string | number;
  adminRole?: string | number;
  deviceOrStationCode?: string;
}

declare global {
  interface Window {
    __MHE_ADMIN_CONFIG__?: {
      contextToken?: string;
      apiBaseUrl?: string;
      hubBaseUrl?: string;
      authRequired?: boolean;
    };
  }
}

const ADMIN_ROLE_ORDINALS: Record<number, AdminRole> = {
  0: 'SUPER_ADMIN',
  1: 'FACTORY_ADMIN',
  2: 'DISPATCH_OPERATOR',
  3: 'FLEET_MANAGER',
  4: 'READ_ONLY_AUDITOR'
};

@Injectable({ providedIn: 'root' })
export class AdminAuthStore {
  private readonly _authRequired = signal<boolean>(
    window.__MHE_ADMIN_CONFIG__?.authRequired ?? environment.authRequired ?? false
  );
  private readonly _token = signal<string>(this.loadInitialToken());
  private readonly _bootstrapKey = signal<string>(this.loadInitialBootstrapKey());
  private readonly _selectedFactoryId = signal<string>('');
  private readonly _factories = signal<AdminFactory[]>([]);
  private readonly _error = signal<string | null>(null);

  readonly authRequired = this._authRequired.asReadonly();
  readonly token = this._token.asReadonly();
  readonly bootstrapKey = this._bootstrapKey.asReadonly();
  readonly selectedFactoryId = this._selectedFactoryId.asReadonly();
  readonly factories = this._factories.asReadonly();
  readonly error = this._error.asReadonly();
  readonly apiBaseUrl = computed(() => window.__MHE_ADMIN_CONFIG__?.apiBaseUrl || environment.apiBaseUrl);
  readonly hubBaseUrl = computed(() => window.__MHE_ADMIN_CONFIG__?.hubBaseUrl || environment.hubBaseUrl);

  readonly isAuthenticated = computed(() =>
    !this._authRequired() || this._token().trim().length > 0 || this._bootstrapKey().trim().length > 0
  );

  readonly isBootstrapSuperAdmin = computed(() =>
    this._token().trim().length === 0 && (!this._authRequired() || this._bootstrapKey().trim().length > 0)
  );

  readonly decodedClaims = computed<DecodedTokenClaims | null>(() => {
    const raw = this._token().trim();
    if (!raw || !raw.includes('.')) return null;
    try {
      const payloadB64 = raw.split('.')[0].replace(/-/g, '+').replace(/_/g, '/');
      const padded = payloadB64 + '='.repeat((4 - (payloadB64.length % 4)) % 4);
      const json = atob(padded);
      return JSON.parse(json) as DecodedTokenClaims;
    } catch {
      return null;
    }
  });

  readonly adminRole = computed<AdminRole>(() => {
    if (this.isBootstrapSuperAdmin()) return 'SUPER_ADMIN';
    const rawRole = this.decodedClaims()?.adminRole;
    if (typeof rawRole === 'number' && ADMIN_ROLE_ORDINALS[rawRole]) {
      return ADMIN_ROLE_ORDINALS[rawRole];
    }
    if (typeof rawRole === 'string' && rawRole.trim()) {
      const norm = rawRole.toUpperCase().replace(/[^A-Z]/g, '');
      if (norm === 'SUPERADMIN') return 'SUPER_ADMIN';
      if (norm === 'DISPATCHOPERATOR') return 'DISPATCH_OPERATOR';
      if (norm === 'FLEETMANAGER') return 'FLEET_MANAGER';
      if (norm === 'READONLYAUDITOR') return 'READ_ONLY_AUDITOR';
    }
    return 'FACTORY_ADMIN';
  });

  readonly activeFactoryId = computed<string | null>(() => {
    const tokenFac = this.decodedClaims()?.factoryId;
    if (tokenFac && tokenFac !== '00000000-0000-0000-0000-000000000000') {
      return tokenFac;
    }
    return this._selectedFactoryId().trim() || null;
  });

  readonly deviceCode = computed(() =>
    this.isBootstrapSuperAdmin()
      ? 'SUPER_ADMIN_BOOTSTRAP'
      : (this.decodedClaims()?.deviceOrStationCode ?? 'ADMIN_CONSOLE')
  );

  readonly canManageOperations = computed(() => {
    const r = this.adminRole();
    return r === 'SUPER_ADMIN' || r === 'FACTORY_ADMIN' || r === 'DISPATCH_OPERATOR';
  });

  readonly canManageFleetAndRoads = computed(() => {
    const r = this.adminRole();
    return r === 'SUPER_ADMIN' || r === 'FACTORY_ADMIN' || r === 'FLEET_MANAGER';
  });

  readonly canManageFactorySecurity = computed(() => {
    const r = this.adminRole();
    return r === 'SUPER_ADMIN' || r === 'FACTORY_ADMIN';
  });

  readonly isReadOnlyAuditor = computed(() => this.adminRole() === 'READ_ONLY_AUDITOR');

  setProvisionedToken(token: string): void {
    const clean = token.trim();
    this._token.set(clean);
    if (clean) {
      this._bootstrapKey.set('');
      this.safeRemoveStorage(environment.bootstrapKeyStorageKey);
    }
    this.safeSetStorage(environment.contextTokenStorageKey, clean);
    this._error.set(null);
  }

  setBootstrapKey(key: string): void {
    const clean = key.trim();
    this._bootstrapKey.set(clean);
    if (clean) {
      this._token.set('');
      this.safeRemoveStorage(environment.contextTokenStorageKey);
    }
    this.safeSetStorage(environment.bootstrapKeyStorageKey, clean);
    this._error.set(null);
  }

  setSelectedFactoryId(factoryId: string): void {
    this._selectedFactoryId.set(factoryId.trim());
  }

  setFactories(list: AdminFactory[]): void {
    this._factories.set(list);
    if (list.length > 0 && !this.activeFactoryId()) {
      this._selectedFactoryId.set(list[0].id);
    }
  }

  setAuthRequired(value: boolean): void {
    this._authRequired.set(value);
  }

  setError(msg: string | null): void {
    this._error.set(msg);
  }

  signOut(): void {
    this._token.set('');
    this._bootstrapKey.set('');
    this._selectedFactoryId.set('');
    this.safeRemoveStorage(environment.contextTokenStorageKey);
    this.safeRemoveStorage(environment.bootstrapKeyStorageKey);
  }

  private loadInitialToken(): string {
    if (typeof window === 'undefined') return '';
    const params = new URLSearchParams(window.location.search);
    const fromUrl = params.get('contextToken');
    if (fromUrl && fromUrl.trim()) {
      const clean = fromUrl.trim();
      this.safeSetStorage(environment.contextTokenStorageKey, clean);
      params.delete('contextToken');
      const next = params.toString();
      window.history.replaceState({}, document.title, `${window.location.pathname}${next ? '?' + next : ''}${window.location.hash}`);
      return clean;
    }
    try {
      return localStorage.getItem(environment.contextTokenStorageKey)?.trim() ?? '';
    } catch {
      return '';
    }
  }

  private loadInitialBootstrapKey(): string {
    if (typeof window === 'undefined') return '';
    try {
      return localStorage.getItem(environment.bootstrapKeyStorageKey)?.trim() ?? '';
    } catch {
      return '';
    }
  }

  private safeSetStorage(k: string, v: string): void {
    try {
      if (v) localStorage.setItem(k, v);
      else localStorage.removeItem(k);
    } catch {
      // Ignore storage exception
    }
  }

  private safeRemoveStorage(k: string): void {
    try {
      localStorage.removeItem(k);
    } catch {
      // Ignore storage exception
    }
  }
}
