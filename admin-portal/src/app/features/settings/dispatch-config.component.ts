import { CommonModule } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from '../../core/api/admin-api.service';
import { AdminAuthStore } from '../../core/auth/admin-auth.store';
import {
  AdminFactory,
  ClaimMappingPreviewResult,
  EnterpriseIntegrationsOverview,
  ExternalIdentityMapping,
  FactoryDispatchConfig,
  IntegrationDeadLetter,
  IntegrationSyncRun,
  NotificationDeliveryLog,
  ProvisionedContextSummary
} from '../../core/models/admin.models';

@Component({
  selector: 'app-dispatch-config',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="cfg-stack">
      <div class="pill-tabs">
        <button type="button" class="pill-tab" [class.is-active]="section() === 'POLICY'" (click)="section.set('POLICY')">
          Dispatch Policy &amp; Tokens
        </button>
        <button type="button" class="pill-tab" [class.is-active]="section() === 'INTEGRATIONS'" (click)="openIntegrations()">
          Enterprise OIDC &amp; Integrations
        </button>
      </div>

      @if (notice()) {
        <div class="cat-card notice">{{ notice() }}</div>
      }

      @if (section() === 'POLICY') {
        @if (activeFactory(); as fac) {
          <section class="cat-card panel">
            <h2>Dispatch, OTP &amp; Geofence Policy — {{ fac.name }} ({{ fac.code }})</h2>
            <div class="form-grid">
              <label><span>Initial Radius (m)</span><input type="number" class="field-input" [(ngModel)]="cfg.initialRadiusMeters" /></label>
              <label><span>Max Radius (m)</span><input type="number" class="field-input" [(ngModel)]="cfg.maxRadiusMeters" /></label>
              <label><span>Expansion Interval (s)</span><input type="number" class="field-input" [(ngModel)]="cfg.expansionIntervalSeconds" /></label>
              <label><span>OTP TTL (s)</span><input type="number" class="field-input" [(ngModel)]="cfg.otpTtlSeconds" /></label>
              <label><span>OTP Max Attempts</span><input type="number" class="field-input" [(ngModel)]="cfg.otpMaxAttempts" /></label>
              <label><span>OTP Resend Cooldown (s)</span><input type="number" class="field-input" [(ngModel)]="cfg.otpResendCooldownSeconds" /></label>
              <label><span>OTP Lockout (s)</span><input type="number" class="field-input" [(ngModel)]="cfg.otpLockoutSeconds" /></label>
              <label><span>Pickup Geofence (m)</span><input type="number" class="field-input" [(ngModel)]="cfg.pickupGeofenceRadiusMeters" /></label>
              <label><span>Drop Geofence (m)</span><input type="number" class="field-input" [(ngModel)]="cfg.deliveryGeofenceRadiusMeters" /></label>
              <label><span>Max GPS Accuracy (m)</span><input type="number" class="field-input" [(ngModel)]="cfg.arrivalMaxGpsAccuracyMeters" /></label>
              <label><span>Max GPS Age (s)</span><input type="number" class="field-input" [(ngModel)]="cfg.arrivalMaxGpsAgeSeconds" /></label>
              <label><span>Deviation Threshold (m)</span><input type="number" class="field-input" [(ngModel)]="cfg.routeDeviationThresholdMeters" /></label>
            </div>

            <div class="toggle-row">
              <label class="chk">
                <input type="checkbox" [(ngModel)]="cfg.requireEmployeeDeliveryConfirmation" />
                <span>Require Employee Delivery Confirmation before Booking Completed</span>
              </label>
              <label class="chk">
                <input type="checkbox" [(ngModel)]="cfg.reNotifyAfterRejection" />
                <span>Re-notify drivers on rejection</span>
              </label>
            </div>

            @if (store.canManageOperations()) {
              <div>
                <button type="button" class="btn btn-primary" (click)="saveConfig(fac.id)">Save Factory Dispatch Policy</button>
              </div>
            }
          </section>
        }

        @if (store.canManageFactorySecurity()) {
          <section class="cat-card panel">
            <h2>Provisioned Context Tokens &amp; Security</h2>
            <div class="provision-row">
              <input class="field-input" placeholder="Station / Operator Code (e.g. KIOSK-B2)" [(ngModel)]="provStationCode" />
              <div class="pill-tabs">
                @for (ct of ['USER_PORTAL', 'FACTORY_ADMIN']; track ct) {
                  <button type="button" class="pill-tab" [class.is-active]="provCtxType === ct" (click)="provCtxType = ct">{{ ct }}</button>
                }
              </div>
              @if (provCtxType === 'FACTORY_ADMIN') {
                <div class="pill-tabs">
                  @for (rl of ['FACTORY_ADMIN', 'DISPATCH_OPERATOR', 'FLEET_MANAGER', 'READ_ONLY_AUDITOR']; track rl) {
                    <button type="button" class="pill-tab" [class.is-active]="provAdminRole === rl" (click)="provAdminRole = rl">{{ rl }}</button>
                  }
                </div>
              }
              <button type="button" class="btn btn-primary" (click)="provisionNewToken()">Issue Signed Context Token</button>
            </div>

            @if (issuedToken()) {
              <div class="issued-box">
                <strong>Newly Issued Token (copy now; server stores SHA-256 hash only):</strong>
                <code class="mono">{{ issuedToken() }}</code>
              </div>
            }

            <table class="data-table">
              <thead><tr><th>Code</th><th>Context</th><th>Admin Role</th><th>Status</th><th>Expires</th><th>Action</th></tr></thead>
              <tbody>
                @for (ctx of contexts(); track ctx.id) {
                  <tr>
                    <td class="mono">{{ ctx.deviceOrStationCode }}</td>
                    <td>{{ ctx.contextType }}</td>
                    <td>{{ ctx.adminRole || '-' }}</td>
                    <td><span class="status-pill" [class.ok]="!ctx.isRevoked" [class.danger]="ctx.isRevoked">{{ ctx.isRevoked ? 'REVOKED' : 'ACTIVE' }}</span></td>
                    <td>{{ ctx.expiresAtUtc ? (ctx.expiresAtUtc | date:'short') : 'Never' }}</td>
                    <td>
                      @if (!ctx.isRevoked) {
                        <button type="button" class="btn btn-danger" (click)="revoke(ctx.id)">Revoke</button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </section>
        }
      } @else {
        <section class="cat-card panel">
          <div class="header-row">
            <div>
              <h2>Enterprise Identity (OIDC / OAuth2) &amp; Adapter Health</h2>
              <p class="sub">No external credentials stored in frontend. Portals retain zero-login provisioned mode alongside optional enterprise SSO.</p>
            </div>
            <button type="button" class="btn btn-secondary" (click)="loadIntegrations()">Refresh Integration Status</button>
          </div>

          @if (overview(); as ov) {
            <div class="auth-summary">
              <span><strong>Environment:</strong> {{ ov.environmentName }}</span>
              <span><strong>OIDC Enabled:</strong> {{ ov.authStatus.oidcEnabled ? 'YES' : 'DISABLED' }}</span>
              <span><strong>Provider:</strong> {{ ov.authStatus.providerName }}</span>
              <span><strong>Zero-Login Portals Preserved:</strong> {{ ov.authStatus.preserveNoLoginPortals ? 'YES' : 'NO' }}</span>
              <span><strong>Pending Dead Letters:</strong> {{ ov.totalPendingDeadLetters }}</span>
            </div>

            <table class="data-table">
              <thead><tr><th>Domain</th><th>Mode</th><th>Provider</th><th>Circuit</th><th>Last Success</th><th>DLQ</th><th>Action</th></tr></thead>
              <tbody>
                @for (d of ov.domains; track d.domain) {
                  <tr>
                    <td class="mono">{{ d.domain }}</td>
                    <td><span class="status-pill" [class.ok]="d.providerMode === 'HTTP_REST'" [class.warn]="d.providerMode === 'SANDBOX_MOCK'">{{ d.providerMode }}</span></td>
                    <td>{{ d.providerName }}</td>
                    <td><span class="status-pill" [class.ok]="d.circuitState === 'CLOSED'" [class.danger]="d.circuitState === 'OPEN'">{{ d.circuitState }}</span></td>
                    <td>{{ d.lastSuccessfulSyncAtUtc ? (d.lastSuccessfulSyncAtUtc | date:'short') : 'Never' }}</td>
                    <td>{{ d.pendingDeadLetters }}</td>
                    <td>
                      @if (d.domain !== 'NOTIFICATIONS' && store.canManageOperations()) {
                        <button type="button" class="btn btn-secondary" (click)="runSync(d.domain)">Sync Now</button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          }
        </section>

        <section class="cat-card panel">
          <h2>Enterprise Claim Mapping Verifier</h2>
          <div class="provision-row">
            <input class="field-input" placeholder="External Role (e.g. CAT_DISPATCH_OPERATOR)" [(ngModel)]="previewRole" />
            <input class="field-input" placeholder="Plant Code (e.g. CAT_PILOT)" [(ngModel)]="previewPlant" />
            <input class="field-input" placeholder="Driver Code (for driver role)" [(ngModel)]="previewDriver" />
            <button type="button" class="btn btn-primary" (click)="testClaimMapping()">Validate Mapping</button>
          </div>
          @if (claimPreview(); as p) {
            <div class="issued-box">
              <strong>{{ p.isValid ? 'VALID MAPPING' : 'REJECTED' }}: {{ p.message }}</strong>
              @if (p.isValid) {
                <span class="mono">Context={{ p.resolvedContextType }} | Role={{ p.resolvedAdminRole || '-' }} | Plant={{ p.resolvedFactoryCode }}</span>
              }
            </div>
          }
        </section>

        <section class="cat-card panel">
          <h2>Dead-Letter Queue &amp; Replay</h2>
          <table class="data-table">
            <thead><tr><th>Domain</th><th>Operation</th><th>Error</th><th>Attempts</th><th>Status</th><th>Action</th></tr></thead>
            <tbody>
              @for (dl of deadLetters(); track dl.id) {
                <tr>
                  <td class="mono">{{ dl.domain }}</td>
                  <td>{{ dl.operationName }}</td>
                  <td>{{ dl.errorCode }}: {{ dl.errorMessage }}</td>
                  <td>{{ dl.attemptCount }} / {{ dl.maxRetries }}</td>
                  <td>{{ dl.status }}</td>
                  <td>
                    @if (dl.status === 'PENDING_RETRY' && store.canManageOperations()) {
                      <button type="button" class="btn btn-secondary" (click)="retryDeadLetter(dl.id)">Retry</button>
                    }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="6">No integration dead-letter failures recorded.</td></tr>
              }
            </tbody>
          </table>
        </section>

        <section class="cat-card panel">
          <h2>Recent Sync Runs &amp; Outbound Notification Delivery Logs</h2>
          <table class="data-table">
            <thead><tr><th>Domain</th><th>Mode</th><th>Status</th><th>Fetched/Applied/Conflict</th><th>Started</th></tr></thead>
            <tbody>
              @for (run of syncRuns(); track run.id) {
                <tr>
                  <td class="mono">{{ run.domain }}</td>
                  <td>{{ run.syncMode }} ({{ run.providerMode }})</td>
                  <td>{{ run.status }}</td>
                  <td>{{ run.recordsFetched }} / {{ run.recordsApplied }} / {{ run.recordsSkippedConflict }}</td>
                  <td>{{ run.startedAt | date:'short' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="5">No enterprise sync runs executed yet.</td></tr>
              }
            </tbody>
          </table>

          <table class="data-table">
            <thead><tr><th>Channel</th><th>Template</th><th>Recipient</th><th>Status</th><th>Subject</th></tr></thead>
            <tbody>
              @for (n of notificationLogs(); track n.id) {
                <tr>
                  <td class="mono">{{ n.channel }}</td>
                  <td>{{ n.templateKey }}</td>
                  <td class="mono">{{ n.recipientAddress }}</td>
                  <td>{{ n.status }}</td>
                  <td>{{ n.subject }}</td>
                </tr>
              } @empty {
                <tr><td colspan="5">No outbound notification records yet.</td></tr>
              }
            </tbody>
          </table>

          @if (identityMappings().length > 0) {
            <table class="data-table">
              <thead><tr><th>External Subject</th><th>Display Name</th><th>Mapped Context</th><th>Role</th><th>Status</th></tr></thead>
              <tbody>
                @for (m of identityMappings(); track m.id) {
                  <tr>
                    <td class="mono">{{ m.externalSubject }}</td>
                    <td>{{ m.displayName || '-' }}</td>
                    <td>{{ m.mappedContextType }}</td>
                    <td>{{ m.mappedAdminRole || '-' }}</td>
                    <td>{{ m.isActive ? 'ACTIVE' : 'DISABLED' }}</td>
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
    .cfg-stack { display: grid; gap: 16px; }
    .panel { padding: 20px; display: grid; gap: 14px; }
    .panel h2 { margin: 0; font-size: 17px; }
    .sub { margin: 4px 0 0; font-size: 12px; color: var(--ink-secondary); }
    .header-row { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; }
    .auth-summary { display: flex; flex-wrap: wrap; gap: 16px; font-size: 13px; padding: 10px 12px; background: var(--surface-subtle, #f6f7f9); border-radius: var(--radius-sm); }
    .notice { padding: 12px 14px; background: var(--status-info-bg); color: var(--status-info); font-weight: 600; font-size: 13px; }
    .form-grid { display: grid; gap: 10px; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); }
    .form-grid label { display: grid; gap: 4px; font-size: 12px; font-weight: 600; color: var(--ink-secondary); }
    .toggle-row { display: flex; flex-wrap: wrap; gap: 18px; }
    .chk { display: flex; align-items: center; gap: 8px; font-size: 13px; font-weight: 600; }
    .provision-row { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; }
    .provision-row .field-input { max-width: 240px; }
    .issued-box { padding: 12px; border-radius: var(--radius-sm); background: var(--accent-primary-soft); border: 1px solid #e2bc54; display: grid; gap: 6px; word-break: break-all; font-size: 12px; }
  `]
})
export class DispatchConfigComponent implements OnInit {
  private readonly api = inject(AdminApiService);
  readonly store = inject(AdminAuthStore);

  readonly section = signal<'POLICY' | 'INTEGRATIONS'>('POLICY');
  readonly activeFactory = signal<AdminFactory | null>(null);
  readonly contexts = signal<ProvisionedContextSummary[]>([]);
  readonly notice = signal<string | null>(null);
  readonly issuedToken = signal<string | null>(null);

  readonly overview = signal<EnterpriseIntegrationsOverview | null>(null);
  readonly syncRuns = signal<IntegrationSyncRun[]>([]);
  readonly deadLetters = signal<IntegrationDeadLetter[]>([]);
  readonly notificationLogs = signal<NotificationDeliveryLog[]>([]);
  readonly identityMappings = signal<ExternalIdentityMapping[]>([]);
  readonly claimPreview = signal<ClaimMappingPreviewResult | null>(null);

  cfg: FactoryDispatchConfig = {
    initialRadiusMeters: 100,
    radiusIncrementMeters: 100,
    expansionIntervalSeconds: 13,
    maxRadiusMeters: 1000,
    scheduledReleaseLeadMinutes: 15,
    scheduledBookingGraceMinutes: 30,
    otpTtlSeconds: 300,
    otpMaxAttempts: 5,
    otpResendCooldownSeconds: 30,
    otpLockoutSeconds: 300,
    pickupGeofenceRadiusMeters: 35,
    deliveryGeofenceRadiusMeters: 35,
    arrivalMaxGpsAccuracyMeters: 30,
    arrivalMaxGpsAgeSeconds: 30,
    delayThresholdSeconds: 180,
    routeDeviationThresholdMeters: 25,
    routeDeviationConsecutivePoints: 3,
    staleLocationThresholdSeconds: 30,
    driverHeartbeatTtlSeconds: 120,
    reNotifyAfterRejection: false,
    requireEmployeeDeliveryConfirmation: false
  };

  provStationCode = '';
  provCtxType = 'USER_PORTAL';
  provAdminRole = 'DISPATCH_OPERATOR';

  previewRole = 'CAT_DISPATCH_OPERATOR';
  previewPlant = 'CAT_P8';
  previewDriver = '';

  ngOnInit(): void {
    this.loadData();
  }

  openIntegrations(): void {
    this.section.set('INTEGRATIONS');
    this.loadIntegrations();
  }

  loadData(): void {
    this.api.listFactories().subscribe({
      next: (list) => {
        const selected = list.find((f) => f.id === this.store.activeFactoryId()) ?? list[0] ?? null;
        this.activeFactory.set(selected);
        if (selected) {
          this.cfg = { ...selected.dispatchConfig };
          this.previewPlant = selected.code;
        }
      }
    });
    if (this.store.canManageFactorySecurity()) {
      this.api.listProvisionedContexts().subscribe({ next: (c) => this.contexts.set(c) });
    }
  }

  loadIntegrations(): void {
    this.api.getIntegrationsOverview().subscribe({
      next: (ov) => this.overview.set(ov),
      error: (err) => this.notice.set(err?.error?.detail || 'Failed to load integrations overview.')
    });
    this.api.listIntegrationRuns(undefined, 20).subscribe({ next: (runs) => this.syncRuns.set(runs) });
    this.api.listDeadLetters(undefined, 25).subscribe({ next: (dl) => this.deadLetters.set(dl) });
    this.api.listNotificationLogs(25).subscribe({ next: (logs) => this.notificationLogs.set(logs) });
    this.api.listIdentityMappings(25).subscribe({ next: (m) => this.identityMappings.set(m) });
  }

  runSync(domain: string): void {
    this.api.triggerIntegrationSync(domain, 'INCREMENTAL').subscribe({
      next: (run) => {
        this.notice.set(`Sync ${run.domain} finished with status ${run.status} (applied=${run.recordsApplied}, skipped=${run.recordsSkippedConflict}).`);
        this.loadIntegrations();
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Sync trigger failed.')
    });
  }

  retryDeadLetter(id: string): void {
    this.api.retryDeadLetter(id).subscribe({
      next: (res) => {
        this.notice.set(`Dead letter replay status: ${res.status}.`);
        this.loadIntegrations();
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Retry failed.')
    });
  }

  testClaimMapping(): void {
    this.api
      .previewClaimMapping({
        externalRole: this.previewRole,
        externalPlantCode: this.previewPlant,
        driverCode: this.previewDriver.trim() || null
      })
      .subscribe({
        next: (res) => this.claimPreview.set(res),
        error: (err) => this.notice.set(err?.error?.detail || 'Preview failed.')
      });
  }

  saveConfig(factoryId: string): void {
    this.api.updateDispatchConfig(factoryId, this.cfg).subscribe({
      next: (updated) => {
        this.cfg = { ...updated };
        this.notice.set('Factory dispatch & OTP policy updated cleanly.');
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Policy update failed.')
    });
  }

  provisionNewToken(): void {
    const fId = this.activeFactory()?.id ?? this.store.activeFactoryId();
    if (!fId || !this.provStationCode.trim()) return;
    this.api
      .provisionContext({
        factoryId: fId,
        contextType: this.provCtxType,
        deviceOrStationCode: this.provStationCode.trim(),
        expiresInHours: 720,
        adminRole: this.provCtxType === 'FACTORY_ADMIN' ? this.provAdminRole : null
      })
      .subscribe({
        next: (res) => {
          this.issuedToken.set(res.token);
          this.provStationCode = '';
          this.loadData();
        },
        error: (err) => this.notice.set(err?.error?.detail || 'Provisioning failed.')
      });
  }

  revoke(ctxId: string): void {
    this.api.revokeContext(ctxId).subscribe({
      next: () => {
        this.notice.set('Context token revoked immediately.');
        this.loadData();
      },
      error: (err) => this.notice.set(err?.error?.detail || 'Revocation failed.')
    });
  }
}
