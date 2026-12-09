import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { AdminAuthStore } from './admin-auth.store';

export const adminAuthInterceptor: HttpInterceptorFn = (req, next) => {
  const store = inject(AdminAuthStore);
  const token = store.token();
  const bootstrapKey = store.bootstrapKey();
  const factoryId = store.activeFactoryId();
  let headers = req.headers.set('X-Portal-Role', 'FACTORY_ADMIN');

  if (factoryId) {
    headers = headers.set('X-Factory-Id', factoryId);
  }

  if (store.authRequired() && token) {
    headers = headers.set('Authorization', `Bearer ${token}`);
  } else if (store.authRequired() && bootstrapKey) {
    headers = headers.set('X-Admin-Bootstrap-Key', bootstrapKey);
  }

  return next(req.clone({ headers }));
};
