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
              <button type="button" class="clear-btn" (click)="changeEquipment()">Change Factory / MHE</button>
            } @else if (store.profile()) {
              <span class="meta-pill">{{ store.profile()!.factoryName }}</span>
              <span class="meta-pill accent">{{ store.profile()!.driverCode }} · {{ store.profile()!.availabilityStatus }}</span>
            } @else if (!store.authRequired()) {
              <span class="meta-pill">Select Factory &amp; MHE</span>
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
          <section class="cat-card setup-panel" aria-label="Select Factory and MHE Equipment">
            <div class="setup-head">
              <div>
                <h1>Select Factory &amp; Equipment</h1>
                <p>Choose your factory, equipment type, and MHE asset number, then click Proceed to start shift dispatch.</p>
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
              <p class="muted">Loading factories and MHE inventory...</p>
            } @else if (store.availableFactories().length === 0) {
              <div class="empty-catalog">
                <p>No active factories or MHE records found in backend yet.</p>
              </div>
            } @else {
              <div class="step-block">
                <span class="step-label">1. Select Factory</span>
                <div class="pill-grid">
                  @for (fac of store.availableFactories(); track fac.id) {
                    <button
                      type="button"
                      class="choice-card"
                      [class.is-selected]="draftFactoryId() === fac.id"
                      (click)="chooseFactory(fac.id)">
                      <strong>{{ fac.name }}</strong>
                      <small>{{ factoryAssetCount(fac.id) }} units</small>
                    </button>
                  }
                </div>
              </div>

              @if (factoryMheTypes().length > 0) {
                <div class="step-block">
                  <span class="step-label">2. Filter by MHE Type</span>
                  <div class="type-pills" role="group" aria-label="MHE Type Filter">
                    <button
                      type="button"
                      class="filter-pill"
                      [class.is-active]="!draftMheTypeId()"
                      (click)="chooseMheType('')">
                      All Types ({{ factoryAssetsAll().length }})
                    </button>
                    @for (mt of factoryMheTypes(); track mt.id) {
                      <button
                        type="button"
                        class="filter-pill"
                        [class.is-active]="draftMheTypeId() === mt.id"
                        (click)="chooseMheType(mt.id)">
                        {{ mt.name }}
                      </button>
                    }
                  </div>
                </div>
              }

              <div class="step-block">
                <div class="mhe-head-row">
                  <span class="step-label">3. Select MHE Number ({{ filteredAssets().length }} units)</span>
                  <input
                    type="search"
                    class="search-input"
                    placeholder="Search Equip # (e.g. 8784 or WK15661)"
                    [ngModel]="assetSearch()"
                    (ngModelChange)="assetSearch.set($event)" />
                </div>

                @if (filteredAssets().length === 0) {
                  <p class="muted">No matching MHE numbers in this factory.</p>
                } @else {
                  <div class="asset-grid">
                    @for (asset of filteredAssets(); track asset.id) {
                      <button
                        type="button"
                        class="asset-card"
                        [class.is-selected]="draftAssetId() === asset.id"
                        [class.in-use]="!!asset.currentBookingId"
                        (click)="chooseAsset(asset)">
                        <div class="asset-num">#{{ asset.assetNumber }}</div>
                        <div class="asset-type">{{ asset.mheTypeName }}</div>
                        <span class="asset-state">{{ asset.currentBookingId ? 'IN USE' : asset.availabilityStatus }}</span>
                      </button>
                    }
                  </div>
                }
              </div>

              <div class="setup-footer">
                <div class="summary-txt">
                  @if (selectedSummary(); as sum) {
                    <span>Selected: <strong>{{ sum.factoryName }}</strong> · <strong>{{ sum.mheTypeName }}</strong> · <strong>MHE #{{ sum.assetNumber }}</strong></span>
                  } @else {
                    <span class="muted">Select a Factory and MHE Number above to continue.</span>
                  }
                </div>
                <button
                  type="button"
                  class="btn btn-primary proceed-btn"
                  [disabled]="!draftFactoryId() || !draftAssetId() || checkingIn()"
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
    .meta-pill { padding: 4px 10px; border-radius: 999px; background: var(--bg-header-elevated); border: 1px solid #334254; font-size: 12px; font-weight: 600; &.accent { border-color: var(--accent-primary); color: var(--accent-primary); } &.warn { border-color: #c28b00; color: #ffd670; } }
    .clear-btn { background: transparent; border: 1px solid #48586c; color: var(--ink-inverse); border-radius: var(--radius-sm); padding: 5px 10px; font-size: 12px; cursor: pointer; }
    .main-wrap { flex: 1; width: 100%; max-width: 1280px; margin: 0 auto; padding: 16px; display: grid; gap: 16px; align-content: start; }
    .context-alert { display: flex; align-items: center; gap: 10px; padding: 12px 14px; border-radius: var(--radius-md); background: var(--status-danger-bg); border: 1px solid #f3c1bd; color: var(--status-danger); font-size: 14px; }
    .provisioning-panel, .setup-panel { max-width: 820px; width: 100%; margin: 16px auto; padding: 20px; display: grid; gap: 18px; }
    .prov-header, .setup-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; h1 { margin: 0 0 6px; font-size: 20px; } p { margin: 0; font-size: 14px; color: var(--ink-secondary); } }
    .prov-form { display: grid; gap: 10px; label { font-size: 13px; font-weight: 700; } textarea { width: 100%; padding: 10px 12px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); font-family: var(--font-mono); font-size: 12px; } }
    .prov-actions { display: flex; justify-content: flex-end; }
    .step-block { display: grid; gap: 10px; }
    .step-label { font-size: 12px; font-weight: 800; text-transform: uppercase; letter-spacing: 0.04em; color: var(--ink-secondary); }
    .pill-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 10px; }
    .choice-card { padding: 12px 14px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); background: var(--bg-surface); text-align: left; display: grid; gap: 3px; cursor: pointer; small { color: var(--ink-muted); font-size: 12px; } &.is-selected { border: 2px solid var(--ink-primary); background: #fff8dc; } }
    .type-pills { display: flex; flex-wrap: wrap; gap: 8px; }
    .filter-pill { padding: 7px 12px; border-radius: 999px; border: 1px solid var(--border-strong); background: var(--bg-surface); font-size: 13px; font-weight: 600; cursor: pointer; &.is-active { background: var(--ink-primary); border-color: var(--ink-primary); color: #ffffff; } }
    .mhe-head-row { display: flex; justify-content: space-between; align-items: center; gap: 10px; flex-wrap: wrap; }
    .search-input { padding: 7px 10px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); font-size: 13px; min-width: 210px; }
    .asset-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(165px, 1fr)); gap: 10px; }
    .asset-card { padding: 12px; border-radius: var(--radius-sm); border: 1px solid var(--border-strong); background: var(--bg-surface); display: grid; gap: 4px; text-align: left; cursor: pointer; &.is-selected { border: 2px solid var(--ink-primary); background: #fff8dc; } &.in-use { opacity: 0.6; } }
    .asset-num { font-family: var(--font-mono); font-size: 15px; font-weight: 800; overflow-wrap: anywhere; }
    .asset-type { font-size: 12px; color: var(--ink-secondary); font-weight: 600; }
    .asset-state { font-size: 10px; font-weight: 700; text-transform: uppercase; color: var(--ink-muted); }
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
  readonly draftFactoryId = signal('');
  readonly draftMheTypeId = signal('');
  readonly draftAssetId = signal('');
  readonly assetSearch = signal('');
  tokenDraft = '';

  readonly factoryMheTypes = computed(() => {
    const fid = this.draftFactoryId();
    return this.store.availableMheTypes().filter((t) => t.factoryId === fid);
  });

  readonly factoryAssetsAll = computed(() => {
    const fid = this.draftFactoryId();
    return this.store.availableMheAssets().filter((a) => a.factoryId === fid);
  });

  readonly filteredAssets = computed(() => {
    const fid = this.draftFactoryId();
    const tid = this.draftMheTypeId();
    const q = this.assetSearch().trim().toLowerCase();
    return this.store.availableMheAssets().filter((a) => {
      if (a.factoryId !== fid) return false;
      if (tid && a.mheTypeId !== tid) return false;
      if (q && !a.assetNumber.toLowerCase().includes(q) && !a.mheTypeName.toLowerCase().includes(q)) return false;
      return true;
    });
  });

  readonly selectedSummary = computed(() => {
    const fid = this.draftFactoryId();
    const aid = this.draftAssetId();
    if (!fid || !aid) return null;
    const fac = this.store.availableFactories().find((f) => f.id === fid);
    const asset = this.store.availableMheAssets().find((a) => a.id === aid && a.factoryId === fid);
    if (!fac || !asset) return null;
    return {
      factoryName: fac.name,
      mheTypeName: asset.mheTypeName,
      assetNumber: asset.assetNumber
    };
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
        const currentDraft = this.draftFactoryId();
        if (boot.factories.length > 0 && (!currentDraft || !boot.factories.some((f) => f.id === currentDraft))) {
          const fallback = this.store.selectedFactoryId();
          const validFallback = boot.factories.some((f) => f.id === fallback) ? fallback : boot.factories[0].id;
          this.draftFactoryId.set(validFallback);
        }
        this.loadingCatalog.set(false);
      },
      error: () => {
        this.loadingCatalog.set(false);
        this.checkInError.set('Unable to load factory and MHE catalog from backend.');
      }
    });
  }

  factoryAssetCount(factoryId: string): number {
    return this.store.availableMheAssets().filter((a) => a.factoryId === factoryId).length;
  }

  chooseFactory(factoryId: string): void {
    this.draftFactoryId.set(factoryId);
    this.draftMheTypeId.set('');
    this.draftAssetId.set('');
    this.assetSearch.set('');
    this.checkInError.set(null);
  }

  chooseMheType(mheTypeId: string): void {
    this.draftMheTypeId.set(mheTypeId);
    const current = this.store.availableMheAssets().find((a) => a.id === this.draftAssetId());
    if (current && mheTypeId && current.mheTypeId !== mheTypeId) {
      this.draftAssetId.set('');
    }
  }

  chooseAsset(asset: OpenMheAssetSummary): void {
    this.draftAssetId.set(asset.id);
    this.draftMheTypeId.set(asset.mheTypeId);
    this.checkInError.set(null);
  }

  proceedNext(): void {
    const factoryId = this.draftFactoryId();
    const mheAssetId = this.draftAssetId();
    if (!factoryId || !mheAssetId) return;

    this.checkingIn.set(true);
    this.checkInError.set(null);
    this.api.openDriverCheckIn({
      factoryId,
      mheAssetId,
      mheTypeId: this.draftMheTypeId() || null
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
    const prevFactory = this.store.selectedFactoryId();
    this.store.clearOpenCheckIn();
    await this.signalR.disconnect();
    if (prevFactory) this.draftFactoryId.set(prevFactory);
    this.draftMheTypeId.set('');
    this.draftAssetId.set('');
    this.loadCatalog();
  }

  applyToken(): void {
    const trimmed = this.tokenDraft.trim();
    if (!trimmed) return;
    this.store.setProvisionedToken(trimmed);
    this.tokenDraft = '';
  }
}
