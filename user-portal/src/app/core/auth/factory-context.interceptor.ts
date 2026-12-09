import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { FactoryContextStore } from './factory-context.store';

export const factoryContextInterceptor: HttpInterceptorFn = (req, next) => {
  const store = inject(FactoryContextStore);
  const token = store.token();
  const factoryId = store.selectedFactoryId();

  let headers = req.headers.set('X-Portal-Role', 'USER_PORTAL');
  if (factoryId) {
    headers = headers.set('X-Factory-Id', factoryId);
  }
  if (token && store.authRequired()) {
    headers = headers.set('Authorization', `Bearer ${token}`);
  }

  return next(req.clone({ headers })).pipe(
    catchError((err: HttpErrorResponse) => {
      if (err.status === 404 && err.error?.title === 'NO_ACTIVE_FACTORY') {
        store.setError('No active factory found in database yet. Import factory data in the backend first.');
      } else if (err.status === 401) {
        store.setError('Factory context token missing, expired, or revoked.');
      } else if (err.status === 403) {
        store.setError('Cross-factory or unauthorized action rejected by server.');
      }
      return throwError(() => err);
    })
  );
};
