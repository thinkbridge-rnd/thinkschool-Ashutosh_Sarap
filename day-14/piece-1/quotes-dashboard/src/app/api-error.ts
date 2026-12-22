import { HttpErrorResponse } from '@angular/common/http';

/**
 * Thrown when the API answers 2xx but the JSON does not match the expected DTO
 * (e.g. a property was renamed in the backend). Without this check, http.get<T>
 * would only *claim* the type at compile time and bad data would reach the UI.
 */
export class UnexpectedResponseError extends Error {
  constructor(detail: string) {
    super(`Unexpected response from the Quotes API: ${detail}`);
    this.name = 'UnexpectedResponseError';
  }
}

/**
 * Every error the backend itself produces is RFC 7807 ProblemDetails JSON with a
 * `title` (GlobalExceptionHandler, ValidationProblem). If there is no such body,
 * the response did not come from the API: status 0 (browser network error) or,
 * under `ng serve`, a 500 text/plain answer from the dev proxy when the
 * backend is down.
 */
export function describeError(error: HttpErrorResponse): string {
  const body: unknown = error.error;
  const title =
    typeof body === 'object' && body !== null && 'title' in body && typeof body.title === 'string'
      ? body.title
      : null;

  if (title) {
    return `The Quotes API returned an error (HTTP ${error.status}): ${title}`;
  }
  return 'Could not reach the Quotes API. Is the backend running on http://localhost:5013?';
}

/**
 * The reasons inside a 400 ProblemDetails, or null if there are none:
 * `errors` (field name to messages) from request validation, `detail` from DomainExceptionHandler.
 */
export function describeValidationErrors(error: HttpErrorResponse): string | null {
  const body: unknown = error.error;
  if (error.status !== 400 || typeof body !== 'object' || body === null) return null;

  if ('errors' in body && typeof body.errors === 'object' && body.errors !== null) {
    const messages = Object.values(body.errors)
      .flat()
      .filter((message): message is string => typeof message === 'string');
    if (messages.length > 0) return messages.join(' ');
  }
  return 'detail' in body && typeof body.detail === 'string' ? body.detail : null;
}
