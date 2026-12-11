import { CommonModule } from '@angular/common';
import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { UserPortalApiService } from '../../core/api/user-portal-api.service';
import { FactoryContextStore } from '../../core/auth/factory-context.store';
import {
  BookingResponse,
  DeliveryCompletedEvent,
  DeliveryCompletionPendingEvent,
  DriverLocationUpdated,
  FactoryLocation,
  FactoryRoadSegment,
  PickupVerificationStatusChangedEvent,
  RouteDeviationDetectedEvent,
  RouteSummary,
  TrackingSnapshot,
  UserPickupOtpResponse
} from '../../core/models/user-portal.models';
import { UserSignalRService } from '../../core/realtime/user-signalr.service';
import { FactoryMapComponent } from '../../shared/components/factory-map.component';
import { IndustrialIconComponent } from '../../shared/components/industrial-icon.component';

@Component({
  selector: 'app-live-tracking',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule, RouterLink, IndustrialIconComponent, FactoryMapComponent],
  template: `
    @if (loading()) {
      <div class="cat-card state-box">Loading live MHE tracking...</div>
    } @else {
      @if (booking(); as b) {
      <div class="tracking-grid">
        <section class="cat-card map-panel">
          <div class="top-bar">
            <div>
              <span class="mono-ref">{{ b.bookingReference }}</span>
              <h1>{{ trackingHeadline() }}</h1>
            </div>
            <div class="pill-group">
              <span class="status-pill" [class.danger]="b.status === 'CANCELLED'" [class.info]="b.status !== 'CANCELLED'">{{ b.status }}</span>
              @if (latestSnapshot()?.etaConfidence || latestTelemetry()?.etaConfidence; as conf) {
                @if (conf === 'HIGH' || conf === 'PROVISIONAL') {
                  <span
                    class="status-pill"
                    [class.ok]="conf === 'HIGH'"
                    [class.warn]="conf === 'PROVISIONAL'">
                    ETA {{ conf }}
                  </span>
                }
              }
            </div>
          </div>

          @if (deviationAlert(); as dev) {
            <div class="alert-strip warn" role="alert">
              <app-icon name="alert" [size]="18" />
              <span>
                Route deviation detected ({{ dev.deviationDistanceMeters | number:'1.0-0' }} m off route at {{ formatTime(dev.detectedAtUtc) }}).
                {{ dev.routeRecalculated ? 'Route automatically recalculated.' : 'Recalculation unavailable.' }}
              </span>
            </div>
          }

          <div class="map-holder">
            <app-factory-map
              [centerLat]="b.pickup.latitude"
              [centerLon]="b.pickup.longitude"
              [geofenceRadiusMeters]="store.factory()?.geofenceRadiusMeters ?? 1500"
              [locations]="factoryLocations()"
              [roads]="factoryRoads()"
              [pickup]="b.pickup"
              [drop]="b.drop"
              [driverPosition]="driverCoords()"
              [driverHeadingDeg]="driverHeadingDeg()"
              [route]="activeRoute()" />

            @if (b.status !== 'CANCELLED' && b.status !== 'COMPLETED') {
              <div class="map-eta-chip" aria-live="polite">
                <div class="eta-chip-main">{{ etaDurationLabel() }}</div>
                <div class="eta-chip-sub">Arrives {{ estimatedArrivalTimeLabel() }}</div>
              </div>
            }
          </div>

          <div class="map-footer">
            <span class="footer-note">
              SignalR: <strong>{{ signalr.connectionState() }}</strong>
              @if (activeRoute()?.algorithmIdentifier; as alg) {
                · Engine: <code>{{ alg }}</code>
              }
            </span>
            <button
              type="button"
              class="btn btn-secondary btn-sm"
              [disabled]="recalculating() || b.status === 'CANCELLED' || b.status === 'COMPLETED'"
              (click)="recalculateRoute()">
              {{ recalculating() ? 'Recalculating Route...' : 'Recalculate Route' }}
            </button>
          </div>
        </section>

        <aside class="side-stack">
          <div class="cat-card uber-card">
            <div class="uber-hero">
              <div>
                <div class="uber-hero-kicker">{{ trackingHeadline() }}</div>
                <div class="uber-hero-sub">{{ telemetryFreshness() }}</div>
              </div>
              <div class="uber-eta-box">
                <span class="uber-eta-val mono">{{ etaDurationLabel() }}</span>
                <span class="uber-eta-dist mono">{{ remainingDistanceLabel() }}</span>
              </div>
            </div>

            <div class="uber-body">
              @if (b.status === 'CANCELLED') {
                <div class="err-msg">
                  Ride Cancelled{{ cancellationReasonText(b) ? ': ' + cancellationReasonText(b) : '.' }}
                </div>
              }

              <div class="uber-driver-row">
                <div class="uber-mhe-badge">
                  <app-icon name="forklift" [size]="20" />
                  <div>
                    <div class="asset-label">MHE Asset</div>
                    <div class="asset-num">{{ b.allocatedMheAsset?.assetNumber || 'Allocating' }}</div>
                  </div>
                </div>
                @if (b.allocatedMheAsset?.capacityKg; as cap) {
                  <span class="status-pill ok">{{ cap }} kg</span>
                }
              </div>

              <dl class="meta-list">
                <div>
                  <dt>Category</dt>
                  <dd>{{ b.mheTypeName }}</dd>
                </div>
                <div>
                  <dt>Operator</dt>
                  <dd>{{ b.assignedDriver?.displayName || '-' }} ({{ b.assignedDriver?.driverCode || '-' }})</dd>
                </div>
              </dl>

              <div class="uber-timeline">
                <div class="tl-stop">
                  <span class="tl-dot pickup"></span>
                  <div>
                    <div class="tl-kicker">Pickup</div>
                    <div class="tl-place">{{ b.pickup.label }}</div>
                  </div>
                </div>
                <div class="tl-stop">
                  <span class="tl-dot drop"></span>
                  <div>
                    <div class="tl-kicker">Destination</div>
                    <div class="tl-place">{{ b.drop.label }}</div>
                  </div>
                </div>
              </div>

              <div class="uber-stats">
                <div class="stat-tile">
                  <span>Estimated Arrival Time</span>
                  <strong class="mono">{{ etaDurationLabel() }} · Arrives {{ estimatedArrivalTimeLabel() }}</strong>
                </div>
              </div>

              @if (mapMatchSummary(); as mm) {
                <div class="pipeline-row">
                  <span>Position Pipeline</span>
                  <code class="mono">{{ mm }}</code>
                </div>
              }

              @if (canCancelBooking()) {
                @if (!cancelConfirmOpen()) {
                  <button type="button" class="btn btn-cancel-outline" (click)="openCancelConfirm()">
                    Cancel Ride
                  </button>
                } @else {
                  <div class="cancel-panel">
                    <div class="cancel-title">Cancel this MHE ride?</div>
                    <input
                      type="text"
                      class="text-input"
                      [value]="cancelReason()"
                      (input)="cancelReason.set($any($event.target).value)"
                      placeholder="Reason for cancellation (optional)" />
                    <div class="cancel-actions">
                      <button
                        type="button"
                        class="btn btn-danger btn-sm"
                        [disabled]="cancelling()"
                        (click)="confirmCancelBooking()">
                        {{ cancelling() ? 'Cancelling...' : 'Confirm Cancel' }}
                      </button>
                      <button
                        type="button"
                        class="btn btn-secondary btn-sm"
                        [disabled]="cancelling()"
                        (click)="cancelConfirmOpen.set(false)">
                        Keep Ride
                      </button>
                    </div>
                    @if (cancelError()) {
                      <div class="err-msg">{{ cancelError() }}</div>
                    }
                  </div>
                }
              }
            </div>
          </div>

          @if (b.status === 'OTP_PENDING' || otpCode()) {
            <div class="cat-card card-pad otp-card">
              <div class="otp-head">
                <div class="otp-title">
                  <app-icon name="shield-check" [size]="18" />
                  <span>Pickup Verification OTP</span>
                </div>
                @if (otpRemainingSeconds() > 0 && !otpLocked()) {
                  <span class="status-pill info mono">Expires {{ formatCountdown(otpRemainingSeconds()) }}</span>
                } @else {
                  @if (otpLocked()) {
                    <span class="status-pill danger">OTP Locked</span>
                  } @else if (otpExpiresAtUtc()) {
                    <span class="status-pill warn">OTP Expired</span>
                  }
                }
              </div>

              <div class="otp-digits">{{ otpLocked() ? 'LOCKED' : (otpCode() || 'Awaiting OTP...') }}</div>

              <div class="otp-meta">
                <span>Share only with the assigned operator at pickup dock.</span>
                @if (otpMaxAttempts() > 0) {
                  <span>Attempts used: {{ otpAttemptsUsed() }} / {{ otpMaxAttempts() }}</span>
                }
              </div>

              <div class="otp-actions">
                <button
                  type="button"
                  class="btn btn-secondary btn-sm"
                  [disabled]="resendingOtp() || otpCooldownRemainingSeconds() > 0"
                  (click)="resendOtp()">
                  {{
                    resendingOtp()
                      ? 'Generating New OTP...'
                      : otpCooldownRemainingSeconds() > 0
                        ? 'Resend in ' + otpCooldownRemainingSeconds() + 's'
                        : 'Resend Pickup OTP'
                  }}
                </button>
                @if (otpFeedback()) {
                  <span class="otp-feedback">{{ otpFeedback() }}</span>
                }
              </div>
            </div>
          }

          @if (b.pickupVerifiedAt && b.status !== 'OTP_PENDING') {
            <div class="cat-card card-pad verified-card">
              <div class="otp-title ok-title">
                <app-icon name="check-circle" [size]="18" />
                <span>Pickup Verified ({{ formatTime(b.pickupVerifiedAt) }})</span>
              </div>
              <p class="verified-note">
                @if (activeRoute()?.legType === 'LEG_TO_DESTINATION') {
                  Active route to destination: {{ activeRoute()?.totalDistanceMeters | number:'1.0-0' }} m.
                } @else {
                  Operator verified handoff and is proceeding to destination.
                }
              </p>
            </div>
          }

          @if (canConfirmEmployeeDelivery()) {
            <div class="cat-card card-pad confirm-card">
              <h2>Confirm Delivery Received</h2>
              <p class="confirm-copy">
                {{ deliveryPending()?.message || 'Operator has arrived at the drop location. Confirm once load handoff is complete.' }}
              </p>
              <input
                type="text"
                class="text-input"
                [value]="deliveryConfirmNotes()"
                (input)="deliveryConfirmNotes.set($any($event.target).value)"
                placeholder="Optional receiver confirmation note..." />
              <button
                type="button"
                class="btn btn-primary"
                [disabled]="confirmingDelivery()"
                (click)="confirmDelivery()">
                {{ confirmingDelivery() ? 'Confirming Delivery...' : 'Confirm Delivery Received' }}
              </button>
              @if (confirmError()) {
                <div class="err-msg">{{ confirmError() }}</div>
              }
            </div>
          }

          <div class="cat-card card-pad">
            <h2>Report Operational Issue</h2>
            <form class="report-form" [formGroup]="reportForm" (ngSubmit)="submitReport()">
              <div class="cat-pills" role="radiogroup" aria-label="Issue Category">
                @for (cat of issueCategories; track cat.value) {
                  <button
                    type="button"
                    class="cat-btn"
                    [class.is-active]="reportForm.value.category === cat.value"
                    (click)="reportForm.patchValue({ category: cat.value })">
                    {{ cat.label }}
                  </button>
                }
              </div>
              <textarea
                rows="2"
                class="text-input"
                formControlName="description"
                placeholder="Describe delay, wrong route, or dock issue..."></textarea>
              <button type="submit" class="btn btn-secondary" [disabled]="reporting()">
                {{ reporting() ? 'Sending Report...' : 'Submit Report to Dispatcher' }}
              </button>
              @if (reportConfirmation()) {
                <div class="ok-msg">{{ reportConfirmation() }}</div>
              }
            </form>
          </div>

          <a routerLink="/" class="btn btn-secondary">New MHE Request</a>
        </aside>
      </div>

      @if (deliveryCompleted() || b.status === 'COMPLETED') {
        <div class="modal-backdrop" role="dialog" aria-modal="true" aria-label="Delivery completed summary">
          <div class="cat-card modal-card">
            <div class="modal-head">
              <app-icon name="check-circle" [size]="26" />
              <h2>MHE DELIVERED SUCCESSFULLY</h2>
            </div>
            <dl class="meta-list">
              <div>
                <dt>Booking Reference</dt>
                <dd class="mono">{{ deliveryCompleted()?.bookingReference || b.bookingReference }}</dd>
              </div>
              <div>
                <dt>Assigned MHE Number</dt>
                <dd class="mono">{{ deliveryCompleted()?.mheAssetNumber || b.allocatedMheAsset?.assetNumber || '-' }}</dd>
              </div>
              <div>
                <dt>Delivery Status</dt>
                <dd>COMPLETED</dd>
              </div>
              @if (deliveryCompleted()?.confirmedByActor; as actor) {
                <div>
                  <dt>Confirmed By</dt>
                  <dd class="mono">{{ actor }}</dd>
                </div>
              }
              <div>
                <dt>Completion Time</dt>
                <dd>{{ formatTime(deliveryCompleted()?.completedAtUtc || deliveryCompleted()?.deliveredAtUtc || b.completedAt) }}</dd>
              </div>
            </dl>
            <div class="modal-actions">
              <a routerLink="/" class="btn btn-primary">Return to Booking Home</a>
            </div>
          </div>
        </div>
      }
      } @else {
      <div class="cat-card state-box">Booking not found.</div>
      }
    }
  `,
  styles: [`
    .tracking-grid { display: grid; grid-template-columns: 1fr; gap: 18px; }
    @media (min-width: 1024px) { .tracking-grid { grid-template-columns: 7fr 5fr; align-items: start; } }
    .map-panel, .card-pad { padding: 16px; }
    .top-bar, .map-footer, .otp-head, .otp-meta, .otp-actions { display: flex; justify-content: space-between; align-items: center; gap: 10px; flex-wrap: wrap; }
    .top-bar { align-items: flex-start; margin-bottom: 10px; }
    .top-bar h1 { margin: 2px 0 0; font-size: 20px; }
    .pill-group { display: flex; flex-wrap: wrap; gap: 6px; }
    .mono-ref { font-family: var(--font-mono); font-size: 12px; font-weight: 700; color: var(--ink-muted); }
    .alert-strip { display: flex; align-items: center; gap: 8px; padding: 10px 12px; margin-bottom: 10px; border-radius: var(--radius-sm); border: 1px solid #f4d39d; background: var(--status-warn-bg); color: var(--status-warn); font-size: 13px; font-weight: 600; }
    .map-footer { margin-top: 10px; }
    .footer-note { font-size: 12px; color: var(--ink-muted); }
    .btn-sm { min-height: 36px; padding: 0 12px; font-size: 12px; }
    .side-stack { display: flex; flex-direction: column; gap: 14px; }
    h2 { margin: 0 0 10px; font-size: 16px; }
    .asset-label { font-size: 11px; font-weight: 700; text-transform: uppercase; color: var(--ink-secondary); }
    .asset-num { font-family: var(--font-mono); font-size: 18px; font-weight: 800; }
    .meta-list { margin: 0; display: flex; flex-direction: column; gap: 6px; }
    .meta-list > div { display: flex; justify-content: space-between; gap: 12px; padding-bottom: 6px; border-bottom: 1px solid var(--border-hairline); }
    .meta-list dt { font-size: 13px; color: var(--ink-muted); }
    .meta-list dd { margin: 0; font-size: 13px; font-weight: 600; text-align: right; }
    .mono { font-family: var(--font-mono); }
    .otp-card { background: var(--status-info-bg); border: 1px solid #bfd3f8; display: flex; flex-direction: column; gap: 8px; }
    .otp-title { display: flex; align-items: center; gap: 8px; font-weight: 700; font-size: 13px; color: var(--status-info); }
    .ok-title { color: var(--status-ok); }
    .otp-digits { font-family: var(--font-mono); font-size: 28px; font-weight: 800; letter-spacing: 0.2em; }
    .otp-meta, .otp-actions { font-size: 12px; color: var(--ink-secondary); }
    .otp-feedback { font-size: 12px; font-weight: 600; color: var(--ink-secondary); }
    .verified-card { background: var(--status-ok-bg); border: 1px solid #b7dec4; }
    .verified-note, .confirm-copy { margin: 6px 0 0; font-size: 13px; color: var(--ink-secondary); }
    .confirm-card { border: 1px solid #e2bc54; background: var(--accent-primary-soft); display: flex; flex-direction: column; gap: 10px; }
    .err-msg, .ok-msg { padding: 8px 10px; border-radius: var(--radius-sm); font-size: 13px; font-weight: 600; }
    .err-msg { background: var(--status-danger-bg); color: var(--status-danger); border: 1px solid #f3c1bd; }
    .ok-msg { background: var(--status-ok-bg); color: var(--status-ok); border: 1px solid #b7dec4; }
    .report-form { display: flex; flex-direction: column; gap: 10px; }
    .cat-pills { display: flex; flex-wrap: wrap; gap: 6px; }
    .cat-btn { min-height: 34px; padding: 0 10px; border-radius: 6px; border: 1px solid var(--border-strong); background: var(--bg-surface); font-size: 12px; font-weight: 600; cursor: pointer; }
    .cat-btn.is-active { background: var(--ink-primary); color: #fff; border-color: var(--ink-primary); }
    .text-input { width: 100%; padding: 8px 10px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); font-size: 14px; }
    .state-box { padding: 32px; text-align: center; color: var(--ink-secondary); }
    .modal-backdrop { position: fixed; inset: 0; z-index: 1200; background: rgba(17,22,28,0.6); display: flex; align-items: center; justify-content: center; padding: 16px; }
    .modal-card { width: 100%; max-width: 440px; padding: 22px; display: flex; flex-direction: column; gap: 16px; }
    .modal-head { display: flex; align-items: center; gap: 10px; color: var(--status-ok); }
    .modal-head h2 { margin: 0; font-size: 18px; }
    .modal-actions { display: flex; justify-content: flex-end; }
  `]
})
export class LiveTrackingComponent implements OnInit, OnDestroy {
  private readonly route = inject(ActivatedRoute);
  private readonly api = inject(UserPortalApiService);
  readonly signalr = inject(UserSignalRService);
  private readonly fb = inject(FormBuilder);
  readonly store = inject(FactoryContextStore);

