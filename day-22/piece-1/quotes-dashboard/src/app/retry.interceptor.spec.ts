import {
  HttpClient,
  HttpContext,
  HttpErrorResponse,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { ApiError } from './api-error';
import { REQUIRES_AUTH } from './auth/auth.interceptor';
import { AuthService } from './auth/auth.service';
import { httpInterceptors } from './http-interceptors';
import { BASE_DELAY_MS, MAX_RETRIES, retryInterceptor } from './retry.interceptor';

const URL = '/api/quotes';

describe('retryInterceptor', () => {
  let http: HttpTestingController;
  let client: HttpClient;

  function setup(interceptors = [retryInterceptor]): void {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors(interceptors)), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    client = TestBed.inject(HttpClient);
  }

  function fail(status: number): void {
    const req = http.expectOne(URL);
    if (status === 0) req.error(new ProgressEvent('error'));
    else req.flush(null, { status, statusText: 'x' });
  }

  beforeEach(() => {
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(1); // the longest possible waits
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
    http.verify();
  });

  it.each([0, 500, 502, 503, 504])('retries a GET after status %i and then succeeds', (status) => {
    setup();
    const next = vi.fn();
    client.get(URL).subscribe(next);

    fail(status);
    vi.advanceTimersByTime(BASE_DELAY_MS);
    http.expectOne(URL).flush('ok');

    expect(next).toHaveBeenCalledExactlyOnceWith('ok');
  });

  it('waits twice as long before each retry, then stops and passes on the original error', () => {
    setup();
    const error = vi.fn();
    client.get(URL).subscribe({ error });

    fail(503);
    for (let n = 0; n < MAX_RETRIES; n++) {
      vi.advanceTimersByTime(BASE_DELAY_MS * 2 ** n - 1);
      http.expectNone(URL);
      vi.advanceTimersByTime(1);
      expect(error).not.toHaveBeenCalled();
      fail(503);
    }

    vi.advanceTimersByTime(60_000);
    http.expectNone(URL);
    expect(error).toHaveBeenCalledOnce();
    expect(error.mock.calls[0][0]).toBeInstanceOf(HttpErrorResponse);
    expect(error.mock.calls[0][0].status).toBe(503);
  });

  it('jitter shortens the wait to no less than half', () => {
    setup();
    vi.mocked(Math.random).mockReturnValue(0);
    client.get(URL).subscribe();
    fail(503);
    vi.advanceTimersByTime(BASE_DELAY_MS / 2 - 1);
    http.expectNone(URL);
    vi.advanceTimersByTime(1);
    http.expectOne(URL).flush('ok');
  });

  it.each([400, 401, 403, 404, 409, 429, 501])('does not retry a GET after status %i', (status) => {
    setup();
    const error = vi.fn();
    client.get(URL).subscribe({ error });
    fail(status);
    expect(error).toHaveBeenCalledOnce(); // at once, not after a wait
    vi.advanceTimersByTime(60_000);
    http.expectNone(URL);
  });

  it.each(['POST', 'PUT', 'PATCH', 'DELETE'])('never retries %s', (method) => {
    setup();
    const error = vi.fn();
    client.request(method, URL).subscribe({ error });
    fail(503);
    expect(error).toHaveBeenCalledOnce();
    vi.advanceTimersByTime(60_000);
    http.expectNone(URL);
  });

  it('unsubscribing during the wait cancels the retry', () => {
    setup();
    const subscription = client.get(URL).subscribe();
    fail(503);
    subscription.unsubscribe();
    expect(vi.getTimerCount()).toBe(0);
    vi.advanceTimersByTime(60_000);
    http.expectNone(URL);
  });

  describe('in the full interceptor chain', () => {
    beforeEach(() => setup(httpInterceptors));

    it('maps the error to an ApiError only after the last attempt', () => {
      const error = vi.fn();
      client.get(URL).subscribe({ error });
      fail(503);
      vi.advanceTimersByTime(BASE_DELAY_MS);
      fail(503);
      vi.advanceTimersByTime(BASE_DELAY_MS * 2);
      expect(error).not.toHaveBeenCalled();
      fail(503);
      expect(error.mock.calls[0][0]).toBeInstanceOf(ApiError);
      expect(error.mock.calls[0][0].status).toBe(503);
    });

    it('reads the token again for each attempt', () => {
      const token = vi.spyOn(TestBed.inject(AuthService), 'accessToken').mockReturnValue('old');
      client.get(URL, { context: new HttpContext().set(REQUIRES_AUTH, true) }).subscribe();
      const first = http.expectOne(URL);
      expect(first.request.headers.get('Authorization')).toBe('Bearer old');
      first.flush(null, { status: 503, statusText: 'x' });

      token.mockReturnValue('new');
      vi.advanceTimersByTime(BASE_DELAY_MS);
      const second = http.expectOne(URL);
      expect(second.request.headers.get('Authorization')).toBe('Bearer new');
      second.flush('ok');
    });
  });
});
