import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Title } from '@angular/platform-browser';

import { QuoteReadModel } from './quote.models';
import { QuoteService, UnexpectedResponseError } from './quote.service';

/** State of the last HTTP request. 'empty' vs 'success' is derived later from the data. */
type RequestStatus = 'loading' | 'loaded' | 'error';

/** What the template shows; drives the @switch. */
export type ViewState = 'loading' | 'error' | 'empty' | 'success';

/** The backend rejects size > 100 (QuoteEndpoints.MaxPageSize). */
export const PAGE_SIZE_OPTIONS = [5, 10, 20, 50, 100] as const;

@Component({
  selector: 'app-quotes',
  templateUrl: './quotes.component.html',
  styleUrl: './quotes.component.css',
})
export class QuotesComponent {
  private readonly quoteService = inject(QuoteService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly title = inject(Title);

  protected readonly pageSizeOptions = PAGE_SIZE_OPTIONS;

  // ---- Source signals (writable state) ----
  /** The quotes exactly as returned by the API for the current page. */
  readonly quotes = signal<QuoteReadModel[]>([]);

  readonly page = signal(1);
  readonly pageSize = signal(10);
  readonly totalCount = signal(0);
  readonly status = signal<RequestStatus>('loading');
  readonly errorMessage = signal('');

  // ---- Derived state (computed) ----
  /** totalPages is not in the API response, so it is derived here. */
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.totalCount() / this.pageSize())));

  readonly viewState = computed<ViewState>(() => {
    const status = this.status();
    if (status === 'loading') return 'loading';
    if (status === 'error') return 'error';
    return this.quotes().length === 0 ? 'empty' : 'success';
  });

  constructor() {
    // effect(): a real side effect outside Angular's template — the browser tab title.
    // It re-runs automatically when viewState or quotes change.
    effect(() => {
      const state = this.viewState();
      this.title.setTitle(
        state === 'success' ? `Quotes (${this.quotes().length})` : 'Quotes Dashboard',
      );
    });

    this.load();
  }

  load(): void {
    this.status.set('loading');
    this.errorMessage.set('');

    this.quoteService
      .getQuotes(this.page(), this.pageSize())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.quotes.set(response.items);
          this.totalCount.set(response.totalCount);
          this.status.set('loaded');
        },
        error: (error: HttpErrorResponse | UnexpectedResponseError) => {
          this.quotes.set([]);
          this.errorMessage.set(
            error instanceof UnexpectedResponseError ? error.message : describeError(error),
          );
          this.status.set('error');
        },
      });
  }

  refresh(): void {
    this.load();
  }

  goToPage(page: number): void {
    if (page < 1 || page > this.totalPages() || page === this.page()) return;
    this.page.set(page);
    this.load();
  }

  changePageSize(size: number): void {
    this.pageSize.set(size);
    this.page.set(1); // the old page number may not exist with the new size
    this.load();
  }
}

/**
 * Every error the backend itself produces is RFC 7807 ProblemDetails JSON with a
 * `title` (GlobalExceptionHandler, ValidationProblem). If there is no such body,
 * the response did not come from the API: status 0 (browser network error) or,
 * under `ng serve`, a 500 text/plain answer from the dev proxy when the
 * backend is down.
 */
function describeError(error: HttpErrorResponse): string {
  const body: unknown = error.error;
  const title =
    typeof body === 'object' && body !== null && 'title' in body && typeof body.title === 'string'
      ? body.title
      : null;

  if (title) {
    return `The Quotes API returned an error (HTTP ${error.status}): ${title}`;
  }
  return 'Could not reach the Quotes API. Is the backend running on http://localhost:5013?';
}
