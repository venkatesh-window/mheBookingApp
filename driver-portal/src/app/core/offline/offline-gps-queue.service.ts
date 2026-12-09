import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { DriverPortalApiService } from '../api/driver-portal-api.service';
import { DriverContextStore } from '../auth/driver-context.store';
import { BatchLocationSyncResponse, RecordLocationRequest } from '../models/driver-portal.models';

const DB_NAME = 'cat_mhe_driver_offline_db';
const DB_VERSION = 1;
const STORE_NAME = 'gps_points';

@Injectable({ providedIn: 'root' })
export class OfflineGpsQueueService {
  private readonly api = inject(DriverPortalApiService);
  private readonly store = inject(DriverContextStore);

  readonly bufferedCount = signal<number>(0);
  readonly syncing = signal<boolean>(false);
  readonly lastSyncMessage = signal<string | null>(null);

  private dbPromise: Promise<IDBDatabase> | null = null;
  private flushInFlight = false;

  constructor() {
    if (typeof indexedDB !== 'undefined') {
      void this.refreshCount();
    }
    if (typeof window !== 'undefined') {
      window.addEventListener('online', () => {
        void this.flushPendingQueue();
      });
    }
  }

  async sendOrBufferGps(point: RecordLocationRequest): Promise<{ buffered: boolean }> {
    if (!this.store.browserOnline()) {
      await this.enqueuePoint(point);
      return { buffered: true };
    }

    try {
      await firstValueFrom(this.api.sendSingleGps(point));
      if (this.bufferedCount() > 0) {
        void this.flushPendingQueue();
      }
      return { buffered: false };
    } catch {
      await this.enqueuePoint(point);
      return { buffered: true };
    }
  }

  async enqueuePoint(point: RecordLocationRequest): Promise<void> {
    const db = await this.openDb();
    await new Promise<void>((resolve, reject) => {
      const tx = db.transaction(STORE_NAME, 'readwrite');
      tx.objectStore(STORE_NAME).put(point);
      tx.oncomplete = () => resolve();
      tx.onerror = () => reject(tx.error);
    });
    await this.refreshCount();
  }

  async getAllQueuedSorted(): Promise<RecordLocationRequest[]> {
    const db = await this.openDb();
    return await new Promise<RecordLocationRequest[]>((resolve, reject) => {
      const tx = db.transaction(STORE_NAME, 'readonly');
      const req = tx.objectStore(STORE_NAME).getAll();
      req.onsuccess = () => {
        const list = (req.result as RecordLocationRequest[]) ?? [];
        list.sort((a, b) => a.clientTimestampUtc.localeCompare(b.clientTimestampUtc));
        resolve(list);
      };
      req.onerror = () => reject(req.error);
    });
  }

  async flushPendingQueue(): Promise<BatchLocationSyncResponse | null> {
    if (this.flushInFlight || !this.store.browserOnline() || !this.store.isProvisioned()) {
      return null;
    }

    const pending = await this.getAllQueuedSorted();
    if (pending.length === 0) return null;

    this.flushInFlight = true;
    this.syncing.set(true);

    try {
      const chunk = pending.slice(0, 500);
      const res = await firstValueFrom(this.api.syncOfflineGpsBatch(chunk));
      await this.deletePoints(chunk.map((p) => p.pointId));
      await this.refreshCount();
      this.lastSyncMessage.set(
        `Synced ${res.acceptedCount} points (${res.duplicateCount} duplicates ignored)`
      );
      return res;
    } catch {
      this.lastSyncMessage.set('Offline GPS sync deferred until backend connectivity recovers.');
      return null;
    } finally {
      this.flushInFlight = false;
      this.syncing.set(false);
    }
  }

  async clearAll(): Promise<void> {
    const db = await this.openDb();
    await new Promise<void>((resolve, reject) => {
      const tx = db.transaction(STORE_NAME, 'readwrite');
      tx.objectStore(STORE_NAME).clear();
      tx.oncomplete = () => resolve();
      tx.onerror = () => reject(tx.error);
    });
    await this.refreshCount();
  }

  async refreshCount(): Promise<void> {
    try {
      const db = await this.openDb();
      const count = await new Promise<number>((resolve, reject) => {
        const tx = db.transaction(STORE_NAME, 'readonly');
        const req = tx.objectStore(STORE_NAME).count();
        req.onsuccess = () => resolve(req.result);
        req.onerror = () => reject(req.error);
      });
      this.bufferedCount.set(count);
    } catch {
      this.bufferedCount.set(0);
    }
  }

  private async deletePoints(pointIds: string[]): Promise<void> {
    if (pointIds.length === 0) return;
    const db = await this.openDb();
    await new Promise<void>((resolve, reject) => {
      const tx = db.transaction(STORE_NAME, 'readwrite');
      const store = tx.objectStore(STORE_NAME);
      for (const id of pointIds) {
        store.delete(id);
      }
      tx.oncomplete = () => resolve();
      tx.onerror = () => reject(tx.error);
    });
  }

  private openDb(): Promise<IDBDatabase> {
    if (this.dbPromise) return this.dbPromise;
    this.dbPromise = new Promise<IDBDatabase>((resolve, reject) => {
      const req = indexedDB.open(DB_NAME, DB_VERSION);
      req.onupgradeneeded = () => {
        const db = req.result;
        if (!db.objectStoreNames.contains(STORE_NAME)) {
          const store = db.createObjectStore(STORE_NAME, { keyPath: 'pointId' });
          store.createIndex('clientTimestampUtc', 'clientTimestampUtc', { unique: false });
        }
      };
      req.onsuccess = () => resolve(req.result);
      req.onerror = () => reject(req.error);
    });
    return this.dbPromise;
  }
}
