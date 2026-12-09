import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { AdminAuthStore } from './admin-auth.store';

export const adminAuthInterceptor: HttpInterceptorFn = (req, next) => {
  const store = inject(AdminAuthStore);
  const token = store.token();
  const bootstrapKey = store.bootstrapKey();
  let headers = req.headers;

  if (token) {
    headers = headers.set('Authorization', `Bearer ${token}`);
  } else if (bootstrapKey) {
    headers = headers.set('X-Admin-Bootstrap-Key', bootstrapKey);
  }

  return next(req.clone({ headers }));
};
