import { CommonModule } from '@angular/common';
import { Component, OnDestroy, OnInit, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { DriverPortalApiService } from '../../core/api/driver-portal-api.service';
import { DriverContextStore } from '../../core/auth/driver-context.store';
import {
  DriverAvailabilityStatus,
  DriverProfile,
  IncomingBookingRequest
} from '../../core/models/driver-portal.models';
import { OfflineGpsQueueService } from '../../core/offline/offline-gps-queue.service';
import { DriverSignalRService } from '../../core/realtime/driver-signalr.service';
import { DriverIconComponent } from '../../shared/components/driver-icon.component';

const REJECT_REASONS = [
  'BUSY_WITH_TASK',
  'MHE_BATTERY_LOW',
  'SHIFT_ENDING',
  'PATH_OBSTRUCTED',
  'OTHER'
] as const;

@Component({
  selector: 'app-driver-home',
  standalone: true,
  imports: [CommonModule, FormsModule, DriverIconComponent],
  template: `
    <div class="driver-home">
      @if (errorBanner()) {
        <div class="alert-banner danger" role="alert">
          <app-driver-icon name="alert" [size]="18" />
          <span>{{ errorBanner() }}</span>
          <button type="button" class="link-btn" (click)="errorBanner.set(null)">Dismiss</button>
        </div>
      }

      @if (noticeBanner()) {
        <div class="alert-banner info" role="status">
          <app-driver-icon name="check" [size]="18" />
          <span>{{ noticeBanner() }}</span>
          <button type="button" class="link-btn" (click)="noticeBanner.set(null)">Dismiss</button>
        </div>
      }

      @if (loading()) {
        <section class="cat-card panel">
          <p class="muted">Loading operator terminal...</p>
        </section>
      } @else {
        @if (profile(); as p) {
          @if (p.activeBooking; as active) {
            <section class="cat-card active-trip-banner" aria-label="Active assigned booking">
              <div>
                <span class="status-pill ok">Active Trip · {{ active.status }}</span>
                <h2>{{ active.bookingReference }} · {{ active.mheTypeName }}</h2>
                <p class="muted">
                  Pickup: <strong>{{ active.pickup.label }}</strong> -> Drop: <strong>{{ active.drop.label }}</strong>
                </p>
              </div>
              <button type="button" class="btn btn-primary" (click)="openTrip(active.bookingId)">
                <app-driver-icon name="navigation" [size]="16" />
                <span>Open Active Trip</span>
              </button>
            </section>
          }

          <div class="dashboard-grid">
            <!-- Provisioned Operator -->
            <section class="cat-card panel" aria-label="Provisioned operator details">
              <div class="panel-header">
                <div>
                  <span class="eyebrow">Provisioned Operator</span>
                  <h2>{{ p.displayName }}</h2>
                  <p class="meta-line">
                    Code: <code>{{ p.driverCode }}</code> · Badge: <code>{{ p.badgeNumber }}</code> · {{ p.factoryName }}
                  </p>
                </div>
                <span
                  class="status-pill"
                  [class.ok]="p.availabilityStatus === 'AVAILABLE'"
                  [class.info]="p.availabilityStatus === 'ON_TRIP'"
                  [class.warn]="p.availabilityStatus === 'ON_BREAK'"
                  [class.danger]="p.availabilityStatus === 'OFFLINE'">
                  {{ p.availabilityStatus }}
                </span>
              </div>

              @if (p.assignedMheAsset; as asset) {
                <div class="op-asset-line">
                  <app-driver-icon name="forklift" [size]="16" />
                  <span>
                    <strong>#{{ asset.assetNumber }}</strong> · {{ asset.mheTypeName }} ·
                    {{ asset.attributes?.capacityName || (asset.capacityKg + ' kg') }}
                    @if (asset.attributes?.bay) {
                      · Bay {{ asset.attributes?.bay }}
                    }
                  </span>
                </div>
              }

              <div class="duty-row" role="radiogroup" aria-label="Duty status">
                @for (st of compactAvailabilityOptions; track st) {
                  <button
                    type="button"
                    role="radio"
                    [attr.aria-checked]="p.availabilityStatus === st"
                    class="duty-pill"
                    [class.active]="p.availabilityStatus === st"
                    [disabled]="updatingStatus() || p.availabilityStatus === 'ON_TRIP'"
                    (click)="changeAvailability(st)">
                    {{ st }}
                  </button>
                }
              </div>

              <div class="tracker-note">
                Location Tracker: Auto-simulated yard GPS active
                @if (p.currentLatitude != null && p.currentLongitude != null) {
                  (<code>{{ p.currentLatitude | number:'1.4-4' }}, {{ p.currentLongitude | number:'1.4-4' }}</code>)
                }
              </div>
            </section>

            <!-- Incoming Booking Requests -->
            <section class="cat-card panel" aria-label="Incoming dispatch offers">
              <div class="panel-header">
                <div>
                  <span class="eyebrow">Live Dispatch Offers</span>
                  <h2>Incoming Booking Requests ({{ pendingRequests().length }})</h2>
                </div>
                <span class="status-pill info">
                  <app-driver-icon name="radio" [size]="14" />
                  <span>Real-Time</span>
                </span>
              </div>

              @if (p.availabilityStatus !== 'AVAILABLE') {
                <div class="empty-state">
                  <p>Switch status to <strong>AVAILABLE</strong> to receive new booking requests.</p>
                </div>
              } @else if (pendingRequests().length === 0) {
                <div class="empty-state">
                  <p>Listening for dispatch broadcasts matching your equipment...</p>
                </div>
              }

              <div class="offers-list">
                @for (offer of pendingRequests(); track offer.bookingId) {
                  <article class="offer-card" [attr.data-booking-id]="offer.bookingId">
                    <div class="offer-top">
                      <div>
                        <span class="ref-code">{{ offer.bookingReference }}</span>
                        <h3>{{ offer.mheTypeName }} ({{ offer.mheTypeCode }})</h3>
                      </div>
                      <div class="distance-badge">
                        <strong>{{ offer.approximateDistanceMeters | number:'1.0-0' }} m</strong>
                        <span>Radius {{ offer.notifiedAtRadiusMeters }} m</span>
                      </div>
                    </div>

                    <dl class="offer-route">
                      <div>
                        <dt>Pickup</dt>
                        <dd>{{ offer.pickup.label }}</dd>
                      </div>
                      <div>
                        <dt>Drop</dt>
                        <dd>{{ offer.drop.label }}</dd>
                      </div>
                      <div>
                        <dt>Load Requirement</dt>
                        <dd>{{ offer.requiredCapacityKg ? (offer.requiredCapacityKg + ' kg') : 'Standard category' }}</dd>
                      </div>
                    </dl>

                    @if (rejectingBookingId() === offer.bookingId) {
                      <div class="reject-drawer">
                        <span class="eyebrow">Select Rejection Reason</span>
                        <div class="reason-pills" role="radiogroup" aria-label="Rejection reason">
                          @for (r of rejectReasonOptions; track r) {
                            <button
                              type="button"
                              role="radio"
                              [attr.aria-checked]="selectedRejectReason() === r"
                              class="reason-pill"
                              [class.active]="selectedRejectReason() === r"
                              (click)="selectedRejectReason.set(r)">
                              {{ r }}
                            </button>
                          }
                        </div>
                        <input
                          type="text"
                          class="text-input"
                          placeholder="Optional detail note..."
                          [(ngModel)]="rejectDetailNote" />
                        <div class="offer-actions">
                          <button
                            type="button"
                            class="btn btn-danger"
                            [disabled]="actionBookingId() === offer.bookingId"
                            (click)="confirmReject(offer)">
                            Submit Rejection
                          </button>
                          <button type="button" class="btn btn-secondary" (click)="rejectingBookingId.set(null)">
                            Keep Offer
                          </button>
                        </div>
                      </div>
                    } @else {
                      <div class="offer-actions">
                        <button
                          type="button"
                          class="btn btn-accept"
                          [disabled]="actionBookingId() === offer.bookingId"
                          (click)="acceptOffer(offer)">
                          <app-driver-icon name="check" [size]="16" />
                          <span>{{ actionBookingId() === offer.bookingId ? 'Claiming...' : 'Accept Job' }}</span>
                        </button>
                        <button
                          type="button"
                          class="btn btn-secondary"
                          [disabled]="actionBookingId() === offer.bookingId"
                          (click)="startReject(offer.bookingId)">
                          <app-driver-icon name="x" [size]="16" />
                          <span>Decline</span>
                        </button>
                      </div>
                    }
                  </article>
                }
              </div>
            </section>
          </div>

          <!-- Shift Log -->
          <section class="cat-card panel" aria-label="Recent assignments">
            <div class="panel-header">
              <div>
                <span class="eyebrow">Shift Log</span>
                <h2>Recent Assignments ({{ p.recentAssignments.length }})</h2>
              </div>
            </div>

            @if (p.recentAssignments.length === 0) {
              <p class="muted">No recent completed or cancelled assignments recorded yet.</p>
            } @else {
              <div class="history-list">
                @for (item of p.recentAssignments; track item.bookingId) {
                  <div class="history-row">
                    <div>
                      <strong>{{ item.bookingReference }}</strong> · {{ item.mheTypeName }}
                      @if (item.allocatedMheAssetNumber) {
                        <span class="muted">({{ item.allocatedMheAssetNumber }})</span>
                      }
                      <div class="muted">{{ item.pickup.label }} -> {{ item.drop.label }}</div>
                    </div>
                    <div class="history-right">
                      <span class="status-pill">{{ item.status }}</span>
                      <button type="button" class="link-btn" (click)="openTrip(item.bookingId)">View</button>
                    </div>
                  </div>
                }
              </div>
            }
          </section>
        }

        <!-- Pilot Operations -->
        <section class="cat-card panel" aria-label="Pilot field feedback">
          <div class="panel-header">
            <div>
              <span class="eyebrow">Pilot Operations</span>
              <h2>Report Yard / App Feedback</h2>
            </div>
            <button type="button" class="btn btn-secondary btn-compact" (click)="showPilotFeedback.set(!showPilotFeedback())">
              {{ showPilotFeedback() ? 'Collapse' : 'Log Feedback' }}
            </button>
          </div>
          @if (showPilotFeedback()) {
            <div class="pilot-fb-grid">
              <div class="reason-pills">
                @for (cat of feedbackCategories; track cat) {
                  <button type="button" class="reason-pill" [class.active]="pilotCategory === cat" (click)="pilotCategory = cat">{{ cat }}</button>
                }
              </div>
              <div class="reason-pills">
                @for (sev of ['INFO', 'WARNING', 'CRITICAL']; track sev) {
                  <button type="button" class="reason-pill" [class.active]="pilotSeverity === sev" (click)="pilotSeverity = $any(sev)">{{ sev }}</button>
                }
              </div>
              <input class="text-input" placeholder="Booking Ref (optional)" [(ngModel)]="pilotBookingRef" />
              <input class="text-input" placeholder="Short issue summary" [(ngModel)]="pilotTitle" />
              <textarea rows="2" class="text-input" placeholder="Details (GPS drift, signage, tablet UX, aisle closure...)" [(ngModel)]="pilotDescription"></textarea>
              <button type="button" class="btn btn-primary" (click)="submitPilotFeedback()">Submit Driver Feedback</button>
            </div>
          }
        </section>
      }
    </div>
  `,
  styles: [`
    .driver-home, .offers-list, .history-list, .pilot-fb-grid { display: grid; gap: 14px; }
    .panel { padding: 16px; display: grid; gap: 12px; }
    .btn-compact { min-height: 36px; padding: 0 12px; font-size: 13px; }
    .alert-banner { display: flex; align-items: center; gap: 10px; padding: 12px 14px; border-radius: var(--radius-md); border: 1px solid var(--border-hairline); font-size: 14px; }
    .alert-banner.danger { background: var(--status-danger-bg); border-color: #f3c1bd; color: var(--status-danger); }
    .alert-banner.info { background: var(--status-info-bg); border-color: #bfd3f8; color: var(--status-info); }
    .alert-banner span { flex: 1; }
    .link-btn { background: transparent; border: none; color: var(--status-info); font-weight: 700; font-size: 13px; cursor: pointer; padding: 4px 6px; }
    .active-trip-banner { padding: 16px; background: #fffcf3; border: 1px solid #e6c675; display: flex; flex-direction: column; gap: 12px; justify-content: space-between; align-items: flex-start; }
    .active-trip-banner h2 { margin: 6px 0 4px; font-size: 18px; }
    .active-trip-banner p { margin: 0; }
    .dashboard-grid { display: grid; gap: 16px; grid-template-columns: 1fr; }
    @media (min-width: 960px) {
      .active-trip-banner { flex-direction: row; align-items: center; }
      .dashboard-grid { grid-template-columns: 360px 1fr; align-items: start; }
    }
    .panel-header, .offer-top, .history-row { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; }
    .panel-header h2 { margin: 2px 0; font-size: 18px; }
    .eyebrow { font-size: 11px; font-weight: 700; text-transform: uppercase; letter-spacing: 0.06em; color: var(--ink-muted); }
    .meta-line { margin: 4px 0 0; font-size: 13px; color: var(--ink-secondary); }
    .muted { color: var(--ink-muted); font-size: 13px; margin: 0; }
    .op-asset-line { display: flex; align-items: center; gap: 8px; padding: 8px 10px; border-radius: var(--radius-sm); background: var(--bg-canvas); border: 1px solid var(--border-hairline); font-size: 13px; }
    .duty-row, .reason-pills, .offer-actions, .history-right { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .duty-pill, .reason-pill { padding: 6px 10px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); background: var(--bg-surface); font-size: 12px; font-weight: 700; cursor: pointer; }
    .duty-pill.active { background: var(--bg-header); color: var(--accent-primary); border-color: var(--bg-header); }
    .duty-pill:disabled { opacity: 0.55; cursor: not-allowed; }
    .reason-pill.active { background: var(--status-danger); color: #fff; border-color: var(--status-danger); }
    .tracker-note { font-size: 12px; color: var(--ink-muted); }
    .empty-state { padding: 20px; border-radius: var(--radius-sm); border: 1px dashed var(--border-strong); background: var(--bg-canvas); text-align: center; color: var(--ink-secondary); }
    .empty-state p { margin: 0; }
    .offer-card { border: 1px solid var(--border-strong); border-radius: var(--radius-md); padding: 14px; display: grid; gap: 12px; background: #fafcff; }
    .offer-top h3 { margin: 4px 0 0; font-size: 16px; }
    .ref-code { font-family: var(--font-mono); font-size: 12px; font-weight: 700; color: var(--status-info); }
    .distance-badge { text-align: right; display: grid; padding: 6px 10px; border-radius: var(--radius-sm); border: 1px solid #f4d39d; background: var(--status-warn-bg); color: var(--status-warn); font-size: 12px; }
    .distance-badge strong { font-size: 15px; }
    .offer-route { margin: 0; display: grid; gap: 8px; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); }
    .offer-route dt { font-size: 11px; text-transform: uppercase; color: var(--ink-muted); font-weight: 700; }
    .offer-route dd { margin: 2px 0 0; font-weight: 600; }
    .offer-actions .btn-accept { flex: 1; }
    .reject-drawer { display: grid; gap: 10px; padding: 12px; border-radius: var(--radius-sm); border: 1px solid #f3c1bd; background: var(--status-danger-bg); }
    .text-input { width: 100%; padding: 8px 10px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); background: var(--bg-surface); font-size: 14px; }
    .history-row { align-items: center; padding: 10px 12px; border-radius: var(--radius-sm); border: 1px solid var(--border-hairline); background: var(--bg-canvas); }
  `]
})
export class DriverHomeComponent implements OnInit, OnDestroy {
  readonly store = inject(DriverContextStore);
  readonly signalR = inject(DriverSignalRService);
  readonly offlineQueue = inject(OfflineGpsQueueService);
  private readonly api = inject(DriverPortalApiService);
  private readonly router = inject(Router);

  readonly compactAvailabilityOptions: DriverAvailabilityStatus[] = ['AVAILABLE', 'ON_BREAK', 'OFFLINE'];
  readonly rejectReasonOptions = REJECT_REASONS;

  readonly profile = signal<DriverProfile | null>(null);
  readonly pendingRequests = signal<IncomingBookingRequest[]>([]);
  readonly loading = signal<boolean>(true);
  readonly updatingStatus = signal<boolean>(false);
  readonly actionBookingId = signal<string | null>(null);
  readonly rejectingBookingId = signal<string | null>(null);
  readonly selectedRejectReason = signal<string>('BUSY_WITH_TASK');
  readonly errorBanner = signal<string | null>(null);
  readonly noticeBanner = signal<string | null>(null);
  readonly showPilotFeedback = signal<boolean>(false);

  readonly feedbackCategories = [
    'DRIVER_USABILITY',
    'GPS_ACCURACY',
    'ROUTE_ISSUE',
    'LOCATION_INCORRECT',
    'DISPATCH_DELAY',
    'MHE_AVAILABILITY',
    'BOOKING_FAILURE',
    'OTHER'
  ];

  manualLat: number | null = null;
  manualLon: number | null = null;
  rejectDetailNote = '';
  pilotCategory = 'DRIVER_USABILITY';
  pilotSeverity: 'INFO' | 'WARNING' | 'CRITICAL' = 'WARNING';
  pilotBookingRef = '';
  pilotTitle = '';
  pilotDescription = '';

  private offerFallbackTimer: ReturnType<typeof setInterval> | null = null;
  private locationSimTimer: ReturnType<typeof setInterval> | null = null;
  private readonly subs: Subscription[] = [];
  private simTickStep = 0;

  private lastDriverSelection = '';
  private initialized = false;

  constructor() {
    effect(() => {
      const did = this.store.selectedDriverId();
      if (this.initialized && did && did !== this.lastDriverSelection) {
        this.lastDriverSelection = did;
        this.refreshAll();
      }
    });
  }

  ngOnInit(): void {
    this.lastDriverSelection = this.store.selectedDriverId();
    this.initialized = true;
    void this.offlineQueue.refreshCount();
    this.refreshAll();

    this.offerFallbackTimer = setInterval(() => {
      if (this.store.browserOnline() && this.signalR.connectionState() !== 'connected') {
        this.loadPendingOffers();
      }
    }, 5000);

    // Automatically simulate yard GPS heartbeats while idle/available until hardware tracker is connected
    this.locationSimTimer = setInterval(() => {
      void this.emitSimulatedYardHeartbeat();
    }, 15000);

    this.subs.push(
      this.signalR.newBookingRequest$.subscribe((offer) => {
        this.pendingRequests.update((list) => {
          const without = list.filter((x) => x.bookingId !== offer.bookingId);
          return [offer, ...without];
        });
      }),
      this.signalR.bookingOfferClosed$.subscribe((closed) => {
        this.pendingRequests.update((list) => list.filter((x) => x.bookingId !== closed.bookingId));
        if (this.rejectingBookingId() === closed.bookingId) {
          this.rejectingBookingId.set(null);
        }
        this.noticeBanner.set(`Offer closed: ${closed.reason}`);
      }),
      this.signalR.bookingStatusChanged$.subscribe((ev) => {
        if (this.profile()?.activeBooking?.bookingId === ev.bookingId) {
          this.loadProfile();
        }
      })
    );
  }

  ngOnDestroy(): void {
    if (this.offerFallbackTimer) clearInterval(this.offerFallbackTimer);
    if (this.locationSimTimer) clearInterval(this.locationSimTimer);
    for (const s of this.subs) s.unsubscribe();
  }

  private async emitSimulatedYardHeartbeat(): Promise<void> {
    const p = this.profile();
    if (!this.store.browserOnline() || !p || p.availabilityStatus !== 'AVAILABLE' || p.activeBooking) {
      return;
    }
    const baseLat = this.manualLat ?? p.currentLatitude;
    const baseLon = this.manualLon ?? p.currentLongitude;
    if (baseLat == null || baseLon == null) return;

    this.simTickStep++;
    const angle = (this.simTickStep % 8) * (Math.PI / 4);
    const jitterLat = baseLat + Math.sin(angle) * 0.000012;
    const jitterLon = baseLon + Math.cos(angle) * 0.000012;

    await this.offlineQueue.sendOrBufferGps({
      pointId: crypto?.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`,
      bookingId: null,
      latitude: jitterLat,
      longitude: jitterLon,
      accuracyMeters: 5,
      speedMps: 0.4,
      headingDeg: Math.round((angle * 180) / Math.PI),
      clientTimestampUtc: new Date().toISOString()
    });
  }

  refreshAll(): void {
    this.loading.set(true);
    this.loadProfile();
    this.loadPendingOffers();
    void this.signalR.ensureConnected().catch(() => undefined);
  }

  private loadProfile(): void {
    this.api.getProfile().subscribe({
      next: (p) => {
        this.lastDriverSelection = p.driverId;
        this.profile.set(p);
        this.store.setProfile(p);
        this.manualLat = p.currentLatitude ?? this.manualLat;
        this.manualLon = p.currentLongitude ?? this.manualLon;
        this.loading.set(false);
        void this.signalR.ensureConnected().catch(() => undefined);
      },
      error: (err) => {
        this.loading.set(false);
        this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Unable to load driver profile from backend.');
      }
    });
  }

  private loadPendingOffers(): void {
    this.api.getPendingRequests().subscribe({
      next: (offers) => this.pendingRequests.set(offers),
      error: () => undefined
    });
  }

  changeAvailability(status: DriverAvailabilityStatus): void {
    this.updatingStatus.set(true);
    this.errorBanner.set(null);
    this.api.updateAvailability(status, this.manualLat, this.manualLon).subscribe({
      next: (updated) => {
        this.profile.set(updated);
        this.store.setProfile(updated);
        this.updatingStatus.set(false);
        this.noticeBanner.set(`Duty availability updated to ${updated.availabilityStatus}.`);
        if (updated.availabilityStatus === 'AVAILABLE') {
          this.loadPendingOffers();
          void this.signalR.ensureConnected().catch(() => undefined);
        }
      },
      error: (err) => {
        this.updatingStatus.set(false);
        this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Failed to update driver availability.');
      }
    });
  }

  acceptOffer(offer: IncomingBookingRequest): void {
    this.actionBookingId.set(offer.bookingId);
    this.errorBanner.set(null);
    this.api.acceptBooking(offer.bookingId).subscribe({
      next: (accepted) => {
        this.actionBookingId.set(null);
        this.pendingRequests.update((list) => list.filter((x) => x.bookingId !== accepted.bookingId));
        this.noticeBanner.set(
          `Assigned to ${accepted.bookingReference} with MHE ${accepted.allocatedMheAsset.assetNumber}.`
        );
        void this.router.navigate(['/trip', accepted.bookingId]);
      },
      error: (err) => {
        this.actionBookingId.set(null);
        this.errorBanner.set(
          err?.error?.detail || err?.error?.message || 'Could not claim booking (it may have already been accepted by another driver).'
        );
        this.loadPendingOffers();
        this.loadProfile();
      }
    });
  }

  startReject(bookingId: string): void {
    this.rejectingBookingId.set(bookingId);
    this.selectedRejectReason.set('BUSY_WITH_TASK');
    this.rejectDetailNote = '';
  }

  confirmReject(offer: IncomingBookingRequest): void {
    this.actionBookingId.set(offer.bookingId);
    const reasonText = this.rejectDetailNote.trim()
      ? `${this.selectedRejectReason()}: ${this.rejectDetailNote.trim()}`
      : this.selectedRejectReason();

    this.api.rejectBooking(offer.bookingId, reasonText).subscribe({
      next: () => {
        this.actionBookingId.set(null);
        this.rejectingBookingId.set(null);
        this.pendingRequests.update((list) => list.filter((x) => x.bookingId !== offer.bookingId));
        this.noticeBanner.set(`Declined offer ${offer.bookingReference}.`);
      },
      error: (err) => {
        this.actionBookingId.set(null);
        this.errorBanner.set(err?.error?.detail || err?.error?.message || 'Unable to reject offer.');
      }
    });
  }

  openTrip(bookingId: string): void {
    void this.router.navigate(['/trip', bookingId]);
  }

  submitPilotFeedback(): void {
    if (!this.pilotTitle.trim() || !this.pilotDescription.trim()) {
      this.errorBanner.set('Enter a title and description before submitting pilot feedback.');
      return;
    }
    this.api.submitPilotFeedback({
      category: this.pilotCategory,
      severity: this.pilotSeverity,
      title: this.pilotTitle.trim(),
      description: this.pilotDescription.trim(),
      bookingReference: this.pilotBookingRef.trim() || this.profile()?.activeBooking?.bookingReference || null
    }).subscribe({
      next: () => {
        this.noticeBanner.set('Pilot feedback submitted to factory operations.');
        this.pilotTitle = '';
        this.pilotDescription = '';
        this.pilotBookingRef = '';
        this.showPilotFeedback.set(false);
      },
      error: (err) => this.errorBanner.set(err?.error?.detail || 'Failed to submit pilot feedback.')
    });
  }
}