  private subs = new Subscription();

  readonly loading = signal(true);
  readonly booking = signal<BookingResponse | null>(null);
  readonly factoryLocations = signal<FactoryLocation[]>([]);
  readonly factoryRoads = signal<FactoryRoadSegment[]>([]);
  readonly activeRoute = signal<RouteSummary | null>(null);
  readonly driverCoords = signal<{ latitude: number; longitude: number } | null>(null);
  readonly driverHeadingDeg = signal<number | null>(null);
  readonly latestTelemetry = signal<DriverLocationUpdated | null>(null);
  readonly latestSnapshot = signal<TrackingSnapshot | null>(null);
  readonly deviationAlert = signal<RouteDeviationDetectedEvent | null>(null);
  readonly recalculating = signal(false);
  readonly cancelConfirmOpen = signal(false);
  readonly cancelReason = signal('');
  readonly cancelling = signal(false);
  readonly cancelError = signal<string | null>(null);
  readonly otpCode = signal<string | null>(null);
  readonly otpExpiresAtUtc = signal<string | null>(null);
  readonly otpResendAvailableAtUtc = signal<string | null>(null);
  readonly otpRemainingSeconds = signal(0);
  readonly otpCooldownRemainingSeconds = signal(0);
  readonly otpAttemptsUsed = signal(0);
  readonly otpMaxAttempts = signal(0);
  readonly otpLocked = signal(false);
  readonly resendingOtp = signal(false);
  readonly otpFeedback = signal<string | null>(null);
  readonly deliveryPending = signal<DeliveryCompletionPendingEvent | null>(null);
  readonly deliveryConfirmNotes = signal('');
  readonly confirmingDelivery = signal(false);
  readonly confirmError = signal<string | null>(null);
  readonly deliveryCompleted = signal<DeliveryCompletedEvent | null>(null);
  readonly reporting = signal(false);
  readonly reportConfirmation = signal<string | null>(null);
  private otpTickTimer: ReturnType<typeof setInterval> | null = null;
  private autoRecalcAttempted = false;

