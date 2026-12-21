import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';

import { QuotesComponent } from './quotes.component';
import { PagedQuotesResponse, QuoteReadModel } from './quote.models';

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
    TestBed.configureTestingModule({
      imports: [QuotesComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuotesComponent);
    component = fixture.componentInstance;
    el = fixture.nativeElement as HTMLElement;
  });

  afterEach(() => http.verify());

  /** Answers the pending request and lets zoneless change detection render. */
  async function respond(body: PagedQuotesResponse): Promise<void> {
    http.expectOne(isQuotesRequest).flush(body);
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
    expect(cells).toEqual(['3', 'Rahul Sharma', 'Success comes from consistency']);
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
    http
      .expectOne(isQuotesRequest)
      .flush({ title: 'An unexpected error occurred.' }, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(component.viewState()).toBe('error');
    expect(byTestId('error')?.textContent).toContain('HTTP 500');
    expect(byTestId('error')?.textContent).toContain('An unexpected error occurred.');
    expect(rows().length).toBe(0);
  });

  it('reports "cannot reach" when the dev proxy answers 500 with no ProblemDetails (backend down)', async () => {
    // Observed for real: with the backend stopped, `ng serve`'s proxy returns 500 text/plain, empty body.
    http.expectOne(isQuotesRequest).flush('', { status: 500, statusText: 'Internal Server Error' });
    await fixture.whenStable();

    expect(component.viewState()).toBe('error');
    expect(byTestId('error')?.textContent).toContain('Could not reach the Quotes API');
  });

  it('shows a "cannot reach" message on a network failure (status 0)', async () => {
    http.expectOne(isQuotesRequest).error(new ProgressEvent('error'));
    await fixture.whenStable();
    expect(byTestId('error')?.textContent).toContain('Could not reach the Quotes API');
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
});
