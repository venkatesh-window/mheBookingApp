import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink, RouterOutlet } from '@angular/router';
import { DriverPortalApiService } from './core/api/driver-portal-api.service';
import { DriverContextStore, OpenMheAssetSummary } from './core/auth/driver-context.store';
import { DriverSignalRService } from './core/realtime/driver-signalr.service';
import { DriverIconComponent } from './shared/components/driver-icon.component';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [RouterOutlet, RouterLink, FormsModule, DriverIconComponent],
  template: `
    <div class="shell">
      <header class="topbar">
        <div class="topbar-inner">
          <a routerLink="/" class="brand">
            <span class="brand-mark">
              <app-driver-icon name="forklift" [size]="20" />
            </span>
            <span class="brand-text">
              <strong>Caterpillar MHE Dispatch</strong>
              <small>Driver Operator Terminal</small>
            </span>
          </a>

          <div class="context-meta">
            @if (!store.authRequired() && store.checkedInEquipment(); as eq) {
              <span class="meta-pill">{{ eq.factoryName }}</span>
              <span class="meta-pill accent">MHE #{{ eq.mheNumber }} · {{ eq.mheTypeName }}</span>
              @if (store.profile(); as p) {
                <span class="meta-pill">{{ p.availabilityStatus }}</span>
              }
              <button type="button" class="clear-btn" (click)="changeEquipment()">Change MHE</button>
            } @else if (store.profile()) {
              <span class="meta-pill">{{ store.profile()!.factoryName }}</span>
              <span class="meta-pill accent">{{ store.profile()!.driverCode }} · {{ store.profile()!.availabilityStatus }}</span>
            } @else if (!store.authRequired()) {
              <span class="meta-pill">Select MHE Equipment</span>
            } @else if (store.isProvisioned()) {
              <span class="meta-pill">Device Context Loaded</span>
            } @else {
              <span class="meta-pill warn">Device Context Unprovisioned</span>
            }

            @if (store.authRequired() && store.isProvisioned()) {
              <button type="button" class="clear-btn" (click)="store.clear()">Switch Device Token</button>
            }
          </div>
        </div>
      </header>

      <main class="main-wrap">
        @if (store.error(); as ctxError) {
          <div class="context-alert" role="alert">
            <app-driver-icon name="alert" [size]="18" />
            <span>{{ ctxError }}</span>
          </div>
        }

        @if (store.authRequired() && !store.isProvisioned()) {
          <section class="cat-card provisioning-panel" aria-label="Provisioned driver device setup">
            <div class="prov-header">
              <app-driver-icon name="shield" [size]="22" />
              <div>
                <h1>Driver Device Context Required</h1>
                <p>
                  This operator terminal uses factory-provisioned cryptographically signed device context tokens
                  instead of a username/password login screen.
                </p>
              </div>
            </div>

            <form class="prov-form" (ngSubmit)="applyToken()">
              <label for="driverTokenInput">Provisioned Driver Context Token</label>
              <textarea
                id="driverTokenInput"
                name="driverTokenInput"
                rows="3"
                placeholder="Paste signed driver context token issued by /api/v1/admin/provisioning/contexts..."
                [(ngModel)]="tokenDraft"
                required
              ></textarea>
              <div class="prov-actions">
                <button type="submit" class="btn btn-primary" [disabled]="!tokenDraft.trim()">
                  Activate Provisioned Terminal
                </button>
              </div>
            </form>
          </section>
        } @else if (!store.authRequired() && !store.hasActiveShiftSelection()) {
          <section class="cat-card setup-panel" aria-label="Select MHE Equipment">
            <div class="setup-head">
              <div>
                <h1>Select MHE Equipment</h1>
                <p>Choose your MHE number to automatically load its factory, equipment type, and configuration.</p>
              </div>
              <button type="button" class="btn btn-secondary btn-compact" (click)="loadCatalog()" [disabled]="loadingCatalog()">
                Refresh
              </button>
            </div>

            @if (checkInError()) {
              <div class="context-alert" role="alert">
                <app-driver-icon name="alert" [size]="18" />
                <span>{{ checkInError() }}</span>
              </div>
            }

            @if (loadingCatalog()) {
              <p class="muted">Loading plant MHE fleet...</p>
            } @else if (store.availableMheAssets().length === 0) {
              <div class="empty-catalog">
                <p class="muted">No active MHE equipment records found in backend yet.</p>
              </div>
            } @else {
              <div class="step-block">
                <div class="mhe-head-row">
                  <label class="step-label" for="mheNumberSelect">
                    Select MHE Number ({{ filteredAssets().length }} / {{ store.availableMheAssets().length }} units)
                  </label>
                  <input
                    type="search"
                    class="search-input"
                    placeholder="Filter MHE # (e.g. 8784 or WK15661)"
                    [ngModel]="assetSearch()"
                    (ngModelChange)="assetSearch.set($event)" />
                </div>

                <select
                  id="mheNumberSelect"
                  class="mhe-select"
                  [ngModel]="draftAssetId()"
                  (ngModelChange)="selectAssetById($event)">
                  <option value="" disabled>Select MHE Number...</option>
                  @for (asset of filteredAssets(); track asset.id) {
                    <option [value]="asset.id">
                      {{ asset.assetNumber }}{{ asset.currentBookingId ? ' (IN USE)' : '' }}
                    </option>
                  }
                </select>
              </div>

              @if (selectedAsset(); as asset) {
                <div class="config-card" aria-label="Fetched MHE Configuration">
                  <div class="config-head">
                    <div>
                      <span class="step-label">Fetched Equipment Configuration</span>
                      <div class="config-title">#{{ asset.assetNumber }}</div>
                    </div>
                    <span class="meta-pill accent">{{ assetFactoryName(asset) }} · {{ asset.mheTypeName }}</span>
                  </div>

                  <dl class="config-grid">
                    <div>
                      <dt>Factory</dt>
                      <dd>{{ assetFactoryName(asset) }}</dd>
                    </div>
                    <div>
                      <dt>MHE Type</dt>
                      <dd>{{ asset.mheTypeName }}</dd>
                    </div>
                    <div>
                      <dt>Capacity</dt>
                      <dd>{{ asset.attributes?.capacityName || (asset.capacityKg ? asset.capacityKg + ' kg' : '-') }}</dd>
                    </div>
                    <div>
                      <dt>Make / Model</dt>
                      <dd>{{ formatMakeModel(asset) }}</dd>
                    </div>
                    <div>
                      <dt>Moving Type</dt>
                      <dd>{{ asset.attributes?.movingType || '-' }}{{ asset.attributes?.yearMf ? ' · ' + asset.attributes?.yearMf : '' }}</dd>
                    </div>
                    <div>
                      <dt>Bay / VSM</dt>
                      <dd>{{ asset.attributes?.bay || '-' }}{{ asset.attributes?.vsm ? ' (' + asset.attributes?.vsm + ')' : '' }}</dd>
                    </div>
                    <div>
                      <dt>Assigned Operator</dt>
                      <dd>{{ asset.attributes?.assignedTo || ('Operator ' + asset.assetNumber) }}</dd>
                    </div>
                    <div>
                      <dt>Supervisor</dt>
                      <dd>{{ asset.attributes?.supervisor || '-' }}</dd>
                    </div>
                    <div>
                      <dt>Device IMEI</dt>
                      <dd class="mono">{{ asset.attributes?.deviceImei || '-' }}</dd>
                    </div>
                    <div>
                      <dt>Shift Window</dt>
                      <dd>{{ asset.attributes?.inTime && asset.attributes?.outTime ? (asset.attributes?.inTime + ' – ' + asset.attributes?.outTime) : '-' }}</dd>
                    </div>
                  </dl>
                </div>
              }

              <div class="setup-footer">
                <div class="summary-txt">
                  @if (selectedAsset(); as sum) {
                    <span>Ready: <strong>#{{ sum.assetNumber }}</strong> · <strong>{{ assetFactoryName(sum) }}</strong> · <strong>{{ sum.mheTypeName }}</strong></span>
                  } @else {
                    <span class="muted">Select an MHE Number above to load factory and configuration details.</span>
                  }
                </div>
                <button
                  type="button"
                  class="btn btn-primary proceed-btn"
                  [disabled]="!draftAssetId() || checkingIn()"
                  (click)="proceedNext()">
                  {{ checkingIn() ? 'Starting Shift...' : 'Proceed / Next ->' }}
                </button>
              </div>
            }
          </section>
        } @else {
          <router-outlet />
        }
      </main>
    </div>
  `,
  styles: [`
    .shell { min-height: 100vh; display: flex; flex-direction: column; }
    .topbar { background: var(--bg-header); color: var(--ink-inverse); border-bottom: 3px solid var(--accent-primary); }
    .topbar-inner { max-width: 1280px; margin: 0 auto; padding: 12px 16px; display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 12px; }
    .brand { display: inline-flex; align-items: center; gap: 10px; color: inherit; text-decoration: none; }
    .brand-mark { width: 38px; height: 38px; border-radius: var(--radius-sm); background: var(--accent-primary); color: var(--ink-on-accent); display: grid; place-items: center; }
    .brand-text { display: grid; line-height: 1.2; strong { font-size: 16px; } small { font-size: 12px; color: #c7d0db; } }
    .context-meta { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
    .meta-pill { padding: 4px 10px; border-radius: 999px; background: var(--bg-header-elevated); border: 1px solid #334254; font-size: 12px; font-weight: 600; color: var(--ink-inverse); &.accent { border-color: var(--accent-primary); color: var(--accent-primary); } &.warn { border-color: #c28b00; color: #ffd670; } }
    .clear-btn { background: transparent; border: 1px solid #48586c; color: var(--ink-inverse); border-radius: var(--radius-sm); padding: 5px 10px; font-size: 12px; cursor: pointer; }
    .main-wrap { flex: 1; width: 100%; max-width: 1280px; margin: 0 auto; padding: 16px; display: grid; gap: 16px; align-content: start; }
    .context-alert { display: flex; align-items: center; gap: 10px; padding: 12px 14px; border-radius: var(--radius-md); background: var(--status-danger-bg); border: 1px solid #f3c1bd; color: var(--status-danger); font-size: 14px; }
    .provisioning-panel, .setup-panel { max-width: 780px; width: 100%; margin: 16px auto; padding: 20px; display: grid; gap: 18px; }
    .prov-header, .setup-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; h1 { margin: 0 0 6px; font-size: 20px; } p { margin: 0; font-size: 14px; color: var(--ink-secondary); } }
    .prov-form, .step-block { display: grid; gap: 10px; }
    .prov-form label, .step-label { font-size: 12px; font-weight: 800; text-transform: uppercase; letter-spacing: 0.04em; color: var(--ink-secondary); }
    .prov-form textarea { width: 100%; padding: 10px 12px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); font-family: var(--font-mono); font-size: 12px; }
    .prov-actions { display: flex; justify-content: flex-end; }
    .mhe-head-row { display: flex; justify-content: space-between; align-items: center; gap: 10px; flex-wrap: wrap; }
    .search-input, .mhe-select { width: 100%; padding: 10px 12px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); background: var(--bg-surface); font-size: 14px; color: var(--ink-primary); }
    .search-input { width: auto; min-width: 230px; padding: 7px 10px; font-size: 13px; }
    .mhe-select { font-weight: 700; min-height: 46px; }
    .config-card { padding: 16px; border-radius: var(--radius-sm); background: #fffcf2; border: 1px solid #e2bc54; display: grid; gap: 12px; }
    .config-head { display: flex; justify-content: space-between; align-items: center; gap: 10px; flex-wrap: wrap; }
    .config-title { font-family: var(--font-mono); font-size: 20px; font-weight: 800; color: var(--ink-primary); }
    .config-grid { margin: 0; display: grid; grid-template-columns: repeat(auto-fit, minmax(210px, 1fr)); gap: 10px 16px; }
    .config-grid dt { font-size: 11px; text-transform: uppercase; color: var(--ink-muted); font-weight: 700; }
    .config-grid dd { margin: 2px 0 0; font-size: 13px; font-weight: 600; color: var(--ink-primary); overflow-wrap: anywhere; }
    .mono { font-family: var(--font-mono); }
    .setup-footer { padding-top: 12px; border-top: 1px solid var(--border-hairline); display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; }
    .summary-txt { font-size: 14px; }
    .proceed-btn { min-width: 180px; }
    .muted { color: var(--ink-muted); font-size: 13px; margin: 0; }
  `]
})
export class AppComponent implements OnInit {
  private readonly api = inject(DriverPortalApiService);
  private readonly signalR = inject(DriverSignalRService);
  readonly store = inject(DriverContextStore);
  readonly title = signal('Caterpillar MHE Driver Portal');

