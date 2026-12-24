import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';

import { httpInterceptors } from '../http-interceptors';
import { QuoteService } from '../quotes/quote.service';
import { LoginResponse } from './auth.models';
import { AuthService } from './auth.service';
import { LoginComponent } from './login.component';

const TOKENS: LoginResponse = {
  access_token: 'access-1',
  refresh_token: 'refresh-1',
  expires_in: 900,
  refresh_token_expires_in: 604800,
};
const CREDENTIALS = { email: 'user@example.com', password: 'secret' };

describe('login', () => {
  let http: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors(httpInterceptors)),
        provideHttpClientTesting(),
        provideRouter([]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => http.verify());

  describe('AuthService and authInterceptor', () => {
    const login = () => {
      auth.login(CREDENTIALS).subscribe();
      http.expectOne('/api/auth/login').flush(TOKENS);
    };

    it('sends the token to protected endpoints, but not on public requests', () => {
      login();
      const quotes = TestBed.inject(QuoteService);

      quotes.createQuote({ author: 'A', text: 'T' }).subscribe();
      const create = http.expectOne('/api/quotes');
      expect(create.request.method).toBe('POST');
      expect(create.request.body).toEqual({ author: 'A', text: 'T' });
      expect(create.request.headers.get('Authorization')).toBe('Bearer access-1');
      create.flush({ id: 1, author: 'A', text: 'T' });

      quotes.getQuote(1).subscribe();
      const detail = http.expectOne('/api/quotes/1');
      expect(detail.request.headers.get('Authorization')).toBe('Bearer access-1');

      quotes.getQuotes(1, 10).subscribe();
      auth.login(CREDENTIALS).subscribe();
      for (const req of http.match(() => true)) {
        expect(req.request.headers.has('Authorization')).toBe(false);
      }
    });

    it('forgets the token when the API answers 401', () => {
      login();
      TestBed.inject(QuoteService)
        .createQuote({ author: 'A', text: 'T' })
        .subscribe({ error: () => undefined });
      http.expectOne('/api/quotes').flush(null, { status: 401, statusText: 'Unauthorized' });
      expect(auth.accessToken()).toBeNull();
    });

    it('rejects a login response without the expected fields and stores nothing', () => {
      let error: Error | undefined;
      auth.login(CREDENTIALS).subscribe({ error: (e: Error) => (error = e) });
      http.expectOne('/api/auth/login').flush({ accessToken: 'x' });
      expect(error?.name).toBe('UnexpectedResponseError');
      expect(auth.accessToken()).toBeNull();
    });
  });

  describe('LoginComponent', () => {
    async function render() {
      const fixture = TestBed.createComponent(LoginComponent);
      const el = fixture.nativeElement as HTMLElement;
      document.body.appendChild(el); // focus only works on attached elements
      await fixture.whenStable();
      const submit = async (email: string, password: string) => {
        fixture.componentInstance.form.setValue({ email, password });
        el.querySelector('form')!.dispatchEvent(new Event('submit'));
        await fixture.whenStable();
      };
      return { fixture, el, submit };
    }

    it.each([
      ['', '', 'email', 'Email is required.'],
      ['not-an-email', 'x', 'email', 'Enter a valid email address'],
      ['user@example.com', '', 'password', 'Password is required.'],
    ])('email "%s", password "%s": focuses %s', async (email, password, id, message) => {
      const { el, submit } = await render();
      await submit(email, password);

      const input = el.querySelector<HTMLInputElement>(`#${id}`)!;
      expect(document.activeElement).toBe(input);
      expect(input.getAttribute('aria-invalid')).toBe('true');
      expect(el.querySelector(`#${input.getAttribute('aria-describedby')}`)?.textContent).toContain(
        message,
      );
    });

    it('sends one request while submitting, then goes to the quotes page', async () => {
      const { el, submit } = await render();
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl');
      await submit('user@example.com', 'secret');
      await submit('user@example.com', 'secret');

      expect(el.querySelector('button')?.getAttribute('aria-disabled')).toBe('true');
      const req = http.expectOne('/api/auth/login'); // fails if there were two
      expect(req.request.body).toEqual(CREDENTIALS);
      req.flush(TOKENS);
      expect(auth.userEmail()).toBe('user@example.com');
      expect(navigate).toHaveBeenCalledWith('/');
    });

    it.each([
      [401, 'Incorrect email or password.'],
      [500, 'The server is not available right now.'],
    ])('shows an error and can be retried after HTTP %i', async (status, message) => {
      const { fixture, el, submit } = await render();
      await submit('user@example.com', 'wrong');
      http.expectOne('/api/auth/login').flush('', { status, statusText: 'x' });
      await fixture.whenStable();

      expect(el.querySelector('[role="alert"]')?.textContent).toContain(message);
      expect(el.querySelector('button')?.getAttribute('aria-disabled')).toBe('false');
      expect(auth.accessToken()).toBeNull();
    });
  });
});
