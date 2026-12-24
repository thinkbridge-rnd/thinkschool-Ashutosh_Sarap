import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Observable } from 'rxjs';

import { httpInterceptors } from '../http-interceptors';
import { QuotesStateService } from './quotes-state.service';

/** The real QuoteService and interceptors run; only the backend is fake. */
describe('QuotesStateService', () => {
  let http: HttpTestingController;
  let state: QuotesStateService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors(httpInterceptors)),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    state = TestBed.inject(QuotesStateService);
  });

  afterEach(() => http.verify());

  const listRequest = (page: number, size = 10) =>
    http.expectOne(`/api/quotes?page=${page}&size=${size}`);
  /** A page of one quote, whose id tells the pages apart. */
  const body = (id: number, totalCount = 25) => ({
    items: [{ id, author: 'A', text: 'T' }],
    page: 1, // the service trusts its own page signal, not this echo
    size: 10,
    totalCount,
  });
  const ids = () => state.quotes().map((quote) => quote.id);
  const notFound = { status: 404, statusText: 'x' };

  function loadPage(page: number, id: number): void {
    if (page === state.page()) state.load();
    else state.goToPage(page);
    listRequest(page).flush(body(id));
  }

  it('goes from loading to success', () => {
    state.load();
    expect(state.viewState()).toBe('loading');
    listRequest(1).flush(body(1));
    expect([state.viewState(), ids(), state.totalPages()]).toEqual(['success', [1], 3]);
  });

  it('is empty only after a successful response without quotes', () => {
    expect(state.viewState()).toBe('loading'); // nothing requested yet: not "no quotes found"
    state.load();
    listRequest(1).flush({ items: [], page: 1, size: 10, totalCount: 0 });
    expect(state.viewState()).toBe('empty');
  });

  it('an error ends the loading, and the next load clears it', () => {
    state.load();
    listRequest(1).flush(null, notFound);
    expect([state.viewState(), state.errorMessage()]).toEqual([
      'error',
      'The requested item was not found.',
    ]);
    loadPage(1, 1);
    expect([state.viewState(), state.errorMessage()]).toEqual(['success', '']);
  });

  describe('overlapping loads', () => {
    it('the latest one wins: older requests are cancelled', () => {
      loadPage(1, 1);
      state.load();
      const older = listRequest(1);
      state.goToPage(2);
      const newer = listRequest(2);
      expect([older.cancelled, newer.cancelled]).toEqual([true, false]);

      newer.flush(body(11));
      expect([state.page(), ids(), state.viewState()]).toEqual([2, [11], 'success']);
    });

    it('leaving the list cancels the request; coming back loads the same page', () => {
      loadPage(1, 1);
      state.goToPage(2);
      const request = listRequest(2);
      state.cancelLoad();
      expect(request.cancelled).toBe(true);

      state.load();
      listRequest(2).flush(body(11));
      expect([state.page(), ids()]).toEqual([2, [11]]);
    });
  });

  it('shows the last page when the current one no longer exists', () => {
    loadPage(1, 1);
    loadPage(3, 21);
    state.load();
    listRequest(3).flush({ items: [], page: 3, size: 10, totalCount: 20 });
    expect(state.viewState()).toBe('loading'); // not "No quotes found"
    listRequest(2).flush(body(20, 20));
    expect([state.page(), ids(), state.viewState()]).toEqual([2, [20], 'success']);
  });

  describe('changes', () => {
    beforeEach(() => loadPage(1, 1));

    it('a created quote is announced on the last page, once', () => {
      state.createQuote({ author: 'A', text: 'T' }).subscribe();
      http
        .expectOne({ method: 'POST', url: '/api/quotes' })
        .flush({ id: 26, author: 'A', text: 'T' });
      expect(state.notice()).toBe(''); // the list has not shown it yet

      state.load();
      listRequest(1).flush(body(1, 26));
      listRequest(3).flush(body(26, 26));
      expect([state.page(), ids(), state.notice()]).toEqual([3, [26], 'Quote #26 was added.']);

      state.load();
      listRequest(3).flush(body(26, 26));
      expect(state.notice()).toBe('');
    });

    it('a deleted quote is announced on the same page, also if the first load fails', () => {
      state.deleteQuote(1).subscribe();
      http.expectOne({ method: 'DELETE', url: '/api/quotes/1' }).flush(null, {
        status: 204,
        statusText: 'No Content',
      });

      state.load();
      listRequest(1).flush(null, notFound);
      expect(state.notice()).toBe('');
      state.load();
      listRequest(1).flush(body(2, 24));
      expect([state.page(), ids(), state.notice()]).toEqual([1, [2], 'Quote #1 was deleted.']);
    });

    it.each<[string, () => Observable<unknown>]>([
      ['create', () => state.createQuote({ author: 'A', text: 'T' })],
      ['delete', () => state.deleteQuote(1)],
    ])('a failed %s changes nothing and gives the error to the caller', (_name, change) => {
      let status: unknown;
      change().subscribe({ error: (error: { status: unknown }) => (status = error.status) });
      http.expectOne((r) => r.method !== 'GET').flush(null, { status: 403, statusText: 'x' });

      expect(status).toBe(403);
      expect([ids(), state.totalCount(), state.viewState()]).toEqual([[1], 25, 'success']);
      loadPage(1, 1);
      expect(state.notice()).toBe('');
    });
  });
});
