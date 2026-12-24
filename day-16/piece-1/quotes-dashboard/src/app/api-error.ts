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

/** Field name to messages, as in the `errors` object of a ValidationProblemDetails. */
export type ValidationErrors = Readonly<Record<string, readonly string[]>>;

/**
 * Every failed HTTP request, as the services and components see it (see apiErrorInterceptor).
 * `message` is always safe to show to the user; `title` is the backend's own text, for
 * diagnostics; `cause` is the original HttpErrorResponse.
 */
export class ApiError extends Error {
  constructor(
    message: string,
    /** HTTP status, or 0 if no response arrived. */
    readonly status: number,
    readonly title: string | null,
    readonly validationErrors: ValidationErrors | null,
    cause: HttpErrorResponse,
  ) {
    super(message, { cause });
    this.name = 'ApiError';
  }
}

export function toApiError(response: HttpErrorResponse): ApiError {
  // Recognised by shape, not by Content-Type: the backend sends validation problems as
  // application/problem+json, but GlobalExceptionHandler's 500 as application/json.
  const body = isObject(response.error) ? response.error : {};
  const title = typeof body['title'] === 'string' ? body['title'] : null;
  const detail = typeof body['detail'] === 'string' ? body['detail'] : null;
  const validationErrors = readValidationErrors(body['errors']);

  return new ApiError(
    friendlyMessage(response.status, title, detail, validationErrors),
    response.status,
    title,
    validationErrors,
    response,
  );
}

/** Text for any error a service can emit. */
export function describeError(error: unknown): string {
  return error instanceof ApiError || error instanceof UnexpectedResponseError
    ? error.message
    : 'Something went wrong. Please try again.';
}

function friendlyMessage(
  status: number,
  title: string | null,
  detail: string | null,
  validationErrors: ValidationErrors | null,
): string {
  if (status === 0) {
    return 'Unable to connect to the server. Check your connection and try again.';
  }
  if (status === 400) {
    // Both are written for the caller: `errors` by request validation, `detail` by DomainExceptionHandler.
    if (validationErrors) return Object.values(validationErrors).flat().join(' ');
    return detail ?? 'Please check your input and try again.';
  }
  if (status === 401) return 'Your session is invalid or has expired. Please sign in again.';
  if (status === 403) return 'You do not have permission to do that.';
  if (status === 404) return 'The requested item was not found.';
  if (status >= 500) {
    // The backend's own 500 always has a title. Without one, something in front of it answered:
    // a gateway, or the `ng serve` proxy, which sends an empty 500 when the backend is down.
    return title
      ? 'Something went wrong on the server. Please try again later.'
      : 'The server is not available right now. Please try again later.';
  }
  return 'The request could not be completed. Please try again.';
}

/** The usable messages in `errors`, or null if there are none. */
function readValidationErrors(errors: unknown): ValidationErrors | null {
  if (!isObject(errors)) return null;
  const entries = Object.entries(errors)
    .map(([field, messages]): [string, string[]] => [
      field,
      Array.isArray(messages) ? messages.filter((m) => typeof m === 'string') : [],
    ])
    .filter(([, messages]) => messages.length > 0);
  return entries.length > 0 ? Object.fromEntries(entries) : null;
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}