  readonly issueCategories: { value: 'DRIVER_LATE' | 'WRONG_ROUTE' | 'NOT_MOVING' | 'OTHER'; label: string }[] = [
    { value: 'DRIVER_LATE', label: 'Driver Delayed' },
    { value: 'WRONG_ROUTE', label: 'Wrong Route' },
    { value: 'NOT_MOVING', label: 'Not Moving' },
    { value: 'OTHER', label: 'Other Issue' }
  ];

  readonly reportForm = this.fb.group({
    category: ['DRIVER_LATE' as 'DRIVER_LATE' | 'WRONG_ROUTE' | 'NOT_MOVING' | 'OTHER'],
    description: ['']
  });

  ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id');
    if (!id) {
      this.loading.set(false);
      return;
    }

    this.api.getFactoryLocations?.()?.subscribe({
      next: (locs) => this.factoryLocations.set(locs),
      error: () => undefined
    });
    this.api.getFactoryRoads?.()?.subscribe({
      next: (roads) => this.factoryRoads.set(roads),
      error: () => undefined
    });
    this.fetchBookingAndTracking(id);
    void this.signalr.subscribeBooking(id);

    this.subs.add(
      this.signalr.driverLocationUpdated$.subscribe((loc) => {
        if (loc.bookingId !== id) return;
        this.latestTelemetry.set(loc);
        this.driverCoords.set({ latitude: loc.latitude, longitude: loc.longitude });
        this.driverHeadingDeg.set(loc.headingDeg ?? null);
      })
    );

