import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { routes } from '../app.routes';
import { AuthService } from '../auth/auth.service';
import { httpInterceptors } from '../http-interceptors';
import { CreateQuoteSignalComponent } from './create-quote-signal.component';

type FieldId = 'author' | 'text';

/** Same cases as create-quote.component.spec.ts, plus field state. Input goes through the DOM. */
describe('CreateQuoteSignalComponent', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let component: CreateQuoteSignalComponent;
  let el: HTMLElement;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors(httpInterceptors)),
        provideHttpClientTesting(),
        provideRouter(routes),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    vi.spyOn(TestBed.inject(AuthService), 'accessToken').mockReturnValue('access-1'); // for authGuard
    harness = await RouterTestingHarness.create();
    component = await harness.navigateByUrl('/quotes/new-signal', CreateQuoteSignalComponent);
    el = harness.fixture.nativeElement as HTMLElement;
    document.body.appendChild(el); // focus only works on attached elements
  });

  afterEach(() => http.verify());

  const field = (id: FieldId) =>
    el.querySelector<HTMLInputElement | HTMLTextAreaElement>(`#${id}`)!;
  const alert = () => el.querySelector('[role="alert"]');

  async function type(id: FieldId, value: string): Promise<void> {
    field(id).value = value;
    field(id).dispatchEvent(new Event('input'));
    await harness.fixture.whenStable();
  }

  async function submit(author: string, text: string): Promise<void> {
    await type('author', author);
    await type('text', text);
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    await harness.fixture.whenStable();
  }

  async function answer(body: object | null, status: number): Promise<void> {
    http.expectOne('/api/quotes').flush(body, { status, statusText: 'x' });
    await new Promise((resolve) => setTimeout(resolve)); // the submit action is a promise
    await harness.fixture.whenStable();
  }

  it('tracks dirty on input and touched on blur; only touched shows the error', async () => {
    const author = component.quoteForm.author;
    expect([author().dirty(), author().touched()]).toEqual([false, false]);

    await type('author', 'A');
    await type('author', '');
    expect([author().dirty(), author().touched()]).toEqual([true, false]);
    expect(el.querySelector('#author-error')).toBeNull();

    field('author').dispatchEvent(new Event('blur'));
    await harness.fixture.whenStable();
    expect(author().touched()).toBe(true);
    expect(el.querySelector('#author-error')?.textContent).toBe('Author is required.');

    await type('author', 'A');
    expect(el.querySelector('#author-error')).toBeNull();
    expect(field('author').getAttribute('aria-invalid')).toBe('false');
    expect(component.quoteForm.text().dirty()).toBe(false);
  });

  it.each<[string, string, FieldId, string]>([
    ['', '', 'author', 'Author is required.'],
    ['   ', 'T', 'author', 'Author is required.'],
    ['a'.repeat(101), 'T', 'author', '100 characters or fewer. You entered 101'],
    ['a'.repeat(100) + ' ', 'T', 'author', '100 characters or fewer. You entered 101'],
    ['A', ' \n ', 'text', 'Text is required.'],
    ['A', 't'.repeat(1001), 'text', '1000 characters or fewer. You entered 1001'],
  ])('rejects invalid input like the backend does (case %#)', async (author, text, id, message) => {
    await submit(author, text);

    const input = field(id);
    expect(document.activeElement).toBe(input);
    expect(input.getAttribute('aria-invalid')).toBe('true');
    const ids = input.getAttribute('aria-describedby')!.split(' ');
    const described = ids.map((i) => el.querySelector(`#${i}`)?.textContent ?? 'MISSING');
    expect(described.join(' ')).toContain(message);
    expect(described).not.toContain('MISSING');
  });

  it('does not let the browser cut off long input', () => {
    // The built-in maxLength() rule would set this attribute, and the error could never appear.
    expect(field('author').hasAttribute('maxlength')).toBe(false);
    expect(field('text').hasAttribute('maxlength')).toBe(false);
  });

  it('accepts the maximum lengths and sends one request while submitting', async () => {
    const body = { author: 'a'.repeat(100), text: 't'.repeat(1000) };
    await submit(body.author, body.text);
    await submit(body.author, body.text);

    expect(el.querySelector('button')?.getAttribute('aria-disabled')).toBe('true');
    expect(http.expectOne('/api/quotes').request.body).toEqual(body); // fails if there were two
  });

  it.each([
    [401, null, 'you are not logged in'],
    [403, null, 'not allowed'],
    [
      400,
      { title: 'T', errors: { Author: ['Bad author.'], Text: ['Bad text.'] } },
      'Bad author. Bad text.',
    ],
    [500, { title: 'An unexpected error occurred.' }, 'Something went wrong on the server.'],
    [201, { id: 1, author: 'A', content: 'T' }, 'Unexpected response from the Quotes API'],
  ])(
    'shows HTTP %i errors, keeps the input and can retry unchanged',
    async (status, body, message) => {
      await submit('A', 'T');
      await answer(body, status);

      expect(alert()?.textContent).toContain(message);
      expect(component.model()).toEqual({ author: 'A', text: 'T' });
      expect(component.quoteForm().submitting()).toBe(false);

      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      await harness.fixture.whenStable();
      expect(alert()).toBeNull();
      http.expectOne('/api/quotes');
    },
  );

  it('on success opens the list and tells it which quote was added', async () => {
    await submit('A', 'T');
    await answer({ id: 1, author: 'A', text: 'T' }, 201);

    http
      .expectOne('/api/quotes?page=1&size=10')
      .flush({ items: [{ id: 1, author: 'A', text: 'T' }], page: 1, size: 10, totalCount: 1 });
    await harness.fixture.whenStable();
    expect(el.querySelector('[data-testid="notice"]')?.textContent).toContain(
      'Quote #1 was added.',
    );
  });

  it('cancels the request when the user leaves the page', async () => {
    await submit('A', 'T');
    const request = http.expectOne('/api/quotes');
    await harness.navigateByUrl('/login');
    expect(request.cancelled).toBe(true);
  });
});
