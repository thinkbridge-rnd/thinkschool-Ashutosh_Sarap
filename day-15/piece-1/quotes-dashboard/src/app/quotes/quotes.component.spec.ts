import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';

import { Observable, Subject, of } from 'rxjs';

import { httpInterceptors } from '../http-interceptors';
import { BASE_DELAY_MS, MAX_RETRIES } from '../retry.interceptor';
import { QuotesComponent } from './quotes.component';
import { PagedQuotesResponse, QuoteReadModel, QuoteResponse } from './quote.models';
import { QuoteService } from './quote.service';

const QUOTES: QuoteReadModel[] = [
  { id: 1, author: 'User A', text: 'This is a quote' },
  { id: 2, author: 'User A', text: 'This is a quote 2' },
  { id: 3, author: 'Rahul Sharma', text: 'Success comes from consistency' },
];

function page(items: QuoteReadModel[], totalCount = items.length, p = 1, size = 10): PagedQuotesResponse {
  return { items, page: p, size, totalCount };
}

describe('QuotesComponent', () => {
  let fixture: ComponentFixture<QuotesComponent>;
  let component: QuotesComponent;
  let http: HttpTestingController;
  let el: HTMLElement;

  const isQuotesRequest = (r: { url: string }) => r.url === '/api/quotes';
  const rows = () => el.querySelectorAll('[data-testid="quote-row"]');
  const byTestId = (id: string) => el.querySelector(`[data-testid="${id}"]`);

  beforeEach(() => {
    // Only the timer RxJS uses for the retry waits; Angular's own scheduling stays real.
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    TestBed.configureTestingModule({
      imports: [QuotesComponent],
      providers: [
        provideHttpClient(withInterceptors(httpInterceptors)),
        provideHttpClientTesting(),
        provideRouter([]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuotesComponent);
    component = fixture.componentInstance;
    el = fixture.nativeElement as HTMLElement;
  });

  afterEach(() => {
    vi.useRealTimers();
    http.verify();
  });

  /** Answers the pending request and lets zoneless change detection render. */
  async function respond(body: PagedQuotesResponse): Promise<void> {
    http.expectOne(isQuotesRequest).flush(body);
    await fixture.whenStable();
  }

  /** Fails the first attempt and every retry of a GET. */
  async function failAllAttempts(url: string, fail: (req: TestRequest) => void): Promise<void> {
    for (let attempt = 0; attempt <= MAX_RETRIES; attempt++) {
      fail(http.expectOne((r) => r.url === url));
      vi.advanceTimersByTime(BASE_DELAY_MS * 2 ** attempt);
    }
    await fixture.whenStable();
  }

  it('requests page 1 with size 10 on start and shows loading meanwhile', async () => {
    await fixture.whenStable();
    expect(byTestId('loading')).not.toBeNull();

    const req = http.expectOne(isQuotesRequest);
    expect(req.request.urlWithParams).toBe('/api/quotes?page=1&size=10');
    req.flush(page(QUOTES));
    await fixture.whenStable();

    expect(byTestId('loading')).toBeNull();
  });

  it('renders id, author and text for each loaded quote, plus the count', async () => {
    await respond(page(QUOTES, 124));

    expect(component.viewState()).toBe('success');
    expect(rows().length).toBe(3);
    const cells = [...rows()[2].querySelectorAll('td')].map((td) => td.textContent?.trim());
    expect(cells).toEqual(['3', 'Rahul Sharma', 'Success comes from consistency', 'View']);
    expect(byTestId('summary')?.textContent).toContain('Showing 3 loaded quotes');
    expect(byTestId('summary')?.textContent).toContain('124 in total');
    expect(byTestId('page-info')?.textContent).toContain('Page 1 of 13');
  });

  it('shows "(no text)" when text is null, which the backend allows', async () => {
    await respond(page([{ id: 9, author: 'X', text: null }]));
    expect(rows()[0].textContent).toContain('(no text)');
  });

  it('shows the empty state when the API returns no items', async () => {
    await respond(page([], 0));

    expect(component.viewState()).toBe('empty');
    expect(byTestId('empty')?.textContent).toContain('No quotes found');
    expect(rows().length).toBe(0);
  });

  it('shows the error state when the request fails', async () => {
    await failAllAttempts('/api/quotes', (req) =>
      req.flush({ title: 'An unexpected error occurred.' }, { status: 500, statusText: 'x' }),
    );

    expect(component.viewState()).toBe('error');
    expect(byTestId('loading')).toBeNull();
    expect(byTestId('error')?.textContent).toContain('Something went wrong on the server.');
    expect(rows().length).toBe(0);
  });

  it('stays in the loading state while a failed request is retried, then shows the quotes', async () => {
    http.expectOne(isQuotesRequest).flush(null, { status: 503, statusText: 'x' });
    await fixture.whenStable();
    expect(byTestId('loading')).not.toBeNull();
    expect(byTestId('error')).toBeNull();

    vi.advanceTimersByTime(BASE_DELAY_MS);
    await respond(page(QUOTES));
    expect(rows().length).toBe(3);
  });

  it('leaving the page during the wait before a retry cancels it', () => {
    http.expectOne(isQuotesRequest).flush(null, { status: 503, statusText: 'x' });
    fixture.destroy();
    vi.advanceTimersByTime(60_000);
    http.expectNone(isQuotesRequest);
  });

  it('shows the validation message of a 400, and a valid page size recovers', async () => {
    await respond(page(QUOTES));
    component.changePageSize(101); // the page only offers valid sizes, so go around the select
    // Real answer to GET /api/quotes?page=1&size=101, pinned by ApiContractTests.cs.
    http.expectOne('/api/quotes?page=1&size=101').flush(
      {
        type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
        title: 'One or more validation errors occurred.',
        status: 400,
        errors: { size: ['Size must be between 1 and 100.'] },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();
    expect(byTestId('error')?.querySelector('p')?.textContent).toBe(
      'Size must be between 1 and 100.',
    );

    component.changePageSize(20);
    await respond(page(QUOTES));
    expect(byTestId('error')).toBeNull();
    expect(rows().length).toBe(3);
  });

  it('"Try again" after an error loads the quotes', async () => {
    http.expectOne(isQuotesRequest).flush(null, { status: 404, statusText: 'x' });
    await fixture.whenStable();
    byTestId('error')!.querySelector('button')!.click();
    await respond(page(QUOTES));
    expect(byTestId('error')).toBeNull();
    expect(rows().length).toBe(3);
  });

  it('reports "not available" when the dev proxy answers 500 with no ProblemDetails (backend down)', async () => {
    // Observed for real: with the backend stopped, `ng serve`'s proxy returns 500 text/plain, empty body.
    await failAllAttempts('/api/quotes', (req) => req.flush('', { status: 500, statusText: 'x' }));

    expect(component.viewState()).toBe('error');
    expect(byTestId('error')?.textContent).toContain('The server is not available right now.');
  });

  it('shows an "unable to connect" message on a network failure (status 0)', async () => {
    await failAllAttempts('/api/quotes', (req) => req.error(new ProgressEvent('error')));
    expect(byTestId('error')?.textContent).toContain('Unable to connect to the server.');
  });

  it('shows the error state (not a crash) when a 2xx response breaks the contract', async () => {
    // Before the shape check, this exact body made viewState throw and left a blank page.
    http.expectOne(isQuotesRequest).flush({ data: QUOTES, page: 1, size: 10, totalCount: 124 });
    await fixture.whenStable();

    expect(component.viewState()).toBe('error');
    expect(byTestId('error')?.textContent).toContain('Unexpected response from the Quotes API');
    expect(byTestId('error')?.textContent).toContain('"items" is missing');
    expect(rows().length).toBe(0);
  });

  it('refresh sends another request', async () => {
    await respond(page(QUOTES));

    (el.querySelector('button.refresh') as HTMLButtonElement).click();
    await fixture.whenStable();

    expect(byTestId('loading')).not.toBeNull();
    const req = http.expectOne(isQuotesRequest);
    expect(req.request.urlWithParams).toBe('/api/quotes?page=1&size=10');
    req.flush(page(QUOTES));
  });

  it('changing page size requests page 1 with the new size', async () => {
    await respond(page(QUOTES, 124));

    const select = byTestId('page-size') as HTMLSelectElement;
    select.value = '20';
    select.dispatchEvent(new Event('change'));

    http.expectOne((r) => r.urlWithParams === '/api/quotes?page=1&size=20').flush(page(QUOTES, 124, 1, 20));
    await fixture.whenStable();
    expect(component.pageSize()).toBe(20);
  });

  it('Next requests the following page', async () => {
    await respond(page(QUOTES, 124));

    const next = [...el.querySelectorAll('nav button')].find((b) => b.textContent?.includes('Next'));
    (next as HTMLButtonElement).click();

    http.expectOne((r) => r.urlWithParams === '/api/quotes?page=2&size=10').flush(page(QUOTES, 124, 2));
    await fixture.whenStable();
    expect(byTestId('page-info')?.textContent).toContain('Page 2 of 13');
  });

  describe('signals and computed', () => {
    beforeEach(async () => {
      await respond(page(QUOTES));
    });

    it('changing the quotes signal re-renders the list without a new request', async () => {
      component.quotes.update((qs) => [...qs, { id: 4, author: 'User A', text: 'new' }]);
      await fixture.whenStable();

      expect(rows().length).toBe(4);
      expect(byTestId('summary')?.textContent).toContain('Showing 4 loaded quotes');
    });

    it('viewState (computed) switches to empty when the quotes signal is emptied', async () => {
      expect(component.viewState()).toBe('success');

      component.quotes.set([]);
      await fixture.whenStable();

      expect(component.viewState()).toBe('empty');
      expect(byTestId('empty')).not.toBeNull();
    });

    it('the effect updates the document title when quotes change', async () => {
      expect(document.title).toBe('Quotes (3)');
      component.quotes.update((qs) => qs.slice(0, 1));
      await fixture.whenStable();
      expect(document.title).toBe('Quotes (1)');
    });
  });

  describe('quote detail (GET /api/quotes/{id})', () => {
    const detailUrl = (id: number) => `/api/quotes/${id}`;
    const viewButtons = () => [...el.querySelectorAll<HTMLButtonElement>('[data-testid="view-quote"]')];
    const detailText = (id: string) => byTestId(id)?.textContent?.replace(/\s+/g, ' ').trim();

    beforeEach(async () => {
      await respond(page(QUOTES));
    });

    it('shows "no quote selected" before anything is picked', () => {
      expect(component.detailStatus()).toBe('idle');
      expect(byTestId('detail-idle')?.textContent).toContain('Select a quote');
      expect(byTestId('close-detail')).toBeNull();
    });

    it('clicking View calls GET /api/quotes/{id} and shows loading, then id, author and text', async () => {
      viewButtons()[2].click(); // row for quote 3
      await fixture.whenStable();

      expect(component.detailStatus()).toBe('loading');
      expect(detailText('detail-loading')).toContain('Loading quote #3');

      const req = http.expectOne(detailUrl(3));
      expect(req.request.method).toBe('GET');
      req.flush({ id: 3, author: 'Rahul Sharma', text: 'Success comes from consistency' });
      await fixture.whenStable();

      expect(component.detailStatus()).toBe('loaded');
      expect(detailText('detail-id')).toBe('3');
      expect(detailText('detail-author')).toBe('Rahul Sharma');
      expect(detailText('detail-text')).toBe('Success comes from consistency');
      expect(rows()[2].classList.contains('selected')).toBe(true);
    });

    it('shows "(no text)" when the detail text is null', async () => {
      component.selectQuote(1);
      http.expectOne(detailUrl(1)).flush({ id: 1, author: 'User A', text: null });
      await fixture.whenStable();

      expect(detailText('detail-text')).toBe('(no text)');
    });

    it('Close clears the selection and returns to the idle state', async () => {
      component.selectQuote(1);
      http.expectOne(detailUrl(1)).flush({ id: 1, author: 'User A', text: 'This is a quote' });
      await fixture.whenStable();

      (byTestId('close-detail') as HTMLButtonElement).click();
      await fixture.whenStable();

      expect(component.selectedQuoteId()).toBeNull();
      expect(component.selectedQuote()).toBeNull();
      expect(component.detailStatus()).toBe('idle');
      expect(byTestId('detail-loaded')).toBeNull();
      expect(byTestId('detail-idle')).not.toBeNull();
    });

    it('404 (empty body, as the real backend sends) shows "not found"', async () => {
      component.selectQuote(42);
      http.expectOne(detailUrl(42)).flush(null, { status: 404, statusText: 'Not Found' });
      await fixture.whenStable();

      expect(component.detailStatus()).toBe('error');
      expect(detailText('detail-error')).toBe('Quote #42 was not found. It may have been deleted.');
    });

    it('401 (empty body, as a backend requiring sign-in sends) shows "not authorized", not "unreachable"', async () => {
      component.selectQuote(1);
      http.expectOne(detailUrl(1)).flush(null, { status: 401, statusText: 'Unauthorized' });
      await fixture.whenStable();

      expect(component.detailStatus()).toBe('error');
      expect(detailText('detail-error')).toContain('Not authorized to view quote #1 (HTTP 401)');
    });

    it('500 shows a friendly text, not the one from the backend', async () => {
      component.selectQuote(1);
      await failAllAttempts(detailUrl(1), (req) =>
        req.flush({ title: 'An unexpected error occurred.' }, { status: 500, statusText: 'x' }),
      );

      expect(component.detailStatus()).toBe('error');
      expect(detailText('detail-error')).toBe(
        'Something went wrong on the server. Please try again later.',
      );
    });

    it('network failure shows "unable to connect"', async () => {
      component.selectQuote(1);
      await failAllAttempts(detailUrl(1), (req) => req.error(new ProgressEvent('error')));

      expect(component.detailStatus()).toBe('error');
      expect(detailText('detail-error')).toContain('Unable to connect to the server.');
    });

    it('an invalid response body shows "unexpected response" instead of bad data', async () => {
      component.selectQuote(1);
      http.expectOne(detailUrl(1)).flush({ items: [QUOTES[0]], page: 1, size: 10, totalCount: 1 });
      await fixture.whenStable();

      expect(component.detailStatus()).toBe('error');
      expect(component.selectedQuote()).toBeNull();
      expect(detailText('detail-error')).toContain('Unexpected response from the Quotes API');
    });

    it('a detail error leaves the list untouched, and a later selection still works', async () => {
      component.selectQuote(42);
      http.expectOne(detailUrl(42)).flush(null, { status: 404, statusText: 'Not Found' });
      await fixture.whenStable();

      expect(component.viewState()).toBe('success');
      expect(rows().length).toBe(3);

      // The pipeline survived the error (catchError is inside switchMap).
      component.selectQuote(2);
      http.expectOne(detailUrl(2)).flush({ id: 2, author: 'User A', text: 'This is a quote 2' });
      await fixture.whenStable();
      expect(detailText('detail-id')).toBe('2');
    });

    it('selecting a quote does not cancel a pending list request', async () => {
      component.refresh();
      const listReq = http.expectOne(isQuotesRequest);

      component.selectQuote(1);
      const detailReq = http.expectOne(detailUrl(1));

      expect(listReq.cancelled).toBe(false);
      detailReq.flush({ id: 1, author: 'User A', text: 'This is a quote' });
      listReq.flush(page(QUOTES));
      await fixture.whenStable();

      expect(component.viewState()).toBe('success');
      expect(component.detailStatus()).toBe('loaded');
    });

    it('race: selecting quote 2 while quote 1 is pending cancels quote 1 and shows quote 2', async () => {
      component.selectQuote(1);
      const req1 = http.expectOne(detailUrl(1));
      component.selectQuote(2);
      const req2 = http.expectOne(detailUrl(2));

      expect(req1.cancelled).toBe(true); // switchMap unsubscribed -> HttpClient aborted it
      expect(req2.cancelled).toBe(false);

      req2.flush({ id: 2, author: 'User A', text: 'This is a quote 2' });
      await fixture.whenStable();

      // Attempt to answer quote 1 afterwards: there is no subscriber left to receive it.
      expect(() => req1.flush({ id: 1, author: 'User A', text: 'This is a quote' })).toThrow();
      await fixture.whenStable();

      expect(component.selectedQuoteId()).toBe(2);
      expect(detailText('detail-id')).toBe('2');
      expect(detailText('detail-text')).toBe('This is a quote 2');
    });

    it('closing while a request is pending cancels it and stays closed', async () => {
      component.selectQuote(1);
      const req = http.expectOne(detailUrl(1));

      component.closeDetail();
      await fixture.whenStable();

      expect(req.cancelled).toBe(true);
      expect(() => req.flush({ id: 1, author: 'User A', text: 'This is a quote' })).toThrow();
      await fixture.whenStable();

      expect(component.detailStatus()).toBe('idle');
      expect(component.selectedQuote()).toBeNull();
      expect(byTestId('detail-idle')).not.toBeNull();
    });

    describe('list reload clears the detail', () => {
      beforeEach(async () => {
        // Replace the 3-quote page with one that has a page 2, so Next is possible.
        component.refresh();
        await respond(page(QUOTES, 124));
      });

      it('Next while a detail request is pending cancels it; the list request is not cancelled', async () => {
        component.selectQuote(1);
        const detailReq = http.expectOne(detailUrl(1));

        component.goToPage(2);
        await fixture.whenStable();
        const listReq = http.expectOne((r) => r.urlWithParams === '/api/quotes?page=2&size=10');

        expect(detailReq.cancelled).toBe(true);
        expect(listReq.cancelled).toBe(false);
        expect(component.detailStatus()).toBe('idle');
        expect(component.selectedQuoteId()).toBeNull();

        // The old quote 1 answer has nowhere to go.
        expect(() => detailReq.flush({ id: 1, author: 'User A', text: 'This is a quote' })).toThrow();
        listReq.flush(page(QUOTES, 124, 2));
        await fixture.whenStable();

        expect(component.viewState()).toBe('success');
        expect(component.selectedQuote()).toBeNull();
        expect(byTestId('detail-idle')).not.toBeNull();
        expect(el.querySelectorAll('tr.selected').length).toBe(0);
      });

      it('Refresh clears a loaded detail', async () => {
        component.selectQuote(3);
        http.expectOne(detailUrl(3)).flush({ id: 3, author: 'Rahul Sharma', text: 'Success comes from consistency' });
        await fixture.whenStable();
        expect(component.detailStatus()).toBe('loaded');

        (el.querySelector('button.refresh') as HTMLButtonElement).click();
        await fixture.whenStable();

        expect(component.selectedQuoteId()).toBeNull();
        expect(component.selectedQuote()).toBeNull();
        expect(component.detailStatus()).toBe('idle');
        await respond(page(QUOTES, 124));
        expect(byTestId('detail-idle')).not.toBeNull();
      });

      it('changing page size clears a detail error', async () => {
        component.selectQuote(42);
        http.expectOne(detailUrl(42)).flush(null, { status: 404, statusText: 'Not Found' });
        await fixture.whenStable();
        expect(component.detailStatus()).toBe('error');

        const select = byTestId('page-size') as HTMLSelectElement;
        select.value = '20';
        select.dispatchEvent(new Event('change'));
        await fixture.whenStable();

        expect(component.detailStatus()).toBe('idle');
        expect(component.detailErrorMessage()).toBe('');
        expect(byTestId('detail-error')).toBeNull();
        http.expectOne((r) => r.urlWithParams === '/api/quotes?page=1&size=20').flush(page(QUOTES, 124, 1, 20));
      });
    });
  });
});

/**
 * Race tests with a hand-controlled service: each getQuote(id) returns its own
 * Subject, so a test decides exactly when (and in which order) responses arrive,
 * including an OLD response arriving AFTER the newer one.
 */
describe('QuotesComponent detail race conditions (controlled responses)', () => {
  let fixture: ComponentFixture<QuotesComponent>;
  let component: QuotesComponent;
  let pending: Map<number, Subject<QuoteResponse>>;

  const fakeService: Pick<QuoteService, 'getQuotes' | 'getQuote'> = {
    getQuotes: (): Observable<PagedQuotesResponse> => of(page(QUOTES, 124)), // 13 pages, so Next works
    getQuote: (id: number): Observable<QuoteResponse> => {
      const subject = new Subject<QuoteResponse>();
      pending.set(id, subject);
      return subject;
    },
  };
  const respondTo = (id: number) => pending.get(id) as Subject<QuoteResponse>;
  const shown = () =>
    (fixture.nativeElement as HTMLElement).querySelector('[data-testid="detail-text"]')?.textContent?.trim();

  beforeEach(async () => {
    pending = new Map();
    TestBed.configureTestingModule({
      imports: [QuotesComponent],
      providers: [{ provide: QuoteService, useValue: fakeService }, provideRouter([])],
    });
    fixture = TestBed.createComponent(QuotesComponent);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('quote 2 answers first, quote 1 answers later: quote 2 stays selected and displayed', async () => {
    component.selectQuote(1);
    component.selectQuote(2);

    respondTo(2).next({ id: 2, author: 'User A', text: 'This is a quote 2' });
    await fixture.whenStable();
    respondTo(1).next({ id: 1, author: 'User A', text: 'This is a quote' }); // stale, arrives last
    await fixture.whenStable();

    expect(respondTo(1).observed).toBe(false); // nobody is listening to quote 1 any more
    expect(component.selectedQuoteId()).toBe(2);
    expect(component.selectedQuote()?.id).toBe(2);
    expect(shown()).toBe('This is a quote 2');
  });

  it('a stale request that FAILS later does not replace the current quote with an error', async () => {
    component.selectQuote(1);
    component.selectQuote(2);

    respondTo(2).next({ id: 2, author: 'User A', text: 'This is a quote 2' });
    respondTo(1).error(new Error('boom')); // old request fails after the new one succeeded
    await fixture.whenStable();

    expect(component.detailStatus()).toBe('loaded');
    expect(component.detailErrorMessage()).toBe('');
    expect(shown()).toBe('This is a quote 2');
  });

  it('a response for a closed selection does not reopen the panel', async () => {
    component.selectQuote(1);
    component.closeDetail();

    respondTo(1).next({ id: 1, author: 'User A', text: 'This is a quote' });
    await fixture.whenStable();

    expect(component.detailStatus()).toBe('idle');
    expect(component.selectedQuote()).toBeNull();
    expect(component.selectedQuoteId()).toBeNull();
  });

  it('quote 1 pending, user goes to page 2, quote 1 answers late: the panel stays empty', async () => {
    component.selectQuote(1);
    component.goToPage(2);

    respondTo(1).next({ id: 1, author: 'User A', text: 'This is a quote' }); // stale, arrives after the page change
    await fixture.whenStable();

    expect(respondTo(1).observed).toBe(false);
    expect(component.page()).toBe(2);
    expect(component.detailStatus()).toBe('idle');
    expect(component.selectedQuote()).toBeNull();
    expect(shown()).toBeUndefined();
  });

  it('a stale detail error after a refresh does not show an error', async () => {
    component.selectQuote(1);
    component.refresh();

    respondTo(1).error(new Error('boom'));
    await fixture.whenStable();

    expect(component.detailStatus()).toBe('idle');
    expect(component.detailErrorMessage()).toBe('');
  });
});
