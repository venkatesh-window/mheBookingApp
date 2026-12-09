import { CommonModule, DecimalPipe } from '@angular/common';
import { Component, OnDestroy, OnInit, effect, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { AdminApiService } from '../../core/api/admin-api.service';
import { AdminAuthStore } from '../../core/auth/admin-auth.store';
import {
  AdminDashboardSummary,
  LiveOperationsMap,
  OperationalAlert,
  SystemHealthMetrics
} from '../../core/models/admin.models';
import { AdminSignalRService } from '../../core/realtime/admin-signalr.service';
import { OperationsMapComponent } from '../../shared/components/operations-map.component';

@Component({
  selector: 'app-dashboard-overview',
  standalone: true,
  imports: [CommonModule, DecimalPipe, RouterLink, OperationsMapComponent],
  template: `
    <div class="dash-stack">
      <div class="dash-top">
        <div>
          <h1>{{ summary()?.factoryName || 'Factory Operations Overview' }}</h1>
          <p class="sub">Real-time MHE Dispatch, Fleet Utilization &amp; Kalman/HMM Floor Telemetry</p>
        </div>
        <div class="top-actions">
          <span class="status-pill" [class.ok]="signalr.connectionState() === 'connected'" [class.warn]="signalr.connectionState() !== 'connected'">
            Hub: {{ signalr.connectionState() }}
          </span>
          <button type="button" class="btn btn-secondary" (click)="refreshAll()">Refresh Live Snapshot</button>
        </div>
      </div>

      @if (liveAlertToast(); as toast) {
        <div class="cat-card toast-banner" role="alert">
          <strong>Live Operational Alert ({{ toast.severity }}):</strong>
          <span>{{ toast.title }} — {{ toast.message }}</span>
          <a routerLink="/alerts" class="btn btn-secondary">Inspect Alert Queue</a>
        </div>
      }

      @if (!summary() && !store.activeFactoryId()) {
        <section class="cat-card panel">
          <h2>No Factory Configured Yet</h2>
          <p class="sub">Your database is currently empty. Create your first factory and add MHE equipment, roads, and drivers in Fleet &amp; Roads.</p>
          <div>
            <a routerLink="/fleet" class="btn btn-primary">Go to Fleet &amp; Roads -> Create Factory</a>
          </div>
        </section>
      }

      @if (summary(); as s) {
        <section class="kpi-grid">
          <div class="cat-card kpi-box">
            <span class="kpi-label">Active Bookings / 24h Total</span>
            <strong class="kpi-val">{{ s.activeBookings }} / {{ s.totalBookings24h }}</strong>
            <span class="kpi-meta">{{ s.searchingBookings }} searching · {{ s.completedBookings24h }} completed</span>
          </div>
          <div class="cat-card kpi-box">
            <span class="kpi-label">Operational MHE Fleet</span>
            <strong class="kpi-val">{{ s.allocatedOrInUseMheUnits }} / {{ s.operationalMheUnits }}</strong>
            <span class="kpi-meta">{{ s.liveFleetUtilizationPercent | number:'1.0-1' }}% live util · {{ s.availableMheUnits }} free</span>
          </div>
          <div class="cat-card kpi-box">
            <span class="kpi-label">Drivers Online / On Trip</span>
            <strong class="kpi-val">{{ s.onlineDrivers }} / {{ s.totalDrivers }}</strong>
            <span class="kpi-meta">{{ s.onTripDrivers }} currently executing trips</span>
          </div>
          <div class="cat-card kpi-box">
            <span class="kpi-label">Open Operational Alerts</span>
            <strong class="kpi-val" [class.danger-txt]="s.criticalOpenAlertsCount > 0">{{ s.openAlertsCount }}</strong>
            <span class="kpi-meta">{{ s.criticalOpenAlertsCount }} critical · {{ s.routeDeviations24h }} deviations</span>
          </div>
        </section>
      }

      <div class="ops-split">
        <section class="cat-card panel">
          <div class="panel-head">
            <h2>Live Factory Floor Map</h2>
            <span class="mono">{{ mapSnapshot()?.activeBookings?.length ?? 0 }} active jobs</span>
          </div>
          <app-operations-map [snapshot]="mapSnapshot()" />
        </section>

        <section class="cat-card panel">
          <div class="panel-head">
            <h2>Active MHE Operators (Processed GPS)</h2>
            @if (health(); as h) {
              <span class="status-pill ok">DB {{ h.databaseProbeLatencyMs }}ms</span>
            }
          </div>
          @if (mapSnapshot()?.activeOperators?.length) {
            <div class="op-list">
              @for (op of mapSnapshot()!.activeOperators; track op.driverId) {
                <div class="op-row">
                  <div>
                    <strong>{{ op.driverName }} ({{ op.driverCode }})</strong>
                    <div class="op-sub mono">
                      MHE: {{ op.mheAssetNumber || '-' }} · Job: {{ op.activeBookingReference || 'IDLE' }}
                    </div>
                    <div class="op-sub mono">
                      {{ op.processingMode || 'RAW' }}
                      @if (op.mapMatchConfidence != null) {
                        · {{ (op.mapMatchConfidence * 100) | number:'1.0-0' }}% conf
                      }
                    </div>
                  </div>
                  <span class="status-pill" [class.ok]="op.isOnline && !op.isGpsStale" [class.warn]="op.isGpsStale">
                    {{ op.availabilityStatus }}
                  </span>
                </div>
              }
            </div>
          } @else {
            <p class="sub">No active drivers registered for this factory.</p>
          }

          @if (health(); as h) {
            <div class="health-bar">
              <span>Status: <strong>{{ h.serviceStatus }}</strong></span>
              <span>Sessions: <strong>{{ h.activeTrackingSessions }}</strong></span>
              <span>PostGIS: <strong>{{ h.postGisAvailable ? 'Enabled' : 'AppFallback' }}</strong></span>
              <span>Redis: <strong>{{ h.redisEnabled ? 'Enabled' : 'Off' }}</strong></span>
            </div>
          }
        </section>
      </div>
    </div>
  `,
  styles: [`
    .dash-stack { display: grid; gap: 16px; }
    .dash-top { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; }
    .dash-top h1 { margin: 0; font-size: 22px; }
    .sub { margin: 4px 0 0; font-size: 13px; color: var(--ink-muted); }
    .top-actions { display: flex; gap: 10px; align-items: center; }
    .toast-banner { padding: 12px 16px; display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 10px; border-color: #f3c1bd; background: var(--status-danger-bg); color: var(--status-danger); }
    .kpi-grid { display: grid; gap: 12px; grid-template-columns: repeat(auto-fit, minmax(210px, 1fr)); }
    .kpi-box { padding: 14px 16px; display: grid; gap: 4px; }
    .kpi-label { font-size: 11px; text-transform: uppercase; font-weight: 700; color: var(--ink-muted); }
    .kpi-val { font-size: 24px; font-weight: 800; }
    .danger-txt { color: var(--status-danger); }
    .kpi-meta { font-size: 12px; color: var(--ink-secondary); }
    .ops-split { display: grid; gap: 16px; grid-template-columns: 1fr; }
    @media (min-width: 1024px) { .ops-split { grid-template-columns: 1.4fr 1fr; align-items: start; } }
    .panel { padding: 16px; display: grid; gap: 12px; }
    .panel-head { display: flex; justify-content: space-between; align-items: center; }
    .panel-head h2 { margin: 0; font-size: 16px; }
    .op-list { display: grid; gap: 8px; max-height: 330px; overflow-y: auto; }
    .op-row { display: flex; justify-content: space-between; align-items: center; gap: 10px; padding: 10px 12px; border: 1px solid var(--border-hairline); border-radius: var(--radius-sm); background: var(--bg-canvas); }
    .op-sub { font-size: 11px; color: var(--ink-muted); margin-top: 2px; }
    .health-bar { display: flex; flex-wrap: wrap; gap: 12px; padding-top: 8px; border-top: 1px solid var(--border-hairline); font-size: 12px; color: var(--ink-secondary); }
  `]
})
export class DashboardOverviewComponent implements OnInit, OnDestroy {
  private readonly api = inject(AdminApiService);
  readonly store = inject(AdminAuthStore);
  readonly signalr = inject(AdminSignalRService);

  readonly summary = signal<AdminDashboardSummary | null>(null);
  readonly mapSnapshot = signal<LiveOperationsMap | null>(null);
  readonly health = signal<SystemHealthMetrics | null>(null);
  readonly liveAlertToast = signal<OperationalAlert | null>(null);

  private readonly subs = new Subscription();

  constructor() {
    effect(() => {
      const fid = this.store.activeFactoryId();
      if (fid) {
        this.refreshAll();
        void this.signalr.ensureConnected();
      }
    });
  }

  ngOnInit(): void {
    this.refreshAll();
    void this.signalr.ensureConnected();

    this.subs.add(
      this.signalr.alertRaised$.subscribe((alert) => {
        this.liveAlertToast.set(alert);
        this.refreshAll();
      })
    );

    this.subs.add(
      this.signalr.driverLocationUpdated$.subscribe((loc) => {
        const snap = this.mapSnapshot();
        if (!snap) return;
        const updatedOps = snap.activeOperators.map((op) =>
          op.driverId === loc.driverId
            ? {
                ...op,
                latitude: loc.latitude,
                longitude: loc.longitude,
                mapMatchConfidence: loc.mapMatchConfidence ?? op.mapMatchConfidence,
                processingMode: loc.processingMode ?? op.processingMode,
                isGpsStale: loc.isStale,
                lastLocationAtUtc: loc.lastUpdatedAtUtc
              }
            : op
        );
        this.mapSnapshot.set({ ...snap, activeOperators: updatedOps });
      })
    );
  }

  ngOnDestroy(): void {
    this.subs.unsubscribe();
  }

  refreshAll(): void {
    if (!this.store.activeFactoryId() && this.store.isBootstrapSuperAdmin()) return;
    this.api.getDashboard().subscribe({ next: (d) => this.summary.set(d), error: () => undefined });
    this.api.getLiveOperationsMap().subscribe({ next: (m) => this.mapSnapshot.set(m), error: () => undefined });
    this.api.getSystemHealth().subscribe({ next: (h) => this.health.set(h), error: () => undefined });
  }
}
