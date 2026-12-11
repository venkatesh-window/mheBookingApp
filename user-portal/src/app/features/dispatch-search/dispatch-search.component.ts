import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { UserPortalApiService } from '../../core/api/user-portal-api.service';
import { FactoryContextStore } from '../../core/auth/factory-context.store';
import { BookingResponse, FactoryLocation, FactoryRoadSegment, SearchingAvailableVehicle } from '../../core/models/user-portal.models';
import { UserSignalRService } from '../../core/realtime/user-signalr.service';
import { FactoryMapComponent } from '../../shared/components/factory-map.component';
import { IndustrialIconComponent } from '../../shared/components/industrial-icon.component';

@Component({
  selector: 'app-dispatch-search',
  standalone: true,
  imports: [RouterLink, IndustrialIconComponent, FactoryMapComponent],
  template: `
    @if (loading()) {
      <div class="cat-card state-panel">Loading live map and booking details...</div>
    } @else {
      @if (booking(); as b) {
      <div class="dispatch-stage">
        <section class="cat-card stage-card">
          <!-- Clean Pickup / Drop / Category Header -->
          <div class="route-strip">
            <div class="endpoints">
              <div class="endpoint-item">
                <span class="dot pickup"></span>
                <div>
                  <span class="endpoint-lbl">Pickup</span>
                  <strong class="endpoint-name">{{ b.pickup.label }}</strong>
                </div>
              </div>
              <span class="endpoint-arrow" aria-hidden="true">-&gt;</span>
              <div class="endpoint-item">
                <span class="dot drop"></span>
                <div>
                  <span class="endpoint-lbl">Drop</span>
                  <strong class="endpoint-name">{{ b.drop.label }}</strong>
                </div>
              </div>
            </div>

            <div class="strip-badges">
              <span class="cat-pill">{{ b.mheTypeName }}</span>
              @if (b.status === 'SEARCHING_FOR_DRIVER') {
                <span class="live-search-pill">
                  <span class="live-dot"></span>
                  Searching Drivers
                </span>
              } @else if (b.status === 'CREATED' && b.isScheduled) {
                <span class="live-search-pill scheduled">Scheduled</span>
              } @else if (b.status === 'CANCELLED') {
                <span class="live-search-pill danger">Cancelled</span>
              }
            </div>
          </div>

          @if (b.status === 'SEARCHING_FOR_DRIVER') {
            <div class="shimmer-track" aria-hidden="true">
              <div class="shimmer-bar"></div>
            </div>
          }

          <!-- Hero Interactive Map with Radar Animation & Live Available Vehicles -->
          <div class="hero-map-wrap">
            <app-factory-map
              [centerLat]="b.pickup.latitude"
              [centerLon]="b.pickup.longitude"
              [geofenceRadiusMeters]="store.factory()?.geofenceRadiusMeters ?? 5000"
              [locations]="factoryLocations()"
              [roads]="factoryRoads()"
              [pickup]="b.pickup"
              [drop]="b.drop"
              [availableVehicles]="availableVehicles()"
              [searchRadiusMeters]="b.status === 'SEARCHING_FOR_DRIVER' ? currentRadius() : null" />
          </div>

          <!-- Rapido / Uber Style Searching Status Footer -->
          <div class="bottom-sheet">
            <div class="sheet-status">
              @if (b.status === 'SEARCHING_FOR_DRIVER') {
                <div class="radar-mini" aria-hidden="true"></div>
                <div>
                  <h1>Looking for nearby {{ b.mheTypeName }}...</h1>
                  <p>
                    @if (availableVehicles().length > 0) {
                      {{ availableVehicles().length }} available vehicle(s) shown on map — waiting for operator acceptance.
                    } @else {
                      Live radar active — request will keep searching until an operator accepts.
                    }
                  </p>
                </div>
              } @else if (b.status === 'CREATED' && b.isScheduled) {
                <app-icon name="clock" [size]="20" />
                <div>
                  <h1>Scheduled Pickup Queued</h1>
                  <p>
                    Live search for available vehicles starts automatically before {{ formatTime(b.scheduledStartAt || b.scheduledReleaseAt) }}.
                  </p>
                </div>
              } @else if (b.status === 'CANCELLED') {
                <app-icon name="alert" [size]="20" />
                <div>
                  <h1>Booking Cancelled</h1>
                  <p>This request has been cancelled.</p>
                </div>
              } @else {
                <app-icon name="radar" [size]="20" />
                <div>
                  <h1>{{ statusHeadline(b.status) }}</h1>
                  <p>{{ b.pickup.label }} -&gt; {{ b.drop.label }}</p>
                </div>
              }
            </div>

            <div class="sheet-actions">
              @if (b.status === 'DRIVER_NOT_FOUND' || b.status === 'EXPIRED') {
                <button type="button" class="btn btn-primary" (click)="retryDispatch()" [disabled]="busy()">
                  Resume Driver Search
                </button>
              }
              @if (b.status === 'CREATED' || b.status === 'SEARCHING_FOR_DRIVER' || b.status === 'DRIVER_NOT_FOUND') {
                <button type="button" class="btn btn-danger" (click)="cancelBooking()" [disabled]="busy()">
                  Cancel Request
                </button>
              }
              <a routerLink="/" class="btn btn-secondary">Back to Booking</a>
            </div>
          </div>

          @if (errorMsg()) {
            <div class="error-banner" role="alert">{{ errorMsg() }}</div>
          }
        </section>
      </div>
      } @else {
      <div class="cat-card state-panel">{{ errorMsg() || 'Booking not found.' }}</div>
      }
    }
  `,
  styles: [`
    .dispatch-stage {
      max-width: 1080px;
      margin: 0 auto;
    }

    .stage-card {
      padding: 0;
      overflow: hidden;
      display: flex;
      flex-direction: column;
    }

    .route-strip {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 14px;
      padding: 14px 18px;
      background: var(--bg-surface);
      border-bottom: 1px solid var(--border-hairline);
      flex-wrap: wrap;
    }

    .endpoints {
      display: flex;
      align-items: center;
      gap: 14px;
      flex-wrap: wrap;
    }

    .endpoint-item {
      display: flex;
      align-items: center;
      gap: 9px;
    }

    .dot {
      width: 11px;
      height: 11px;
      border-radius: 999px;
      flex-shrink: 0;

      &.pickup {
        background: #16a34a;
        box-shadow: 0 0 0 4px rgba(22, 163, 74, 0.16);
      }

      &.drop {
        border-radius: 2px;
        background: #dc2626;
        box-shadow: 0 0 0 4px rgba(220, 38, 38, 0.16);
      }
    }

    .endpoint-lbl {
      display: block;
      font-size: 11px;
      text-transform: uppercase;
      letter-spacing: 0.05em;
      color: var(--ink-muted);
      font-weight: 700;
    }

    .endpoint-name {
      font-size: 15px;
      color: var(--ink-primary);
    }

    .endpoint-arrow {
      font-family: var(--font-mono);
      color: var(--ink-muted);
      font-weight: 700;
    }

    .strip-badges {
      display: flex;
      align-items: center;
      gap: 8px;
      flex-wrap: wrap;
    }

    .cat-pill {
      padding: 5px 10px;
      border-radius: 999px;
      background: var(--bg-muted);
      border: 1px solid var(--border-strong);
      font-size: 12px;
      font-weight: 700;
      color: var(--ink-primary);
    }

    .live-search-pill {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      padding: 5px 11px;
      border-radius: 999px;
      font-size: 12px;
      font-weight: 700;
      background: var(--status-warn-bg);
      color: #92400e;
      border: 1px solid #f4d39d;

      &.scheduled {
        background: var(--bg-muted);
        color: var(--ink-primary);
        border-color: var(--border-strong);
      }

      &.danger {
        background: var(--status-danger-bg);
        color: var(--status-danger);
        border-color: #f3c1bd;
      }
    }

    .live-dot {
      width: 8px;
      height: 8px;
      border-radius: 999px;
      background: #eab308;
      animation: liveBlink 1.3s ease-in-out infinite;
    }

    @keyframes liveBlink {
      0%, 100% { opacity: 1; transform: scale(1); }
      50% { opacity: 0.4; transform: scale(0.75); }
    }

    .shimmer-track {
      height: 3px;
      width: 100%;
      background: #f1f5f9;
      overflow: hidden;
      position: relative;
    }

    .shimmer-bar {
      position: absolute;
      inset: 0;
      width: 38%;
      background: linear-gradient(90deg, transparent, #f2b705, transparent);
      animation: shimmerSlide 1.6s ease-in-out infinite;
    }

    @keyframes shimmerSlide {
      0% { transform: translateX(-100%); }
      100% { transform: translateX(360%); }
    }

    .hero-map-wrap {
      height: clamp(380px, 56vh, 540px);
      width: 100%;
      padding: 12px;
      background: #f8fafc;
    }

    .bottom-sheet {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 16px;
      padding: 16px 18px;
      background: var(--bg-surface);
      border-top: 1px solid var(--border-hairline);
      flex-wrap: wrap;
    }

    .sheet-status {
      display: flex;
      align-items: center;
      gap: 12px;

      h1 {
        margin: 0;
        font-size: 17px;
        font-weight: 700;
      }

      p {
        margin: 3px 0 0;
        font-size: 13px;
        color: var(--ink-secondary);
      }
    }

    .radar-mini {
      width: 24px;
      height: 24px;
      border-radius: 999px;
      background: var(--accent-primary);
      box-shadow: 0 0 0 0 rgba(242, 183, 5, 0.55);
      animation: pulseDot 1.8s infinite;
      flex-shrink: 0;
    }

    @keyframes pulseDot {
      0% { box-shadow: 0 0 0 0 rgba(242, 183, 5, 0.6); }
      70% { box-shadow: 0 0 0 12px rgba(242, 183, 5, 0); }
      100% { box-shadow: 0 0 0 0 rgba(242, 183, 5, 0); }
    }

    .sheet-actions {
      display: flex;
      gap: 10px;
      flex-wrap: wrap;
    }

    .error-banner {
      margin: 0 18px 16px;
      padding: 10px 12px;
      border-radius: var(--radius-sm);
      background: var(--status-danger-bg);
      color: var(--status-danger);
      border: 1px solid #f3c1bd;
      font-size: 13px;
      font-weight: 600;
    }

    .state-panel {
      padding: 30px;
      text-align: center;
      color: var(--ink-secondary);
    }
  `]
})
export class DispatchSearchComponent implements OnInit, OnDestroy {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly api = inject(UserPortalApiService);
  private readonly signalr = inject(UserSignalRService);
  readonly store = inject(FactoryContextStore);

