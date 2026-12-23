import { HttpInterceptorFn } from '@angular/common/http';

import { apiErrorInterceptor } from './api-error.interceptor';
import { authInterceptor } from './auth/auth.interceptor';
import { retryInterceptor } from './retry.interceptor';

/**
 * The app's interceptors; the specs use this same list. A request passes them top to bottom, a
 * response or error bottom to top, so the order matters:
 * - apiError is outermost: it maps only the final error, after the retries. The two below
 *   still see the raw HttpErrorResponse and its status.
 * - retry is outside auth, so every attempt reads the current token again.
 */
export const httpInterceptors: HttpInterceptorFn[] = [
  apiErrorInterceptor,
  retryInterceptor,
  authInterceptor,
];
