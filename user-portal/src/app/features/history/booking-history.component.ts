import { CommonModule } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { UserPortalApiService } from '../../core/api/user-portal-api.service';
import { FactoryContextStore } from '../../core/auth/factory-context.store';
import { BookingResponse, PilotFeedbackItem } from '../../core/models/user-portal.models';

@Component({
  selector: 'app-booking-history',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  template: `
    <div class="cat-card history-card">
      <div class="head-row">
        <div>
          <h1>Factory MHE Booking Ledger</h1>
          <p>Scoped strictly to {{ store.factory()?.factoryName || 'authorized factory' }}.</p>
        </div>
        <div class="head-actions">
          <button type="button" class="btn btn-secondary" (click)="showFeedbackForm.set(!showFeedbackForm())">
            {{ showFeedbackForm() ? 'Hide Pilot Feedback' : 'Report Pilot Feedback' }}
          </button>
          <a routerLink="/" class="btn btn-primary">New Request</a>
        </div>
      </div>

      @if (feedbackNotice()) {
        <div class="notice-strip" role="status">{{ feedbackNotice() }}</div>
      }

      @if (showFeedbackForm()) {
        <div class="feedback-panel">
          <h3>Pilot &amp; Floor Operations Feedback</h3>
          <div class="pill-row">
            @for (cat of feedbackCategories; track cat) {
              <button
                type="button"
                class="pill-btn"
                [class.active]="fbCategory === cat"
                (click)="fbCategory = cat">{{ cat }}</button>
            }
          </div>
          <div class="pill-row">
            @for (sev of ['INFO', 'WARNING', 'CRITICAL']; track sev) {
              <button
                type="button"
                class="pill-btn"
                [class.active]="fbSeverity === sev"
                (click)="fbSeverity = $any(sev)">{{ sev }}</button>
            }
          </div>
          <div class="fb-fields">
            <input class="fb-input" placeholder="Booking Reference (optional)" [(ngModel)]="fbBookingRef" />
            <input class="fb-input" placeholder="Short summary title" [(ngModel)]="fbTitle" />
          </div>
          <textarea rows="3" class="fb-input" placeholder="Describe booking failure, location mismatch, wait delay, or usability feedback..." [(ngModel)]="fbDescription"></textarea>
          <div>
            <button type="button" class="btn btn-primary" [disabled]="submittingFeedback()" (click)="submitFeedback()">
              {{ submittingFeedback() ? 'Submitting...' : 'Submit Feedback' }}
            </button>
          </div>
        </div>
      }

      @if (loading()) {
        <div class="empty">Loading booking history...</div>
      } @else if (bookings().length === 0) {
        <div class="empty">No bookings recorded for this factory yet.</div>
      } @else {
        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Reference</th>
                <th>Category</th>
                <th>Pickup / Drop</th>
                <th>Asset #</th>
                <th>Status</th>
                <th>Action</th>
              </tr>
            </thead>
            <tbody>
              @for (b of bookings(); track b.bookingId) {
                <tr>
                  <td class="mono">{{ b.bookingReference }}</td>
                  <td>{{ b.mheTypeName }}</td>
                  <td>{{ b.pickup.label }} to {{ b.drop.label }}</td>
                  <td class="mono">{{ b.allocatedMheAsset?.assetNumber || 'Pending' }}</td>
                  <td><span class="status-pill">{{ b.status }}</span></td>
                  <td class="act-cell">
                    @if (b.status === 'CREATED' || b.status === 'SEARCHING_FOR_DRIVER' || b.status === 'DRIVER_NOT_FOUND') {
                      <a [routerLink]="['/bookings', b.bookingId, 'dispatch']" class="link-btn">Dispatch</a>
                    } @else {
                      <a [routerLink]="['/bookings', b.bookingId, 'track']" class="link-btn">View</a>
                    }
                    <button type="button" class="link-btn link-reset" (click)="prefillFeedback(b.bookingReference)">Feedback</button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
      @if (myFeedback().length > 0) {
        <div class="fb-history">
          <h3>Submitted Pilot Feedback ({{ myFeedback().length }})</h3>
          @for (fb of myFeedback(); track fb.id) {
            <div class="fb-row">
              <div>
                <strong>{{ fb.title }}</strong>
                <div class="fb-meta">{{ fb.category }} · {{ fb.severity }} · Ref: {{ fb.bookingReference || 'General' }}</div>
              </div>
              <span class="status-pill">{{ fb.status }}</span>
            </div>
          }
        </div>
      }
    </div>
  `,
  styles: [`
    .history-card {
      padding: 20px;
    }

    .head-actions { display: flex; gap: 8px; flex-wrap: wrap; }
    .notice-strip { margin-bottom: 12px; padding: 10px 12px; border-radius: var(--radius-sm); background: var(--status-info-bg); color: var(--status-info); font-weight: 600; font-size: 13px; }
    .feedback-panel { margin-bottom: 16px; padding: 14px; border: 1px solid var(--border-strong); border-radius: var(--radius-md); background: var(--bg-canvas); display: grid; gap: 10px; }
    .feedback-panel h3, .fb-history h3 { margin: 0; font-size: 15px; }
    .pill-row { display: flex; flex-wrap: wrap; gap: 6px; }
    .pill-btn { padding: 5px 10px; border-radius: 999px; border: 1px solid var(--border-strong); background: var(--bg-surface); font-size: 11px; font-weight: 700; cursor: pointer; &.active { background: var(--bg-header); color: var(--accent-primary); border-color: var(--bg-header); } }
    .fb-fields { display: grid; gap: 8px; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); }
    .fb-input { width: 100%; padding: 8px 10px; border: 1px solid var(--border-strong); border-radius: var(--radius-sm); background: var(--bg-surface); font-size: 13px; }
    .act-cell { display: flex; gap: 10px; align-items: center; }
    .link-reset { background: transparent; border: none; padding: 0; cursor: pointer; font-size: 13px; }
    .fb-history { margin-top: 18px; display: grid; gap: 8px; }
    .fb-row { display: flex; justify-content: space-between; align-items: center; padding: 10px 12px; border: 1px solid var(--border-hairline); border-radius: var(--radius-sm); background: var(--bg-canvas); }
    .fb-meta { font-size: 12px; color: var(--ink-muted); }

    .head-row {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 12px;
      margin-bottom: 16px;
      flex-wrap: wrap;

      h1 { margin: 0; font-size: 20px; }
      p { margin: 4px 0 0; font-size: 13px; color: var(--ink-secondary); }
    }

    .table-wrap {
      overflow-x: auto;
    }

    table {
      width: 100%;
      border-collapse: collapse;
      font-size: 14px;
    }

    th, td {
      padding: 10px 12px;
      text-align: left;
      border-bottom: 1px solid var(--border-hairline);
    }

    th {
      font-size: 12px;
      text-transform: uppercase;
      color: var(--ink-muted);
    }

    .mono { font-family: var(--font-mono); font-weight: 700; }

    .link-btn {
      font-weight: 700;
      color: var(--status-info);
      text-decoration: none;
    }

    .empty {
      padding: 24px;
      text-align: center;
      color: var(--ink-secondary);
    }
  `]
})
export class BookingHistoryComponent implements OnInit {
  private readonly api = inject(UserPortalApiService);
  readonly store = inject(FactoryContextStore);

