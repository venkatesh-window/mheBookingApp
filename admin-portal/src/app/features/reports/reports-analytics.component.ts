import { CommonModule, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from '../../core/api/admin-api.service';
import { AdminAuthStore } from '../../core/auth/admin-auth.store';
import {
  AdminMheType,
  AnalyticsReport,
  DemandForecastReport,
  DispatchAdvisory,
  OperationalIntelligenceReport
} from '../../core/models/admin.models';

@Component({
  selector: 'app-reports-analytics',
  standalone: true,
  imports: [CommonModule, DecimalPipe, FormsModule],
  template: `
    <div class="rep-stack">
      <div class="pill-tabs">
        <button type="button" class="pill-tab" [class.is-active]="viewTab() === 'SUMMARY'" (click)="viewTab.set('SUMMARY')">
          Executive Summary
        </button>
        <button type="button" class="pill-tab" [class.is-active]="viewTab() === 'INTELLIGENCE'" (click)="openIntelligence()">
          Optimization Intelligence
        </button>
        <button type="button" class="pill-tab" [class.is-active]="viewTab() === 'FORECAST'" (click)="openForecast()">
          Demand Forecast &amp; Backtest
        </button>
      </div>

      @if (notice()) {
        <div class="cat-card formula-box">{{ notice() }}</div>
      }

      <section class="cat-card panel">
        <div class="head-bar">
          <div>
            <h1>Factory Analytics, Utilization &amp; Operational Intelligence</h1>
            <p class="sub">Real-time database aggregations — interval-merged metrics, GPS quality filtering, zero fabricated figures</p>
          </div>
          <div class="range-controls">
            <label><span>From (UTC ISO)</span><input class="field-input mono" [(ngModel)]="fromIso" /></label>
            <label><span>To (UTC ISO)</span><input class="field-input mono" [(ngModel)]="toIso" /></label>
            <button type="button" class="btn btn-secondary" (click)="refreshCurrent()">Run Report</button>
            <button type="button" class="btn btn-primary" (click)="downloadCsv()">Export CSV</button>
          </div>
        </div>

        @if (mheTypes().length > 0 && viewTab() === 'INTELLIGENCE') {
          <div class="pill-tabs">
            <button type="button" class="pill-tab" [class.is-active]="!selectedMheTypeId()" (click)="filterMheType(undefined)">All MHE Categories</button>
            @for (t of mheTypes(); track t.id) {
              <button type="button" class="pill-tab" [class.is-active]="selectedMheTypeId() === t.id" (click)="filterMheType(t.id)">{{ t.code }}</button>
            }
          </div>
        }

        @if (viewTab() === 'SUMMARY' && report(); as r) {
          <div class="formula-box">
            <strong>Utilization Definition:</strong> {{ r.utilizationFormulaDescription }}
          </div>

          <div class="kpi-grid">
            <div class="cat-card kpi"><span class="lbl">Bookings / Completed</span><strong>{{ r.totalBookings }} / {{ r.completedBookings }}</strong><span>{{ r.completionRatePercent | number:'1.1-1' }}% completion</span></div>
            <div class="cat-card kpi"><span class="lbl">Avg Dispatch / Trip Time</span><strong>{{ r.averageDispatchSearchSeconds | number:'1.0-0' }}s / {{ r.averageTripDurationSeconds | number:'1.0-0' }}s</strong><span>Accepted -> Completed</span></div>
            <div class="cat-card kpi"><span class="lbl">Overall MHE Utilization</span><strong>{{ r.overallMheUtilizationPercent | number:'1.1-1' }}%</strong><span>Fleet operating window</span></div>
            <div class="cat-card kpi"><span class="lbl">Deviations / OTP Lockouts</span><strong>{{ r.routeDeviationCount }} / {{ r.otpLockoutCount }}</strong><span>Delay reports: {{ r.delayReportCount }}</span></div>
          </div>
        }
      </section>

      @if (viewTab() === 'SUMMARY' && report(); as r) {
        <section class="cat-card panel">
          <h2>Per-MHE Asset Utilization</h2>
          <table class="data-table">
            <thead><tr><th>Asset #</th><th>Type</th><th>Assigned Time</th><th>Window</th><th>Utilization %</th></tr></thead>
            <tbody>
              @for (a of r.assetUtilization; track a.assetId) {
                <tr>
                  <td class="mono">{{ a.assetNumber }}</td>
                  <td>{{ a.mheTypeCode }}</td>
                  <td>{{ a.assignedOperatingSeconds | number:'1.0-0' }} s</td>
                  <td>{{ a.availableWindowSeconds | number:'1.0-0' }} s</td>
                  <td>
                    <div class="bar-cell">
                      <div class="bar-track"><div class="bar-fill" [style.width.%]="a.utilizationPercent"></div></div>
                      <span class="mono">{{ a.utilizationPercent | number:'1.1-1' }}%</span>
                    </div>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </section>

        <section class="cat-card panel">
          <h2>Operator Performance Summary</h2>
          <table class="data-table">
            <thead><tr><th>Driver Code</th><th>Operator Name</th><th>Completed Trips</th><th>Operating Time</th><th>Deviations</th></tr></thead>
            <tbody>
              @for (d of r.driverPerformance; track d.driverId) {
                <tr>
                  <td class="mono">{{ d.driverCode }}</td>
                  <td>{{ d.displayName }}</td>
                  <td>{{ d.completedTrips }}</td>
                  <td>{{ d.totalAssignedSeconds | number:'1.0-0' }} s</td>
                  <td>{{ d.deviationCount }}</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }

      @if (viewTab() === 'INTELLIGENCE' && intel(); as inReport) {
        <section class="cat-card panel">
          <div class="formula-box">
            <strong>State Breakdown Formula:</strong> {{ inReport.utilizationFormula }}
          </div>
          <div class="kpi-grid">
            <div class="cat-card kpi"><span class="lbl">Fleet Utilization</span><strong>{{ inReport.utilization.fleetUtilizationPercent | number:'1.1-1' }}%</strong><span>{{ inReport.utilization.operationalAssets }} / {{ inReport.utilization.totalAssets }} operational</span></div>
            <div class="cat-card kpi"><span class="lbl">Workload Balance</span><strong>{{ inReport.driverWorkload.balanceClassification }}</strong><span>CV = {{ inReport.driverWorkload.workloadBalanceCv | number:'1.2-2' }} ({{ inReport.driverWorkload.activeDrivers }} drivers)</span></div>
            <div class="cat-card kpi"><span class="lbl">Dispatch Avg / P95</span><strong>{{ inReport.dispatchEfficiency.avgDispatchLatencySeconds | number:'1.0-0' }}s / {{ inReport.dispatchEfficiency.p95DispatchLatencySeconds | number:'1.0-0' }}s</strong><span>No-driver rate: {{ inReport.dispatchEfficiency.noDriverFoundRatePercent | number:'1.1-1' }}%</span></div>
            <div class="cat-card kpi"><span class="lbl">Route Distance Variance</span><strong>{{ inReport.routeAnalytics.distanceVariancePercent | number:'1.1-1' }}%</strong><span>{{ inReport.routeAnalytics.analyzedTrips }} clean trips analyzed</span></div>
          </div>

          <h2>Time-State Fleet Utilization (En-Route vs Loaded vs Idle vs Maintenance)</h2>
          <table class="data-table">
            <thead><tr><th>Asset #</th><th>Status</th><th>En-Route</th><th>Loaded</th><th>Idle</th><th>Maint.</th><th>Utilization</th></tr></thead>
            <tbody>
              @for (a of inReport.utilization.assetDetails; track a.assetId) {
                <tr>
                  <td class="mono">{{ a.assetNumber }} ({{ a.mheTypeCode }})</td>
                  <td>{{ a.currentOperationalStatus }}</td>
                  <td>{{ a.assignedEnRouteSeconds | number:'1.0-0' }} s</td>
                  <td>{{ a.operatingLoadedSeconds | number:'1.0-0' }} s</td>
                  <td>{{ a.idleAvailableSeconds | number:'1.0-0' }} s</td>
                  <td>{{ a.maintenanceUnavailableSeconds | number:'1.0-0' }} s</td>
                  <td>
                    <div class="bar-cell">
                      <div class="bar-track"><div class="bar-fill" [style.width.%]="a.utilizationPercent"></div></div>
                      <span class="mono">{{ a.utilizationPercent | number:'1.1-1' }}%</span>
                    </div>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </section>

        <section class="cat-card panel">
          <h2>Hourly Demand Distribution &amp; Top Pickup Zones</h2>
          <div class="demand-bars">
            @for (hr of inReport.demandPatterns.hourlyDemand; track hr.hourUtc) {
              @if (hr.count > 0) {
                <div class="bar-cell">
                  <span class="mono hour-lbl">{{ hr.hourUtc }}:00</span>
                  <div class="bar-track"><div class="bar-fill" [style.width.%]="hr.utilizationOrSharePercent"></div></div>
                  <span class="mono">{{ hr.count }} ({{ hr.utilizationOrSharePercent | number:'1.0-0' }}%)</span>
                </div>
              }
            }
          </div>
          @if (inReport.demandPatterns.topZones.length > 0) {
            <table class="data-table">
              <thead><tr><th>Zone / Pickup</th><th>Bookings</th><th>Share %</th></tr></thead>
              <tbody>
                @for (z of inReport.demandPatterns.topZones; track z.label) {
                  <tr><td>{{ z.label }}</td><td>{{ z.count }}</td><td class="mono">{{ z.sharePercent | number:'1.1-1' }}%</td></tr>
                }
              </tbody>
            </table>
          }
        </section>

        <section class="cat-card panel">
          <h2>Explainable Optimization &amp; Dispatch Configuration Advisories</h2>
          @for (rec of inReport.recommendations; track rec.recommendationCode) {
            <div class="cat-card rec-card">
              <strong>[{{ rec.severity }}] {{ rec.title }}</strong>
              <p>{{ rec.rationale }}</p>
              <code class="mono">{{ rec.evidenceFormula }}</code>
              <span>Suggested Action: {{ rec.suggestedAction }}</span>
            </div>
          } @empty {
            <p class="sub">No optimization bottlenecks detected in the selected window.</p>
          }

          @for (adv of inReport.dispatchEfficiency.advisories; track adv.advisoryId) {
            <div class="cat-card rec-card advisory">
              <strong>Advisory (Admin Approval Required): {{ adv.title }}</strong>
              <p>{{ adv.rationale }} — <span class="mono">{{ adv.evidenceSummary }}</span></p>
              @if (store.canManageOperations()) {
                <div>
                  <button type="button" class="btn btn-primary" (click)="approveAdvisory(adv)">Approve &amp; Apply Policy</button>
                </div>
              }
            </div>
          }

          <h3>Data Quality &amp; Exclusions Audit</h3>
          <ul class="dq-list">
            <li>Cancelled bookings excluded: <strong>{{ inReport.dataQuality.cancelledBookingsExcluded }}</strong></li>
            <li>Corrupt accuracy GPS samples excluded: <strong>{{ inReport.dataQuality.corruptAccuracyGpsExcluded }}</strong></li>
            <li>Low-confidence HMM samples excluded: <strong>{{ inReport.dataQuality.lowConfidenceMapMatchExcluded }}</strong></li>
            <li>Teleport speed segments excluded: <strong>{{ inReport.dataQuality.teleportGpsSegmentsExcluded }}</strong></li>
            <li>Clean GPS samples analyzed: <strong>{{ inReport.dataQuality.totalCleanGpsSamplesAnalyzed }}</strong></li>
          </ul>
          @for (note of inReport.dataQuality.notes; track note) {
            <div class="sub">{{ note }}</div>
          }
        </section>
      }

      @if (viewTab() === 'FORECAST' && forecast(); as fc) {
        <section class="cat-card panel">
          <h2>Demand Forecasting &amp; Chronological Backtest Evaluation</h2>
          <div class="formula-box">
            <strong>Status: {{ fc.status }}</strong> — {{ fc.statusReason }}
          </div>
          <div class="kpi-grid">
            <div class="cat-card kpi"><span class="lbl">Historical Sample</span><strong>{{ fc.totalHistoricalBookings }} bookings</strong><span>{{ fc.activeDayBuckets }} active day(s) in {{ fc.historyDays }}d</span></div>
            <div class="cat-card kpi"><span class="lbl">{{ fc.baselineModelName }}</span><strong>MAE {{ fc.baselineMae ?? '--' }}</strong><span>RMSE: {{ fc.baselineRmse ?? '--' }}</span></div>
            <div class="cat-card kpi"><span class="lbl">{{ fc.seasonalModelName }}</span><strong>MAE {{ fc.seasonalMae ?? '--' }}</strong><span>RMSE: {{ fc.seasonalRmse ?? '--' }}</span></div>
            <div class="cat-card kpi"><span class="lbl">Train / Holdout Split</span><strong>{{ fc.trainBuckets }} / {{ fc.holdoutBuckets }}</strong><span>80/20 chronological split</span></div>
          </div>

          @if (fc.forecast.length > 0) {
            <table class="data-table">
              <thead><tr><th>Hour (UTC)</th><th>Predicted Bookings</th><th>80% Confidence Interval</th></tr></thead>
              <tbody>
                @for (pt of fc.forecast; track pt.bucketStartUtc) {
                  <tr>
                    <td class="mono">{{ pt.bucketStartUtc | date:'short' }}</td>
                    <td class="mono">{{ pt.predictedBookings | number:'1.2-2' }}</td>
                    <td class="mono">[{{ pt.lowerBound | number:'1.2-2' }}, {{ pt.upperBound | number:'1.2-2' }}]</td>
                  </tr>
                }
              </tbody>
            </table>
          }
        </section>
      }
    </div>
  `,
  styles: [`
    .rep-stack { display: grid; gap: 16px; }
    .panel { padding: 20px; display: grid; gap: 14px; }
    .panel h1, .panel h2, .panel h3 { margin: 0; font-size: 18px; }
    .sub { margin: 4px 0 0; font-size: 13px; color: var(--ink-muted); }
    .head-bar { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 12px; align-items: flex-end; }
    .range-controls { display: flex; flex-wrap: wrap; gap: 8px; align-items: flex-end; }
    .range-controls label { display: grid; gap: 4px; font-size: 11px; font-weight: 700; color: var(--ink-muted); }
    .formula-box { padding: 10px 12px; border-radius: var(--radius-sm); background: var(--bg-canvas); border: 1px solid var(--border-hairline); font-size: 12px; }
    .kpi-grid { display: grid; gap: 12px; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); }
    .kpi { padding: 12px 14px; display: grid; gap: 4px; background: var(--bg-canvas); }
    .lbl { font-size: 11px; text-transform: uppercase; font-weight: 700; color: var(--ink-muted); }
    .kpi strong { font-size: 20px; }
    .kpi span:last-child { font-size: 12px; color: var(--ink-secondary); }
    .bar-cell { display: flex; align-items: center; gap: 8px; }
    .bar-track { flex: 1; height: 8px; background: var(--bg-muted); border-radius: 4px; overflow: hidden; }
    .bar-fill { height: 100%; background: var(--accent-primary); }
    .hour-lbl { width: 52px; font-size: 12px; }
    .demand-bars { display: grid; gap: 6px; }
    .rec-card { padding: 12px 14px; display: grid; gap: 6px; background: var(--bg-canvas); font-size: 13px; }
    .rec-card p { margin: 0; }
    .advisory { border: 1px solid #e2bc54; background: var(--accent-primary-soft); }
    .dq-list { margin: 0; padding-left: 18px; display: grid; gap: 4px; font-size: 13px; }
  `]
})
export class ReportsAnalyticsComponent implements OnInit {
  private readonly api = inject(AdminApiService);
  readonly store = inject(AdminAuthStore);

  readonly viewTab = signal<'SUMMARY' | 'INTELLIGENCE' | 'FORECAST'>('SUMMARY');
  readonly report = signal<AnalyticsReport | null>(null);
  readonly intel = signal<OperationalIntelligenceReport | null>(null);
  readonly forecast = signal<DemandForecastReport | null>(null);
  readonly mheTypes = signal<AdminMheType[]>([]);
  readonly selectedMheTypeId = signal<string | undefined>(undefined);
  readonly notice = signal<string | null>(null);

  fromIso = new Date(Date.now() - 24 * 3600_000).toISOString();
  toIso = new Date().toISOString();

  ngOnInit(): void {
    this.runReport();
    if (typeof this.api.listMheTypes === 'function') {
      this.api.listMheTypes().subscribe({ next: (t) => this.mheTypes.set(t) });
    }
  }

  refreshCurrent(): void {
    if (this.viewTab() === 'SUMMARY') this.runReport();
    else if (this.viewTab() === 'INTELLIGENCE') this.loadIntelligence();
    else this.loadForecast();
  }

  openIntelligence(): void {
    this.viewTab.set('INTELLIGENCE');
    this.loadIntelligence();
  }

  openForecast(): void {
    this.viewTab.set('FORECAST');
    this.loadForecast();
  }

  filterMheType(mheTypeId?: string): void {
    this.selectedMheTypeId.set(mheTypeId);
    this.loadIntelligence();
  }

  runReport(): void {
    this.api.getAnalyticsReport(this.fromIso, this.toIso).subscribe({
      next: (r) => this.report.set(r)
    });
  }

  loadIntelligence(): void {
    if (typeof this.api.getOperationalIntelligence !== 'function') return;
    this.api.getOperationalIntelligence(this.fromIso, this.toIso, this.selectedMheTypeId()).subscribe({
      next: (r) => this.intel.set(r),
      error: (err) => this.notice.set(err?.error?.detail || 'Failed to compute optimization intelligence.')
    });
  }

  loadForecast(): void {
    if (typeof this.api.getDemandForecast !== 'function') return;
    this.api.getDemandForecast(30, 24).subscribe({
      next: (f) => this.forecast.set(f),
      error: (err) => this.notice.set(err?.error?.detail || 'Failed to compute demand forecast.')
    });
  }

  approveAdvisory(adv: DispatchAdvisory): void {
    this.api
      .applyDispatchAdvisory({
        advisoryId: adv.advisoryId,
        initialRadiusMeters: adv.suggestedInitialRadiusMeters,
        expansionIntervalSeconds: adv.suggestedExpansionIntervalSeconds,
        notes: adv.evidenceSummary
      })
      .subscribe({
        next: () => {
          this.notice.set(`Advisory '${adv.title}' applied cleanly and audited.`);
          this.loadIntelligence();
        },
        error: (err) => this.notice.set(err?.error?.detail || 'Failed to apply advisory.')
      });
  }

  downloadCsv(): void {
    this.api.exportAnalyticsCsv(this.fromIso, this.toIso).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = 'mhe-analytics-report.csv';
        a.click();
        URL.revokeObjectURL(url);
      }
    });
  }
}
