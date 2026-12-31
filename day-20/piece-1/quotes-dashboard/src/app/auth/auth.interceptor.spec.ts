import {
  HttpClient,
  HttpContext,
  HttpHeaders,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { API_BASE_URL } from '../api.config';
import { REQUIRES_AUTH, authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

/** Which requests are public is covered with the real services in login.component.spec.ts. */
describe('authInterceptor', () => {
  let http: HttpTestingController;
  let auth: AuthService;

  function setup(apiBaseUrl = '/api'): void {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: apiBaseUrl },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  }

  function login(accessToken = 'access-1'): void {
    auth.login({ email: 'user@example.com', password: 'secret' }).subscribe();
    http
      .expectOne((r) => r.url.endsWith('/auth/login'))
      .flush({
        access_token: accessToken,
        refresh_token: 'refresh-1',
        expires_in: 900,
        refresh_token_expires_in: 604800,
      });
  }

  /** Sends a request marked REQUIRES_AUTH and returns it as the backend would receive it. */
  function sendProtected(url: string, headers = new HttpHeaders()) {
    const context = new HttpContext().set(REQUIRES_AUTH, true);
    TestBed.inject(HttpClient)
      .get(url, { context, headers })
      .subscribe({ error: () => undefined });
    return http.expectOne(url);
  }

  const authorization = (url: string) => sendProtected(url).request.headers.get('Authorization');

  afterEach(() => http.verify());

  it('adds the access token, and the refresh token nowhere', () => {
    setup();
    login();
    const { request } = sendProtected('/api/quotes');
    expect(request.headers.get('Authorization')).toBe('Bearer access-1');
    const sent = request.headers.keys().map((name) => request.headers.get(name));
    expect(JSON.stringify([request.urlWithParams, request.body, sent])).not.toContain('refresh-1');
  });

  it.each(['logged out', 'empty token'])('sends no Authorization header: %s', (state) => {
    setup();
    if (state === 'empty token') login('');
    expect(sendProtected('/api/quotes').request.headers.has('Authorization')).toBe(false);
  });

  it('keeps an Authorization header set by the caller, and a 401 to it does not log out', () => {
    setup();
    login();
    const headers = new HttpHeaders({ Authorization: 'Bearer own' });
    const req = sendProtected('/api/quotes', headers);
    expect(req.request.headers.get('Authorization')).toBe('Bearer own');
    req.flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(auth.accessToken()).toBe('access-1');
  });

  it.each([
    'https://evil.test/api/quotes',
    '//evil.test/api/quotes',
    '/apiary/quotes',
    '/api/../other',
  ])('does not send the token to %s, even if the request is marked', (url) => {
    setup();
    login();
    expect(authorization(url)).toBeNull();
  });

  it.each(['https://api.example.com', 'https://api.example.com/v1'])(
    'works with the absolute API base URL %s',
    (baseUrl) => {
      setup(baseUrl);
      login();
      expect(authorization(`${baseUrl}/quotes`)).toBe('Bearer access-1');
      expect(authorization('https://api.example.com.evil.test/v1/quotes')).toBeNull();
      expect(authorization('/api/quotes')).toBeNull();
    },
  );
});
