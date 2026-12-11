import { CommonModule } from '@angular/common';
import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { DriverPortalApiService } from '../../core/api/driver-portal-api.service';
import { DriverContextStore } from '../../core/auth/driver-context.store';
import {
  DriverActiveBooking,
  DriverLocationUpdated,
  PickupVerificationStatusChangedEvent,
  RouteDeviationDetectedEvent,
  RouteDetails,
  RouteSummary,
  TrackingSnapshot
} from '../../core/models/driver-portal.models';
import { OfflineGpsQueueService } from '../../core/offline/offline-gps-queue.service';
import { DriverSignalRService } from '../../core/realtime/driver-signalr.service';
import { DriverIconComponent } from '../../shared/components/driver-icon.component';
import { DriverMapComponent } from '../../shared/components/driver-map.component';

const ISSUE_CATEGORIES = [
  'ROAD_BLOCKED',
  'DESTINATION_INACCESSIBLE',
  'EQUIPMENT_ISSUE',
  'SAFETY_ISSUE',
  'OTHER_DELAY'
] as const;

type IssueCategory = (typeof ISSUE_CATEGORIES)[number];
export type GpsWatchStatus = 'IDLE' | 'ACTIVE' | 'PERMISSION_DENIED' | 'UNAVAILABLE';