    this.subs.add(
      this.signalr.routeUpdated$.subscribe((ev) => {
        if (ev.bookingId !== id) return;
        this.recalculating.set(false);
        this.activeRoute.set({
          legType: ev.route.legType,
          totalDistanceMeters: ev.route.totalDistanceMeters,
          estimatedDurationSeconds: ev.route.estimatedDurationSeconds,
          polyline: ev.route.polyline,
          nodeIds: ev.route.nodeIds,
          isAvailable: ev.route.isAvailable,
          unavailableReason: ev.route.unavailableReason,
          routeId: ev.route.routeId,
          edgeIds: ev.route.edgeIds,
          startNodeId: ev.route.startNodeId,
          destinationNodeId: ev.route.destinationNodeId,
          algorithmIdentifier: ev.route.algorithmIdentifier,
          calculatedAtUtc: ev.route.calculatedAtUtc,
          routeStatus: ev.route.routeStatus
        });
      })
    );

    this.subs.add(
      this.signalr.routeDeviationDetected$.subscribe((dev) => {
        if (dev.bookingId !== id) return;
        this.deviationAlert.set(dev);
        if (dev.newRoute) {
          this.activeRoute.set(dev.newRoute);
        }
      })
    );

    this.subs.add(
      this.signalr.otpGenerated$.subscribe((ev) => {
        if (ev.bookingId !== id) return;
        this.otpCode.set(ev.otpCode);
        this.otpExpiresAtUtc.set(ev.expiresAtUtc);
        this.otpResendAvailableAtUtc.set(ev.resendAvailableAtUtc ?? null);
        this.otpLocked.set(false);
        this.otpAttemptsUsed.set(0);
        this.otpFeedback.set(null);
        this.refreshOtpTimers();
      })
    );