  readonly loadingCatalog = signal(false);
  readonly checkingIn = signal(false);
  readonly checkInError = signal<string | null>(null);
  readonly draftAssetId = signal('');
  readonly assetSearch = signal('');
  tokenDraft = '';

  readonly filteredAssets = computed(() => {
    const q = this.assetSearch().trim().toLowerCase();
    return this.store.availableMheAssets().filter((a) => {
      if (!q) return true;
      return (
        a.assetNumber.toLowerCase().includes(q)
        || a.mheTypeName.toLowerCase().includes(q)
        || (a.factoryName ?? '').toLowerCase().includes(q)
        || (a.attributes?.assignedTo ?? '').toLowerCase().includes(q)
      );
    });
  });

  readonly selectedAsset = computed(() => {
    const aid = this.draftAssetId();
    if (!aid) return null;
    return this.store.availableMheAssets().find((a) => a.id === aid) ?? null;
  });

  ngOnInit(): void {
    if (!this.store.authRequired()) {
      this.loadCatalog();
    }
  }

  loadCatalog(): void {
    this.loadingCatalog.set(true);
    this.checkInError.set(null);
    this.api.getOpenBootstrap().subscribe({
      next: (boot) => {
        this.store.setOpenCatalog(boot.factories, boot.drivers, boot.mheTypes ?? [], boot.mheAssets ?? []);
        const current = this.draftAssetId();
        if (current && !(boot.mheAssets ?? []).some((a) => a.id === current)) {
          this.draftAssetId.set('');
        }
        this.loadingCatalog.set(false);
      },
      error: () => {
        this.loadingCatalog.set(false);
        this.checkInError.set('Unable to load factory and MHE catalog from backend.');
      }
    });
  }

