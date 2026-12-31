import { DOCUMENT } from '@angular/common';
import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { tap } from 'rxjs';

import { API_BASE_URL } from '../api.config';
import { AuthService } from './auth.service';

/** Set to true on requests to protected endpoints. Public requests never carry the token. */
export const REQUIRES_AUTH = new HttpContextToken<boolean>(() => false);

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.context.get(REQUIRES_AUTH)) return next(req);
  // The caller chose its own credentials, so neither replace them nor end our session on a 401.
  if (req.headers.has('Authorization')) return next(req);
  // Even if a request to another site is marked by mistake, the token must not leave our API.
  if (!isApiUrl(req.url, inject(API_BASE_URL), inject(DOCUMENT).baseURI)) return next(req);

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

/** Compares resolved URLs: a text prefix would accept /apiary, or https://api.example.com.evil.test. */
function isApiUrl(url: string, apiBaseUrl: string, documentUrl: string): boolean {
  const target = new URL(url, documentUrl);
  const api = new URL(apiBaseUrl, documentUrl);
  // The path of an API at the root of its host is already '/'; adding another would match nothing.
  const apiPath = api.pathname.endsWith('/') ? api.pathname : `${api.pathname}/`;
  return target.origin === api.origin && target.pathname.startsWith(apiPath);
}
