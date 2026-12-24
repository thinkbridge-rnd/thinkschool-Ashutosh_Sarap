import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';

import { ApiError, UnexpectedResponseError } from '../api-error';
import { httpInterceptors } from '../http-interceptors';
import { QuoteService } from './quote.service';
import { PagedQuotesResponse, QuoteResponse } from './quote.models';

describe('QuoteService', () => {
  let service: QuoteService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors(httpInterceptors)), provideHttpClientTesting()],
    });
    service = TestBed.inject(QuoteService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('sends GET /api/quotes with page and size query parameters', () => {
    // Shape copied from a real response of the running backend.
    const body: PagedQuotesResponse = {
      items: [{ id: 1, author: 'User A', text: 'This is a quote' }],
      page: 2,
      size: 5,
      totalCount: 124,
    };
    let result: PagedQuotesResponse | undefined;

    service.getQuotes(2, 5).subscribe((r) => (result = r));

    const req = http.expectOne((r) => r.url === '/api/quotes');
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('page')).toBe('2');
    expect(req.request.params.get('size')).toBe('5');
    expect(req.request.urlWithParams).toBe('/api/quotes?page=2&size=5');
    req.flush(body);

    expect(result).toEqual(body);
  });

  it('accepts text: null, which the backend allows (string?)', () => {
    const body = { items: [{ id: 9, author: 'X', text: null }], page: 1, size: 10, totalCount: 1 };
    let result: PagedQuotesResponse | undefined;
    service.getQuotes(1, 10).subscribe((r) => (result = r));
    http.expectOne((r) => r.url === '/api/quotes').flush(body);
    expect(result).toEqual(body);
  });

  describe('getQuote (GET /api/quotes/{id})', () => {
    it('requests /api/quotes/{id} and returns the bare quote object', () => {
      // Shape copied from the real backend: GET /api/quotes/3 -> 200
      const body = { id: 3, author: 'Rahul Sharma', text: 'Success comes from consistency' };
      let result: QuoteResponse | undefined;

      service.getQuote(3).subscribe((r) => (result = r));

      const req = http.expectOne('/api/quotes/3');
      expect(req.request.method).toBe('GET');
      req.flush(body);
      expect(result).toEqual(body);
    });

    it('accepts text: null', () => {
      let result: QuoteResponse | undefined;
      service.getQuote(9).subscribe((r) => (result = r));
      http.expectOne('/api/quotes/9').flush({ id: 9, author: 'X', text: null });
      expect(result).toEqual({ id: 9, author: 'X', text: null });
    });

    it('passes a 404 through as an error (never as an empty success)', () => {
      let error: unknown;
      let nexted = false;
      service.getQuote(999999).subscribe({ next: () => (nexted = true), error: (e) => (error = e) });

      // Real backend: 404 with Content-Length: 0
      http.expectOne('/api/quotes/999999').flush(null, { status: 404, statusText: 'Not Found' });

      expect(nexted).toBe(false);
      expect(error).toBeInstanceOf(ApiError);
      expect((error as ApiError).status).toBe(404);
    });

    const invalid: [string, object][] = [
      ['wrapped like the list', { items: [{ id: 1, author: 'User A', text: 'q' }], page: 1, size: 10, totalCount: 1 }],
      ['text renamed to content', { id: 1, author: 'User A', content: 'q' }],
      ['id as a string', { id: '1', author: 'User A', text: 'q' }],
    ];
    for (const [name, body] of invalid) {
      it(`rejects an invalid body: ${name}`, () => {
        let error: unknown;
        service.getQuote(1).subscribe({ error: (e) => (error = e) });
        http.expectOne('/api/quotes/1').flush(body);
        expect(error).toBeInstanceOf(UnexpectedResponseError);
      });
    }
  });

  describe('rejects a 2xx response that breaks the contract', () => {
    const valid = { items: [{ id: 1, author: 'User A', text: 'q' }], page: 1, size: 10, totalCount: 124 };

    // Each case is a change that previously reached the UI unchecked (crash, blank cells or NaN).
    const cases: [string, object, string][] = [
      ['items renamed to data', { data: valid.items, page: 1, size: 10, totalCount: 124 }, '"items" is missing'],
      ['bare array instead of the wrapper', valid.items, 'expected a JSON object'],
      ['totalCount removed', { items: valid.items, page: 1, size: 10 }, '"totalCount" is missing'],
      ['totalCount as a string', { ...valid, totalCount: '124' }, '"totalCount" is missing or not a number'],
      ['text renamed to content', { ...valid, items: [{ id: 1, author: 'User A', content: 'q' }] }, 'items[0]'],
      ['author renamed to authorName', { ...valid, items: [{ id: 1, authorName: 'User A', text: 'q' }] }, 'items[0]'],
      ['id as a GUID string', { ...valid, items: [{ id: '3f2a', author: 'User A', text: 'q' }] }, 'items[0]'],
    ];

    for (const [name, body, expected] of cases) {
      it(name, () => {
        let error: unknown;
        service.getQuotes(1, 10).subscribe({ error: (e) => (error = e) });
        http.expectOne((r) => r.url === '/api/quotes').flush(body);

        expect(error).toBeInstanceOf(UnexpectedResponseError);
        expect((error as Error).message).toContain(expected);
      });
    }
  });
});
