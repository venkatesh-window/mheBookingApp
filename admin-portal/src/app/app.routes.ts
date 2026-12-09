import { Routes } from '@angular/router';
import { adminAccessRouteGuard, adminAuthGuard } from './core/auth/admin-role.guard';
import { AdminAccessComponent } from './features/access/admin-access.component';
import { AlertsQueueComponent } from './features/alerts/alerts-queue.component';
import { AuditLogsComponent } from './features/audit/audit-logs.component';
import { DashboardOverviewComponent } from './features/dashboard/dashboard-overview.component';
import { FleetManagementComponent } from './features/fleet/fleet-management.component';
import { ReportsAnalyticsComponent } from './features/reports/reports-analytics.component';
import { DispatchConfigComponent } from './features/settings/dispatch-config.component';

export const routes: Routes = [
  { path: 'access', component: AdminAccessComponent, canActivate: [adminAccessRouteGuard] },
  { path: '', component: DashboardOverviewComponent, canActivate: [adminAuthGuard] },
  { path: 'alerts', component: AlertsQueueComponent, canActivate: [adminAuthGuard] },
  { path: 'fleet', component: FleetManagementComponent, canActivate: [adminAuthGuard] },
  { path: 'settings', component: DispatchConfigComponent, canActivate: [adminAuthGuard] },
  { path: 'reports', component: ReportsAnalyticsComponent, canActivate: [adminAuthGuard] },
  { path: 'audit', component: AuditLogsComponent, canActivate: [adminAuthGuard] },
  { path: '**', redirectTo: '' }
];