  private subs = new Subscription();
  private pollTimer: ReturnType<typeof setInterval> | null = null;

  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly errorMsg = signal<string | null>(null);
  readonly booking = signal<BookingResponse | null>(null);
  readonly availableVehicles = signal<SearchingAvailableVehicle[]>([]);
  readonly factoryLocations = signal<FactoryLocation[]>([]);
  readonly factoryRoads = signal<FactoryRoadSegment[]>([]);
  readonly currentRadius = signal(100);

  ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id');
    if (!id) {
      this.loading.set(false);
      this.errorMsg.set('Missing booking identifier.');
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
    this.loadBooking(id);
    this.loadAvailableVehicles(id);
    void this.signalr.subscribeBooking(id);

    this.subs.add(
      this.signalr.searchProgress$.subscribe((p) => {
        if (p.bookingId !== id) return;
        this.currentRadius.set(p.currentSearchRadiusMeters);
        this.loadAvailableVehicles(id);
      })
    );

    this.subs.add(
      this.signalr.bookingAccepted$.subscribe((accepted) => {
        if (accepted.bookingId !== id) return;
        void this.router.navigate(['/bookings', id, 'track']);
      })
    );

    this.subs.add(
      this.signalr.statusChanged$.subscribe((ev) => {
        if (ev.bookingId !== id) return;
        if (ev.newStatus === 'ACCEPTED' || ev.newStatus === 'EN_ROUTE_TO_PICKUP') {
          void this.router.navigate(['/bookings', id, 'track']);
          return;
        }
        this.loadBooking(id);
      })
    );

    let tick = 0;
    this.pollTimer = setInterval(() => {
      tick++;
      const b = this.booking();
      if (!b) return;
      if (b.status === 'SEARCHING_FOR_DRIVER') {
        this.loadAvailableVehicles(id);
      }
      if ((b.status === 'SEARCHING_FOR_DRIVER' || b.status === 'CREATED') && (tick % 2 === 0 || this.signalr.connectionState() !== 'connected')) {
        this.loadBooking(id);
      }
    }, 4000);
  }