    this.subs.add(
      this.signalr.pickupVerificationStatus$.subscribe((ev: PickupVerificationStatusChangedEvent) => {
        if (ev.bookingId !== id) return;
        this.otpAttemptsUsed.set(ev.attemptsUsed);
        this.otpMaxAttempts.set(ev.maxAttempts);
        this.otpLocked.set(ev.isLocked);
        if (ev.expiresAtUtc) this.otpExpiresAtUtc.set(ev.expiresAtUtc);
        if (ev.resendAvailableAtUtc) this.otpResendAvailableAtUtc.set(ev.resendAvailableAtUtc);
        if (ev.isLocked) this.otpCode.set(null);
        this.refreshOtpTimers();
      })
    );

    this.subs.add(
      this.signalr.pickupVerified$.subscribe((ev) => {
        if (ev.bookingId !== id) return;
        this.otpCode.set(null);
        this.otpExpiresAtUtc.set(null);
        this.fetchBookingAndTracking(id);
      })
    );

    this.subs.add(
      this.signalr.destinationRouteAvailable$.subscribe((details) => {
        if (details.bookingId !== id) return;
        this.activeRoute.set({
          legType: details.legType,
          totalDistanceMeters: details.totalDistanceMeters,
          estimatedDurationSeconds: details.estimatedDurationSeconds,
          polyline: details.polyline,
          nodeIds: details.nodeIds,
          isAvailable: details.isAvailable,
          unavailableReason: details.unavailableReason,
          routeId: details.routeId,
          edgeIds: details.edgeIds,
          startNodeId: details.startNodeId,
          destinationNodeId: details.destinationNodeId,
          algorithmIdentifier: details.algorithmIdentifier,
          calculatedAtUtc: details.calculatedAtUtc,
          routeStatus: details.routeStatus
        });
      })
    );

