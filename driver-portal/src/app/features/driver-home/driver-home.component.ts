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

      <!-- Connectivity & Offline Telemetry Strip -->
      <section class="cat-card telemetry-strip" aria-label="Connectivity and offline buffer">
        <div class="telemetry-row">
          <span
            class="status-pill"
            [class.ok]="store.browserOnline() && signalR.connectionState() === 'connected'"
            [class.warn]="store.browserOnline() && signalR.connectionState() !== 'connected'"
            [class.danger]="!store.browserOnline()"
          >
            <app-driver-icon [name]="store.browserOnline() ? 'wifi' : 'wifi-off'" [size]="14" />
            <span>
              {{ store.browserOnline() ? 'Network Online' : 'Offline Mode' }}
              · SignalR: {{ signalR.connectionState() }}
            </span>
          </span>

          <span class="status-pill" [class.warn]="offlineQueue.bufferedCount() > 0">
            <app-driver-icon name="database" [size]="14" />
            <span>Buffered GPS: {{ offlineQueue.bufferedCount() }}</span>
          </span>

          @if (offlineQueue.bufferedCount() > 0) {
            <button
              type="button"
              class="btn btn-secondary btn-compact"
              [disabled]="offlineQueue.syncing() || !store.browserOnline()"
              (click)="flushOfflineQueue()"
            >
              <app-driver-icon name="refresh" [size]="14" />
              <span>{{ offlineQueue.syncing() ? 'Syncing...' : 'Sync Buffered GPS' }}</span>
            </button>
          }

          <button type="button" class="btn btn-secondary btn-compact" (click)="refreshAll()">
            <app-driver-icon name="refresh" [size]="14" />
            <span>Refresh Feed</span>
          </button>
        </div>

        @if (offlineQueue.lastSyncMessage()) {
          <p class="sync-note">{{ offlineQueue.lastSyncMessage() }}</p>
        }
      </section>

      @if (loading()) {
        <section class="cat-card panel">
          <p class="muted">Loading driver profile and dispatch feed...</p>
        </section>
      } @else {
        @if (profile(); as p) {
        <!-- Active Trip Resume Card -->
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
          <!-- Driver Duty & Equipment Card -->
          <section class="cat-card panel" aria-label="Driver duty status and assigned vehicle">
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
                [class.danger]="p.availabilityStatus === 'OFFLINE'"
              >
                {{ p.availabilityStatus }}
              </span>
            </div>

            <div class="availability-block">
              <span class="field-label">Duty Availability</span>
              <div class="status-segmented" role="radiogroup" aria-label="Driver duty status">
                @for (st of availabilityOptions; track st) {
                  <button
                    type="button"
                    role="radio"
                    [attr.aria-checked]="p.availabilityStatus === st"
                    class="seg-btn"
                    [class.active]="p.availabilityStatus === st"
                    [disabled]="updatingStatus() || (p.availabilityStatus === 'ON_TRIP' && st !== 'ON_TRIP')"
                    (click)="changeAvailability(st)"
                  >
                    {{ st }}
                  </button>
                }
              </div>
              <small class="help-text">
                AVAILABLE drivers within the active search radius receive SignalR dispatch offers.
              </small>
            </div>

            <div class="coord-box">
              <div class="coord-header">
                <span class="field-label">Current Yard Position (GPS: {{ gpsStatus() }})</span>
                <div style="display:flex;gap:10px;align-items:center">
                  <button
                    type="button"
                    class="link-btn"
                    (click)="requestBrowserGpsLocation()"
                  >
                    Allow Browser GPS
                  </button>
                  <button
                    type="button"
                    class="link-btn"
                    (click)="sendQuickPositionUpdate()"
                  >
                    Send GPS Ping
                  </button>
                </div>
              </div>
              @if (gpsNotice()) {
                <small class="help-text">{{ gpsNotice() }}</small>
              }
              <div class="coord-inputs">
                <label>
                  <span>Latitude</span>
                  <input type="number" step="0.00001" [(ngModel)]="manualLat" />
                </label>
                <label>
                  <span>Longitude</span>
                  <input type="number" step="0.00001" [(ngModel)]="manualLon" />
                </label>
              </div>
              @if (p.lastLocationAt) {
                <small class="help-text">Last server GPS: {{ p.lastLocationAt | date:'mediumTime' }}</small>
              }
            </div>

            <div class="qual-box">
              <span class="field-label">Authorized MHE Qualifications</span>
              <div class="tag-row">
                @for (code of p.qualifiedMheTypeCodes; track code) {
                  <span class="tag-chip">{{ code }}</span>
                }
                @if (p.qualifiedMheTypeCodes.length === 0) {
                  <span class="muted">No active MHE qualifications found.</span>
                }
              </div>
            </div>

            <div class="mhe-box">
              <span class="field-label">Checked-Out MHE Asset</span>
              @if (p.assignedMheAsset; as asset) {
                <div class="asset-summary">
                  <app-driver-icon name="forklift" [size]="20" />
                  <div>
                    <strong>{{ asset.assetNumber }}</strong> ({{ asset.mheTypeName }} · {{ p.factoryName }})
                    <div class="muted">
                      {{ asset.attributes?.capacityName || (asset.capacityKg + ' kg') }}
                      @if (asset.attributes?.make || asset.attributes?.machineModel) {
                        · {{ asset.attributes?.make }} {{ asset.attributes?.machineModel }}
                      }
                      @if (asset.attributes?.bay) {
                        · Bay {{ asset.attributes?.bay }}
                      }
                    </div>
                  </div>
                </div>
              } @else {
                <p class="muted">
                  No MHE unit pre-assigned. Accepting a dispatch request automatically allocates a compatible unit in your factory.
                </p>
              }
            </div>
          </section>

          <!-- Incoming Dispatch Requests Feed -->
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
                <p>Switch duty status to <strong>AVAILABLE</strong> to receive new booking broadcasts.</p>
              </div>
            } @else if (pendingRequests().length === 0) {
              <div class="empty-state">
                <p>Listening for dispatch broadcasts matching your qualifications and search radius...</p>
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
                      <span class="field-label">Select Rejection Reason</span>
                      <div class="reason-pills" role="radiogroup" aria-label="Rejection reason">
                        @for (r of rejectReasonOptions; track r) {
                          <button
                            type="button"
                            role="radio"
                            [attr.aria-checked]="selectedRejectReason() === r"
                            class="reason-pill"
                            [class.active]="selectedRejectReason() === r"
                            (click)="selectedRejectReason.set(r)"
                          >
                            {{ r }}
                          </button>
                        }
                      </div>
                      <input
                        type="text"
                        class="reject-note"
                        placeholder="Optional detail note..."
                        [(ngModel)]="rejectDetailNote"
                      />
                      <div class="offer-actions">
                        <button
                          type="button"
                          class="btn btn-danger"
                          [disabled]="actionBookingId() === offer.bookingId"
                          (click)="confirmReject(offer)"
                        >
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
                        (click)="acceptOffer(offer)"
                      >
                        <app-driver-icon name="check" [size]="16" />
                        <span>{{ actionBookingId() === offer.bookingId ? 'Claiming...' : 'Accept Job' }}</span>
                      </button>

                      <button
                        type="button"
                        class="btn btn-secondary"
                        [disabled]="actionBookingId() === offer.bookingId"
                        (click)="startReject(offer.bookingId)"
                      >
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

        <!-- Recent Assignments -->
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
              <input class="reject-note" placeholder="Booking Ref (optional)" [(ngModel)]="pilotBookingRef" />
              <input class="reject-note" placeholder="Short issue summary" [(ngModel)]="pilotTitle" />
              <textarea rows="2" class="reject-note" placeholder="Details (GPS drift, signage, tablet UX, aisle closure...)" [(ngModel)]="pilotDescription"></textarea>
              <button type="button" class="btn btn-primary" (click)="submitPilotFeedback()">Submit Driver Feedback</button>
            </div>
          }
        </section>
      }
    </div>
  `,
  styles: [`
    .driver-home {
      display: grid;
      gap: 16px;
    }

    .panel {
      padding: 16px;
      display: grid;
      gap: 14px;
    }

    .telemetry-strip {
      padding: 12px 16px;
      display: grid;
      gap: 8px;
    }

    .telemetry-row {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 10px;
    }

    .btn-compact {
      min-height: 36px;
      padding: 0 12px;
      font-size: 13px;
    }

    .sync-note {
      margin: 0;
      font-size: 13px;
      color: var(--ink-secondary);
    }

    .alert-banner {
      display: flex;
      align-items: center;
      gap: 10px;
      padding: 12px 14px;
      border-radius: var(--radius-md);
      border: 1px solid var(--border-hairline);
      font-size: 14px;

      &.danger {
        background: var(--status-danger-bg);
        border-color: #f3c1bd;
        color: var(--status-danger);
      }

      &.info {
        background: var(--status-info-bg);
        border-color: #bfd3f8;
        color: var(--status-info);
      }

      span {
        flex: 1;
      }
    }

    .link-btn {
      background: transparent;
      border: none;
      color: var(--status-info);
      font-weight: 700;
      font-size: 13px;
      cursor: pointer;
      padding: 4px 6px;
    }

    .active-trip-banner {
      padding: 16px;
      background: #fffcf3;
      border: 1px solid #e6c675;
      display: flex;
      flex-direction: column;
      gap: 12px;
      justify-content: space-between;
      align-items: flex-start;

      h2 {
        margin: 6px 0 4px;
        font-size: 18px;
      }

      p {
        margin: 0;
      }
    }

    .dashboard-grid {
      display: grid;
      gap: 16px;
      grid-template-columns: 1fr;
    }

    @media (min-width: 960px) {
      .active-trip-banner {
        flex-direction: row;
        align-items: center;
      }

      .dashboard-grid {
        grid-template-columns: 380px 1fr;
        align-items: start;
      }
    }

    .panel-header {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 12px;

      h2 {
        margin: 2px 0;
        font-size: 18px;
      }
    }

    .eyebrow {
      font-size: 11px;
      font-weight: 700;
      text-transform: uppercase;
      letter-spacing: 0.06em;
      color: var(--ink-muted);
    }

    .meta-line {
      margin: 4px 0 0;
      font-size: 13px;
      color: var(--ink-secondary);
    }

    .muted {
      color: var(--ink-muted);
      font-size: 13px;
    }

    .field-label {
      display: block;
      font-size: 12px;
      font-weight: 700;
      text-transform: uppercase;
      color: var(--ink-secondary);
      margin-bottom: 6px;
    }

    .status-segmented {
      display: grid;
      grid-template-columns: repeat(2, 1fr);
      gap: 8px;
    }

    .seg-btn {
      min-height: 44px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-strong);
      background: var(--bg-surface);
      color: var(--ink-primary);
      font-weight: 700;
      font-size: 13px;
      cursor: pointer;

      &.active {
        background: var(--bg-header);
        color: var(--accent-primary);
        border-color: var(--bg-header);
      }

      &:disabled {
        opacity: 0.5;
        cursor: not-allowed;
      }
    }

    .help-text {
      display: block;
      margin-top: 6px;
      font-size: 12px;
      color: var(--ink-muted);
    }

    .coord-box,
    .qual-box,
    .mhe-box {
      padding: 12px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-hairline);
      background: var(--bg-canvas);
    }

    .coord-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }

    .coord-inputs {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 8px;

      label {
        display: grid;
        gap: 4px;
        font-size: 12px;
        color: var(--ink-secondary);
      }

      input {
        width: 100%;
        padding: 8px 10px;
        border-radius: var(--radius-sm);
        border: 1px solid var(--border-strong);
        background: var(--bg-surface);
        font-family: var(--font-mono);
        font-size: 13px;
      }
    }

    .tag-row {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
    }

    .tag-chip {
      padding: 4px 10px;
      border-radius: 999px;
      border: 1px solid var(--border-strong);
      background: var(--bg-surface);
      font-family: var(--font-mono);
      font-size: 12px;
      font-weight: 700;
    }

    .asset-summary {
      display: flex;
      align-items: center;
      gap: 10px;
    }

    .empty-state {
      padding: 20px;
      border-radius: var(--radius-sm);
      border: 1px dashed var(--border-strong);
      background: var(--bg-canvas);
      text-align: center;
      color: var(--ink-secondary);

      p {
        margin: 0;
      }
    }

    .offers-list {
      display: grid;
      gap: 12px;
    }

    .offer-card {
      border: 1px solid var(--border-strong);
      border-radius: var(--radius-md);
      padding: 14px;
      display: grid;
      gap: 12px;
      background: #fafcff;
    }

    .offer-top {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 12px;

      h3 {
        margin: 4px 0 0;
        font-size: 16px;
      }
    }

    .ref-code {
      font-family: var(--font-mono);
      font-size: 12px;
      font-weight: 700;
      color: var(--status-info);
    }

    .distance-badge {
      text-align: right;
      display: grid;
      padding: 6px 10px;
      border-radius: var(--radius-sm);
      border: 1px solid #f4d39d;
      background: var(--status-warn-bg);
      color: var(--status-warn);
      font-size: 12px;

      strong {
        font-size: 15px;
      }
    }

    .offer-route {
      margin: 0;
      display: grid;
      gap: 8px;
      grid-template-columns: repeat(auto-fit, minmax(160px, 1fr));

      dt {
        font-size: 11px;
        text-transform: uppercase;
        color: var(--ink-muted);
        font-weight: 700;
      }

      dd {
        margin: 2px 0 0;
        font-weight: 600;
      }
    }

    .offer-actions {
      display: flex;
      flex-wrap: wrap;
      gap: 10px;

      .btn-accept {
        flex: 1;
      }
    }

    .reject-drawer {
      display: grid;
      gap: 10px;
      padding: 12px;
      border-radius: var(--radius-sm);
      border: 1px solid #f3c1bd;
      background: var(--status-danger-bg);
    }

    .reason-pills {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
    }

    .reason-pill {
      padding: 6px 10px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-strong);
      background: var(--bg-surface);
      font-size: 12px;
      font-weight: 600;
      cursor: pointer;

      &.active {
        background: var(--status-danger);
        color: #ffffff;
        border-color: var(--status-danger);
      }
    }

    .reject-note {
      width: 100%;
      padding: 8px 10px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-strong);
      background: var(--bg-surface);
    }

    .history-list {
      display: grid;
      gap: 8px;
    }

    .history-row {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 12px;
      padding: 10px 12px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-hairline);
      background: var(--bg-canvas);
    }

    .history-right {
      display: flex;
      align-items: center;
      gap: 8px;
    }

    .pilot-fb-grid {
      display: grid;
      gap: 10px;
    }
  `]
})
export class DriverHomeComponent implements OnInit, OnDestroy {
  readonly store = inject(DriverContextStore);
  readonly signalR = inject(DriverSignalRService);
  readonly offlineQueue = inject(OfflineGpsQueueService);
  private readonly api = inject(DriverPortalApiService);
  private readonly router = inject(Router);

  readonly availabilityOptions: DriverAvailabilityStatus[] = ['AVAILABLE', 'ON_TRIP', 'ON_BREAK', 'OFFLINE'];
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
  readonly gpsStatus = signal<'IDLE' | 'REQUESTING' | 'ALLOWED' | 'DENIED' | 'UNAVAILABLE'>('IDLE');
  readonly gpsNotice = signal<string | null>(null);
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
  private readonly subs: Subscription[] = [];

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
    for (const s of this.subs) s.unsubscribe();
  }

  requestBrowserGpsLocation(): void {
    if (typeof navigator === 'undefined' || !navigator.geolocation) {
      this.gpsStatus.set('UNAVAILABLE');
      this.gpsNotice.set('Browser geolocation API is unavailable. Enter yard coordinates or verify browser settings.');
      return;
    }

    this.gpsStatus.set('REQUESTING');
    this.gpsNotice.set(null);
    navigator.geolocation.getCurrentPosition(
      (pos) => {
        const lat = pos.coords.latitude;
        const lon = pos.coords.longitude;
        const acc = Math.round(pos.coords.accuracy ?? 0);
        this.gpsStatus.set('ALLOWED');

        const curLat = this.profile()?.currentLatitude;
        const curLon = this.profile()?.currentLongitude;
        if (curLat != null && curLon != null) {
          const dMeters = this.haversineMeters(lat, lon, curLat, curLon);
          if (dMeters > 5000) {
            this.gpsNotice.set(
              `Location allowed (${lat.toFixed(4)}, ${lon.toFixed(4)}, ±${acc}m) — ${(dMeters / 1000).toFixed(1)} km outside factory yard; keeping staged factory coordinates so dispatch continues matching.`
            );
            return;
          }
        }

        this.manualLat = lat;
        this.manualLon = lon;
        this.gpsNotice.set(`Location allowed (${lat.toFixed(5)}, ${lon.toFixed(5)}, ±${acc}m) and synced.`);
        void this.sendQuickPositionUpdate();
      },
      (err) => {
        if (err.code === 1) {
          this.gpsStatus.set('DENIED');
          this.gpsNotice.set('Location permission denied. Allow location access in browser site settings.');
        } else {
          this.gpsStatus.set('UNAVAILABLE');
          this.gpsNotice.set(`GPS unavailable: ${err.message}`);
        }
      },
      { enableHighAccuracy: true, timeout: 10000, maximumAge: 5000 }
    );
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

  refreshAll(): void {
    this.loading.set(true);
    this.loadProfile();
    this.loadPendingOffers();
    void this.signalR.ensureConnected().catch(() => {
      // Allow REST fallback and offline mode
    });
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
      error: () => {
        // Keep current offers when offline
      }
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

  async sendQuickPositionUpdate(): Promise<void> {
    if (this.manualLat == null || this.manualLon == null) {
      this.errorBanner.set('Enter valid latitude and longitude values before sending a GPS ping.');
      return;
    }

    const res = await this.offlineQueue.sendOrBufferGps({
      pointId: crypto?.randomUUID ? crypto.randomUUID() : `${Date.now()}`,
      bookingId: this.profile()?.activeBooking?.bookingId ?? null,
      latitude: this.manualLat,
      longitude: this.manualLon,
      accuracyMeters: 5,
      speedMps: 0,
      headingDeg: 0,
      clientTimestampUtc: new Date().toISOString()
    });

    this.noticeBanner.set(
      res.buffered
        ? 'Network unavailable — GPS point buffered in IndexedDB for batch upload.'
        : 'Current yard position reported to dispatch engine.'
    );
    if (!res.buffered) {
      this.loadProfile();
    }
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

  async flushOfflineQueue(): Promise<void> {
    const result = await this.offlineQueue.flushPendingQueue();
    if (result) {
      this.noticeBanner.set(`Offline sync complete (${result.acceptedCount} accepted, ${result.duplicateCount} deduplicated).`);
    }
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