  ngOnDestroy(): void {
    this.subs.unsubscribe();
    if (this.pollTimer) clearInterval(this.pollTimer);
    const id = this.booking()?.bookingId;
    if (id) void this.signalr.unsubscribeBooking(id);
  }

  loadBooking(id: string): void {
    this.api.getBooking(id).subscribe({
      next: (b) => {
        this.loading.set(false);
        this.booking.set(b);
        this.currentRadius.set(b.currentSearchRadiusMeters || 100);

        if (b.status === 'ACCEPTED' || b.status === 'EN_ROUTE_TO_PICKUP' || b.status === 'COMPLETED') {
          void this.router.navigate(['/bookings', b.bookingId, 'track']);
        }
      },
      error: (err) => {
        this.loading.set(false);
        this.errorMsg.set(err?.error?.detail || 'Failed to load booking status.');
      }
    });
  }

  loadAvailableVehicles(id: string): void {
    this.api.getAvailableVehicles(id).subscribe({
      next: (vehicles) => this.availableVehicles.set(vehicles),
      error: () => {
        // Non-blocking overlay refresh
      }
    });
  }

  retryDispatch(): void {
    const id = this.booking()?.bookingId;
    if (!id) return;
    this.busy.set(true);
    this.errorMsg.set(null);
    this.api.retryBooking(id).subscribe({
      next: (updated) => {
        this.busy.set(false);
        this.booking.set(updated);
        this.currentRadius.set(updated.currentSearchRadiusMeters);
        this.loadAvailableVehicles(id);
      },
      error: (err) => {
        this.busy.set(false);
        this.errorMsg.set(err?.error?.detail || 'Unable to resume dispatch.');
      }
    });
  }

  cancelBooking(): void {
    const id = this.booking()?.bookingId;
    if (!id) return;
    this.busy.set(true);
    this.errorMsg.set(null);
    this.api.cancelBooking(id, 'Cancelled by requestor from dispatch screen').subscribe({
      next: (updated) => {
        this.busy.set(false);
        this.booking.set(updated);
      },
      error: (err) => {
        this.busy.set(false);
        this.errorMsg.set(err?.error?.detail || 'Failed to cancel booking.');
      }
    });
  }

  statusHeadline(status: string): string {
    switch (status) {
      case 'SEARCHING_FOR_DRIVER': return 'Looking for nearby operator';
      case 'CREATED': return 'Scheduled Pickup Queued';
      case 'CANCELLED': return 'Booking Cancelled';
      default: return 'Dispatch Status';
    }
  }

  formatTime(iso?: string | null): string {
    return iso ? new Date(iso).toLocaleString() : '-';
  }
}
