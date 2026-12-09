import { CommonModule, DecimalPipe } from '@angular/common';
import { Component, OnInit, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from '../../core/api/admin-api.service';
import { AdminAuthStore } from '../../core/auth/admin-auth.store';
import {
  AdminDriver,
  AdminFactory,
  AdminMheAsset,
  AdminMheType,
  FactoryDatasetValidationReport,
  FactoryLocation,
  LiveOperationsRoadEdge,
  LiveOperationsRoadNode,
  RoadNetworkValidation
} from '../../core/models/admin.models';

@Component({
  selector: 'app-fleet-management',
  standalone: true,
  imports: [CommonModule, DecimalPipe, FormsModule],
  template: `
    <div class="cat-card page-card">
      <div class="head-bar">
        <div>
          <h1>Fleet, Drivers, Locations &amp; Road Network</h1>
          <p class="sub">Database-backed master operational registry with A* graph cache invalidation</p>
        </div>
        <div class="pill-tabs" role="tablist">
          @for (t of tabs; track t.id) {
            <button type="button" class="pill-tab" [class.is-active]="tab() === t.id" (click)="tab.set(t.id)">
              {{ t.label }}
            </button>
          }
        </div>
      </div>

      @if (notice()) {
        <div class="notice">{{ notice() }}</div>
      }

      @if (tab() === 'FACTORIES') {
        <div class="split-grid">
          <div class="sub-card">
            <h3>Create Factory</h3>
            <div class="inline-form">
              <input class="field-input" placeholder="Code (e.g. CAT_FAC_01)" [(ngModel)]="newFactory.code" />
              <input class="field-input" placeholder="Factory Name" [(ngModel)]="newFactory.name" />
              <input class="field-input" placeholder="Timezone (UTC)" [(ngModel)]="newFactory.timezone" />
              <input class="field-input" type="number" step="0.0001" placeholder="Center Lat" [(ngModel)]="newFactory.centerLatitude" />
              <input class="field-input" type="number" step="0.0001" placeholder="Center Lon" [(ngModel)]="newFactory.centerLongitude" />
              <input class="field-input" type="number" placeholder="Radius (m)" [(ngModel)]="newFactory.geofenceRadiusMeters" />
              <button type="button" class="btn btn-primary" (click)="createFactory()">Create Factory</button>
            </div>
          </div>

          <div class="sub-card">
            <h3>Registered Factories ({{ factories().length }})</h3>
            <table class="data-table">
              <thead><tr><th>Code</th><th>Name</th><th>Center</th><th>Geofence</th><th>Action</th></tr></thead>
              <tbody>
                @for (f of factories(); track f.id) {
                  <tr>
                    <td class="mono">{{ f.code }}</td>
                    <td>{{ f.name }}</td>
                    <td class="mono">{{ f.centerLatitude | number:'1.4-4' }}, {{ f.centerLongitude | number:'1.4-4' }}</td>
                    <td>{{ f.geofenceRadiusMeters }} m</td>
                    <td>
                      <button
                        type="button"
                        class="btn"
                        [class.btn-primary]="store.activeFactoryId() === f.id"
                        [class.btn-secondary]="store.activeFactoryId() !== f.id"
                        (click)="selectFactory(f.id)">
                        {{ store.activeFactoryId() === f.id ? 'Active' : 'Select' }}
                      </button>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </div>
      }

      @if (tab() === 'MHE') {
        <div class="split-grid">
          <div class="sub-card">
            <h3>MHE Types ({{ mheTypes().length }})</h3>
            @if (store.canManageFleetAndRoads()) {
              <div class="inline-form">
                <input class="field-input" placeholder="Code (e.g. FL_5T)" [(ngModel)]="newType.code" />
                <input class="field-input" placeholder="Name" [(ngModel)]="newType.name" />
                <input class="field-input" type="number" placeholder="Speed m/s" [(ngModel)]="newType.defaultSpeedMps" />
                <button type="button" class="btn btn-primary" (click)="createMheType()">Add MHE Type</button>
              </div>
            }
            <table class="data-table">
              <thead><tr><th>Code</th><th>Name</th><th>Capacity</th><th>Speed</th></tr></thead>
              <tbody>
                @for (mt of mheTypes(); track mt.id) {
                  <tr>
                    <td class="mono">{{ mt.code }}</td>
                    <td>{{ mt.name }}</td>
                    <td>{{ mt.minCapacityKg }}-{{ mt.maxCapacityKg }} kg</td>
                    <td>{{ mt.defaultSpeedMps }} m/s</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>

          <div class="sub-card">
            <h3>MHE Inventory Units ({{ mheAssets().length }})</h3>
            @if (store.canManageFleetAndRoads() && mheTypes().length > 0) {
              <div class="inline-form">
                <div class="pill-tabs">
                  @for (mt of mheTypes(); track mt.id) {
                    <button type="button" class="pill-tab" [class.is-active]="newAsset.mheTypeId === mt.id" (click)="newAsset.mheTypeId = mt.id">
                      {{ mt.code }}
                    </button>
                  }
                </div>
                <input class="field-input" placeholder="Asset # (CAT-FL-09)" [(ngModel)]="newAsset.assetNumber" />
                <input class="field-input" type="number" placeholder="Capacity kg" [(ngModel)]="newAsset.capacityKg" />
                <button type="button" class="btn btn-primary" (click)="createMheAsset()">Add MHE Asset</button>
              </div>
            }
            <table class="data-table">
              <thead><tr><th>Asset #</th><th>Type</th><th>Status</th><th>Avail</th><th>Action</th></tr></thead>
              <tbody>
                @for (a of mheAssets(); track a.id) {
                  <tr>
                    <td class="mono">{{ a.assetNumber }}</td>
                    <td>{{ a.mheTypeCode }}</td>
                    <td><span class="status-pill" [class.ok]="a.operationalStatus === 'OPERATIONAL'" [class.warn]="a.operationalStatus !== 'OPERATIONAL'">{{ a.operationalStatus }}</span></td>
                    <td>{{ a.availabilityStatus }}</td>
                    <td>
                      @if (store.canManageFleetAndRoads()) {
                        <button type="button" class="btn btn-secondary" (click)="toggleAssetStatus(a)">
                          {{ a.operationalStatus === 'OPERATIONAL' ? 'Set Maintenance' : 'Set Operational' }}
                        </button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </div>
      }

      @if (tab() === 'DRIVERS') {
        <div class="sub-card">
          <h3>Drivers &amp; Certifications ({{ drivers().length }})</h3>
          @if (store.canManageFleetAndRoads()) {
            <div class="inline-form">
              <input class="field-input" placeholder="Driver Code" [(ngModel)]="newDriver.driverCode" />
              <input class="field-input" placeholder="Display Name" [(ngModel)]="newDriver.displayName" />
              <input class="field-input" placeholder="Badge #" [(ngModel)]="newDriver.badgeNumber" />
              <button type="button" class="btn btn-primary" (click)="createDriver()">Add Driver</button>
            </div>
          }
          <table class="data-table">
            <thead><tr><th>Code</th><th>Name</th><th>Badge</th><th>Status</th><th>Qualified MHEs</th><th>Add Qual</th></tr></thead>
            <tbody>
              @for (d of drivers(); track d.driverId) {
                <tr>
                  <td class="mono">{{ d.driverCode }}</td>
                  <td>{{ d.displayName }}</td>
                  <td>{{ d.badgeNumber }}</td>
                  <td><span class="status-pill" [class.ok]="d.isOnline">{{ d.availabilityStatus }}</span></td>
                  <td class="mono">{{ d.qualifiedMheTypeCodes.join(', ') || '-' }}</td>
                  <td>
                    @if (store.canManageFleetAndRoads() && mheTypes().length > 0) {
                      <button type="button" class="btn btn-secondary" (click)="qualifyFirstType(d.driverId)">
                        Certify {{ mheTypes()[0].code }}
                      </button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }

      @if (tab() === 'ROADS') {
        <div class="sub-card">
          <div class="road-head">
            <h3>Road Network ({{ roadNodes().length }} Nodes · {{ roadEdges().length }} Edges)</h3>
            <div class="btn-group">
              <button type="button" class="btn btn-secondary" (click)="runValidation()">Validate Graph Connectivity</button>
              <button type="button" class="btn btn-primary" (click)="runDatasetReport()">Full Dataset Readiness Audit</button>
            </div>
          </div>

          @if (datasetReport(); as dr) {
            <div class="cat-card report-box">
              <div class="road-head">
                <strong>{{ dr.factoryCode }} Dataset Audit — {{ dr.isReadyForOperations ? 'READY FOR OPERATIONS' : 'BLOCKING ERRORS PRESENT' }}</strong>
                <span class="mono">Errors: {{ dr.errorsCount }} · Warnings: {{ dr.warningsCount }} · Components: {{ dr.connectedComponentCount }}</span>
              </div>
              @if (dr.findings.length === 0) {
                <p class="sub">Zero structural errors or warnings detected across locations, roads, MHE inventory, and drivers.</p>
              } @else {
                <ul class="finding-list">
                  @for (f of dr.findings; track f.code + f.entityCode) {
                    <li [class.err-item]="f.severity === 'ERROR'">
                      <strong>[{{ f.severity }}] {{ f.code }}</strong> ({{ f.entityType }}: {{ f.entityCode }}) — {{ f.message }}
                    </li>
                  }
                </ul>
              }
            </div>
          }

          @if (validation(); as val) {
            <div class="val-banner" [class.val-ok]="val.isHealthy" [class.val-warn]="!val.isHealthy">
              <strong>Graph {{ val.isHealthy ? 'HEALTHY' : 'ISSUES FOUND' }}:</strong>
              <span>Open edges {{ val.openEdges }}/{{ val.totalEdges }}</span>
              <span>Disconnected: {{ val.disconnectedNodeCodes.join(', ') || 'None' }}</span>
              <span>Locations far (&gt;85m): {{ val.locationsFarFromRoadCodes.join(', ') || 'None' }}</span>
            </div>
          }

          <table class="data-table">
            <thead><tr><th>Edge Code</th><th>Length</th><th>Speed</th><th>One-Way</th><th>Status</th><th>Control</th></tr></thead>
            <tbody>
              @for (e of roadEdges(); track e.id) {
                <tr>
                  <td class="mono">{{ e.edgeCode }}</td>
                  <td>{{ e.distanceMeters | number:'1.0-1' }} m</td>
                  <td>{{ e.speedLimitMps }} m/s</td>
                  <td>{{ e.isOneWay ? 'YES' : 'NO' }}</td>
                  <td><span class="status-pill" [class.ok]="e.roadStatus === 'OPEN'" [class.danger]="e.roadStatus !== 'OPEN'">{{ e.roadStatus }}</span></td>
                  <td>
                    @if (store.canManageOperations() || store.canManageFleetAndRoads()) {
                      <button type="button" class="btn btn-secondary" (click)="toggleRoadStatus(e)">
                        {{ e.roadStatus === 'OPEN' ? 'Close Segment' : 'Reopen Segment' }}
                      </button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }

      @if (tab() === 'LOCATIONS') {
        <div class="sub-card">
          <h3>Factory Docks, Bays &amp; Stations ({{ locations().length }})</h3>
          <table class="data-table">
            <thead><tr><th>Code</th><th>Name</th><th>Type</th><th>Zone</th><th>Coords</th></tr></thead>
            <tbody>
              @for (l of locations(); track l.id) {
                <tr>
                  <td class="mono">{{ l.code }}</td>
                  <td>{{ l.name }}</td>
                  <td>{{ l.locationType }}</td>
                  <td>{{ l.zoneName }}</td>
                  <td class="mono">{{ l.latitude | number:'1.5-5' }}, {{ l.longitude | number:'1.5-5' }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </div>
  `,
  styles: [`
    .page-card { padding: 20px; display: grid; gap: 16px; }
    .head-bar { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; }
    .head-bar h1 { margin: 0; font-size: 20px; }
    .sub { margin: 4px 0 0; font-size: 13px; color: var(--ink-muted); }
    .notice { padding: 10px 12px; border-radius: var(--radius-sm); background: var(--status-info-bg); color: var(--status-info); font-size: 13px; font-weight: 600; }
    .split-grid { display: grid; gap: 16px; }
    .sub-card { display: grid; gap: 12px; }
    .sub-card h3 { margin: 0; font-size: 15px; }
    .inline-form { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .inline-form .field-input { width: auto; min-width: 150px; flex: 1 1 150px; }
    .road-head { display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 10px; }
    .val-banner { padding: 10px 14px; border-radius: var(--radius-sm); display: flex; flex-wrap: wrap; gap: 12px; font-size: 12px; }
    .val-ok { background: var(--status-ok-bg); color: var(--status-ok); }
    .val-warn { background: var(--status-warn-bg); color: var(--status-warn); }
    .btn-group { display: flex; gap: 8px; flex-wrap: wrap; }
    .report-box { padding: 12px 14px; background: var(--bg-canvas); display: grid; gap: 8px; }
    .finding-list { margin: 0; padding-left: 18px; display: grid; gap: 4px; font-size: 12px; }
    .err-item { color: var(--status-danger); }
  `]
})
export class FleetManagementComponent implements OnInit {
  private readonly api = inject(AdminApiService);
  readonly store = inject(AdminAuthStore);

  readonly tabs = [
    { id: 'FACTORIES' as const, label: 'Factories' },
    { id: 'MHE' as const, label: 'MHE Fleet' },
    { id: 'DRIVERS' as const, label: 'Drivers' },
    { id: 'ROADS' as const, label: 'Road Network' },
    { id: 'LOCATIONS' as const, label: 'Locations' }
  ];
  readonly tab = signal<'FACTORIES' | 'MHE' | 'DRIVERS' | 'ROADS' | 'LOCATIONS'>('MHE');
  readonly factories = signal<AdminFactory[]>([]);
  readonly mheTypes = signal<AdminMheType[]>([]);
  readonly mheAssets = signal<AdminMheAsset[]>([]);
  readonly drivers = signal<AdminDriver[]>([]);
  readonly roadNodes = signal<LiveOperationsRoadNode[]>([]);
  readonly roadEdges = signal<LiveOperationsRoadEdge[]>([]);
  readonly locations = signal<FactoryLocation[]>([]);
  readonly validation = signal<RoadNetworkValidation | null>(null);
  readonly datasetReport = signal<FactoryDatasetValidationReport | null>(null);
  readonly notice = signal<string | null>(null);

  newFactory = { code: '', name: '', timezone: 'UTC', centerLatitude: 40.6936, centerLongitude: -89.5890, geofenceRadiusMeters: 2500 };
  newType = { code: '', name: '', description: 'Industrial MHE', minCapacityKg: 500, maxCapacityKg: 5000, defaultSpeedMps: 3.5 };
  newAsset = { mheTypeId: '', assetNumber: '', capacityKg: 3000 };
  newDriver = { driverCode: '', displayName: '', badgeNumber: '' };

  constructor() {
    effect(() => {
      const fid = this.store.activeFactoryId();
      if (fid) {
        this.reloadFactoryScoped();
      }
    });
  }

  ngOnInit(): void {
    this.reloadAll();
  }

  reloadAll(): void {
    this.api.listFactories().subscribe({
      next: (list) => {
        this.factories.set(list);
        this.store.setFactories(list);
        if (list.length === 0) {
          this.tab.set('FACTORIES');
        }
      }
    });
    if (this.store.activeFactoryId()) {
      this.reloadFactoryScoped();
    }
  }

  reloadFactoryScoped(): void {
    this.api.listMheTypes().subscribe({
      next: (t) => {
        this.mheTypes.set(t);
        if (t.length > 0 && !this.newAsset.mheTypeId) this.newAsset.mheTypeId = t[0].id;
      }
    });
    this.api.listMheAssets().subscribe({ next: (a) => this.mheAssets.set(a) });
    this.api.listDrivers().subscribe({ next: (d) => this.drivers.set(d) });
    this.api.listLocations().subscribe({ next: (l) => this.locations.set(l) });
    this.api.getRoadNetwork().subscribe({
      next: (r) => {
        this.roadNodes.set(r.nodes);
        this.roadEdges.set(r.edges);
      }
    });
  }

  createFactory(): void {
    this.api.createFactory(this.newFactory).subscribe({
      next: (f) => {
        this.notice.set(`Created factory ${f.code} (${f.name}).`);
        this.newFactory.code = '';
        this.newFactory.name = '';
        this.store.setSelectedFactoryId(f.id);
        this.reloadAll();
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Failed to create factory.')
    });
  }

  selectFactory(factoryId: string): void {
    this.store.setSelectedFactoryId(factoryId);
    this.notice.set('Switched active factory context.');
  }

  createMheType(): void {
    this.api.createMheType(this.newType).subscribe({
      next: (t) => {
        this.notice.set(`Created MHE type ${t.code}.`);
        this.newType.code = '';
        this.newType.name = '';
        this.reloadAll();
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Failed to add MHE type.')
    });
  }

  createMheAsset(): void {
    this.api.createMheAsset(this.newAsset).subscribe({
      next: (a) => {
        this.notice.set(`Created MHE unit ${a.assetNumber}.`);
        this.newAsset.assetNumber = '';
        this.reloadAll();
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Failed to add MHE unit.')
    });
  }

  toggleAssetStatus(a: AdminMheAsset): void {
    const nextStatus = a.operationalStatus === 'OPERATIONAL' ? 'MAINTENANCE' : 'OPERATIONAL';
    this.api.updateMheAssetStatus(a.id, nextStatus).subscribe({
      next: () => {
        this.notice.set(`Updated ${a.assetNumber} to ${nextStatus}.`);
        this.reloadAll();
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Cannot change MHE status.')
    });
  }

  createDriver(): void {
    this.api.createDriver(this.newDriver).subscribe({
      next: (d) => {
        this.notice.set(`Registered driver ${d.driverCode}.`);
        this.newDriver = { driverCode: '', displayName: '', badgeNumber: '' };
        this.reloadAll();
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Failed to create driver.')
    });
  }

  qualifyFirstType(driverId: string): void {
    const first = this.mheTypes()[0];
    if (!first) return;
    this.api.addDriverQualification(driverId, { mheTypeId: first.id, certificationCode: `CERT-${first.code}` }).subscribe({
      next: () => {
        this.notice.set(`Added ${first.code} qualification.`);
        this.reloadAll();
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Qualification failed.')
    });
  }

  toggleRoadStatus(e: LiveOperationsRoadEdge): void {
    const nextStatus = e.roadStatus === 'OPEN' ? 'CLOSED' : 'OPEN';
    this.api.updateRoadEdgeStatus(e.id, nextStatus).subscribe({
      next: () => {
        this.notice.set(`Road ${e.edgeCode} marked ${nextStatus} and A* graph cache invalidated.`);
        this.reloadAll();
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Failed to update road edge.')
    });
  }

  runValidation(): void {
    this.api.validateRoadNetwork().subscribe({
      next: (v) => this.validation.set(v),
      error: (err) => this.notice.set(err?.error?.detail || 'Validation failed.')
    });
  }

  runDatasetReport(): void {
    this.api.getDatasetValidationReport().subscribe({
      next: (r) => this.datasetReport.set(r),
      error: (err) => this.notice.set(err?.error?.detail || 'Dataset readiness audit failed.')
    });
  }
}
