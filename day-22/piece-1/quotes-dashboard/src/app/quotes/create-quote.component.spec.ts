import { Location } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { routes } from '../app.routes';
import { AuthService } from '../auth/auth.service';
import { httpInterceptors } from '../http-interceptors';
import { CreateQuoteComponent } from './create-quote.component';

describe('CreateQuoteComponent', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let component: CreateQuoteComponent;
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
    component = await harness.navigateByUrl('/quotes/new', CreateQuoteComponent);
    el = harness.fixture.nativeElement as HTMLElement;
    document.body.appendChild(el); // focus only works on attached elements
  });

  afterEach(() => http.verify());

  async function submit(author: string, text: string): Promise<void> {
    component.form.setValue({ author, text });
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    await harness.fixture.whenStable();
  }

  it.each([
    ['', '', 'author', 'Author is required.'],
    ['   ', 'T', 'author', 'Author is required.'],
    ['a'.repeat(101), 'T', 'author', '100 characters or fewer. You entered 101'],
    ['a'.repeat(100) + ' ', 'T', 'author', '100 characters or fewer. You entered 101'],
    ['A', ' \n ', 'text', 'Text is required.'],
    ['A', 't'.repeat(1001), 'text', '1000 characters or fewer. You entered 1001'],
  ])('rejects invalid input like the backend does (case %#)', async (author, text, id, message) => {
    await submit(author, text);

    const input = el.querySelector(`#${id}`)!;
    expect(document.activeElement).toBe(input);
    expect(input.getAttribute('aria-invalid')).toBe('true');
    const ids = input.getAttribute('aria-describedby')!.split(' ');
    const described = ids.map((i) => el.querySelector(`#${i}`)?.textContent ?? 'MISSING');
    expect(described.join(' ').replace(/\s+/g, ' ')).toContain(message);
    expect(described).not.toContain('MISSING');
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
    [400, { title: 'T', detail: 'OwnerId is required.' }, 'OwnerId is required.'],
    [500, { title: 'An unexpected error occurred.' }, 'Something went wrong on the server.'],
  ])('shows HTTP %i errors and keeps the input', async (status, body, message) => {
    await submit('A', 'T');
    http.expectOne('/api/quotes').flush(body, { status, statusText: 'x' });
    await harness.fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain(message);
    expect(component.form.getRawValue()).toEqual({ author: 'A', text: 'T' });
    expect(component.submitting()).toBe(false);
  });

  it('on success opens the last page of the list, where the new quote is', async () => {
    await submit('A', 'T');
    http
      .expectOne('/api/quotes')
      .flush({ id: 125, author: 'A', text: 'T' }, { status: 201, statusText: 'Created' });
    await harness.fixture.whenStable();

    const list = (page: number, id: number) =>
      http
        .expectOne(`/api/quotes?page=${page}&size=10`)
        .flush({ items: [{ id, author: 'A', text: 'T' }], page, size: 10, totalCount: 125 });
    list(1, 1);
    list(13, 125);
    await harness.fixture.whenStable();

    expect(el.querySelector('[data-testid="quote-row"]')?.textContent).toContain('125');
    expect(el.querySelector('[data-testid="notice"]')?.textContent).toContain(
      'Quote #125 was added.',
    );
    // Nothing about the new quote stays in the history, or a reload would announce it again.
    expect(JSON.stringify(TestBed.inject(Location).getState())).not.toContain('createdQuoteId');
  });
});
