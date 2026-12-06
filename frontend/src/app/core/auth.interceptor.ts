import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';

const AUTH_ENDPOINTS = ['/api/auth/login', '/api/auth/register', '/api/auth/refresh', '/api/auth/logout'];

function withToken(req: HttpRequest<unknown>, token: string | null): HttpRequest<unknown> {
  return token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;
}

/**
 * Attaches the in-memory access token to same-origin /api requests. On a 401 it performs one silent refresh and
 * retries the request; if refresh fails the user is signed out locally and sent to the login page.
 * A 403 with code "password_change_required" redirects to the change-password page.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.url.startsWith('/api/')) return next(req);

  const auth = inject(AuthService);
  const router = inject(Router);
  const isAuthCall = AUTH_ENDPOINTS.some(e => req.url.startsWith(e));

  return next(withToken(req, auth.token)).pipe(
    catchError((err: unknown) => {
      if (!(err instanceof HttpErrorResponse)) return throwError(() => err);

      if (err.status === 403 && err.error?.code === 'password_change_required') {
        void router.navigateByUrl('/change-password');
        return throwError(() => err);
      }

      if (err.status !== 401 || isAuthCall) return throwError(() => err);

      return auth.refresh().pipe(
        switchMap(token => next(withToken(req, token))),
        catchError(refreshErr => {
          auth.clear();
          void router.navigate(['/login'], { queryParams: { expired: 1 } });
          return throwError(() => refreshErr);
        }),
      );
    }),
  );
};
