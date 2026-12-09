import { CommonModule } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from '../../core/api/admin-api.service';
import { AdminAuthStore } from '../../core/auth/admin-auth.store';
import { OperationalAlert, PilotFeedbackItem } from '../../core/models/admin.models';

@Component({
  selector: 'app-alerts-queue',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="cat-card page-card">
      <div class="head-bar">
        <div>
          <h1>Operational Alerts &amp; Pilot Feedback Queue</h1>
          <p class="sub">Deduplicated route deviations, OTP lockouts, no-driver timeouts, and pilot feedback triage</p>
        </div>
        <div class="pill-tabs" role="tablist">
          <button type="button" class="pill-tab" [class.is-active]="sectionTab() === 'ALERTS'" (click)="sectionTab.set('ALERTS')">
            Operational Alerts ({{ alerts().length }})
          </button>
          <button type="button" class="pill-tab" [class.is-active]="sectionTab() === 'PILOT_FEEDBACK'" (click)="sectionTab.set('PILOT_FEEDBACK'); loadPilotFeedback()">
            Pilot Feedback ({{ pilotFeedback().length }})
          </button>
        </div>
        <button type="button" class="btn btn-secondary" (click)="reloadCurrent()">Reload Queue</button>
      </div>

      @if (sectionTab() === 'ALERTS') {
      <div class="filter-bar">
        <div class="pill-tabs" role="radiogroup" aria-label="Filter alert status">
          @for (s of statuses; track s.value) {
            <button type="button" class="pill-tab" [class.is-active]="statusFilter() === s.value" (click)="setStatus(s.value)">
              {{ s.label }}
            </button>
          }
        </div>
        <div class="pill-tabs" role="radiogroup" aria-label="Filter alert severity">
          @for (sv of severities; track sv.value) {
            <button type="button" class="pill-tab" [class.is-active]="severityFilter() === sv.value" (click)="setSeverity(sv.value)">
              {{ sv.label }}
            </button>
          }
        </div>
      </div>

      @if (feedback()) {
        <div class="notice">{{ feedback() }}</div>
      }

      @if (alerts().length === 0) {
        <p class="sub">No operational alerts match the selected filter.</p>
      } @else {
        <div class="alert-list">
          @for (a of alerts(); track a.id) {
            <article class="cat-card alert-item">
              <div class="alert-main">
                <div class="alert-badges">
                  <span class="status-pill" [class.danger]="a.severity === 'CRITICAL'" [class.warn]="a.severity === 'WARNING'" [class.info]="a.severity === 'INFO'">
                    {{ a.severity }}
                  </span>
                  <span class="status-pill">{{ a.status }}</span>
                  <span class="mono">{{ a.alertType }}</span>
                  <span class="mono">x{{ a.occurrenceCount }}</span>
                </div>
                <h3>{{ a.title }}</h3>
                <p>{{ a.message }}</p>
                <div class="meta-line">
                  Last Seen: {{ formatDate(a.lastOccurredAtUtc) }}
                  @if (a.assignedOperator) { · Assigned: <strong>{{ a.assignedOperator }}</strong> }
                  @if (a.resolutionNotes) { · Notes: {{ a.resolutionNotes }} }
                </div>
              </div>

              @if (store.canManageOperations() && a.status !== 'RESOLVED') {
                <div class="alert-actions">
                  <input
                    type="text"
                    class="field-input"
                    placeholder="Resolution / handoff notes..."
                    [(ngModel)]="notesByAlert[a.id]" />
                  <div class="btn-row">
                    @if (a.status === 'OPEN') {
                      <button type="button" class="btn btn-secondary" (click)="acknowledge(a.id)">Acknowledge</button>
                    }
                    <button type="button" class="btn btn-secondary" (click)="assignToSelf(a.id)">Assign Self</button>
                    <button type="button" class="btn btn-primary" (click)="resolve(a.id)">Resolve</button>
                  </div>
                </div>
              }
            </article>
          }
        </div>
      }
      } @else {
        @if (pilotFeedback().length === 0) {
          <p class="sub">No pilot feedback items logged for this factory yet.</p>
        } @else {
          <div class="alert-list">
            @for (fb of pilotFeedback(); track fb.id) {
              <article class="cat-card alert-item">
                <div class="alert-main">
                  <div class="alert-badges">
                    <span class="status-pill" [class.danger]="fb.severity === 'CRITICAL'" [class.warn]="fb.severity === 'WARNING'" [class.info]="fb.severity === 'INFO'">{{ fb.severity }}</span>
                    <span class="status-pill">{{ fb.status }}</span>
                    <span class="mono">{{ fb.source }} · {{ fb.category }}</span>
                    @if (fb.bookingReference) { <span class="mono">{{ fb.bookingReference }}</span> }
                  </div>
                  <h3>{{ fb.title }}</h3>
                  <p>{{ fb.description }}</p>
                  <div class="meta-line">
                    Submitted {{ formatDate(fb.createdAtUtc) }} by {{ fb.reporterActorId }}
                    @if (fb.resolutionNotes) { · Notes: {{ fb.resolutionNotes }} }
                  </div>
                </div>
                @if ((store.canManageOperations() || store.canManageFleetAndRoads()) && fb.status !== 'RESOLVED' && fb.status !== 'WONT_FIX') {
                  <div class="alert-actions">
                    <input type="text" class="field-input" placeholder="Review / resolution notes..." [(ngModel)]="feedbackNotesById[fb.id]" />
                    <div class="btn-row">
                      <button type="button" class="btn btn-secondary" (click)="reviewFeedback(fb.id, 'IN_REVIEW')">In Review</button>
                      <button type="button" class="btn btn-primary" (click)="reviewFeedback(fb.id, 'RESOLVED')">Resolve</button>
                      <button type="button" class="btn btn-secondary" (click)="reviewFeedback(fb.id, 'WONT_FIX')">Won't Fix</button>
                    </div>
                  </div>
                }
              </article>
            }
          </div>
        }
      }
    </div>
  `,
  styles: [`
    .page-card { padding: 20px; display: grid; gap: 16px; }
    .head-bar { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; }
    .head-bar h1 { margin: 0; font-size: 20px; }
    .sub { margin: 4px 0 0; font-size: 13px; color: var(--ink-muted); }
    .filter-bar { display: flex; flex-wrap: wrap; gap: 12px; justify-content: space-between; }
    .notice { padding: 10px 12px; border-radius: var(--radius-sm); background: var(--status-info-bg); color: var(--status-info); font-size: 13px; font-weight: 600; }
    .alert-list { display: grid; gap: 12px; }
    .alert-item { padding: 14px 16px; display: flex; flex-wrap: wrap; justify-content: space-between; gap: 14px; background: var(--bg-canvas); }
    .alert-main { display: grid; gap: 6px; flex: 1 1 360px; }
    .alert-main h3 { margin: 0; font-size: 15px; }
    .alert-main p { margin: 0; font-size: 13px; color: var(--ink-secondary); }
    .alert-badges { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; font-size: 12px; }
    .meta-line { font-size: 12px; color: var(--ink-muted); }
    .alert-actions { display: grid; gap: 8px; flex: 0 1 300px; align-content: start; }
    .btn-row { display: flex; flex-wrap: wrap; gap: 6px; }
  `]
})
export class AlertsQueueComponent implements OnInit {
  private readonly api = inject(AdminApiService);
  readonly store = inject(AdminAuthStore);

  readonly alerts = signal<OperationalAlert[]>([]);
  readonly pilotFeedback = signal<PilotFeedbackItem[]>([]);
  readonly sectionTab = signal<'ALERTS' | 'PILOT_FEEDBACK'>('ALERTS');
  readonly statusFilter = signal<string>('');
  readonly severityFilter = signal<string>('');
  readonly feedback = signal<string | null>(null);
  readonly notesByAlert: Record<string, string> = {};
  readonly feedbackNotesById: Record<string, string> = {};

  readonly statuses = [
    { value: '', label: 'All Statuses' },
    { value: 'OPEN', label: 'Open' },
    { value: 'ACKNOWLEDGED', label: 'Acknowledged' },
    { value: 'IN_PROGRESS', label: 'In Progress' },
    { value: 'RESOLVED', label: 'Resolved' }
  ];

  readonly severities = [
    { value: '', label: 'All Severities' },
    { value: 'CRITICAL', label: 'Critical' },
    { value: 'WARNING', label: 'Warning' },
    { value: 'INFO', label: 'Info' }
  ];

  ngOnInit(): void {
    this.loadAlerts();
    this.loadPilotFeedback();
  }

  reloadCurrent(): void {
    if (this.sectionTab() === 'ALERTS') this.loadAlerts();
    else this.loadPilotFeedback();
  }

  loadPilotFeedback(): void {
    this.api.listPilotFeedback().subscribe({
      next: (list) => this.pilotFeedback.set(list),
      error: (err) => this.feedback.set(err?.error?.detail || 'Unable to load pilot feedback.')
    });
  }

  reviewFeedback(id: string, status: string): void {
    this.api.reviewPilotFeedback(id, status, this.feedbackNotesById[id]).subscribe({
      next: () => {
        this.feedback.set(`Pilot feedback marked ${status}.`);
        this.loadPilotFeedback();
      },
      error: (err) => this.feedback.set(err?.error?.detail || 'Feedback update failed.')
    });
  }

  setStatus(s: string): void {
    this.statusFilter.set(s);
    this.loadAlerts();
  }

  setSeverity(sv: string): void {
    this.severityFilter.set(sv);
    this.loadAlerts();
  }

  loadAlerts(): void {
    this.api.listAlerts({ status: this.statusFilter(), severity: this.severityFilter() }).subscribe({
      next: (list) => this.alerts.set(list),
      error: (err) => this.feedback.set(err?.error?.detail || 'Unable to load alerts.')
    });
  }

  acknowledge(id: string): void {
    this.api.acknowledgeAlert(id, this.notesByAlert[id]).subscribe({
      next: () => {
        this.feedback.set('Alert acknowledged.');
        this.loadAlerts();
      },
      error: (err) => this.feedback.set(err?.error?.detail || 'Acknowledge failed.')
    });
  }

  assignToSelf(id: string): void {
    this.api.assignAlert(id, this.store.deviceCode(), this.notesByAlert[id]).subscribe({
      next: () => {
        this.feedback.set('Alert assigned.');
        this.loadAlerts();
      },
      error: (err) => this.feedback.set(err?.error?.detail || 'Assign failed.')
    });
  }

  resolve(id: string): void {
    this.api.resolveAlert(id, this.notesByAlert[id] || 'Resolved via operations console').subscribe({
      next: () => {
        this.feedback.set('Alert resolved.');
        this.loadAlerts();
      },
      error: (err) => this.feedback.set(err?.error?.detail || 'Resolve failed.')
    });
  }

  formatDate(iso: string): string {
    return new Date(iso).toLocaleString();
  }
}
