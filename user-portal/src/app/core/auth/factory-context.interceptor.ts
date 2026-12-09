import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { FactoryContextStore } from './factory-context.store';

export const factoryContextInterceptor: HttpInterceptorFn = (req, next) => {
  const store = inject(FactoryContextStore);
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
        store.setError('Factory context token missing, expired, or revoked.');
      } else if (err.status === 403) {
        store.setError('Cross-factory or unauthorized action rejected by server.');
      }
      return throwError(() => err);
    })
  );
};
