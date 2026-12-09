import { Injectable, OnDestroy, inject, signal } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { DriverContextStore } from '../auth/driver-context.store';
import {
  BatchLocationSyncResponse,
  DeliveryCompletedEvent,
  DeliveryCompletionPendingEvent,
  DriverLocationUpdated,
  IncomingBookingRequest,
  PickupVerificationStatusChangedEvent,
  PickupVerifiedEvent,
  RecordLocationRequest,
  RouteDetails,
  RouteDeviationDetectedEvent,
  RouteUpdatedEvent
} from '../models/driver-portal.models';
import { OfflineGpsQueueService } from '../offline/offline-gps-queue.service';

export type DriverHubState = 'disconnected' | 'connecting' | 'connected' | 'reconnecting';

@Injectable({ providedIn: 'root' })
export class DriverSignalRService implements OnDestroy {
  private readonly store = inject(DriverContextStore);
  private readonly offlineQueue = inject(OfflineGpsQueueService);
  private connection: signalR.HubConnection | null = null;
  private connectInFlight: Promise<void> | null = null;
  private heartbeatInterval: ReturnType<typeof setInterval> | null = null;

  readonly connectionState = signal<DriverHubState>('disconnected');
  readonly newBookingRequest$ = new Subject<IncomingBookingRequest>();
  readonly bookingOfferClosed$ = new Subject<{ bookingId: string; reason: string }>();
  readonly bookingStatusChanged$ = new Subject<{ bookingId: string; previousStatus?: string | null; newStatus: string; occurredAtUtc: string; reason?: string | null }>();
  readonly driverLocationUpdated$ = new Subject<DriverLocationUpdated>();
  readonly routeUpdated$ = new Subject<RouteUpdatedEvent>();
  readonly routeDeviationDetected$ = new Subject<RouteDeviationDetectedEvent>();
  readonly pickupVerificationStatus$ = new Subject<PickupVerificationStatusChangedEvent>();
  readonly pickupVerified$ = new Subject<PickupVerifiedEvent>();
  readonly destinationRouteAvailable$ = new Subject<RouteDetails>();
  readonly deliveryCompletionPending$ = new Subject<DeliveryCompletionPendingEvent>();
  readonly deliveryCompleted$ = new Subject<DeliveryCompletedEvent>();

  async ensureConnected(): Promise<void> {
    const token = this.store.token();
    const profile = this.store.profile();
    const factoryId = profile?.factoryId || this.store.selectedFactoryId();
    const driverId = profile?.driverId || this.store.selectedDriverId();
    if (this.store.authRequired() && !token) return;
    if (!token && (!factoryId || !driverId)) return;

    if (this.connection && this.connection.state === signalR.HubConnectionState.Connected) {
      return;
    }

    if (this.connectInFlight) {
      await this.connectInFlight;
      return;
    }

    const hubQuery = !token && factoryId && driverId
      ? `?factoryId=${encodeURIComponent(factoryId)}&driverId=${encodeURIComponent(driverId)}`
      : '';

    if (!this.connection) {
      this.connection = new signalR.HubConnectionBuilder()
        .withUrl(`${this.store.hubBaseUrl()}/driver${hubQuery}`, token
          ? { accessTokenFactory: () => this.store.token() }
          : {})
        .withAutomaticReconnect([0, 2000, 5000, 10000, 20000])
        .configureLogging(signalR.LogLevel.Warning)
        .build();

      this.registerHandlers(this.connection);
    }

    if (this.connection.state === signalR.HubConnectionState.Disconnected) {
      this.connectionState.set('connecting');
      const conn = this.connection;
      this.connectInFlight = (async () => {
        try {
          await conn.start();
          this.connectionState.set('connected');
          this.startHeartbeatLoop();
        } catch (err) {
          this.connectionState.set('disconnected');
          throw err;
        } finally {
          this.connectInFlight = null;
        }
      })();
      await this.connectInFlight;
    }
  }

  async sendHeartbeat(lat: number | null = null, lon: number | null = null): Promise<void> {
    if (this.connection?.state === signalR.HubConnectionState.Connected) {
      await this.connection.invoke('Heartbeat', lat, lon).catch(() => undefined);
    }
  }

  async sendDriverLocation(point: RecordLocationRequest): Promise<BatchLocationSyncResponse | null> {
    if (this.connection?.state === signalR.HubConnectionState.Connected) {
      try {
        return await this.connection.invoke<BatchLocationSyncResponse>('SendDriverLocation', point);
      } catch {
        return null;
      }
    }
    return null;
  }

  async disconnect(): Promise<void> {
    if (this.heartbeatInterval) {
      clearInterval(this.heartbeatInterval);
      this.heartbeatInterval = null;
    }
    if (this.connection) {
      await this.connection.stop().catch(() => undefined);
      this.connection = null;
    }
    this.connectionState.set('disconnected');
  }

  ngOnDestroy(): void {
    void this.disconnect();
  }

  private registerHandlers(conn: signalR.HubConnection): void {
    conn.onreconnecting(() => this.connectionState.set('reconnecting'));
    conn.onreconnected(() => {
      this.connectionState.set('connected');
      void this.offlineQueue.flushPendingQueue();
    });
    conn.onclose(() => this.connectionState.set('disconnected'));

    conn.on('NewBookingRequest', (offer: IncomingBookingRequest) => this.newBookingRequest$.next(offer));
    conn.on('BookingOfferClosed', (ev: { bookingId: string; reason: string }) => this.bookingOfferClosed$.next(ev));
    conn.on('BookingStatusChanged', (ev) => this.bookingStatusChanged$.next(ev));
    conn.on('DriverLocationUpdated', (loc: DriverLocationUpdated) => this.driverLocationUpdated$.next(loc));
    conn.on('RouteUpdated', (ev: RouteUpdatedEvent) => this.routeUpdated$.next(ev));
    conn.on('RouteDeviationDetected', (ev: RouteDeviationDetectedEvent) => this.routeDeviationDetected$.next(ev));
    conn.on('PickupVerificationStatusChanged', (ev: PickupVerificationStatusChangedEvent) => this.pickupVerificationStatus$.next(ev));
    conn.on('PickupVerified', (ev: PickupVerifiedEvent) => this.pickupVerified$.next(ev));
    conn.on('DestinationRouteAvailable', (route: RouteDetails) => this.destinationRouteAvailable$.next(route));
    conn.on('DeliveryCompletionPending', (ev: DeliveryCompletionPendingEvent) => this.deliveryCompletionPending$.next(ev));
    conn.on('DeliveryCompleted', (ev: DeliveryCompletedEvent) => this.deliveryCompleted$.next(ev));
  }

  private startHeartbeatLoop(): void {
    if (this.heartbeatInterval) clearInterval(this.heartbeatInterval);
    this.heartbeatInterval = setInterval(() => {
      const p = this.store.profile();
      if (p && p.availabilityStatus !== 'OFFLINE') {
        void this.sendHeartbeat(p.currentLatitude ?? null, p.currentLongitude ?? null);
      }
    }, 30_000);
  }
}
