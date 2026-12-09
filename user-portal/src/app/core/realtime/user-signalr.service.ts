import { Injectable, OnDestroy, inject, signal } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { FactoryContextStore } from '../auth/factory-context.store';
import {
  BookingResponse,
  BookingSearchProgress,
  DeliveryCompletedEvent,
  DeliveryCompletionPendingEvent,
  DriverLocationUpdated,
  OtpGeneratedEvent,
  PickupVerificationStatusChangedEvent,
  PickupVerifiedEvent,
  RouteDetails,
  RouteDeviationDetectedEvent,
  RouteUpdatedEvent
} from '../models/user-portal.models';

export type RealtimeConnectionState = 'disconnected' | 'connecting' | 'connected' | 'reconnecting';

@Injectable({ providedIn: 'root' })
export class UserSignalRService implements OnDestroy {
  private readonly store = inject(FactoryContextStore);
  private connection: signalR.HubConnection | null = null;
  private connectInFlight: Promise<void> | null = null;
  private activeBookingSubscription: string | null = null;

  readonly connectionState = signal<RealtimeConnectionState>('disconnected');

  readonly searchProgress$ = new Subject<BookingSearchProgress>();
  readonly bookingAccepted$ = new Subject<BookingResponse>();
  readonly noDriverFound$ = new Subject<{ bookingId: string; finalRadiusMeters: number; retryAllowed: boolean }>();
  readonly statusChanged$ = new Subject<{ bookingId: string; previousStatus?: string | null; newStatus: string; occurredAtUtc: string; reason?: string | null }>();
  readonly driverLocationUpdated$ = new Subject<DriverLocationUpdated>();
  readonly routeUpdated$ = new Subject<RouteUpdatedEvent>();
  readonly routeDeviationDetected$ = new Subject<RouteDeviationDetectedEvent>();
  readonly otpGenerated$ = new Subject<OtpGeneratedEvent>();
  readonly pickupVerificationStatus$ = new Subject<PickupVerificationStatusChangedEvent>();
  readonly pickupVerified$ = new Subject<PickupVerifiedEvent>();
  readonly destinationRouteAvailable$ = new Subject<RouteDetails>();
  readonly deliveryCompletionPending$ = new Subject<DeliveryCompletionPendingEvent>();
  readonly deliveryCompleted$ = new Subject<DeliveryCompletedEvent>();

  async ensureConnected(): Promise<void> {
    const token = this.store.token();
    const factory = this.store.factory();
    if (this.store.authRequired() && !token) return;
    if (!token && !factory) return;

    if (this.connection && this.connection.state === signalR.HubConnectionState.Connected) {
      return;
    }

    if (this.connectInFlight) {
      await this.connectInFlight;
      return;
    }

    const hubQuery = !token && factory?.factoryId
      ? `?factoryId=${encodeURIComponent(factory.factoryId)}`
      : '';

    if (!this.connection) {
      this.connection = new signalR.HubConnectionBuilder()
        .withUrl(`${this.store.hubBaseUrl()}/booking${hubQuery}`, token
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
          if (this.activeBookingSubscription) {
            await conn.invoke('SubscribeBooking', this.activeBookingSubscription).catch(() => undefined);
          }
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

  async subscribeBooking(bookingId: string): Promise<void> {
    this.activeBookingSubscription = bookingId;
    await this.ensureConnected();
    if (this.connection?.state === signalR.HubConnectionState.Connected) {
      await this.connection.invoke('SubscribeBooking', bookingId);
    }
  }

  async unsubscribeBooking(bookingId: string): Promise<void> {
    if (this.activeBookingSubscription === bookingId) {
      this.activeBookingSubscription = null;
    }
    if (this.connection?.state === signalR.HubConnectionState.Connected) {
      await this.connection.invoke('UnsubscribeBooking', bookingId).catch(() => undefined);
    }
  }

  async disconnect(): Promise<void> {
    this.activeBookingSubscription = null;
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
    conn.onreconnected(async () => {
      this.connectionState.set('connected');
      if (this.activeBookingSubscription) {
        await conn.invoke('SubscribeBooking', this.activeBookingSubscription).catch(() => undefined);
      }
    });
    conn.onclose(() => this.connectionState.set('disconnected'));

    conn.on('BookingSearchProgress', (p: BookingSearchProgress) => this.searchProgress$.next(p));
    conn.on('BookingAccepted', (b: BookingResponse) => this.bookingAccepted$.next(b));
    conn.on('NoDriverFound', (ev: { bookingId: string; finalRadiusMeters: number; retryAllowed: boolean }) => this.noDriverFound$.next(ev));
    conn.on('BookingStatusChanged', (ev) => this.statusChanged$.next(ev));
    conn.on('DriverLocationUpdated', (loc: DriverLocationUpdated) => this.driverLocationUpdated$.next(loc));
    conn.on('RouteUpdated', (ev: RouteUpdatedEvent) => this.routeUpdated$.next(ev));
    conn.on('RouteDeviationDetected', (ev: RouteDeviationDetectedEvent) => this.routeDeviationDetected$.next(ev));
    conn.on('PickupOtpGenerated', (otp: OtpGeneratedEvent) => this.otpGenerated$.next(otp));
    conn.on('OtpGeneratedForUser', (otp: OtpGeneratedEvent) => this.otpGenerated$.next(otp));
    conn.on('PickupVerificationStatusChanged', (ev: PickupVerificationStatusChangedEvent) => this.pickupVerificationStatus$.next(ev));
    conn.on('PickupVerified', (ev: PickupVerifiedEvent) => this.pickupVerified$.next(ev));
    conn.on('DestinationRouteAvailable', (route: RouteDetails) => this.destinationRouteAvailable$.next(route));
    conn.on('DeliveryCompletionPending', (ev: DeliveryCompletionPendingEvent) => this.deliveryCompletionPending$.next(ev));
    conn.on('DeliveryCompleted', (dlv: DeliveryCompletedEvent) => this.deliveryCompleted$.next(dlv));
  }
}
