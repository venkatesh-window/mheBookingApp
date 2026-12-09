import { CommonModule } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AdminApiService } from '../../core/api/admin-api.service';
import { AdminAuthStore } from '../../core/auth/admin-auth.store';

@Component({
  selector: 'app-admin-access',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="access-shell">
      <div class="cat-card access-card">
        <span class="status-pill info">Factory Operations Security</span>
        <h1>Caterpillar MHE Admin &amp; Dispatch Console</h1>
        <p class="muted">
          Authenticate using a provisioned Factory Admin / Operator / Auditor context token or an authorized Super Admin Bootstrap key.
        </p>

        <div class="pill-tabs" role="tablist">
          <button
            type="button"
            class="pill-tab"
            [class.is-active]="mode() === 'TOKEN'"
            (click)="mode.set('TOKEN')">
            Provisioned Admin Token
          </button>
          <button
            type="button"
            class="pill-tab"
            [class.is-active]="mode() === 'BOOTSTRAP'"
            (click)="mode.set('BOOTSTRAP')">
            Super Admin Bootstrap Key
          </button>
        </div>

        @if (mode() === 'TOKEN') {
          <label class="field-label">
            <span>Factory Admin Bearer Token (SUPER_ADMIN / FACTORY_ADMIN / DISPATCH_OPERATOR / FLEET_MANAGER / READ_ONLY_AUDITOR)</span>
            <textarea
              rows="3"
              class="field-input mono"
              placeholder="Paste signed Base64Url context token..."
              [(ngModel)]="tokenInput"></textarea>
          </label>
        } @else {
          <label class="field-label">
            <span>Super Admin Bootstrap Key</span>
            <input
              type="password"
              class="field-input mono"
              placeholder="X-Admin-Bootstrap-Key"
              [(ngModel)]="bootstrapKeyInput" />
          </label>
        }

        @if (errorMsg()) {
          <div class="err-box">{{ errorMsg() }}</div>
        }

        <button type="button" class="btn btn-primary" [disabled]="verifying()" (click)="activateAccess()">
          {{ verifying() ? 'Verifying Credentials...' : 'Enter Operations Console' }}
        </button>
      </div>
    </div>
  `,
  styles: [`
    .access-shell { display: flex; justify-content: center; padding: 36px 16px; }
    .access-card { width: 100%; max-width: 560px; padding: 24px; display: grid; gap: 16px; }
    .access-card h1 { margin: 0; font-size: 20px; }
    .muted { margin: 0; font-size: 13px; color: var(--ink-muted); }
    .field-label { display: grid; gap: 6px; font-size: 12px; font-weight: 600; color: var(--ink-secondary); }
    .err-box { padding: 10px 12px; border-radius: var(--radius-sm); background: var(--status-danger-bg); color: var(--status-danger); border: 1px solid #f3c1bd; font-size: 13px; }
  `]
})
export class AdminAccessComponent {
  private readonly store = inject(AdminAuthStore);
  private readonly api = inject(AdminApiService);
  private readonly router = inject(Router);

  readonly mode = signal<'TOKEN' | 'BOOTSTRAP'>('TOKEN');
  readonly verifying = signal(false);
  readonly errorMsg = signal<string | null>(null);

  tokenInput = '';
  bootstrapKeyInput = '';

  activateAccess(): void {
    this.errorMsg.set(null);
    if (this.mode() === 'TOKEN') {
      if (!this.tokenInput.trim()) {
        this.errorMsg.set('Enter a valid signed Factory Admin context token.');
        return;
      }
      this.store.setProvisionedToken(this.tokenInput);
      this.verifying.set(true);
      this.api.getDashboard().subscribe({
        next: () => {
          this.verifying.set(false);
          void this.router.navigate(['/']);
        },
        error: (err) => {
          this.verifying.set(false);
          this.store.signOut();
          this.errorMsg.set(err?.error?.detail || err?.error?.message || 'Admin token rejected or lacks FactoryAdmin role.');
        }
      });
    } else {
      if (!this.bootstrapKeyInput.trim()) {
        this.errorMsg.set('Enter the X-Admin-Bootstrap-Key.');
        return;
      }
      this.store.setBootstrapKey(this.bootstrapKeyInput);
      this.verifying.set(true);
      this.api.listFactories().subscribe({
        next: (facts) => {
          this.verifying.set(false);
          if (facts.length > 0 && !this.store.activeFactoryId()) {
            this.store.setSelectedFactoryId(facts[0].id);
          }
          void this.router.navigate(['/']);
        },
        error: () => {
          this.verifying.set(false);
          this.store.signOut();
          this.errorMsg.set('Bootstrap key rejected by server.');
        }
      });
    }
  }
}
