import { Injectable, OnDestroy, inject, signal } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { AdminAuthStore } from '../auth/admin-auth.store';
import { OperationalAlert } from '../models/admin.models';

export interface LiveDriverTelemetryEvent {
  bookingId: string;
  driverId: string;
  latitude: number;
  longitude: number;
  mapMatchConfidence?: number | null;
  processingMode?: string;
  isStale: boolean;
  lastUpdatedAtUtc: string;
}

@Injectable({ providedIn: 'root' })
export class AdminSignalRService implements OnDestroy {
  private readonly store = inject(AdminAuthStore);
  private connection: signalR.HubConnection | null = null;

  readonly connectionState = signal<'disconnected' | 'connecting' | 'connected' | 'reconnecting'>('disconnected');
  readonly driverLocationUpdated$ = new Subject<LiveDriverTelemetryEvent>();
  readonly alertRaised$ = new Subject<OperationalAlert>();
  readonly alertUpdated$ = new Subject<OperationalAlert>();
  readonly deliveryCompleted$ = new Subject<{ bookingId: string; driverId?: string; completedAtUtc: string }>();

  async ensureConnected(): Promise<void> {
    const token = this.store.token();
    const factoryId = this.store.activeFactoryId();
    if (this.store.authRequired() && !token) return;
    if (!token && !factoryId) return;

    if (this.connection?.state === signalR.HubConnectionState.Connected) return;

    const hubBase = this.store.hubBaseUrl();
    const hubQuery = !token && factoryId ? `?factoryId=${encodeURIComponent(factoryId)}` : '';

    if (!this.connection) {
      this.connection = new signalR.HubConnectionBuilder()
        .withUrl(`${hubBase}/tracking${hubQuery}`, token ? { accessTokenFactory: () => this.store.token() } : {})
        .withAutomaticReconnect([0, 2000, 5000, 10000])
        .configureLogging(signalR.LogLevel.Warning)
        .build();

      this.connection.onreconnecting(() => this.connectionState.set('reconnecting'));
      this.connection.onreconnected(() => this.connectionState.set('connected'));
      this.connection.onclose(() => this.connectionState.set('disconnected'));

      this.connection.on('DriverLocationUpdated', (ev: LiveDriverTelemetryEvent) => this.driverLocationUpdated$.next(ev));
      this.connection.on('OperationalAlertRaised', (a: OperationalAlert) => this.alertRaised$.next(a));
      this.connection.on('OperationalAlertUpdated', (a: OperationalAlert) => this.alertUpdated$.next(a));
      this.connection.on('DeliveryCompleted', (d) => this.deliveryCompleted$.next(d));
    }

    if (this.connection.state === signalR.HubConnectionState.Disconnected) {
      this.connectionState.set('connecting');
      try {
        await this.connection.start();
        this.connectionState.set('connected');
      } catch {
        this.connectionState.set('disconnected');
      }
    }
  }

  async disconnect(): Promise<void> {
    if (this.connection) {
      await this.connection.stop().catch(() => undefined);
      this.connection = null;
    }
    this.connectionState.set('disconnected');
  }

  ngOnDestroy(): void {
    void this.disconnect();
  }
}
