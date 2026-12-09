import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { UserPortalApiService } from '../../core/api/user-portal-api.service';
import { FactoryContextStore } from '../../core/auth/factory-context.store';
import { BookingResponse } from '../../core/models/user-portal.models';
import { UserSignalRService } from '../../core/realtime/user-signalr.service';
import { FactoryMapComponent } from '../../shared/components/factory-map.component';
import { IndustrialIconComponent } from '../../shared/components/industrial-icon.component';

@Component({
  selector: 'app-dispatch-search',
  standalone: true,
  imports: [RouterLink, IndustrialIconComponent, FactoryMapComponent],
  template: `
    @if (loading()) {
      <div class="cat-card state-panel">Loading booking dispatch status...</div>
    } @else {
      @if (booking(); as b) {
      <div class="dispatch-layout">
        <section class="cat-card map-card">
          <div class="map-head">
            <div>
              <span class="ref-code">{{ b.bookingReference }}</span>
              <h1>{{ statusHeadline(b.status) }}</h1>
            </div>
            <span class="status-pill" [class.warn]="b.status === 'SEARCHING_FOR_DRIVER'" [class.danger]="b.status === 'DRIVER_NOT_FOUND' || b.status === 'CANCELLED'">
              <app-icon name="radar" [size]="14" />
              {{ b.status }}
            </span>
          </div>
          <div class="map-wrap">
            <app-factory-map
              [centerLat]="b.pickup.latitude"
              [centerLon]="b.pickup.longitude"
              [geofenceRadiusMeters]="store.factory()?.geofenceRadiusMeters ?? 1500"
              [pickup]="b.pickup"
              [drop]="b.drop"
              [searchRadiusMeters]="b.status === 'SEARCHING_FOR_DRIVER' ? currentRadius() : null" />
          </div>
        </section>

        <aside class="cat-card side-card">
          <h2>Dynamic Radius Dispatch</h2>
          <p class="sub-note">
            Backend worker evaluates eligible factory drivers every {{ b.expansionIntervalSeconds }} seconds.
          </p>

          @if (b.status === 'SEARCHING_FOR_DRIVER') {
            <div class="radar-banner">
              <div class="pulse-ring" aria-hidden="true"></div>
              <div>
                <div class="radar-title">Searching within {{ currentRadius() }} m</div>
                <div class="radar-meta">
                  Next radius expansion in {{ secondsToNextExpansion() }}s (Max {{ b.maxSearchRadiusMeters }} m)
                </div>
              </div>
            </div>
          }

          @if (b.status === 'CREATED' && b.isScheduled) {
            <div class="info-box">
              <strong>Scheduled Booking Confirmed</strong>
              <span>Dispatch will begin automatically at {{ formatTime(b.scheduledReleaseAt) }}.</span>
            </div>
          }

          <div class="progress-block">
            <div class="progress-labels">
              <span>Coverage Radius</span>
              <span>{{ currentRadius() }} m / {{ b.maxSearchRadiusMeters }} m</span>
            </div>
            <div class="progress-track">
              <div class="progress-fill" [style.width.%]="radiusPercent()"></div>
            </div>
          </div>

          <dl class="facts">
            <div>
              <dt>Equipment Category</dt>
              <dd>{{ b.mheTypeName }}</dd>
            </div>
            <div>
              <dt>Pickup</dt>
              <dd>{{ b.pickup.label }}</dd>
            </div>
            <div>
              <dt>Destination</dt>
              <dd>{{ b.drop.label }}</dd>
            </div>
            <div>
              <dt>Eligible Drivers Notified</dt>
              <dd class="mono">{{ notifiedCount() }}</dd>
            </div>
            <div>
              <dt>Dispatch Attempt</dt>
              <dd class="mono">#{{ b.dispatchAttemptNumber }}</dd>
            </div>
          </dl>

          @if (errorMsg()) {
            <div class="error-banner" role="alert">{{ errorMsg() }}</div>
          }

          <div class="actions">
            @if (b.status === 'DRIVER_NOT_FOUND' || b.status === 'EXPIRED') {
              <button type="button" class="btn btn-primary" (click)="retryDispatch()" [disabled]="busy()">
                Retry Driver Search
              </button>
            }
            @if (b.status === 'CREATED' || b.status === 'SEARCHING_FOR_DRIVER' || b.status === 'DRIVER_NOT_FOUND') {
              <button type="button" class="btn btn-danger" (click)="cancelBooking()" [disabled]="busy()">
                Cancel Request
              </button>
            }
            <a routerLink="/" class="btn btn-secondary">Back to Booking Home</a>
          </div>
        </aside>
      </div>
      } @else {
      <div class="cat-card state-panel">{{ errorMsg() || 'Booking not found.' }}</div>
      }
    }
  `,
  styles: [`
    .dispatch-layout {
      display: grid;
      grid-template-columns: 1fr;
      gap: 18px;
    }

    @media (min-width: 1024px) {
      .dispatch-layout {
        grid-template-columns: 7fr 5fr;
        align-items: start;
      }
    }

    .map-card, .side-card {
      padding: 18px;
    }

    .map-head {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 12px;
      margin-bottom: 14px;
      flex-wrap: wrap;

      h1 {
        margin: 4px 0 0;
        font-size: 20px;
      }
    }

    .ref-code {
      font-family: var(--font-mono);
      font-size: 13px;
      font-weight: 700;
      color: var(--ink-muted);
    }

    .map-wrap {
      height: 380px;
    }

    .side-card {
      display: flex;
      flex-direction: column;
      gap: 14px;

      h2 {
        margin: 0;
        font-size: 18px;
      }
    }

    .sub-note {
      margin: 0;
      font-size: 13px;
      color: var(--ink-secondary);
    }

    .radar-banner {
      display: flex;
      align-items: center;
      gap: 14px;
      padding: 14px;
      border-radius: var(--radius-sm);
      background: var(--accent-primary-soft);
      border: 1px solid #e2bc54;
    }

    .pulse-ring {
      width: 24px;
      height: 24px;
      border-radius: 999px;
      border: 3px solid var(--accent-primary);
      animation: cat-pulse 1.5s infinite ease-out;
      flex-shrink: 0;
    }

    @keyframes cat-pulse {
      0% { transform: scale(0.8); opacity: 1; }
      100% { transform: scale(1.35); opacity: 0.25; }
    }

    .radar-title {
      font-weight: 700;
      font-size: 15px;
    }

    .radar-meta {
      font-size: 13px;
      color: var(--ink-secondary);
    }

    .info-box {
      display: flex;
      flex-direction: column;
      gap: 4px;
      padding: 12px;
      background: var(--status-info-bg);
      color: var(--status-info);
      border: 1px solid #bfd3f8;
      border-radius: var(--radius-sm);
      font-size: 13px;
    }

    .progress-block {
      display: flex;
      flex-direction: column;
      gap: 6px;
    }

    .progress-labels {
      display: flex;
      justify-content: space-between;
      font-size: 13px;
      font-weight: 600;
    }

    .progress-track {
      height: 10px;
      border-radius: 999px;
      background: var(--bg-muted);
      border: 1px solid var(--border-hairline);
      overflow: hidden;
    }

    .progress-fill {
      height: 100%;
      background: var(--accent-primary);
      transition: width 300ms ease;
    }

    .facts {
      margin: 0;
      display: grid;
      grid-template-columns: 1fr;
      gap: 10px;

      > div {
        display: flex;
        justify-content: space-between;
        gap: 12px;
        padding-bottom: 8px;
        border-bottom: 1px solid var(--border-hairline);
      }

      dt {
        font-size: 13px;
        color: var(--ink-muted);
      }

      dd {
        margin: 0;
        font-weight: 600;
        font-size: 14px;
        text-align: right;
      }

      .mono {
        font-family: var(--font-mono);
      }
    }

    .actions {
      display: flex;
      flex-direction: column;
      gap: 8px;
    }

    .error-banner {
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
  private countdownTimer: ReturnType<typeof setInterval> | null = null;

  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly errorMsg = signal<string | null>(null);
  readonly booking = signal<BookingResponse | null>(null);
  readonly currentRadius = signal(100);
  readonly notifiedCount = signal(0);
  readonly nextExpansionUtc = signal<string | null>(null);
  readonly secondsToNextExpansion = signal(13);

  readonly radiusPercent = computed(() => {
    const b = this.booking();
    if (!b || b.maxSearchRadiusMeters <= 0) return 0;
    return Math.min(100, Math.round((this.currentRadius() / b.maxSearchRadiusMeters) * 100));
  });

  ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id');
    if (!id) {
      this.loading.set(false);
      this.errorMsg.set('Missing booking identifier.');
      return;
    }

    this.loadBooking(id);
    void this.signalr.subscribeBooking(id);

    this.subs.add(
      this.signalr.searchProgress$.subscribe((p) => {
        if (p.bookingId !== id) return;
        this.currentRadius.set(p.currentSearchRadiusMeters);
        this.notifiedCount.set(p.eligibleDriversNotifiedCount);
        this.nextExpansionUtc.set(p.nextExpansionAtUtc ?? null);
        this.updateCountdownDisplay();
      })
    );

    this.subs.add(
      this.signalr.bookingAccepted$.subscribe((accepted) => {
        if (accepted.bookingId !== id) return;
        void this.router.navigate(['/bookings', id, 'track']);
      })
    );

    this.subs.add(
      this.signalr.noDriverFound$.subscribe((ev) => {
        if (ev.bookingId !== id) return;
        this.loadBooking(id);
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

    let pollTick = 0;
    this.countdownTimer = setInterval(() => {
      this.updateCountdownDisplay();
      pollTick++;
      const b = this.booking();
      if (pollTick % 5 === 0 && b && (b.status === 'SEARCHING_FOR_DRIVER' || b.status === 'CREATED') && this.signalr.connectionState() !== 'connected') {
        this.loadBooking(id);
      }
    }, 1000);
  }

  ngOnDestroy(): void {
    this.subs.unsubscribe();
    if (this.countdownTimer) clearInterval(this.countdownTimer);
    const id = this.booking()?.bookingId;
    if (id) void this.signalr.unsubscribeBooking(id);
  }

  loadBooking(id: string): void {
    this.api.getBooking(id).subscribe({
      next: (b) => {
        this.loading.set(false);
        this.booking.set(b);
        this.currentRadius.set(b.currentSearchRadiusMeters || 100);
        this.notifiedCount.set(b.eligibleDriversNotifiedCount);
        this.nextExpansionUtc.set(b.nextRadiusExpansionAt ?? null);
        this.updateCountdownDisplay();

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
        this.nextExpansionUtc.set(updated.nextRadiusExpansionAt ?? null);
      },
      error: (err) => {
        this.busy.set(false);
        this.errorMsg.set(err?.error?.detail || 'Unable to retry dispatch.');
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
      case 'SEARCHING_FOR_DRIVER': return 'Broadcasting to Eligible Operators';
      case 'DRIVER_NOT_FOUND': return 'No Operator Accepted Within Radius';
      case 'CREATED': return 'Scheduled Request Queued';
      case 'CANCELLED': return 'Booking Cancelled';
      default: return 'Dispatch Update';
    }
  }

  formatTime(iso?: string | null): string {
    return iso ? new Date(iso).toLocaleString() : '-';
  }

  private updateCountdownDisplay(): void {
    const targetIso = this.nextExpansionUtc();
    if (!targetIso) {
      this.secondsToNextExpansion.set(0);
      return;
    }
    const diff = Math.max(0, Math.ceil((new Date(targetIso).getTime() - Date.now()) / 1000));
    this.secondsToNextExpansion.set(diff);
  }
}