  selectAssetById(assetId: string): void {
    this.draftAssetId.set(assetId);
    this.checkInError.set(null);
  }

  assetFactoryName(asset: OpenMheAssetSummary): string {
    if (asset.factoryName) return asset.factoryName;
    return this.store.availableFactories().find((f) => f.id === asset.factoryId)?.name ?? 'Factory';
  }

  formatMakeModel(asset: OpenMheAssetSummary): string {
    const parts = [asset.attributes?.make, asset.attributes?.machineModel]
      .map((x) => (x ?? '').trim())
      .filter((x) => x.length > 0);
    return parts.length > 0 ? parts.join(' ') : '-';
  }

  proceedNext(): void {
    const asset = this.selectedAsset();
    if (!asset) return;

    this.checkingIn.set(true);
    this.checkInError.set(null);
    this.api.openDriverCheckIn({
      factoryId: asset.factoryId,
      mheAssetId: asset.id,
      mheTypeId: asset.mheTypeId
    }).subscribe({
      next: (res) => {
        this.checkingIn.set(false);
        this.store.completeOpenCheckIn(res);
        void this.signalR.disconnect();
      },
      error: (err) => {
        this.checkingIn.set(false);
        this.checkInError.set(err?.error?.detail || err?.error?.message || 'Unable to check in selected MHE equipment.');
      }
    });
  }

  async changeEquipment(): Promise<void> {
    this.store.clearOpenCheckIn();
    await this.signalR.disconnect();
    this.draftAssetId.set('');
    this.assetSearch.set('');
    this.loadCatalog();
  }

  applyToken(): void {
    const trimmed = this.tokenDraft.trim();
    if (!trimmed) return;
    this.store.setProvisionedToken(trimmed);
    this.tokenDraft = '';
  }
}
