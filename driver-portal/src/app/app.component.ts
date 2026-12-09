import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink, RouterOutlet } from '@angular/router';
import { DriverPortalApiService } from './core/api/driver-portal-api.service';
import { DriverContextStore } from './core/auth/driver-context.store';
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
            @if (!store.authRequired() && store.availableDrivers().length > 1) {
              @for (d of store.availableDrivers(); track d.driverId) {
                <button
                  type="button"
                  class="driver-switch-pill"
                  [class.is-active]="store.selectedDriverId() === d.driverId"
                  (click)="selectDriver(d.driverId)">
                  {{ d.driverCode }}
                </button>
              }
            }

            @if (store.profile(); as p) {
              <span class="meta-pill">{{ p.factoryName }}</span>
              <span class="meta-pill accent">{{ p.driverCode }} · {{ p.availabilityStatus }}</span>
            } @else if (!store.authRequired()) {
              <span class="meta-pill">Open Access Mode</span>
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
        } @else {
          <router-outlet />
        }
      </main>
    </div>
  `,
  styles: [`
    .shell {
      min-height: 100vh;
      display: flex;
      flex-direction: column;
    }

    .topbar {
      background: var(--bg-header);
      color: var(--ink-inverse);
      border-bottom: 3px solid var(--accent-primary);
    }

    .topbar-inner {
      max-width: 1280px;
      margin: 0 auto;
      padding: 12px 16px;
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      align-items: center;
      gap: 12px;
    }

    .brand {
      display: inline-flex;
      align-items: center;
      gap: 10px;
      color: inherit;
      text-decoration: none;
    }

    .brand-mark {
      width: 38px;
      height: 38px;
      border-radius: var(--radius-sm);
      background: var(--accent-primary);
      color: var(--ink-on-accent);
      display: grid;
      place-items: center;
    }

    .brand-text {
      display: grid;
      line-height: 1.2;

      strong {
        font-size: 16px;
      }

      small {
        font-size: 12px;
        color: #c7d0db;
      }
    }

    .context-meta {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
    }

    .meta-pill {
      padding: 4px 10px;
      border-radius: 999px;
      background: var(--bg-header-elevated);
      border: 1px solid #334254;
      font-size: 12px;
      font-weight: 600;

      &.accent {
        border-color: var(--accent-primary);
        color: var(--accent-primary);
      }

      &.warn {
        border-color: #c28b00;
        color: #ffd670;
      }
    }

    .clear-btn {
      background: transparent;
      border: 1px solid #48586c;
      color: var(--ink-inverse);
      border-radius: var(--radius-sm);
      padding: 5px 10px;
      font-size: 12px;
      cursor: pointer;
    }

    .driver-switch-pill {
      padding: 4px 10px;
      border-radius: 999px;
      background: transparent;
      border: 1px solid #48586c;
      color: #d6dde6;
      font-size: 11px;
      font-weight: 700;
      cursor: pointer;

      &.is-active {
        background: var(--accent-primary);
        border-color: var(--accent-primary);
        color: #11161c;
      }
    }

    .main-wrap {
      flex: 1;
      width: 100%;
      max-width: 1280px;
      margin: 0 auto;
      padding: 16px;
      display: grid;
      gap: 16px;
      align-content: start;
    }

    .context-alert {
      display: flex;
      align-items: center;
      gap: 10px;
      padding: 12px 14px;
      border-radius: var(--radius-md);
      background: var(--status-danger-bg);
      border: 1px solid #f3c1bd;
      color: var(--status-danger);
      font-size: 14px;
    }

    .provisioning-panel {
      max-width: 680px;
      margin: 24px auto;
      padding: 20px;
      display: grid;
      gap: 16px;
    }

    .prov-header {
      display: flex;
      align-items: flex-start;
      gap: 12px;

      h1 {
        margin: 0 0 6px;
        font-size: 20px;
      }

      p {
        margin: 0;
        font-size: 14px;
        color: var(--ink-secondary);
      }
    }

    .prov-form {
      display: grid;
      gap: 10px;

      label {
        font-size: 13px;
        font-weight: 700;
      }

      textarea {
        width: 100%;
        padding: 10px 12px;
        border-radius: var(--radius-sm);
        border: 1px solid var(--border-strong);
        font-family: var(--font-mono);
        font-size: 12px;
      }
    }

    .prov-actions {
      display: flex;
      justify-content: flex-end;
    }
  `]
})
export class AppComponent implements OnInit {
  private readonly api = inject(DriverPortalApiService);
  private readonly signalR = inject(DriverSignalRService);
  readonly store = inject(DriverContextStore);
  readonly title = signal('Caterpillar MHE Driver Portal');
  tokenDraft = '';

  ngOnInit(): void {
    if (!this.store.authRequired()) {
      this.api.getOpenBootstrap(this.store.selectedFactoryId() || undefined).subscribe({
        next: (boot) => this.store.setOpenCatalog(boot.factories, boot.drivers),
        error: () => undefined
      });
    }
  }

  async selectDriver(driverId: string): Promise<void> {
    this.store.setSelectedDriverId(driverId);
    await this.signalR.disconnect();
  }

  applyToken(): void {
    const trimmed = this.tokenDraft.trim();
    if (!trimmed) return;
    this.store.setProvisionedToken(trimmed);
    this.tokenDraft = '';
  }
}
