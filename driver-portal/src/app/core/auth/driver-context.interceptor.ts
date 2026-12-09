import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { DriverContextStore } from './driver-context.store';

export const driverContextInterceptor: HttpInterceptorFn = (req, next) => {
  const store = inject(DriverContextStore);
  const token = store.token();
  const factoryId = store.selectedFactoryId();
  const driverId = store.selectedDriverId();

  let headers = req.headers.set('X-Portal-Role', 'DRIVER_PORTAL');
  if (factoryId) {
    headers = headers.set('X-Factory-Id', factoryId);
  }
  if (driverId) {
    headers = headers.set('X-Driver-Id', driverId);
  }
  if (token && store.authRequired()) {
    headers = headers.set('Authorization', `Bearer ${token}`);
  }

  return next(req.clone({ headers })).pipe(
    catchError((err: HttpErrorResponse) => {
      if (err.status === 404 && (err.error?.title === 'NO_ACTIVE_FACTORY' || err.error?.title === 'NO_ACTIVE_DRIVER')) {
        store.setError(err.error?.detail || 'No active factory or driver found in database yet. Import factory and driver data in the backend first.');
      } else if (err.status === 401) {
        store.setError('Driver device context token missing, expired, or revoked.');
      } else if (err.status === 403) {
        store.setError('Action forbidden for your authorized factory or driver device.');
      }
      return throwError(() => err);
    })
  );
};