@Component({
  selector: 'app-active-trip',
  standalone: true,
  imports: [CommonModule, FormsModule, DriverIconComponent, DriverMapComponent],
  template: `
    <div class="trip-page">
      <div class="top-bar">
        <button type="button" class="btn btn-secondary" (click)="goHome()">
          Back to Dispatch Home
        </button>

        <div class="top-pills">
          <span
            class="status-pill"
            [class.ok]="store.browserOnline() && signalR.connectionState() === 'connected'"
            [class.warn]="store.browserOnline() && signalR.connectionState() !== 'connected'"
            [class.danger]="!store.browserOnline()"
          >
            {{ store.browserOnline() ? 'Online · ' + signalR.connectionState() : 'Offline Mode' }}
          </span>
          <span
            class="status-pill"
            [class.ok]="gpsWatchStatus() === 'ACTIVE'"
            [class.danger]="gpsWatchStatus() === 'PERMISSION_DENIED' || gpsWatchStatus() === 'UNAVAILABLE'"
          >
            GPS: {{ gpsWatchStatus() }}
          </span>
          <span class="status-pill" [class.warn]="offlineQueue.bufferedCount() > 0">
            Buffered Points: {{ offlineQueue.bufferedCount() }}
          </span>
        </div>
      </div>

      @if (errorBanner()) {
        <div class="alert-banner danger" role="alert">
          <app-driver-icon name="alert" [size]="18" />
          <span>{{ errorBanner() }}</span>
        </div>
      }

      @if (deviationBanner()) {
        <div class="alert-banner warn" role="alert">
          <app-driver-icon name="alert" [size]="18" />
          <span>{{ deviationBanner() }}</span>
        </div>
      }

      @if (noticeBanner()) {
        <div class="alert-banner info" role="status">
          <app-driver-icon name="check" [size]="18" />
          <span>{{ noticeBanner() }}</span>
        </div>
      }

      @if (loading()) {
        <section class="cat-card panel">
          <p>Loading trip assignment...</p>
        </section>
      } @else {
        @if (booking(); as b) {
        <section class="cat-card panel trip-summary">
          <div class="summary-header">
            <div>
              <span class="ref-code">{{ b.bookingReference }}</span>
              <h2>{{ b.mheTypeName }} ({{ b.mheTypeCode }})</h2>
            </div>
            <div class="header-badges">
              <span class="status-pill info">{{ b.status }}</span>
              @if (latestTelemetry()?.etaConfidence || latestSnapshot()?.etaConfidence; as conf) {
                <span
                  class="status-pill"
                  [class.ok]="conf === 'HIGH'"
                  [class.warn]="conf === 'PROVISIONAL'"
                  [class.danger]="conf === 'LOW' || conf === 'UNAVAILABLE'"
                >
                  ETA {{ conf }}
                </span>
              }
            </div>
          </div>

          <div class="route-stops">
            <div class="stop-card">
              <span class="stop-label">Pickup Point</span>
              <strong>{{ b.pickup.label }}</strong>
              <code>{{ b.pickup.latitude | number:'1.5-5' }}, {{ b.pickup.longitude | number:'1.5-5' }}</code>
            </div>

            <div class="stop-card">
              <span class="stop-label">Drop Destination</span>
              <strong>{{ b.drop.label }}</strong>
              <code>{{ b.drop.latitude | number:'1.5-5' }}, {{ b.drop.longitude | number:'1.5-5' }}</code>
            </div>

            @if (b.allocatedMheAsset; as mhe) {
              <div class="stop-card">
                <span class="stop-label">Allocated MHE Asset</span>
                <strong>{{ mhe.assetNumber }}</strong>
                <span>{{ mhe.mheTypeName }} · {{ mhe.capacityKg }} kg</span>
              </div>
            }

            <div class="stop-card">
              <span class="stop-label">Navigation &amp; ETA</span>
              <strong>{{ etaRemainingLabel() }}</strong>
              <span>Remaining: {{ remainingDistanceLabel() }} · Waypoints: {{ activeRoute()?.nodeIds?.length ?? 0 }}</span>
            </div>
          </div>
        </section>

        <div class="trip-grid">
          <section class="cat-card panel">
            <div class="panel-title">
              <h3>Yard Navigation Map</h3>
              <button
                type="button"
                class="btn btn-secondary btn-sm"
                [disabled]="recalculatingRoute() || !store.browserOnline()"
                (click)="recalculateActiveRoute()"
              >
                <app-driver-icon name="refresh" [size]="14" />
                <span>{{ recalculatingRoute() ? 'Recalculating...' : 'Recalculate Route' }}</span>
              </button>
            </div>
            <app-driver-map
              [pickup]="b.pickup"
              [drop]="b.drop"
              [driverLatitude]="liveLat()"
              [driverLongitude]="liveLon()"
              [headingDegrees]="liveHeadingDeg()"
              [route]="activeRoute()"
            />
          </section>

          <div class="side-stack">
            <!-- GPS & Offline Buffering -->
            <section class="cat-card panel">
              <div class="panel-title">
                <h3>Live GPS Telemetry &amp; Offline Queue</h3>
                <span class="status-pill" [class.ok]="gpsWatchStatus() === 'ACTIVE'">
                  {{ gpsWatchStatus() }}
                </span>
              </div>

              <div class="telemetry-readout">
                <div><span>Tracker Mode:</span> <code>{{ hasInCampusRealGps ? 'Hardware / Browser GPS' : 'Auto-Simulated Route GPS' }}</code></div>
                <div><span>Position:</span> <code>{{ coordsLabel() }}</code></div>
                <div><span>Speed / Heading:</span> <code>{{ speedHeadingLabel() }}</code></div>
                <div><span>Accuracy:</span> <code>{{ liveAccuracy() != null ? (liveAccuracy() | number:'1.0-1') + ' m' : '-' }}</code></div>
                @if (pipelineStatusLabel(); as ppl) {
                  <div><span>HMM Pipeline:</span> <code>{{ ppl }}</code></div>
                }
              </div>

              @if (offlineQueue.bufferedCount() > 0) {
                <div class="gps-actions">
                  <button
                    type="button"
                    class="btn btn-secondary"
                    [disabled]="!store.browserOnline() || offlineQueue.syncing()"
                    (click)="flushOfflineQueue()"
                  >
                    <app-driver-icon name="refresh" [size]="16" />
                    <span>Sync Queued ({{ offlineQueue.bufferedCount() }})</span>
                  </button>
                </div>
              }

              @if (offlineQueue.lastSyncMessage()) {
                <p class="muted">{{ offlineQueue.lastSyncMessage() }}</p>
              }
            </section>

            <!-- Pickup OTP & Drop Delivery Execution -->
            <section class="cat-card panel">
              <div class="panel-title">
                <h3>Pickup &amp; Delivery Workflow</h3>
                <span class="status-pill info">{{ b.status }}</span>
              </div>

              @if (!store.browserOnline()) {
                <div class="alert-banner warn" role="alert">
                  <app-driver-icon name="alert" [size]="16" />
                  <span>Network offline. Arrival confirmation, OTP verification, and delivery completion require live connectivity.</span>
                </div>
              }

              @if (b.status === 'ACCEPTED') {
                <button
                  type="button"
                  class="btn btn-primary"
                  [disabled]="actionBusy() || !store.browserOnline()"
                  (click)="startPickupRoute()"
                >
                  {{ actionBusy() ? 'Updating Status...' : 'Start Route to Pickup' }}
                </button>
              }

              @if (b.status === 'ACCEPTED' || b.status === 'EN_ROUTE_TO_PICKUP') {
                <button
                  type="button"
                  class="btn btn-primary"
                  [disabled]="actionBusy() || !store.browserOnline()"
                  (click)="markArrivedAtPickup()"
                >
                  {{ actionBusy() ? 'Validating Geofence...' : 'Arrived at Pickup (Trigger OTP)' }}
                </button>
              }

              @if (b.status === 'OTP_PENDING') {
                <div class="otp-entry-box">
                  <div class="otp-status-row">
                    <span>Enter 6-Digit User Pickup OTP</span>
                    @if (otpRemainingSeconds() > 0 && !otpLocked()) {
                      <span class="status-pill info">{{ formatCountdown(otpRemainingSeconds()) }}</span>
                    } @else {
                      @if (otpLocked()) {
                        <span class="status-pill danger">Locked</span>
                      }
                    }
                  </div>

                  <input
                    type="text"
                    inputmode="numeric"
                    maxlength="6"
                    class="otp-input"
                    aria-label="6-digit Pickup OTP"
                    placeholder="000000"
                    [ngModel]="otpInput()"
                    (ngModelChange)="onOtpInputChange($event)"
                  />

                  <div class="keypad-grid" role="group" aria-label="Touch numeric OTP keypad">
                    @for (key of keypadKeys; track key) {
                      <button
                        type="button"
                        class="key-btn"
                        [disabled]="otpLocked() || actionBusy()"
                        (click)="pressKeypad(key)"
                      >
                        {{ key }}
                      </button>
                    }
                  </div>

                  @if (otpMaxAttempts() > 0) {
                    <p class="muted">
                      Remaining attempts: <strong>{{ otpAttemptsRemaining() }}</strong> of {{ otpMaxAttempts() }}
                    </p>
                  }

                  <button
                    type="button"
                    class="btn btn-primary"
                    [disabled]="otpInput().length !== 6 || otpLocked() || actionBusy() || !store.browserOnline()"
                    (click)="submitOtpVerification()"
                  >
                    {{ actionBusy() ? 'Verifying OTP...' : 'Verify Pickup OTP & Activate Drop Route' }}
                  </button>
                </div>
              }

              @if (b.status === 'PICKUP_VERIFIED' || b.status === 'EN_ROUTE_TO_DESTINATION') {
                <div class="phase-actions">
                  <p class="muted">
                    Pickup verified. Navigate along <strong>{{ activeRoute()?.legType || 'LEG_TO_DESTINATION' }}</strong> to drop zone.
                  </p>
                  <button
                    type="button"
                    class="btn btn-secondary"
                    [disabled]="actionBusy() || !store.browserOnline()"
                    (click)="markArrivedAtDestination()"
                  >
                    Arrived at Drop Location
                  </button>
                  <input
                    type="text"
                    class="issue-input"
                    placeholder="Optional unload / handover note..."
                    [ngModel]="completionNotes()"
                    (ngModelChange)="completionNotes.set($event)"
                  />
                  <button
                    type="button"
                    class="btn btn-primary"
                    [disabled]="actionBusy() || !store.browserOnline()"
                    (click)="submitDeliveryCompletion()"
                  >
                    {{ actionBusy() ? 'Submitting Delivery...' : 'Complete Delivery' }}
                  </button>
                </div>
              }

              @if (b.status === 'ARRIVED_AT_DESTINATION') {
                <div class="phase-actions">
                  @if (b.awaitingEmployeeDeliveryConfirmation || deliveryAwaitingEmployee()) {
                    <div class="alert-banner info" role="status">
                      <app-driver-icon name="check" [size]="16" />
                      <span>Delivery submitted. Waiting for employee confirmation on User Portal.</span>
                    </div>
                  } @else {
                    <input
                      type="text"
                      class="issue-input"
                      placeholder="Optional unload / handover note..."
                      [ngModel]="completionNotes()"
                      (ngModelChange)="completionNotes.set($event)"
                    />
                    <button
                      type="button"
                      class="btn btn-primary"
                      [disabled]="actionBusy() || !store.browserOnline()"
                      (click)="submitDeliveryCompletion()"
                    >
                      {{ actionBusy() ? 'Completing...' : 'Confirm & Complete Delivery' }}
                    </button>
                  }
                </div>
              }

              @if (b.status === 'COMPLETED') {
                <div class="phase-actions">
                  <div class="alert-banner info" role="status">
                    <app-driver-icon name="check" [size]="16" />
                    <span>Delivery completed. MHE and operator are ready for next dispatch.</span>
                  </div>
                  <button type="button" class="btn btn-primary" (click)="goHome()">Return to Dispatch Home</button>
                </div>
              }
            </section>

            <!-- Road Block / Delay Report -->
            <section class="cat-card panel">
              <h3>Report Route Block or Delay</h3>
              <div class="reason-pills" role="radiogroup" aria-label="Issue category">
                @for (cat of issueCategories; track cat) {
                  <button
                    type="button"
                    role="radio"
                    [attr.aria-checked]="selectedIssueCategory() === cat"
                    class="reason-pill"
                    [class.active]="selectedIssueCategory() === cat"
                    (click)="selectedIssueCategory.set(cat)"
                  >
                    {{ cat }}
                  </button>
                }
              </div>
              <textarea
                rows="3"
                class="issue-input"
                placeholder="Describe aisle blockage, safety gate hold, or equipment issue..."
                [(ngModel)]="issueDescription"
              ></textarea>
              <button
                type="button"
                class="btn btn-danger"
                [disabled]="reportingIssue() || !issueDescription.trim()"
                (click)="submitIssueReport()"
              >
                {{ reportingIssue() ? 'Submitting...' : 'Submit Issue Report' }}
              </button>
            </section>
          </div>
        </div>
        }
      }
    </div>
  `,
  styles: [`
    .trip-page { display: grid; gap: 16px; }
    .top-bar { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 12px; }
    .top-pills, .header-badges { display: flex; flex-wrap: wrap; gap: 8px; }
    .panel { padding: 16px; display: grid; gap: 12px; }
    .panel h3 { margin: 0; font-size: 16px; }
    .btn-sm { min-height: 36px; padding: 0 12px; font-size: 12px; }
    .alert-banner { display: flex; align-items: center; gap: 10px; padding: 12px 14px; border-radius: var(--radius-md); border: 1px solid var(--border-hairline); font-size: 14px; }
    .alert-banner.danger { background: var(--status-danger-bg); border-color: #f3c1bd; color: var(--status-danger); }
    .alert-banner.warn { background: var(--status-warn-bg); border-color: #f4d39d; color: var(--status-warn); }
    .alert-banner.info { background: var(--status-info-bg); border-color: #bfd3f8; color: var(--status-info); }
    .summary-header { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; }
    .summary-header h2 { margin: 4px 0 0; font-size: 20px; }
    .ref-code { font-family: var(--font-mono); font-size: 12px; font-weight: 700; color: var(--status-info); }
    .route-stops { display: grid; gap: 10px; grid-template-columns: 1fr; }
    .stop-card { padding: 12px; border-radius: var(--radius-sm); border: 1px solid var(--border-hairline); background: var(--bg-canvas); display: grid; gap: 4px; font-size: 13px; }
    .stop-card code { font-family: var(--font-mono); font-size: 12px; color: var(--ink-secondary); }
    .stop-label { font-size: 11px; text-transform: uppercase; font-weight: 700; color: var(--ink-muted); }
    .trip-grid { display: grid; gap: 16px; grid-template-columns: 1fr; }
    @media (min-width: 900px) {
      .route-stops { grid-template-columns: repeat(2, 1fr); }
      .trip-grid { grid-template-columns: 1.2fr 1fr; align-items: start; }
    }
    @media (min-width: 1200px) {
      .route-stops { grid-template-columns: repeat(4, 1fr); }
    }
    .side-stack { display: grid; gap: 16px; }
    .panel-title { display: flex; justify-content: space-between; align-items: center; gap: 10px; flex-wrap: wrap; }
    .telemetry-readout { display: grid; gap: 4px; font-size: 12px; color: var(--ink-secondary); padding: 8px 10px; border: 1px solid var(--border-hairline); border-radius: var(--radius-sm); background: var(--bg-canvas); }
    .gps-actions { display: flex; flex-wrap: wrap; gap: 8px; }
    .manual-gps { display: grid; gap: 10px; padding: 12px; border-radius: var(--radius-sm); border: 1px solid var(--border-hairline); background: var(--bg-canvas); }
    .field-label { font-size: 12px; font-weight: 700; text-transform: uppercase; color: var(--ink-secondary); }
    .coord-inputs { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; }
    .coord-inputs label { display: grid; gap: 4px; font-size: 12px; }
    .coord-inputs input { width: 100%; padding: 8px 10px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); background: var(--bg-surface); font-family: var(--font-mono); }
    .muted { margin: 0; font-size: 13px; color: var(--ink-muted); }
    .reason-pills { display: flex; flex-wrap: wrap; gap: 6px; }
    .reason-pill { padding: 6px 10px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); background: var(--bg-surface); font-size: 12px; font-weight: 600; cursor: pointer; }
    .reason-pill.active { background: var(--bg-header); color: var(--accent-primary); border-color: var(--bg-header); }
    .issue-input { width: 100%; padding: 10px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); background: var(--bg-surface); resize: vertical; }
    .otp-entry-box, .phase-actions { display: grid; gap: 10px; }
    .otp-status-row { display: flex; justify-content: space-between; align-items: center; gap: 8px; font-size: 13px; font-weight: 700; }
    .otp-input { width: 100%; padding: 10px 12px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); background: var(--bg-canvas); font-family: var(--font-mono); font-size: 24px; font-weight: 800; letter-spacing: 0.25em; text-align: center; }
    .keypad-grid { display: grid; grid-template-columns: repeat(3, 1fr); gap: 8px; }
    .key-btn { min-height: 44px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); background: var(--bg-surface); font-family: var(--font-mono); font-size: 16px; font-weight: 700; cursor: pointer; }
    .key-btn:active { background: var(--accent-primary-soft); }
  `]
})
export class ActiveTripComponent implements OnInit, OnDestroy {
  readonly store = inject(DriverContextStore);
  readonly offlineQueue = inject(OfflineGpsQueueService);
  readonly signalR = inject(DriverSignalRService);
  private readonly api = inject(DriverPortalApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  readonly issueCategories = ISSUE_CATEGORIES;
  readonly keypadKeys = ['1', '2', '3', '4', '5', '6', '7', '8', '9', 'Clear', '0', 'Del'] as const;

  readonly booking = signal<DriverActiveBooking | null>(null);
  readonly activeRoute = signal<RouteSummary | null>(null);
  readonly latestSnapshot = signal<TrackingSnapshot | null>(null);
  readonly latestTelemetry = signal<DriverLocationUpdated | null>(null);
  readonly loading = signal<boolean>(true);
  readonly actionBusy = signal<boolean>(false);
  readonly gpsWatchStatus = signal<GpsWatchStatus>('IDLE');
  readonly recalculatingRoute = signal<boolean>(false);
  readonly liveLat = signal<number | null>(null);
  readonly liveLon = signal<number | null>(null);
  readonly liveAccuracy = signal<number | null>(null);
  readonly liveSpeedMps = signal<number | null>(null);
  readonly liveHeadingDeg = signal<number | null>(null);
  readonly lastGpsTimestampIso = signal<string | null>(null);
  readonly otpInput = signal<string>('');
  readonly otpExpiresAtUtc = signal<string | null>(null);
  readonly otpRemainingSeconds = signal<number>(0);
  readonly otpAttemptsRemaining = signal<number>(0);
  readonly otpMaxAttempts = signal<number>(0);
  readonly otpLocked = signal<boolean>(false);
  readonly completionNotes = signal<string>('');
  readonly deliveryAwaitingEmployee = signal<boolean>(false);
  readonly selectedIssueCategory = signal<IssueCategory>('ROAD_BLOCKED');
  readonly reportingIssue = signal<boolean>(false);
  readonly errorBanner = signal<string | null>(null);
  readonly deviationBanner = signal<string | null>(null);
  readonly noticeBanner = signal<string | null>(null);

  pingLat: number | null = null;
  pingLon: number | null = null;
  issueDescription = '';

  private bookingId = '';
  private geoWatchId: number | null = null;
  private otpTickTimer: ReturnType<typeof setInterval> | null = null;
  private simTickTimer: ReturnType<typeof setInterval> | null = null;
  hasInCampusRealGps = false;
  private readonly subs = new Subscription();

  ngOnInit(): void {
    this.bookingId = this.route.snapshot.paramMap.get('bookingId') ?? '';
    void this.offlineQueue.refreshCount();
    this.loadTrip();

    const p = this.store.profile();
    if (p?.currentLatitude != null && p?.currentLongitude != null) {
      this.liveLat.set(p.currentLatitude);
      this.liveLon.set(p.currentLongitude);
      this.pingLat = p.currentLatitude;
      this.pingLon = p.currentLongitude;
    }

    void this.signalR.ensureConnected().catch(() => undefined);

    if (typeof navigator !== 'undefined' && navigator.permissions?.query) {
      void navigator.permissions.query({ name: 'geolocation' as PermissionName }).then((perm) => {
        if (perm.state === 'granted' && this.gpsWatchStatus() === 'IDLE') {
          this.startGpsWatch();
        }
      }).catch(() => undefined);
    }

    this.subs.add(
      this.signalR.bookingStatusChanged$.subscribe((ev) => {
        if (ev.bookingId !== this.bookingId) return;
        this.noticeBanner.set(`Booking status updated to ${ev.newStatus}${ev.reason ? ': ' + ev.reason : ''}`);
        this.loadTrip();
      })
    );

    this.subs.add(
      this.signalR.driverLocationUpdated$.subscribe((loc) => {
        if (loc.bookingId !== this.bookingId) return;
        this.latestTelemetry.set(loc);
        this.liveLat.set(loc.latitude);
        this.liveLon.set(loc.longitude);
        if (loc.headingDeg != null) this.liveHeadingDeg.set(loc.headingDeg);
      })
    );

    this.subs.add(
      this.signalR.routeUpdated$.subscribe((ev) => {
        if (ev.bookingId !== this.bookingId) return;
        this.recalculatingRoute.set(false);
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
        this.noticeBanner.set(`Route updated (v${ev.route.routeVersion}, ${ev.triggerReason}).`);
      })
    );

    this.subs.add(
      this.signalR.routeDeviationDetected$.subscribe((dev: RouteDeviationDetectedEvent) => {
        if (dev.bookingId !== this.bookingId) return;
        this.deviationBanner.set(
          `Off-route deviation (${dev.deviationDistanceMeters.toFixed(0)} m). ${
            dev.routeRecalculated ? 'Follow updated A* path.' : 'Re-orient to factory aisle.'
          }`
        );
        if (dev.newRoute) {
          this.activeRoute.set(dev.newRoute);
        }
      })
    );

    this.subs.add(
      this.signalR.pickupVerificationStatus$.subscribe((ev: PickupVerificationStatusChangedEvent) => {
        if (ev.bookingId !== this.bookingId) return;
        if (ev.expiresAtUtc) this.otpExpiresAtUtc.set(ev.expiresAtUtc);
        this.otpAttemptsRemaining.set(ev.attemptsRemaining);
        this.otpMaxAttempts.set(ev.maxAttempts);
        this.otpLocked.set(ev.isLocked);
        this.refreshOtpTimer();
      })
    );

    this.subs.add(
      this.signalR.destinationRouteAvailable$.subscribe((details: RouteDetails) => {
        if (details.bookingId !== this.bookingId) return;
        this.applyRouteDetails(details);
        this.noticeBanner.set(`Pickup verified. Activated A* destination route (${Math.round(details.totalDistanceMeters)} m).`);
      })
    );

    this.subs.add(
      this.signalR.deliveryCompletionPending$.subscribe((ev) => {
        if (ev.bookingId !== this.bookingId) return;
        this.deliveryAwaitingEmployee.set(true);
        this.noticeBanner.set(ev.message);
        this.loadTrip();
      })
    );

    this.subs.add(
      this.signalR.deliveryCompleted$.subscribe((ev) => {
        if (ev.bookingId !== this.bookingId) return;
        this.deliveryAwaitingEmployee.set(false);
        this.noticeBanner.set(`Delivery completed (${ev.confirmedByActor}).`);
        this.loadTrip();
        this.api.getProfile().subscribe({ next: (p) => this.store.setProfile(p), error: () => undefined });
      })
    );

    this.otpTickTimer = setInterval(() => this.refreshOtpTimer(), 1000);
    this.simTickTimer = setInterval(() => {
      void this.stepSimulatedRouteGps();
    }, 2500);
  }

  ngOnDestroy(): void {
    if (this.otpTickTimer) clearInterval(this.otpTickTimer);
    if (this.simTickTimer) clearInterval(this.simTickTimer);
    this.stopGpsWatch();
    this.subs.unsubscribe();
  }

  loadTrip(): void {
    if (!this.bookingId) {
      this.loading.set(false);
      this.errorBanner.set('No booking ID specified in route.');
      return;
    }

    this.loading.set(true);
    this.api.getBookingForTrip(this.bookingId).subscribe({
      next: (b) => {
        this.booking.set(b);
        const currentRoute = this.activeRoute();
        if (b.activeRoute && !(currentRoute?.legType === 'LEG_TO_DESTINATION' && b.activeRoute.legType === 'LEG_TO_PICKUP')) {
          this.activeRoute.set(b.activeRoute);
        }
        this.loading.set(false);
        this.api.getTrackingLatest(this.bookingId).subscribe({
          next: (snap) => {
            this.latestSnapshot.set(snap);
            const cur = this.activeRoute();
            if (snap.activeRoute && !(cur?.legType === 'LEG_TO_DESTINATION' && snap.activeRoute.legType === 'LEG_TO_PICKUP')) {
              this.activeRoute.set(snap.activeRoute);
            }
            if (snap.driverLatitude != null && snap.driverLongitude != null && this.liveLat() == null) {
              this.liveLat.set(snap.driverLatitude);
              this.liveLon.set(snap.driverLongitude);
              if (this.pingLat == null) this.pingLat = snap.driverLatitude;
              if (this.pingLon == null) this.pingLon = snap.driverLongitude;
            }
            const yardLat = this.liveLat() ?? this.pingLat;
            const yardLon = this.liveLon() ?? this.pingLon;
            if (
              (snap.isStale || snap.driverLatitude == null)
              && yardLat != null
              && yardLon != null
              && this.haversineMeters(yardLat, yardLon, b.pickup.latitude, b.pickup.longitude) <= 5000
              && (b.status === 'ACCEPTED' || b.status === 'EN_ROUTE_TO_PICKUP' || b.status === 'PICKUP_VERIFIED' || b.status === 'EN_ROUTE_TO_DESTINATION')
            ) {
              void this.offlineQueue.sendOrBufferGps({
                pointId: crypto?.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`,
                bookingId: this.bookingId,
                latitude: yardLat,
                longitude: yardLon,
                accuracyMeters: 5,
                speedMps: null,
                headingDeg: null,
                clientTimestampUtc: new Date().toISOString()
              });
            }
            if (!snap.activeRoute?.isAvailable
                && (b.status === 'ACCEPTED' || b.status === 'EN_ROUTE_TO_PICKUP' || b.status === 'PICKUP_VERIFIED' || b.status === 'EN_ROUTE_TO_DESTINATION')) {
              this.recalculateActiveRoute();
            }
          },
          error: () => undefined
        });
      },
      error: (err) => {
        this.loading.set(false);
        this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Unable to load booking details.');
      }
    });
  }

  startGpsWatch(): void {
    if (typeof navigator === 'undefined' || !navigator.geolocation) {
      this.gpsWatchStatus.set('UNAVAILABLE');
      this.errorBanner.set('Browser geolocation API is unavailable on this device. Real GPS cannot be read automatically.');
      return;
    }

    this.errorBanner.set(null);
    this.gpsWatchStatus.set('ACTIVE');
    this.geoWatchId = navigator.geolocation.watchPosition(
      (pos) => {
        const lat = pos.coords.latitude;
        const lon = pos.coords.longitude;
        const anchor = this.booking()?.pickup;
        const prof = this.store.profile();
        const refLat = anchor?.latitude ?? prof?.currentLatitude;
        const refLon = anchor?.longitude ?? prof?.currentLongitude;
        if (refLat != null && refLon != null) {
          const distFromCampus = this.haversineMeters(lat, lon, refLat, refLon);
          if (distFromCampus > 5000) {
            this.gpsWatchStatus.set('ACTIVE');
            this.noticeBanner.set(
              `Browser GPS (${lat.toFixed(4)}, ${lon.toFixed(4)}) is ${(distFromCampus / 1000).toFixed(1)} km outside factory campus; keeping factory yard position active.`
            );
            return;
          }
        }

        this.hasInCampusRealGps = true;
        this.gpsWatchStatus.set('ACTIVE');
        this.liveLat.set(lat);
        this.liveLon.set(lon);
        this.liveAccuracy.set(pos.coords.accuracy ?? null);
        this.liveSpeedMps.set(pos.coords.speed ?? null);
        this.liveHeadingDeg.set(pos.coords.heading ?? null);
        this.lastGpsTimestampIso.set(new Date(pos.timestamp).toISOString());
        this.pingLat = lat;
        this.pingLon = lon;

        void this.offlineQueue.sendOrBufferGps({
          pointId: crypto?.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`,
          bookingId: this.bookingId,
          latitude: lat,
          longitude: lon,
          accuracyMeters: pos.coords.accuracy ?? null,
          speedMps: pos.coords.speed ?? null,
          headingDeg: pos.coords.heading ?? null,
          clientTimestampUtc: new Date(pos.timestamp).toISOString()
        });
      },
      (geoErr) => {
        if (geoErr.code === 1) {
          this.gpsWatchStatus.set('PERMISSION_DENIED');
          this.errorBanner.set('Location permission denied by browser. Authorize location access to stream live GPS.');
        } else {
          this.gpsWatchStatus.set('UNAVAILABLE');
          this.errorBanner.set(`GPS signal unavailable: ${geoErr.message}`);
        }
        this.stopWatchHandleOnly();
      },
      { enableHighAccuracy: true, maximumAge: 2000, timeout: 10000 }
    );
  }

  stopGpsWatch(): void {
    this.stopWatchHandleOnly();
    this.gpsWatchStatus.set('IDLE');
  }

  private stopWatchHandleOnly(): void {
    if (this.geoWatchId !== null && typeof navigator !== 'undefined' && navigator.geolocation) {
      navigator.geolocation.clearWatch(this.geoWatchId);
      this.geoWatchId = null;
    }
  }

  async sendTelemetryPing(): Promise<void> {
    if (this.pingLat == null || this.pingLon == null) {
      this.errorBanner.set('Provide valid latitude and longitude coordinates.');
      return;
    }

    this.liveLat.set(this.pingLat);
    this.liveLon.set(this.pingLon);
    this.liveAccuracy.set(4);
    this.liveSpeedMps.set(2.5);
    this.liveHeadingDeg.set(90);
    const nowIso = new Date().toISOString();
    this.lastGpsTimestampIso.set(nowIso);

    const res = await this.offlineQueue.sendOrBufferGps({
      pointId: crypto?.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`,
      bookingId: this.bookingId,
      latitude: this.pingLat,
      longitude: this.pingLon,
      accuracyMeters: 4,
      speedMps: 2.5,
      headingDeg: 90,
      clientTimestampUtc: nowIso
    });

    this.noticeBanner.set(
      res.buffered
        ? 'Offline mode active — GPS point stored in IndexedDB queue.'
        : 'GPS telemetry sample transmitted to backend.'
    );
  }

  private async stepSimulatedRouteGps(): Promise<void> {
    if (this.hasInCampusRealGps || !this.store.browserOnline()) return;
    const b = this.booking();
    if (!b) return;

    const toDest = b.status === 'PICKUP_VERIFIED' || b.status === 'EN_ROUTE_TO_DESTINATION';
    const toPickup = b.status === 'ACCEPTED' || b.status === 'EN_ROUTE_TO_PICKUP';
    if (!toPickup && !toDest) return;

    const target = toDest ? b.drop : b.pickup;
    const poly = this.activeRoute()?.isAvailable && (this.activeRoute()?.polyline?.length ?? 0) >= 2
      ? this.activeRoute()!.polyline
      : null;

    let curLat = this.liveLat() ?? (poly ? poly[0][0] : (toDest ? b.pickup.latitude : b.pickup.latitude - 0.0008));
    let curLon = this.liveLon() ?? (poly ? poly[0][1] : (toDest ? b.pickup.longitude : b.pickup.longitude - 0.0008));

    // Snap target waypoint smoothly along A* polyline vertices toward destination
    let wpLat = target.latitude;
    let wpLon = target.longitude;
    if (poly) {
      let bestIdx = 0;
      let bestDist = Number.MAX_VALUE;
      for (let i = 0; i < poly.length; i++) {
        const d = this.haversineMeters(curLat, curLon, poly[i][0], poly[i][1]);
        if (d < bestDist) {
          bestDist = d;
          bestIdx = i;
        }
      }
      const nextIdx = bestDist < 12 && bestIdx + 1 < poly.length ? bestIdx + 1 : Math.min(bestIdx + 1, poly.length - 1);
      wpLat = poly[nextIdx][0];
      wpLon = poly[nextIdx][1];
      if (bestIdx === poly.length - 1 && bestDist < 8) {
        wpLat = target.latitude;
        wpLon = target.longitude;
      }
    }

    const rem = this.haversineMeters(curLat, curLon, wpLat, wpLon);
    const stepMeters = 10.0;
    let nextLat = wpLat;
    let nextLon = wpLon;
    let speed = 3.5;

    if (rem > stepMeters) {
      const ratio = stepMeters / rem;
      nextLat = curLat + (wpLat - curLat) * ratio;
      nextLon = curLon + (wpLon - curLon) * ratio;
    } else if (this.haversineMeters(curLat, curLon, target.latitude, target.longitude) <= 8) {
      speed = 0.0;
    }

    const dLat = nextLat - curLat;
    const dLon = (nextLon - curLon) * Math.cos((curLat * Math.PI) / 180);
    const heading = dLat === 0 && dLon === 0
      ? (this.liveHeadingDeg() ?? 0)
      : ((Math.atan2(dLon, dLat) * 180) / Math.PI + 360) % 360;

    const nowIso = new Date().toISOString();
    this.gpsWatchStatus.set('ACTIVE');
    this.liveLat.set(nextLat);
    this.liveLon.set(nextLon);
    this.liveAccuracy.set(4);
    this.liveSpeedMps.set(speed);
    this.liveHeadingDeg.set(Math.round(heading));
    this.lastGpsTimestampIso.set(nowIso);
    this.pingLat = nextLat;
    this.pingLon = nextLon;

    await this.offlineQueue.sendOrBufferGps({
      pointId: crypto?.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`,
      bookingId: this.bookingId,
      latitude: nextLat,
      longitude: nextLon,
      accuracyMeters: 4,
      speedMps: speed,
      headingDeg: Math.round(heading),
      clientTimestampUtc: nowIso
    });
  }

  recalculateActiveRoute(): void {
    if (!this.bookingId) return;
    this.recalculatingRoute.set(true);
    this.api.recalculateRoute(this.bookingId).subscribe({
      next: (details) => {
        this.recalculatingRoute.set(false);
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
        this.noticeBanner.set(`Recalculated A* route (${Math.round(details.totalDistanceMeters)} m).`);
      },
      error: (err) => {
        this.recalculatingRoute.set(false);
        this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Unable to recalculate A* route (NO_VALID_ROUTE).');
      }
    });
  }

  async flushOfflineQueue(): Promise<void> {
    const res = await this.offlineQueue.flushPendingQueue();
    if (res) {
      this.noticeBanner.set(`Flushed ${res.acceptedCount} points (${res.duplicateCount} already synced).`);
    }
  }

  submitIssueReport(): void {
    const desc = this.issueDescription.trim();
    if (!desc) return;

    this.reportingIssue.set(true);
    this.api.reportIssue(this.bookingId, this.selectedIssueCategory(), desc).subscribe({
      next: () => {
        this.reportingIssue.set(false);
        this.issueDescription = '';
        this.noticeBanner.set('Issue report logged with factory dispatch.');
      },
      error: (err) => {
        this.reportingIssue.set(false);
        this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Unable to submit issue report.');
      }
    });
  }

  etaRemainingLabel(): string {
    const t = this.latestTelemetry();
    const s = this.latestSnapshot();
    const secs = t?.etaSeconds ?? s?.etaSeconds;
    const arr = t?.estimatedArrivalAtUtc ?? s?.estimatedArrivalAtUtc;
    if (secs != null) {
      const dur = secs < 60 ? `${Math.round(secs)}s` : `${Math.ceil(secs / 60)}m`;
      return arr ? `${dur} (ETA ${new Date(arr).toLocaleTimeString()})` : dur;
    }
    const r = this.activeRoute();
    if (!r?.isAvailable) return 'Unavailable (no route)';
    return 'Awaiting GPS speed';
  }

  remainingDistanceLabel(): string {
    const t = this.latestTelemetry();
    const s = this.latestSnapshot();
    const rem = t?.remainingDistanceMeters ?? s?.remainingDistanceMeters;
    if (rem != null) return `${Math.round(rem)} m`;
    const r = this.activeRoute();
    return r?.isAvailable ? `${Math.round(r.totalDistanceMeters)} m` : 'Unavailable';
  }

  coordsLabel(): string {
    const t = this.latestTelemetry();
    const s = this.latestSnapshot();
    const lat = t?.matchedLatitude ?? t?.filteredLatitude ?? s?.matchedLatitude ?? s?.filteredLatitude ?? this.liveLat();
    const lon = t?.matchedLongitude ?? t?.filteredLongitude ?? s?.matchedLongitude ?? s?.filteredLongitude ?? this.liveLon();
    return lat != null && lon != null ? `${lat.toFixed(5)}, ${lon.toFixed(5)}` : 'Awaiting GPS fix';
  }

  pipelineStatusLabel(): string | null {
    const t = this.latestTelemetry();
    const s = this.latestSnapshot();
    const mode = t?.processingMode ?? s?.processingMode;
    const conf = t?.mapMatchConfidence ?? s?.mapMatchConfidence;
    if (!mode || mode === 'RAW') return null;
    return conf != null ? `${mode} · ${Math.round(conf * 100)}% conf` : mode;
  }

  speedHeadingLabel(): string {
    const spd = this.liveSpeedMps();
    const hdg = this.liveHeadingDeg();
    const spdStr = spd != null ? `${spd.toFixed(1)} m/s` : '-';
    const hdgStr = hdg != null ? `${Math.round(hdg)} deg` : '-';
    return `${spdStr} · ${hdgStr}`;
  }

  goHome(): void {
    void this.router.navigate(['/']);
  }

  startPickupRoute(): void {
    if (!this.bookingId || !this.store.browserOnline()) return;
    this.actionBusy.set(true);
    this.errorBanner.set(null);
    this.api.startPickupRoute(this.bookingId).subscribe({
      next: (updated) => {
        this.actionBusy.set(false);
        this.booking.set(updated);
        this.noticeBanner.set('Navigation to pickup location started.');
      },
      error: (err) => {
        this.actionBusy.set(false);
        this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Unable to start pickup route.');
      }
    });
  }

  markArrivedAtPickup(): void {
    const b = this.booking();
    if (!b || !this.store.browserOnline()) return;

    const coords = this.resolveCurrentGpsFix();
    if (!coords) return;

    this.actionBusy.set(true);
    this.errorBanner.set(null);
    this.api
      .arriveAtPickup(b.bookingId, {
        latitude: coords.latitude,
        longitude: coords.longitude,
        accuracyMeters: coords.accuracyMeters,
        clientTimestampUtc: coords.clientTimestampUtc,
        mheAssetId: b.allocatedMheAsset?.assetId ?? null
      })
      .subscribe({
        next: (res) => {
          this.actionBusy.set(false);
          this.otpExpiresAtUtc.set(res.otpExpiresAtUtc);
          this.otpAttemptsRemaining.set(res.attemptsRemaining);
          this.otpMaxAttempts.set(res.maxAttempts);
          this.otpLocked.set(false);
          this.otpInput.set('');
          this.refreshOtpTimer();
          this.noticeBanner.set(`Arrived at pickup (${res.distanceToPickupMeters.toFixed(1)} m). Enter 6-digit OTP from employee.`);
          this.loadTrip();
        },
        error: (err) => {
          this.actionBusy.set(false);
          this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Pickup arrival rejected by backend geofence/GPS policy.');
        }
      });
  }

  onOtpInputChange(raw: string): void {
    const digits = (raw ?? '').replace(/\D+/g, '').slice(0, 6);
    this.otpInput.set(digits);
  }

  pressKeypad(key: string): void {
    if (key === 'Clear') {
      this.otpInput.set('');
      return;
    }
    if (key === 'Del') {
      this.otpInput.set(this.otpInput().slice(0, -1));
      return;
    }
    if (this.otpInput().length < 6) {
      this.otpInput.set(this.otpInput() + key);
    }
  }

  submitOtpVerification(): void {
    const b = this.booking();
    const code = this.otpInput().trim();
    if (!b || code.length !== 6 || !this.store.browserOnline()) return;

    this.actionBusy.set(true);
    this.errorBanner.set(null);
    this.api
      .verifyPickupOtp(b.bookingId, {
        otpCode: code,
        latitude: this.liveLat(),
        longitude: this.liveLon(),
        accuracyMeters: this.liveAccuracy(),
        clientTimestampUtc: this.lastGpsTimestampIso()
      })
      .subscribe({
        next: (res) => {
          this.actionBusy.set(false);
          this.otpInput.set('');
          if (res.destinationRoute) {
            this.applyRouteDetails(res.destinationRoute);
          }
          this.noticeBanner.set(
            res.destinationRoute
              ? `Pickup verified! Destination route (${Math.round(res.destinationRoute.totalDistanceMeters)} m) active.`
              : `Pickup verified! Destination route state: ${res.routeState}.`
          );
          this.loadTrip();
        },
        error: (err) => {
          this.actionBusy.set(false);
          if (err?.status === 423) {
            this.otpLocked.set(true);
          }
          this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Pickup OTP verification failed.');
        }
      });
  }

  markArrivedAtDestination(): void {
    const b = this.booking();
    if (!b || !this.store.browserOnline()) return;

    const coords = this.resolveCurrentGpsFix();
    if (!coords) return;

    this.actionBusy.set(true);
    this.errorBanner.set(null);
    this.api
      .arriveAtDestination(b.bookingId, {
        latitude: coords.latitude,
        longitude: coords.longitude,
        accuracyMeters: coords.accuracyMeters,
        clientTimestampUtc: coords.clientTimestampUtc,
        mheAssetId: b.allocatedMheAsset?.assetId ?? null
      })
      .subscribe({
        next: (res) => {
          this.actionBusy.set(false);
          this.noticeBanner.set(`Arrived within destination geofence (${res.distanceToDropMeters.toFixed(1)} m).`);
          this.loadTrip();
        },
        error: (err) => {
          this.actionBusy.set(false);
          this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Destination arrival failed geofence/GPS check.');
        }
      });
  }

  submitDeliveryCompletion(): void {
    const b = this.booking();
    if (!b || !this.store.browserOnline()) return;

    const coords = this.resolveCurrentGpsFix();
    if (!coords) return;

    this.actionBusy.set(true);
    this.errorBanner.set(null);
    this.api
      .completeDelivery(b.bookingId, {
        latitude: coords.latitude,
        longitude: coords.longitude,
        accuracyMeters: coords.accuracyMeters,
        clientTimestampUtc: coords.clientTimestampUtc,
        mheAssetId: b.allocatedMheAsset?.assetId ?? null,
        completionNotes: this.completionNotes().trim() || null
      })
      .subscribe({
        next: (res) => {
          this.actionBusy.set(false);
          this.completionNotes.set('');
          if (res.awaitingEmployeeConfirmation) {
            this.deliveryAwaitingEmployee.set(true);
            this.noticeBanner.set('Delivery submitted. Awaiting employee confirmation on User Portal.');
          } else {
            this.noticeBanner.set('Delivery completed! MHE & operator status returned to AVAILABLE.');
            this.api.getProfile().subscribe({ next: (p) => this.store.setProfile(p), error: () => undefined });
          }
          this.loadTrip();
        },
        error: (err) => {
          this.actionBusy.set(false);
          this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Delivery completion rejected.');
        }
      });
  }

  formatCountdown(totalSeconds: number): string {
    const mins = Math.floor(totalSeconds / 60);
    const secs = totalSeconds % 60;
    return `${mins}:${secs.toString().padStart(2, '0')}`;
  }

  private resolveCurrentGpsFix(): { latitude: number; longitude: number; accuracyMeters: number; clientTimestampUtc: string } | null {
    const lat = this.liveLat() ?? this.pingLat;
    const lon = this.liveLon() ?? this.pingLon;
    if (lat == null || lon == null) {
      this.errorBanner.set('No live GPS coordinates available. Start browser GPS watch or submit real yard coordinates first.');
      return null;
    }

    return {
      latitude: lat,
      longitude: lon,
      accuracyMeters: this.liveAccuracy() ?? 5,
      clientTimestampUtc: this.lastGpsTimestampIso() ?? new Date().toISOString()
    };
  }

  private applyRouteDetails(details: RouteDetails): void {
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
  }

  private refreshOtpTimer(): void {
    const exp = this.otpExpiresAtUtc();
    if (!exp) {
      this.otpRemainingSeconds.set(0);
      return;
    }
    this.otpRemainingSeconds.set(Math.max(0, Math.ceil((new Date(exp).getTime() - Date.now()) / 1000)));
  }

  private haversineMeters(lat1: number, lon1: number, lat2: number, lon2: number): number {
    const r = 6371000;
    const dLat = ((lat2 - lat1) * Math.PI) / 180;
    const dLon = ((lon2 - lon1) * Math.PI) / 180;
    const a =
      Math.sin(dLat / 2) * Math.sin(dLat / 2) +
      Math.cos((lat1 * Math.PI) / 180) * Math.cos((lat2 * Math.PI) / 180) *
      Math.sin(dLon / 2) * Math.sin(dLon / 2);
    return r * 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a));
  }
}
