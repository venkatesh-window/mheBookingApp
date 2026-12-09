import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { DriverContextStore } from './driver-context.store';

export const driverContextInterceptor: HttpInterceptorFn = (req, next) => {
  const store = inject(DriverContextStore);
  const token = store.token();

  let cloned = req;
  if (token) {
    cloned = req.clone({
      setHeaders: {
        Authorization: `Bearer ${token}`
      }
    });
  }

  return next(cloned).pipe(
    catchError((err: HttpErrorResponse) => {
      if (err.status === 401) {
        store.setError('Driver device context token missing, expired, or revoked.');
      } else if (err.status === 403) {
        store.setError('Action forbidden for your authorized factory or driver device.');
      }
      return throwError(() => err);
    })
  );
};
