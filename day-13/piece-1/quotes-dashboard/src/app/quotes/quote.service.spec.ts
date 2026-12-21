import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';

import { QuoteService, UnexpectedResponseError } from './quote.service';
import { PagedQuotesResponse } from './quote.models';

describe('QuoteService', () => {
  let service: QuoteService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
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
