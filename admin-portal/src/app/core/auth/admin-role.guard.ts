import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AdminAuthStore } from './admin-auth.store';
import { AdminRole } from '../models/admin.models';

export const adminAuthGuard: CanActivateFn = () => {
  const store = inject(AdminAuthStore);
  const router = inject(Router);
  if (!store.authRequired() || store.isAuthenticated()) return true;
  return router.createUrlTree(['/access']);
};

export const adminAccessRouteGuard: CanActivateFn = () => {
  const store = inject(AdminAuthStore);
  const router = inject(Router);
  if (!store.authRequired()) return router.createUrlTree(['/']);
  return true;
};

export function adminRolesGuard(...allowedRoles: AdminRole[]): CanActivateFn {
  return () => {
    const store = inject(AdminAuthStore);
    const router = inject(Router);
    if (!store.authRequired()) return true;
    if (!store.isAuthenticated()) return router.createUrlTree(['/access']);
    if (allowedRoles.length === 0 || allowedRoles.includes(store.adminRole())) return true;
    return router.createUrlTree(['/']);
  };
}