  readonly loading = signal(true);
  readonly bookings = signal<BookingResponse[]>([]);
  readonly myFeedback = signal<PilotFeedbackItem[]>([]);
  readonly showFeedbackForm = signal(false);
  readonly submittingFeedback = signal(false);
  readonly feedbackNotice = signal<string | null>(null);

  readonly feedbackCategories = [
    'BOOKING_FAILURE',
    'LOCATION_INCORRECT',
    'GPS_ACCURACY',
    'ROUTE_ISSUE',
    'DISPATCH_DELAY',
    'EMPLOYEE_USABILITY',
    'MHE_AVAILABILITY',
    'OTHER'
  ];

  fbCategory = 'EMPLOYEE_USABILITY';
  fbSeverity: 'INFO' | 'WARNING' | 'CRITICAL' = 'WARNING';
  fbBookingRef = '';
  fbTitle = '';
  fbDescription = '';

  ngOnInit(): void {
    if (!this.store.isProvisioned()) {
      this.loading.set(false);
      return;
    }
    this.api.listBookings().subscribe({
      next: (list) => {
        this.bookings.set(list);
        this.loading.set(false);
      },
      error: () => this.loading.set(false)
    });
    this.api.listMyPilotFeedback().subscribe({
      next: (items) => this.myFeedback.set(items),
      error: () => undefined
    });
  }

  prefillFeedback(bookingRef: string): void {
    this.fbBookingRef = bookingRef;
    this.showFeedbackForm.set(true);
  }

  submitFeedback(): void {
    if (!this.fbTitle.trim() || !this.fbDescription.trim()) {
      this.feedbackNotice.set('Please enter both a short title and description.');
      return;
    }
    this.submittingFeedback.set(true);
    this.api.submitPilotFeedback({
      category: this.fbCategory,
      severity: this.fbSeverity,
      title: this.fbTitle.trim(),
      description: this.fbDescription.trim(),
      bookingReference: this.fbBookingRef.trim() || null
    }).subscribe({
      next: (created) => {
        this.submittingFeedback.set(false);
        this.feedbackNotice.set(`Pilot feedback ${created.id.slice(0, 8)} recorded.`);
        this.fbTitle = '';
        this.fbDescription = '';
        this.fbBookingRef = '';
        this.showFeedbackForm.set(false);
        this.myFeedback.update((list) => [created, ...list]);
      },
      error: (err) => {
        this.submittingFeedback.set(false);
        this.feedbackNotice.set(err?.error?.detail || 'Failed to submit pilot feedback.');
      }
    });
  }
}
