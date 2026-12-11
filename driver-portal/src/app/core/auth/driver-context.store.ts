import { Injectable, computed, signal } from '@angular/core';
import { environment } from '../../../environments/environment';
import { DriverProfile } from '../models/driver-portal.models';

declare global {
  interface Window {
    __MHE_DRIVER_CONFIG__?: {
      contextToken?: string;
      apiBaseUrl?: string;
      hubBaseUrl?: string;
      authRequired?: boolean;
    };
  }
}

export interface OpenDriverSummary {
  driverId: string;
  driverCode: string;
  displayName: string;
  factoryId: string;
  availabilityStatus: string;
}

export interface OpenDriverFactorySummary {
  id: string;
  code: string;
  name: string;
}

export interface OpenMheTypeSummary {
  id: string;
  factoryId: string;
  code: string;
  name: string;
  iconKey: string;
}

export interface EquipmentAttributes {
  assignedTo?: string | null;
  supervisor?: string | null;
  bay?: string | null;
  deviceImei?: string | null;
  yearMf?: string | null;
  movingType?: string | null;
  make?: string | null;
  machineModel?: string | null;
  capacityName?: string | null;
  vsm?: string | null;
  nomenclature?: string | null;
  inTime?: string | null;
  outTime?: string | null;
  lastUpdatedTime?: string | null;
}

export interface OpenMheAssetSummary {
  id: string;
  factoryId: string;
  factoryCode?: string;
  factoryName?: string;
  mheTypeId: string;
  mheTypeCode: string;
  mheTypeName: string;
  assetNumber: string;
  capacityKg?: number;
  operationalStatus: string;
  availabilityStatus: string;
  currentBookingId?: string | null;
  attributes?: EquipmentAttributes | null;
}

export interface CheckedInEquipment {
  factoryId: string;
  factoryCode: string;
  factoryName: string;
  driverId: string;
  driverCode: string;
  displayName: string;
  mheAssetId: string;
  mheNumber: string;
  mheTypeId: string;
  mheTypeCode: string;
  mheTypeName: string;
  capacityKg?: number;
  attributes?: EquipmentAttributes | null;
}

const CHECKIN_STORAGE_KEY = 'cat_mhe_driver_checkin';

@Injectable({ providedIn: 'root' })
export class DriverContextStore {
  private readonly _authRequired = signal<boolean>(
    window.__MHE_DRIVER_CONFIG__?.authRequired ?? environment.authRequired ?? false
  );
  private readonly _token = signal<string>(this.resolveInitialToken());
  private readonly _selectedFactoryId = signal<string>(this.resolveQueryOrStorage('factoryId', 'cat_mhe_driver_factory_id'));
  private readonly _selectedDriverId = signal<string>(this.resolveQueryOrStorage('driverId', 'cat_mhe_driver_id'));
  private readonly _checkedInEquipment = signal<CheckedInEquipment | null>(this.loadInitialCheckIn());
  private readonly _availableFactories = signal<OpenDriverFactorySummary[]>([]);
  private readonly _availableDrivers = signal<OpenDriverSummary[]>([]);
  private readonly _availableMheTypes = signal<OpenMheTypeSummary[]>([]);
  private readonly _availableMheAssets = signal<OpenMheAssetSummary[]>([]);
  private readonly _profile = signal<DriverProfile | null>(null);
  private readonly _error = signal<string | null>(null);
  private readonly _browserOnline = signal<boolean>(typeof navigator !== 'undefined' ? navigator.onLine : true);

  readonly authRequired = this._authRequired.asReadonly();
  readonly token = this._token.asReadonly();
  readonly selectedFactoryId = this._selectedFactoryId.asReadonly();
  readonly selectedDriverId = this._selectedDriverId.asReadonly();
  readonly checkedInEquipment = this._checkedInEquipment.asReadonly();
  readonly availableFactories = this._availableFactories.asReadonly();
  readonly availableDrivers = this._availableDrivers.asReadonly();
  readonly availableMheTypes = this._availableMheTypes.asReadonly();
  readonly availableMheAssets = this._availableMheAssets.asReadonly();
  readonly profile = this._profile.asReadonly();
  readonly error = this._error.asReadonly();
  readonly browserOnline = this._browserOnline.asReadonly();

