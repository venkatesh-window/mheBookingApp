import { CommonModule } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from '../../core/api/admin-api.service';
import { AuditLogEntry } from '../../core/models/admin.models';

@Component({
  selector: 'app-audit-logs',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="cat-card page-card">
      <div class="head-bar">
        <div>
          <h1>Security &amp; Operations Audit Trail</h1>
          <p class="sub">Immutable factory-scoped audit log entries (OTP plaintexts never recorded)</p>
        </div>
        <div class="filters">
          <input class="field-input" placeholder="Action filter..." [(ngModel)]="actionFilter" />
          <div class="pill-tabs">
            @for (out of ['', 'SUCCESS', 'FORBIDDEN', 'LOCKED', 'REJECTED']; track out) {
              <button type="button" class="pill-tab" [class.is-active]="outcomeFilter === out" (click)="outcomeFilter = out; loadLogs()">
                {{ out || 'ALL' }}
              </button>
            }
          </div>
          <button type="button" class="btn btn-primary" (click)="loadLogs()">Query Logs</button>
        </div>
      </div>

      <table class="data-table">
        <thead><tr><th>Timestamp</th><th>Actor</th><th>Action</th><th>Entity</th><th>Outcome</th><th>Correlation</th></tr></thead>
        <tbody>
          @for (row of logs(); track row.id) {
            <tr>
              <td class="mono">{{ row.occurredAtUtc | date:'short' }}</td>
              <td>{{ row.actorType }} · <span class="mono">{{ row.actorId }}</span></td>
              <td class="mono">{{ row.action }}</td>
              <td>{{ row.entityType }}: <span class="mono">{{ row.entityId }}</span></td>
              <td><span class="status-pill" [class.ok]="row.outcome === 'SUCCESS'" [class.danger]="row.outcome === 'FORBIDDEN' || row.outcome === 'LOCKED'">{{ row.outcome }}</span></td>
              <td class="mono">{{ row.correlationId || '-' }}</td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
  styles: [`
    .page-card { padding: 20px; display: grid; gap: 14px; }
    .head-bar { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 12px; align-items: flex-end; }
    .head-bar h1 { margin: 0; font-size: 20px; }
    .sub { margin: 4px 0 0; font-size: 13px; color: var(--ink-muted); }
    .filters { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .filters .field-input { max-width: 200px; }
  `]
})
export class AuditLogsComponent implements OnInit {
  private readonly api = inject(AdminApiService);
  readonly logs = signal<AuditLogEntry[]>([]);

  actionFilter = '';
  outcomeFilter = '';

  ngOnInit(): void {
    this.loadLogs();
  }

  loadLogs(): void {
    this.api.getAuditLogs({ action: this.actionFilter, outcome: this.outcomeFilter, pageSize: 100 }).subscribe({
      next: (rows) => this.logs.set(rows)
    });
  }
}
