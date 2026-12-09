import { CommonModule } from '@angular/common';
import { Component, OnInit, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AdminApiService } from './core/api/admin-api.service';
import { AdminAuthStore } from './core/auth/admin-auth.store';
import { AdminIconComponent } from './shared/components/admin-icon.component';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, RouterOutlet, RouterLink, RouterLinkActive, AdminIconComponent],
  template: `
    <div class="admin-shell">
      <header class="top-nav">
        <div class="brand">
          <div class="cat-badge">CAT</div>
          <div>
            <div class="brand-title">MHE Factory Command Center</div>
            <div class="brand-sub">Operations · Fleet · Security</div>
          </div>
        </div>

        @if (store.isAuthenticated()) {
          <nav class="nav-links" aria-label="Admin sections">
            <a routerLink="/" [routerLinkActiveOptions]="{ exact: true }" routerLinkActive="is-active" class="nav-link">
              <app-admin-icon name="dashboard" [size]="15" /><span>Live Operations</span>
            </a>
            <a routerLink="/alerts" routerLinkActive="is-active" class="nav-link">
              <app-admin-icon name="alert" [size]="15" /><span>Alerts</span>
            </a>
            <a routerLink="/fleet" routerLinkActive="is-active" class="nav-link">
              <app-admin-icon name="truck" [size]="15" /><span>Fleet &amp; Roads</span>
            </a>
            <a routerLink="/settings" routerLinkActive="is-active" class="nav-link">
              <app-admin-icon name="settings" [size]="15" /><span>Dispatch &amp; Access</span>
            </a>
            <a routerLink="/reports" routerLinkActive="is-active" class="nav-link">
              <app-admin-icon name="chart" [size]="15" /><span>Analytics</span>
            </a>
            <a routerLink="/audit" routerLinkActive="is-active" class="nav-link">
              <app-admin-icon name="shield" [size]="15" /><span>Audit Logs</span>
            </a>
          </nav>

          <div class="role-cluster">
            @for (f of store.factories(); track f.id) {
              <button
                type="button"
                class="factory-chip"
                [class.is-active]="store.activeFactoryId() === f.id"
                (click)="selectFactory(f.id)">
                {{ f.code }}
              </button>
            }
            @if (store.authRequired()) {
              <span class="role-pill">{{ store.adminRole() }}</span>
              <button type="button" class="signout-btn" (click)="logout()">Disconnect</button>
            } @else {
              <span class="role-pill">OPEN ACCESS</span>
            }
          </div>
        }
      </header>

      <main class="main-wrap">
        <router-outlet />
      </main>
    </div>
  `,
  styles: [`
    .admin-shell { min-height: 100vh; display: flex; flex-direction: column; }
    .top-nav {
      background: var(--bg-header);
      color: var(--ink-inverse);
      padding: 12px 20px;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 14px;
      border-bottom: 3px solid var(--accent-primary);
    }
    .brand { display: flex; align-items: center; gap: 10px; }
    .cat-badge {
      background: var(--accent-primary);
      color: #11161c;
      font-weight: 900;
      padding: 4px 8px;
      border-radius: 4px;
      font-size: 13px;
      letter-spacing: 0.06em;
    }
    .brand-title { font-weight: 700; font-size: 15px; }
    .brand-sub { font-size: 11px; color: #9aa6b4; }
    .nav-links { display: flex; flex-wrap: wrap; gap: 6px; }
    .nav-link {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      padding: 7px 12px;
      border-radius: 6px;
      color: #cfd8e3;
      text-decoration: none;
      font-size: 13px;
      font-weight: 600;
      &:hover { background: var(--bg-header-elevated); color: #ffffff; }
      &.is-active { background: var(--accent-primary); color: #11161c; }
    }
    .role-cluster { display: flex; align-items: center; gap: 10px; }
    .role-pill {
      padding: 4px 10px;
      border-radius: 999px;
      background: var(--bg-header-elevated);
      border: 1px solid #354150;
      font-size: 11px;
      font-weight: 700;
      color: var(--accent-primary);
    }
    .signout-btn {
      padding: 6px 10px;
      border-radius: 6px;
      border: 1px solid #354150;
      background: transparent;
      color: #cfd8e3;
      font-size: 12px;
      cursor: pointer;
    }
    .factory-chip {
      padding: 4px 10px;
      border-radius: 999px;
      background: transparent;
      border: 1px solid #354150;
      color: #cfd8e3;
      font-size: 11px;
      font-weight: 700;
      cursor: pointer;
      &.is-active { background: var(--accent-primary); border-color: var(--accent-primary); color: #11161c; }
    }
    .main-wrap { width: 100%; max-width: 1400px; margin: 0 auto; padding: 20px 16px 36px; flex: 1; }
  `]
})
export class AppComponent implements OnInit {
  readonly store = inject(AdminAuthStore);
  private readonly api = inject(AdminApiService);
  private readonly router = inject(Router);

  ngOnInit(): void {
    if (!this.store.authRequired() && this.router.url.startsWith('/access')) {
      void this.router.navigate(['/']);
    }

    if (this.store.isAuthenticated()) {
      this.api.listFactories().subscribe({
        next: (facts) => this.store.setFactories(facts),
        error: () => undefined
      });
    }
  }

  selectFactory(factoryId: string): void {
    this.store.setSelectedFactoryId(factoryId);
  }

  logout(): void {
    this.store.signOut();
    if (this.store.authRequired()) {
      void this.router.navigate(['/access']);
    }
  }
}