  readonly isProvisioned = computed(() => !this._authRequired() || this._token().trim().length > 0);
  readonly hasActiveShiftSelection = computed(() => {
    if (this._authRequired()) return this.isProvisioned();
    return this._checkedInEquipment() !== null
      && this._selectedFactoryId().trim().length > 0
      && this._selectedDriverId().trim().length > 0;
  });
  readonly apiBaseUrl = computed(() => window.__MHE_DRIVER_CONFIG__?.apiBaseUrl || environment.apiBaseUrl);
  readonly hubBaseUrl = computed(() => window.__MHE_DRIVER_CONFIG__?.hubBaseUrl || environment.hubBaseUrl);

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
      // Ignore storage error
    }
  }

  setProfile(profile: DriverProfile): void {
    this._profile.set(profile);
    this._selectedFactoryId.set(profile.factoryId);
    this._selectedDriverId.set(profile.driverId);
    this._error.set(null);
  }

  setOpenCatalog(
    factories: OpenDriverFactorySummary[],
    drivers: OpenDriverSummary[],
    mheTypes: OpenMheTypeSummary[] = [],
    mheAssets: OpenMheAssetSummary[] = []
  ): void {
    this._availableFactories.set(factories);
    this._availableDrivers.set(drivers);
    this._availableMheTypes.set(mheTypes);
    this._availableMheAssets.set(mheAssets);

    const checked = this._checkedInEquipment();
    if (checked && factories.length > 0) {
      const factoryExists = factories.some((f) => f.id === checked.factoryId);
      const assetExists = mheAssets.length === 0 || mheAssets.some((a) => a.id === checked.mheAssetId);
      if (!factoryExists || !assetExists) {
        this.clearOpenCheckIn();
        this.saveStorage('cat_mhe_driver_factory_id', '');
        this.saveStorage('cat_mhe_driver_id', '');
        this._selectedFactoryId.set('');
        this._selectedDriverId.set('');
      }
    } else if (factories.length > 0 && this._selectedFactoryId() && !factories.some((f) => f.id === this._selectedFactoryId())) {
      this._selectedFactoryId.set('');
      this._selectedDriverId.set('');
      this.saveStorage('cat_mhe_driver_factory_id', '');
      this.saveStorage('cat_mhe_driver_id', '');
    }
  }

  completeOpenCheckIn(equipment: CheckedInEquipment): void {
    this._checkedInEquipment.set(equipment);
    this._selectedFactoryId.set(equipment.factoryId);
    this._selectedDriverId.set(equipment.driverId);
    this._profile.set(null);
    this._error.set(null);
    this.saveStorage('cat_mhe_driver_factory_id', equipment.factoryId);
    this.saveStorage('cat_mhe_driver_id', equipment.driverId);
    try {
      localStorage.setItem(CHECKIN_STORAGE_KEY, JSON.stringify(equipment));
    } catch {
      // Ignore storage error
    }
  }

  clearOpenCheckIn(): void {
    this._checkedInEquipment.set(null);
    this._profile.set(null);
    this._error.set(null);
    try {
      localStorage.removeItem(CHECKIN_STORAGE_KEY);
    } catch {
      // Ignore storage error
    }
  }

  setSelectedFactoryId(factoryId: string): void {
    const clean = factoryId.trim();
    this._selectedFactoryId.set(clean);
    this._selectedDriverId.set('');
    this._profile.set(null);
    this._error.set(null);
    this.saveStorage('cat_mhe_driver_factory_id', clean);
    this.saveStorage('cat_mhe_driver_id', '');
  }

  setSelectedDriverId(driverId: string): void {
    const clean = driverId.trim();
    this._selectedDriverId.set(clean);
    this._error.set(null);
    this.saveStorage('cat_mhe_driver_id', clean);
  }

  setAuthRequired(value: boolean): void {
    this._authRequired.set(value);
  }

  setError(msg: string | null): void {
    this._error.set(msg);
  }

  clear(): void {
    this._profile.set(null);
    this.setProvisionedToken('');
  }

  private loadInitialCheckIn(): CheckedInEquipment | null {
    if (typeof window === 'undefined') return null;
    try {
      const raw = localStorage.getItem(CHECKIN_STORAGE_KEY);
      if (!raw) return null;
      const parsed = JSON.parse(raw) as CheckedInEquipment;
      if (parsed && parsed.factoryId && parsed.driverId && parsed.mheNumber) {
        return parsed;
      }
    } catch {
      // Ignore parse/storage errors
    }
    return null;
  }

  private saveStorage(key: string, val: string): void {
    try {
      if (val) localStorage.setItem(key, val);
      else localStorage.removeItem(key);
    } catch {
      // Ignore storage error
    }
  }

  private resolveQueryOrStorage(queryKey: string, storageKey: string): string {
    if (typeof window === 'undefined') return '';
    const params = new URLSearchParams(window.location.search);
    const fromUrl = params.get(queryKey);
    if (fromUrl && fromUrl.trim()) {
      const clean = fromUrl.trim();
      this.saveStorage(storageKey, clean);
      return clean;
    }
    try {
      return localStorage.getItem(storageKey)?.trim() ?? '';
    } catch {
      return '';
    }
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
          // Ignore storage error
        }
        return clean;
      }

      const runtimeToken = window.__MHE_DRIVER_CONFIG__?.contextToken;
      if (runtimeToken && runtimeToken.trim().length > 0) {
        return runtimeToken.trim();
      }

      try {
        const stored = localStorage.getItem(environment.contextTokenStorageKey);
        if (stored && stored.trim().length > 0) {
          return stored.trim();
        }
      } catch {
        // Ignore storage error
      }
    }
    return environment.defaultProvisionedToken || '';
  }
}
