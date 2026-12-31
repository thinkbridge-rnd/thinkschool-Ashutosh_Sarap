import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';

import { API_BASE_URL } from '../api.config';
import { UnexpectedResponseError } from '../api-error';
import { REQUIRES_AUTH } from '../auth/auth.interceptor';
import {
  CreateQuoteRequest,
  PagedQuotesResponse,
  QuoteReadModel,
  QuoteResponse,
} from './quote.models';

/** All HTTP communication for quotes lives here; components never touch HttpClient. */
@Injectable({ providedIn: 'root' })
export class QuoteService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  /** GET /api/quotes?page={page}&size={size} (anonymous; size must be 1..100). */
  getQuotes(page: number, size: number): Observable<PagedQuotesResponse> {
    const params = new HttpParams().set('page', page).set('size', size);
    // `unknown` on purpose: the body is untrusted until assertPagedQuotesResponse checks it.
    return this.http
      .get<unknown>(`${this.baseUrl}/quotes`, { params })
      .pipe(map(assertPagedQuotesResponse));
  }

  /** GET /api/quotes/{id} (login required): 200 with a bare QuoteResponse, or 401/404 with an empty body. */
  getQuote(id: number): Observable<QuoteResponse> {
    return this.http
      .get<unknown>(`${this.baseUrl}/quotes/${id}`, {
        context: new HttpContext().set(REQUIRES_AUTH, true),
      })
      .pipe(map(assertQuoteResponse));
  }

  /** POST /api/quotes: 201 with the created quote, 400 ProblemDetails, or 401 with an empty body. */
  createQuote(request: CreateQuoteRequest): Observable<QuoteResponse> {
    return this.http
      .post<unknown>(`${this.baseUrl}/quotes`, request, {
        context: new HttpContext().set(REQUIRES_AUTH, true),
      })
      .pipe(map(assertQuoteResponse));
  }

  /** DELETE /api/quotes/{id}: 204, or an empty 401, 403 (not the owner) or 404. */
  deleteQuote(id: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/quotes/${id}`, {
      context: new HttpContext().set(REQUIRES_AUTH, true),
    });
  }
}

/** Same field rules as a list item: id (number), author (string), text (string or null). */
function assertQuoteResponse(body: unknown): QuoteResponse {
  if (!isQuoteReadModel(body)) {
    throw new UnexpectedResponseError(
      'quote must have id (number), author (string) and text (string or null)',
    );
  }
  return body;
}

/** Checks the JSON against the backend contract; throws UnexpectedResponseError on the first mismatch. */
function assertPagedQuotesResponse(body: unknown): PagedQuotesResponse {
  if (!isObject(body)) {
    throw new UnexpectedResponseError('expected a JSON object');
  }
  if (!Array.isArray(body['items'])) {
    throw new UnexpectedResponseError('"items" is missing or not an array');
  }
  for (const key of ['page', 'size', 'totalCount'] as const) {
    if (typeof body[key] !== 'number') {
      throw new UnexpectedResponseError(`"${key}" is missing or not a number`);
    }
  }
  body['items'].forEach((item: unknown, index: number) => {
    if (!isQuoteReadModel(item)) {
      throw new UnexpectedResponseError(
        `items[${index}] must have id (number), author (string) and text (string or null)`,
      );
    }
  });
  return body as unknown as PagedQuotesResponse; // safe: every field was checked above
}

function isQuoteReadModel(item: unknown): item is QuoteReadModel {
  return (
    isObject(item) &&
    typeof item['id'] === 'number' &&
    typeof item['author'] === 'string' &&
    (typeof item['text'] === 'string' || item['text'] === null)
  );
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}
