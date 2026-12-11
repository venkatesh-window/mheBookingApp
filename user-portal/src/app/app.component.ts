import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { UserPortalApiService } from './core/api/user-portal-api.service';
import { FactoryContextStore } from './core/auth/factory-context.store';
import { UserSignalRService } from './core/realtime/user-signalr.service';
import { IndustrialIconComponent } from './shared/components/industrial-icon.component';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, FormsModule, IndustrialIconComponent],
  template: `
    <div class="app-shell">
      <header class="top-header">
        <div class="brand-area">
          <div class="brand-mark">CAT MHE</div>
          <div class="brand-text">
            <span class="portal-name">Equipment Request Portal</span>
            @if (store.factory(); as f) {
              <span class="factory-badge">{{ f.factoryCode.toUpperCase() === f.factoryName.toUpperCase() ? f.factoryName : f.factoryCode + ' / ' + f.factoryName }}</span>
            } @else {
              <span class="factory-badge">Open Access Mode</span>
            }
          </div>
        </div>

        <nav class="nav-links" aria-label="User Portal Navigation">
          <a routerLink="/" routerLinkActive="is-active" [routerLinkActiveOptions]="{ exact: true }">Request MHE</a>
          <a routerLink="/history" routerLinkActive="is-active">Booking History</a>
        </nav>

        <div class="status-cluster">
          @if (!store.authRequired() && store.availableFactories().length > 1) {
            @for (fac of store.availableFactories(); track fac.id) {
              <button
                type="button"
                class="fac-pill"
                [class.is-active]="store.selectedFactoryId() === fac.id"
                (click)="switchFactory(fac.id)">
                {{ fac.name }}
              </button>
            }
          }
          <span class="conn-chip" [class.offline]="!store.browserOnline() || signalr.connectionState() !== 'connected'">
            <app-icon [name]="store.browserOnline() ? 'wifi' : 'wifi-off'" [size]="14" />
            <span>
              {{ !store.browserOnline() ? 'Offline' : (signalr.connectionState() === 'connected' ? 'Live' : signalr.connectionState()) }}
            </span>
          </span>
        </div>
      </header>

      @if (!store.browserOnline()) {
        <div class="offline-banner" role="alert">
          Network unavailable. Bookings require active server confirmation and cannot be submitted offline.
        </div>
      }

      @if (store.error()) {
        <div class="error-strip" role="alert">
          <span>{{ store.error() }}</span>
          @if (store.authRequired()) {
            <button type="button" class="btn btn-secondary btn-xs" (click)="showProvisionPanel.set(true)">
              Update Provisioned Token
            </button>
          } @else {
            <button type="button" class="btn btn-secondary btn-xs" (click)="retryBootstrap()">
              Retry
            </button>
          }
        </div>
      }

      @if (store.authRequired() && (!store.isProvisioned() || showProvisionPanel())) {
        <section class="provision-container">
          <div class="cat-card provision-card">
            <h2>Provisioned Factory Context Required</h2>
            <p>
              This portal does not use a username/password login screen. Paste the signed factory-context token provisioned for this terminal or launch with <code>?contextToken=...</code>.
            </p>
            <textarea
              rows="3"
              class="token-input"
              [(ngModel)]="tokenInput"
              placeholder="Paste server-signed User Portal context token..."></textarea>
            <div class="prov-actions">
              <button type="button" class="btn btn-primary" (click)="applyProvisionedToken()">
                Activate Factory Context
              </button>
              @if (store.isProvisioned()) {
                <button type="button" class="btn btn-secondary" (click)="showProvisionPanel.set(false)">
                  Close
                </button>
              }
            </div>
          </div>
        </section>
      }

      <main class="main-content">
        @if (store.isProvisioned()) {
          <router-outlet />
        }
      </main>
    </div>
  `,
  styles: [`
    .app-shell {
      min-height: 100vh;
      display: flex;
      flex-direction: column;
    }

    .top-header {
      background: var(--bg-header);
      color: var(--ink-inverse);
      padding: 12px 18px;
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 14px;
      flex-wrap: wrap;
      border-bottom: 2px solid var(--accent-primary);
    }

    .brand-area {
      display: flex;
      align-items: center;
      gap: 12px;
    }

    .brand-mark {
      background: var(--accent-primary);
      color: var(--ink-on-accent);
      font-weight: 800;
      font-size: 13px;
      padding: 6px 10px;
      border-radius: 4px;
      letter-spacing: 0.05em;
    }

    .brand-text {
      display: flex;
      flex-direction: column;
    }

    .portal-name {
      font-weight: 700;
      font-size: 15px;
    }

    .factory-badge {
      font-size: 12px;
      color: #b7c2ce;
    }

    .nav-links {
      display: flex;
      gap: 8px;

      a {
        color: #d6dde6;
        text-decoration: none;
        padding: 8px 12px;
        border-radius: 6px;
        font-size: 13px;
        font-weight: 600;

        &.is-active {
          background: var(--bg-header-elevated);
          color: var(--accent-primary-bright);
          border: 1px solid #334152;
        }
      }
    }

    .status-cluster {
      display: flex;
      align-items: center;
      gap: 8px;
      flex-wrap: wrap;
    }

    .fac-pill {
      padding: 4px 10px;
      border-radius: 999px;
      border: 1px solid #3c4d61;
      background: transparent;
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

    .conn-chip {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      padding: 5px 10px;
      border-radius: 999px;
      font-size: 12px;
      font-weight: 700;
      text-transform: uppercase;
      background: #173624;
      color: #7ee2a8;
      border: 1px solid #2b6842;

      &.offline {
        background: #3d1d1c;
        color: #f9b1ae;
        border-color: #7d3230;
      }
    }

    .offline-banner, .error-strip {
      padding: 10px 18px;
      background: var(--status-danger-bg);
      color: var(--status-danger);
      border-bottom: 1px solid #f3c1bd;
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 12px;
      font-size: 13px;
      font-weight: 600;
    }

    .btn-xs {
      min-height: 32px;
      padding: 0 10px;
      font-size: 12px;
    }

    .provision-container {
      max-width: 680px;
      margin: 24px auto 0;
      padding: 0 16px;
      width: 100%;
    }

    .provision-card {
      padding: 20px;
      display: flex;
      flex-direction: column;
      gap: 12px;

      h2 { margin: 0; font-size: 18px; }
      p { margin: 0; font-size: 14px; color: var(--ink-secondary); }
    }

    .token-input {
      width: 100%;
      padding: 10px;
      border-radius: 6px;
      border: 1px solid var(--border-strong);
      font-family: var(--font-mono);
      font-size: 12px;
    }

    .prov-actions {
      display: flex;
      gap: 10px;
    }

    .main-content {
      flex: 1;
      width: 100%;
      max-width: 1360px;
      margin: 0 auto;
      padding: 18px;
    }
  `]
})
export class AppComponent implements OnInit {
  private readonly api = inject(UserPortalApiService);
  readonly store = inject(FactoryContextStore);
  readonly signalr = inject(UserSignalRService);

