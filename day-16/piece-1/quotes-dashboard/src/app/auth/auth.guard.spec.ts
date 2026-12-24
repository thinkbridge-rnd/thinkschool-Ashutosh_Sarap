import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { routes } from '../app.routes';
import { httpInterceptors } from '../http-interceptors';
import { AuthService } from './auth.service';

/** Uses the app's real routes, so a route that lost its guard fails here. */
describe('authGuard', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  const url = () => TestBed.inject(Router).url;
  const heading = () => harness.routeNativeElement?.querySelector('h1')?.textContent;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors(httpInterceptors)),
        provideHttpClientTesting(),
        provideRouter(routes),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  afterEach(() => http.verify());

  async function logInOnPage(): Promise<void> {
    const el = harness.routeNativeElement!;
    for (const id of ['email', 'password']) {
      const input = el.querySelector<HTMLInputElement>(`#${id}`)!;
      input.value = 'user@example.com';
      input.dispatchEvent(new Event('input'));
    }
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    http.expectOne('/api/auth/login').flush({
      access_token: 'access-1',
      refresh_token: 'refresh-1',
      expires_in: 900,
      refresh_token_expires_in: 604800,
    });
    await harness.fixture.whenStable();
  }

  describe.each([
    ['/quotes/new', 'Add Quote'],
    ['/quotes/new-signal', 'Create Quote – Signal Forms'],
    ['/quotes/abc', 'Quote details'], // an invalid id, so the page sends no request
  ])('%s', (path, pageHeading) => {
    it('logged out: opens /login instead, and returns after the login', async () => {
      await harness.navigateByUrl(path);
      expect(url()).toBe(`/login?returnUrl=${encodeURIComponent(path)}`);
      expect(heading()).toBe('Login');

      await logInOnPage();
      expect(url()).toBe(path);
      expect(heading()).toBe(pageHeading);
    });

    it('redirects again after the session was cleared', async () => {
      await harness.navigateByUrl('/login');
      await logInOnPage();
      http.expectOne((r) => r.url === '/api/quotes');
      TestBed.inject(AuthService).clearSession();
      await harness.navigateByUrl(path);
      expect(heading()).toBe('Login');
    });
  });

  it.each(['https://evil.example/x', '//evil.example/x'])(
    'a foreign returnUrl (%s) ends on the list of this app',
    async (returnUrl) => {
      await harness.navigateByUrl(`/login?returnUrl=${encodeURIComponent(returnUrl)}`);
      await logInOnPage();
      expect(url()).toBe('/quotes');
      http.expectOne((r) => r.url === '/api/quotes');
    },
  );
});