    this.subs.add(
      this.signalr.deliveryCompletionPending$.subscribe((ev) => {
        if (ev.bookingId !== id) return;
        this.deliveryPending.set(ev);
        this.fetchBookingAndTracking(id);
      })
    );

    let syncTick = 0;
    this.otpTickTimer = setInterval(() => {
      this.refreshOtpTimers();
      syncTick++;
      const status = this.booking()?.status;
      if (status
          && status !== 'COMPLETED'
          && status !== 'CANCELLED'
          && status !== 'EXPIRED'
          && status !== 'FAILED'
          && ((syncTick % 4 === 0 && this.signalr.connectionState() !== 'connected') || syncTick % 8 === 0)) {
        this.fetchBookingAndTracking(id);
      }
    }, 1000);

    this.subs.add(
      this.signalr.deliveryCompleted$.subscribe((ev) => {
        if (ev.bookingId !== id) return;
        this.deliveryCompleted.set(ev);
        this.fetchBookingAndTracking(id);
      })
    );

    this.subs.add(
      this.signalr.statusChanged$.subscribe((ev) => {
        if (ev.bookingId !== id) return;
        this.fetchBookingAndTracking(id);
      })
    );
  }

  ngOnDestroy(): void {
    if (this.otpTickTimer) clearInterval(this.otpTickTimer);
    this.subs.unsubscribe();
    const id = this.booking()?.bookingId;
    if (id) void this.signalr.unsubscribeBooking(id);
  }

  fetchBookingAndTracking(id: string): void {
    this.api.getBooking(id).subscribe({
      next: (b) => {
        this.loading.set(false);
        this.booking.set(b);
        if (b.activeRoute) {
          this.activeRoute.set(b.activeRoute);
        }
        if (b.pickupOtpForUserOnly) this.otpCode.set(b.pickupOtpForUserOnly);
        if (b.pickupOtpExpiresAtUtc) this.otpExpiresAtUtc.set(b.pickupOtpExpiresAtUtc);
        if (b.pickupOtpResendAvailableAtUtc) this.otpResendAvailableAtUtc.set(b.pickupOtpResendAvailableAtUtc);
        if (b.status === 'OTP_PENDING') {
          this.api.getPickupOtp(id).subscribe({
            next: (otpRes: UserPickupOtpResponse) => this.applyOtpResponse(otpRes),
            error: () => undefined
          });
        } else if (b.pickupVerifiedAt) {
          this.otpCode.set(null);
          this.otpExpiresAtUtc.set(null);
        }
        this.refreshOtpTimers();
        if (b.assignedDriver?.currentLatitude != null && b.assignedDriver?.currentLongitude != null) {
          this.driverCoords.set({
            latitude: b.assignedDriver.currentLatitude,
            longitude: b.assignedDriver.currentLongitude
          });
        }
        if (b.assignedDriver) {
          this.api.getBookingTracking(id).subscribe({
            next: (snap) => {
              this.latestSnapshot.set(snap);
              if (snap.activeRoute) {
                this.activeRoute.set(snap.activeRoute);
              }
              if (snap.driverLatitude != null && snap.driverLongitude != null) {
                this.driverCoords.set({ latitude: snap.driverLatitude, longitude: snap.driverLongitude });
                this.driverHeadingDeg.set(snap.headingDeg ?? null);
              }
              if (!this.autoRecalcAttempted
                  && (!snap.activeRoute || !snap.activeRoute.isAvailable)
                  && (b.status === 'ACCEPTED' || b.status === 'EN_ROUTE_TO_PICKUP' || b.status === 'EN_ROUTE_TO_DESTINATION')) {
                this.autoRecalcAttempted = true;
                this.recalculateRoute();
              }
            },
            error: () => undefined
          });
        }
      },
      error: () => this.loading.set(false)
    });
  }

  canCancelBooking(): boolean {
    const status = this.booking()?.status;
    return status === 'ACCEPTED'
      || status === 'EN_ROUTE_TO_PICKUP'
      || status === 'ARRIVED_AT_PICKUP'
      || status === 'OTP_PENDING';
  }

  openCancelConfirm(): void {
    this.cancelError.set(null);
    this.cancelConfirmOpen.set(true);
  }

  cancellationReasonText(b: BookingResponse): string | null {
    const entry = [...(b.history ?? [])].reverse().find((h) => h.newStatus === 'CANCELLED');
    return entry?.reason ?? null;
  }

  confirmCancelBooking(): void {
    this.cancelBooking(this.cancelReason().trim() || 'Cancelled by employee from live tracking screen');
  }

  cancelBooking(reason = 'Cancelled by employee from live tracking screen'): void {
    const id = this.booking()?.bookingId;
    if (!id || this.cancelling()) return;
    this.cancelling.set(true);
    this.cancelError.set(null);
    this.api.cancelBooking(id, reason).subscribe({
      next: (updated) => {
        this.cancelling.set(false);
        this.cancelConfirmOpen.set(false);
        this.booking.set(updated);
      },
      error: (err) => {
        this.cancelling.set(false);
        this.cancelError.set(err?.error?.detail || err?.error?.message || 'Unable to cancel booking right now.');
      }
    });
  }

  recalculateRoute(): void {
    const id = this.booking()?.bookingId;
    if (!id || typeof this.api.recalculateRoute !== 'function') return;
    const req$ = this.api.recalculateRoute(id);
    if (!req$) return;
    this.recalculating.set(true);
    req$.subscribe({
      next: (details) => {
        this.recalculating.set(false);
        this.activeRoute.set({
          legType: details.legType,
          totalDistanceMeters: details.totalDistanceMeters,
          estimatedDurationSeconds: details.estimatedDurationSeconds,
          polyline: details.polyline,
          nodeIds: details.nodeIds,
          isAvailable: details.isAvailable,
          unavailableReason: details.unavailableReason,
          routeId: details.routeId,
          edgeIds: details.edgeIds,
          startNodeId: details.startNodeId,
          destinationNodeId: details.destinationNodeId,
          algorithmIdentifier: details.algorithmIdentifier,
          calculatedAtUtc: details.calculatedAtUtc,
          routeStatus: details.routeStatus
        });
      },
      error: () => {
        this.recalculating.set(false);
      }
    });
  }

  trackingHeadline(): string {
    if (this.recalculating()) return 'Route recalculating';
    const b = this.booking();
    if (!b) return 'Live MHE Tracking';

    switch (b.status) {
      case 'CANCELLED':
        return 'Ride cancelled';
      case 'ARRIVED_AT_PICKUP':
      case 'OTP_PENDING':
      case 'PICKUP_VERIFIED':
        return 'Driver arrived at pickup';
      case 'ARRIVED_AT_DESTINATION':
      case 'COMPLETED':
        return 'Destination reached';
      case 'EN_ROUTE_TO_DESTINATION':
        return 'Driver travelling to destination';
      case 'ACCEPTED':
      case 'EN_ROUTE_TO_PICKUP':
        if (!this.driverCoords()) return 'Locating operator...';
        return 'Driver approaching pickup';
      default:
        return 'Live MHE Assignment & Tracking';
    }
  }

  remainingDistanceLabel(): string {
    const t = this.latestTelemetry();
    if (t?.remainingDistanceMeters != null) return `${Math.round(t.remainingDistanceMeters)} m`;
    const s = this.latestSnapshot();
    if (s?.remainingDistanceMeters != null) return `${Math.round(s.remainingDistanceMeters)} m`;
    const r = this.activeRoute();
    if (r?.isAvailable) return `${Math.round(r.totalDistanceMeters)} m`;
    return 'Locating...';
  }

  etaDurationLabel(): string {
    const t = this.latestTelemetry();
    if (t?.etaSeconds != null) return this.formatDuration(t.etaSeconds);
    const s = this.latestSnapshot();
    if (s?.etaSeconds != null) return this.formatDuration(s.etaSeconds);
    const r = this.activeRoute();
    if (r?.isAvailable && r.estimatedDurationSeconds > 0) return this.formatDuration(r.estimatedDurationSeconds);
    return 'Calculating...';
  }

  estimatedArrivalTimeLabel(): string {
    const t = this.latestTelemetry();
    const etaIso = t?.estimatedArrivalAtUtc ?? this.latestSnapshot()?.estimatedArrivalAtUtc;
    if (etaIso) return this.formatTime(etaIso);
    const secs =
      t?.etaSeconds ??
      this.latestSnapshot()?.etaSeconds ??
      (this.activeRoute()?.isAvailable ? this.activeRoute()?.estimatedDurationSeconds : null);
    if (secs != null && secs > 0) return this.formatTime(new Date(Date.now() + secs * 1000).toISOString());
    return 'Calculating...';
  }

  telemetryFreshness(): string {
    const t = this.latestTelemetry();
    const ts = t?.lastUpdatedAtUtc ?? this.latestSnapshot()?.lastLocationAtUtc;
    if (!ts) return 'Connecting live GPS...';
    const isStale = t?.isStale ?? this.latestSnapshot()?.isStale ?? false;
    return isStale ? `Updated ${this.formatTime(ts)}` : `Live · ${this.formatTime(ts)}`;
  }

  mapMatchSummary(): string | null {
    const t = this.latestTelemetry();
    const s = this.latestSnapshot();
    const mode = t?.processingMode ?? s?.processingMode;
    const conf = t?.mapMatchConfidence ?? s?.mapMatchConfidence;
    if (!mode || mode === 'RAW') return null;
    if (mode === 'KALMAN_ONLY' && (!conf || conf <= 0)) return null;
    if (conf != null) return `${mode} (${Math.round(conf * 100)}%)`;
    return mode;
  }

  formatDuration(seconds: number): string {
    if (seconds < 60) return `${Math.round(seconds)} sec`;
    return `${Math.ceil(seconds / 60)} min`;
  }

  resendOtp(): void {
    const id = this.booking()?.bookingId;
    if (!id) return;
    this.resendingOtp.set(true);
    this.otpFeedback.set(null);
    this.api.resendPickupOtp(id).subscribe({
      next: (res) => {
        this.resendingOtp.set(false);
        this.applyOtpResponse(res);
        this.otpFeedback.set('New pickup OTP generated. Previous OTP invalidated.');
      },
      error: (err) => {
        this.resendingOtp.set(false);
        this.otpFeedback.set(err?.error?.detail || err?.error?.message || 'Unable to resend OTP right now.');
      }
    });
  }

  canConfirmEmployeeDelivery(): boolean {
    const b = this.booking();
    if (!b || b.status !== 'ARRIVED_AT_DESTINATION') return false;
    const requireConfirm = this.store.factory()?.dispatchConfig?.requireEmployeeDeliveryConfirmation ?? false;
    return requireConfirm || Boolean(b.awaitingEmployeeDeliveryConfirmation || this.deliveryPending());
  }

  confirmDelivery(): void {
    const id = this.booking()?.bookingId;
    if (!id) return;
    this.confirmingDelivery.set(true);
    this.confirmError.set(null);
    this.api.confirmDelivery(id, this.deliveryConfirmNotes().trim() || undefined).subscribe({
      next: (res) => {
        this.confirmingDelivery.set(false);
        this.deliveryPending.set(null);
        this.deliveryCompleted.set({
          bookingId: res.bookingId,
          completedAtUtc: res.completedAtUtc ?? undefined,
          confirmedByActor: res.confirmedByActor ?? undefined
        });
        this.fetchBookingAndTracking(id);
      },
      error: (err) => {
        this.confirmingDelivery.set(false);
        this.confirmError.set(err?.error?.detail || err?.error?.message || 'Unable to confirm delivery.');
      }
    });
  }

  formatCountdown(totalSeconds: number): string {
    const mins = Math.floor(totalSeconds / 60);
    const secs = totalSeconds % 60;
    return `${mins}:${secs.toString().padStart(2, '0')}`;
  }

  private applyOtpResponse(res: UserPickupOtpResponse): void {
    this.otpCode.set(res.otpCode ?? null);
    this.otpExpiresAtUtc.set(res.expiresAtUtc ?? null);
    this.otpAttemptsUsed.set(res.attemptsUsed);
    this.otpMaxAttempts.set(res.maxAttempts);
    this.otpLocked.set(res.isLocked);
    this.otpRemainingSeconds.set(res.remainingSeconds);
    this.otpCooldownRemainingSeconds.set(res.resendCooldownRemainingSeconds);
    if (res.resendCooldownRemainingSeconds > 0) {
      this.otpResendAvailableAtUtc.set(new Date(Date.now() + res.resendCooldownRemainingSeconds * 1000).toISOString());
    } else {
      this.otpResendAvailableAtUtc.set(null);
    }
  }

  private refreshOtpTimers(): void {
    const now = Date.now();
    const exp = this.otpExpiresAtUtc();
    if (exp) {
      const rem = Math.max(0, Math.ceil((new Date(exp).getTime() - now) / 1000));
      this.otpRemainingSeconds.set(rem);
    } else {
      this.otpRemainingSeconds.set(0);
    }
    const cd = this.otpResendAvailableAtUtc();
    if (cd) {
      const cdRem = Math.max(0, Math.ceil((new Date(cd).getTime() - now) / 1000));
      this.otpCooldownRemainingSeconds.set(cdRem);
    } else {
      this.otpCooldownRemainingSeconds.set(0);
    }
  }

  formatTime(iso?: string | null): string {
    return iso ? new Date(iso).toLocaleTimeString() : '-';
  }

  submitReport(): void {
    const id = this.booking()?.bookingId;
    if (!id) return;
    this.reporting.set(true);
    this.reportConfirmation.set(null);

    const cat = this.reportForm.value.category || 'DRIVER_LATE';
    const desc = this.reportForm.value.description || '';
    this.api.reportIssue(id, cat, desc).subscribe({
      next: () => {
        this.reporting.set(false);
        this.reportConfirmation.set('Report recorded and forwarded to factory dispatch.');
        this.reportForm.patchValue({ description: '' });
      },
      error: () => {
        this.reporting.set(false);
        this.reportConfirmation.set('Failed to submit report. Please retry.');
      }
    });
  }
}
