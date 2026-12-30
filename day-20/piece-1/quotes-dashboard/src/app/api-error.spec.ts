import {
  HttpClient,
  HttpErrorResponse,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { ApiError, describeError } from './api-error';
import { apiErrorInterceptor } from './api-error.interceptor';

const URL = '/api/quotes';
const NETWORK = 'Unable to connect to the server. Check your connection and try again.';
const SERVER_ERROR = 'Something went wrong on the server. Please try again later.';
const UNAVAILABLE = 'The server is not available right now. Please try again later.';
const CHECK_INPUT = 'Please check your input and try again.';

/** The backend bodies are the ones pinned by Quotes.Tests.Integration/ApiContractTests.cs. */
describe('apiErrorInterceptor', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([apiErrorInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function errorFrom(answer: (req: ReturnType<HttpTestingController['expectOne']>) => void) {
    let error: unknown;
    TestBed.inject(HttpClient)
      .get(URL)
      .subscribe({ error: (e: unknown) => (error = e) });
    answer(http.expectOne(URL));
    expect(error).toBeInstanceOf(ApiError);
    return error as ApiError;
  }

  const failWith = (status: number, body: string | object | null) =>
    errorFrom((req) => req.flush(body, { status, statusText: 'x' }));

  it('maps ValidationProblemDetails: field errors and the backend message', () => {
    const error = failWith(400, {
      type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
      title: 'One or more validation errors occurred.',
      status: 400,
      errors: { size: ['Size must be between 1 and 100.'] },
    });
    expect(error.status).toBe(400);
    expect(error.title).toBe('One or more validation errors occurred.');
    expect(error.validationErrors).toEqual({ size: ['Size must be between 1 and 100.'] });
    expect(error.message).toBe('Size must be between 1 and 100.');
  });

  it('joins the messages of several fields', () => {
    const errors = { page: ['Bad page.'], size: ['Bad size.', 'Really bad.'] };
    expect(failWith(400, { errors }).message).toBe('Bad page. Bad size. Really bad.');
  });

  it('maps ProblemDetails (500) without showing the backend texts', () => {
    const error = failWith(500, {
      type: 'about:blank',
      title: 'An unexpected error occurred.',
      status: 500,
      detail: 'SqlException at QuoteRepository.cs:42',
      instance: URL,
    });
    expect(error.message).toBe(SERVER_ERROR);
    expect(error.title).toBe('An unexpected error occurred.');
    expect(error.validationErrors).toBeNull();
  });

  it('shows the detail of a broken business rule (400 from DomainExceptionHandler)', () => {
    const body = {
      title: 'A business rule was violated.',
      status: 400,
      detail: 'Name is required.',
    };
    expect(failWith(400, body).message).toBe('Name is required.');
  });

  it.each<[string, number, string | object | null, string]>([
    ['empty 400', 400, null, CHECK_INPUT],
    ['errors is not an object', 400, { errors: 'nope' }, CHECK_INPUT],
    ['errors is an array', 400, { errors: ['nope'] }, CHECK_INPUT],
    ['errors has no text messages', 400, { errors: { page: [1, null], size: 'x' } }, CHECK_INPUT],
    ['title and detail are not strings', 400, { title: 1, detail: {} }, CHECK_INPUT],
    ['HTML page from a gateway', 502, '<html>Bad gateway</html>', UNAVAILABLE],
    ['empty 500 from the dev proxy', 500, '', UNAVAILABLE],
    ['empty 401', 401, null, 'Your session is invalid or has expired. Please sign in again.'],
    ['empty 403', 403, null, 'You do not have permission to do that.'],
    ['empty 404', 404, null, 'The requested item was not found.'],
    ['any other status', 418, null, 'The request could not be completed. Please try again.'],
  ])('%s: keeps the status and falls back to a friendly text', (_, status, body, message) => {
    const error = failWith(status, body);
    expect(error.status).toBe(status);
    expect(error.message).toBe(message);
    expect(error.validationErrors).toBeNull();
  });

  it('maps a network failure to status 0', () => {
    const error = errorFrom((req) => req.error(new ProgressEvent('error')));
    expect(error.status).toBe(0);
    expect(error.message).toBe(NETWORK);
  });

  it('keeps the original HttpErrorResponse as the cause', () => {
    expect(failWith(404, null).cause).toBeInstanceOf(HttpErrorResponse);
  });

  it('describeError does not show the text of an unknown error', () => {
    expect(describeError(new TypeError('x is undefined'))).toBe(
      'Something went wrong. Please try again.',
    );
  });
});
