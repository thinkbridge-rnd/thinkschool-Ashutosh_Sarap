import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { defer, retry, throwError, timer } from 'rxjs';

/** Retries after the first attempt. Two keep the longest extra wait at 1.5 s, behind the loading text. */
export const MAX_RETRIES = 2;
/** Longest wait before the first retry; it doubles for each further one. */
export const BASE_DELAY_MS = 500;

/**
 * 0 is a network error. 500 is included because GlobalExceptionHandler reports everything that
 * way, also a short database outage, and so does the `ng serve` proxy while the backend restarts.
 * Every 4xx is left out: the same request would get the same answer.
 */
const TRANSIENT_STATUSES: readonly number[] = [0, 500, 502, 503, 504];

/**
 * Repeats failed GET requests only. A POST may have been saved even though its response was
 * lost, so repeating it could create a duplicate. Unsubscribing also cancels a pending wait.
 */
export const retryInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.method !== 'GET') return next(req);

  // defer: retry() only subscribes again, so without it the interceptors after this one would run
  // once and every retry would repeat the token of the first attempt.
  return defer(() => next(req)).pipe(
    retry({
      count: MAX_RETRIES, // after the last retry, the original error is passed on
      delay: (error: unknown, attempt) =>
        isTransient(error) ? timer(backoff(attempt)) : throwError(() => error),
    }),
  );
};

function isTransient(error: unknown): boolean {
  return error instanceof HttpErrorResponse && TRANSIENT_STATUSES.includes(error.status);
}

/** Between half and all of 500 ms, 1000 ms...: random, so many clients do not retry in step. */
function backoff(attempt: number): number {
  const longest = BASE_DELAY_MS * 2 ** (attempt - 1);
  return longest / 2 + (Math.random() * longest) / 2;
}
