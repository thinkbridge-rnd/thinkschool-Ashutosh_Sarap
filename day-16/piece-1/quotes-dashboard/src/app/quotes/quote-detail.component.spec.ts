import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { routes } from '../app.routes';
import { AuthService } from '../auth/auth.service';
import { httpInterceptors } from '../http-interceptors';
import { BASE_DELAY_MS, MAX_RETRIES } from '../retry.interceptor';

/** Uses the app's real routes, so the guard, the route order and loadComponent are tested too. */
describe('/quotes/:id', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  const url = () => TestBed.inject(Router).url;
  const text = (testId: string) =>
    harness.routeNativeElement
      ?.querySelector(`[data-testid="${testId}"]`)
      ?.textContent?.replace(/\s+/g, ' ')
      .trim();

  beforeEach(async () => {
    // Only the timer RxJS uses for the retry waits; Angular's own scheduling stays real.
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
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

  afterEach(() => {
    vi.useRealTimers();
    http.verify();
  });

  function logIn(): void {
    TestBed.inject(AuthService).login({ email: 'user@example.com', password: 'x' }).subscribe();
    http.expectOne('/api/auth/login').flush({
      access_token: 'access-1',
      refresh_token: 'refresh-1',
      expires_in: 900,
      refresh_token_expires_in: 604800,
    });
  }

  describe('logged in', () => {
    beforeEach(() => logIn());

    it('requests the quote once, with the token, and shows id, author and text', async () => {
      await harness.navigateByUrl('/quotes/15');
      expect(url()).toBe('/quotes/15');
      expect(text('loading')).toBe('Loading quote #15…');

      const req = http.expectOne('/api/quotes/15'); // fails if there were two
      expect(req.request.method).toBe('GET');
      expect(req.request.headers.get('Authorization')).toBe('Bearer access-1');
      req.flush({ id: 15, author: 'User A', text: 'This is a quote' });
      await harness.fixture.whenStable();

      expect([text('id'), text('author'), text('text')]).toEqual([
        '15',
        'User A',
        'This is a quote',
      ]);
      expect(text('loading')).toBeUndefined();
    });

    it('shows "(no text)" when text is null', async () => {
      await harness.navigateByUrl('/quotes/15');
      http.expectOne('/api/quotes/15').flush({ id: 15, author: 'User A', text: null });
      await harness.fixture.whenStable();
      expect(text('text')).toBe('(no text)');
    });

    it.each(['abc', '0', '-1', '1.5', '1e3', '0x10', '15abc', '%20', '99999999999999999999'])(
      '/quotes/%s is invalid and sends no request',
      async (id) => {
        await harness.navigateByUrl(`/quotes/${id}`);
        expect(text('invalid')).toContain('not a valid quote address');
      },
    );

    it('a missing id is invalid and sends no request', async () => {
      // The router reads the trailing slash as an empty segment, so this matches :id with ''.
      // Typed in the address bar it is the list instead: Location removes the slash first.
      await harness.navigateByUrl('/quotes/');
      expect(text('invalid')).toContain('not a valid quote address');
    });

    it('404 shows "not found" and is not retried', async () => {
      await harness.navigateByUrl('/quotes/999999');
      http.expectOne('/api/quotes/999999').flush(null, { status: 404, statusText: 'Not Found' });
      await harness.fixture.whenStable();
      expect(text('not-found')).toContain('Quote #999999 was not found.');
    });

    it('401 (expired token) ends the session and offers a new login', async () => {
      await harness.navigateByUrl('/quotes/15');
      http.expectOne('/api/quotes/15').flush(null, { status: 401, statusText: 'Unauthorized' });
      await harness.fixture.whenStable();
      expect(text('signed-out')).toContain('Please sign in again.');
      expect(
        harness.routeNativeElement
          ?.querySelector('[data-testid="signed-out"] a')
          ?.getAttribute('href'),
      ).toBe('/login?returnUrl=%2Fquotes%2F15');
      expect(TestBed.inject(AuthService).accessToken()).toBeNull();
    });

    it('a body that breaks the contract shows an error, not bad data', async () => {
      await harness.navigateByUrl('/quotes/15');
      http.expectOne('/api/quotes/15').flush({ quoteId: 15, author: 'User A', text: 'T' });
      await harness.fixture.whenStable();
      expect(text('error')).toContain('Unexpected response from the Quotes API');
    });

    it.each<[string, (req: TestRequest) => void, string]>([
      [
        '500',
        (r) => r.flush({ title: 'x' }, { status: 500, statusText: 'x' }),
        'Something went wrong on the server.',
      ],
      [
        'network failure',
        (r) => r.error(new ProgressEvent('error')),
        'Unable to connect to the server.',
      ],
    ])('%s shows an error, and "Try again" loads the quote', async (_name, fail, message) => {
      await harness.navigateByUrl('/quotes/15');
      for (let attempt = 0; attempt <= MAX_RETRIES; attempt++) {
        fail(http.expectOne('/api/quotes/15'));
        vi.advanceTimersByTime(BASE_DELAY_MS * 2 ** attempt);
      }
      await harness.fixture.whenStable();
      expect(text('error')).toContain(message);

      harness
        .routeNativeElement!.querySelector<HTMLButtonElement>('[data-testid="error"] button')!
        .click();
      await harness.fixture.whenStable();
      expect(text('loading')).toBeDefined();
      http.expectOne('/api/quotes/15').flush({ id: 15, author: 'User A', text: 'T' });
      await harness.fixture.whenStable();
      expect(text('id')).toBe('15');
    });

    it('going from quote 1 to quote 2 cancels the request for quote 1', async () => {
      await harness.navigateByUrl('/quotes/1');
      const first = http.expectOne('/api/quotes/1');
      await harness.navigateByUrl('/quotes/2');
      expect(first.cancelled).toBe(true);
      http.expectOne('/api/quotes/2').flush({ id: 2, author: 'User B', text: 'T' });
      await harness.fixture.whenStable();
      expect(text('id')).toBe('2');
    });

    describe('delete', () => {
      const click = async () => {
        harness
          .routeNativeElement!.querySelector<HTMLButtonElement>('[data-testid="delete"]')!
          .click();
        await harness.fixture.whenStable();
      };
      const deleteRequest = { method: 'DELETE', url: '/api/quotes/15' };

      beforeEach(async () => {
        vi.spyOn(window, 'confirm').mockReturnValue(true);
        await harness.navigateByUrl('/quotes/15');
        http.expectOne('/api/quotes/15').flush({ id: 15, author: 'User A', text: 'T' });
        await harness.fixture.whenStable();
      });

      it('asks first, and sends nothing after Cancel', async () => {
        vi.mocked(window.confirm).mockReturnValue(false);
        await click();
        expect(window.confirm).toHaveBeenCalledWith('Delete quote #15?');
        http.expectNone(deleteRequest);
      });

      it('sends one request with the token, then the list confirms it', async () => {
        await click();
        await click();
        expect(text('delete')).toBe('Deleting…');
        const req = http.expectOne(deleteRequest); // fails if there were two
        expect(req.request.headers.get('Authorization')).toBe('Bearer access-1');
        req.flush(null, { status: 204, statusText: 'No Content' });
        await harness.fixture.whenStable();

        expect(url()).toBe('/quotes');
        http
          .expectOne('/api/quotes?page=1&size=10')
          .flush({ items: [{ id: 1, author: 'A', text: 'T' }], page: 1, size: 10, totalCount: 1 });
        await harness.fixture.whenStable();
        expect(text('notice')).toBe('Quote #15 was deleted.');
      });

      it.each([
        [401, 'The quote was not deleted. Your session is invalid or has expired.'],
        [403, 'You can only delete quotes that you added yourself.'],
        [404, 'This quote was already deleted.'],
        [500, 'The quote was not deleted. The server is not available right now.'],
      ])(
        'HTTP %i keeps the quote on screen, shows why, and can be retried',
        async (status, message) => {
          await click();
          http.expectOne(deleteRequest).flush(null, { status, statusText: 'x' });
          await harness.fixture.whenStable();
          expect(text('delete-error')).toContain(message);
          expect(text('id')).toBe('15');

          await click();
          expect(text('delete-error')).toBeUndefined();
          http.expectOne(deleteRequest);
        },
      );
    });

    it('leaving the page cancels the request', async () => {
      await harness.navigateByUrl('/quotes/1');
      const req = http.expectOne('/api/quotes/1');
      await harness.navigateByUrl('/login');
      expect(req.cancelled).toBe(true);
    });
  });
});