  readonly showProvisionPanel = signal(false);
  tokenInput = '';

  ngOnInit(): void {
    if (!this.store.authRequired()) {
      this.api.getOpenBootstrap().subscribe({
        next: (boot) => {
          this.store.setAvailableFactories(boot.factories);
          if (boot.factories.length > 0) {
            this.bootstrapSession();
          }
        },
        error: () => {
          this.bootstrapSession();
        }
      });
      return;
    }

    if (this.store.isProvisioned()) {
      this.bootstrapSession();
    }
  }

  async switchFactory(factoryId: string): Promise<void> {
    this.store.setSelectedFactoryId(factoryId);
    await this.signalr.disconnect();
    this.bootstrapSession();
  }

  retryBootstrap(): void {
    this.ngOnInit();
  }

  applyProvisionedToken(): void {
    if (!this.tokenInput.trim()) return;
    this.store.setProvisionedToken(this.tokenInput);
    this.showProvisionPanel.set(false);
    this.bootstrapSession();
  }

  private bootstrapSession(): void {
    this.api.getFactoryContext().subscribe({
      next: (ctx) => {
        this.store.setFactoryContext(ctx);
        void this.signalr.ensureConnected();
      },
      error: () => {
        this.store.setError('Provisioned context token could not be verified by backend.');
      }
    });
  }
}
