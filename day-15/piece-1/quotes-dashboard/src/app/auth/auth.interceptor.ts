import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { tap } from 'rxjs';

import { AuthService } from './auth.service';

/** Set to true on requests to protected endpoints. Public requests never carry the token. */
export const REQUIRES_AUTH = new HttpContextToken<boolean>(() => false);

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.context.get(REQUIRES_AUTH)) return next(req);

  const auth = inject(AuthService);
  const token = auth.accessToken();
  // Without a token the request is still sent: the API decides, and answers 401.
  const outgoing = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;

  return next(outgoing).pipe(
    tap({
      error: (error: unknown) => {
        // The token is missing, expired or invalid, so stop showing the user as logged in.
        if (error instanceof HttpErrorResponse && error.status === 401) auth.clearSession();
      },
    }),
  );
};
