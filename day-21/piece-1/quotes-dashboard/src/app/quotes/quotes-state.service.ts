import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, Subscription, tap } from 'rxjs';

import { describeError } from '../api-error';
import { CreateQuoteRequest, QuoteReadModel, QuoteResponse } from './quote.models';
import { QuoteService } from './quote.service';

/** 'idle' = nothing requested yet, or the request was cancelled because the user left the list. */
type RequestStatus = 'idle' | 'loading' | 'loaded' | 'error';

/** What the list page shows; drives its @switch. */
export type ViewState = 'loading' | 'error' | 'empty' | 'success';

/** A saved change that the list has not shown yet. */
interface UnseenChange {
  readonly notice: string;
  /** The API sorts by id, so a new quote is on the last page. */
  readonly showLastPage: boolean;
}

/**
 * Owns the state of the quotes list. Components read the signals and call the methods; only this
 * service writes. It lives as long as the app, so the page and page size survive navigation.
 *
 * State that one page needs (a form's `submitting`, the quote opened at /quotes/:id) stays there.
 */
@Injectable({ providedIn: 'root' })
export class QuotesStateService {
  private readonly api = inject(QuoteService);

  // ---- Source state: private and writable, public and read-only ----
  private readonly _quotes = signal<readonly QuoteReadModel[]>([]);
  private readonly _page = signal(1);
  private readonly _pageSize = signal(10);
  private readonly _totalCount = signal(0);
  private readonly _status = signal<RequestStatus>('idle');
  private readonly _errorMessage = signal('');
  private readonly _notice = signal('');

  /** The quotes exactly as returned by the API for the current page. */
  readonly quotes = this._quotes.asReadonly();
  readonly page = this._page.asReadonly();
  readonly pageSize = this._pageSize.asReadonly();
  readonly totalCount = this._totalCount.asReadonly();
  readonly errorMessage = this._errorMessage.asReadonly();
  /** Confirmation of a saved change; cleared by the next load. */
  readonly notice = this._notice.asReadonly();

  // ---- Derived state: never stored, so it cannot contradict the source state ----
  /** totalPages is not in the API response. */
  readonly totalPages = computed(() =>
    Math.max(1, Math.ceil(this._totalCount() / this._pageSize())),
  );

  readonly viewState = computed<ViewState>(() => {
    const status = this._status();
    if (status === 'error') return 'error';
    if (status !== 'loaded') return 'loading';
    return this._quotes().length === 0 ? 'empty' : 'success';
  });

  private listRequest?: Subscription;
  private unseenChange: UnseenChange | null = null;

  /** Requests the current page. The latest call wins: it cancels a request still in flight. */
  load(): void {
    this.listRequest?.unsubscribe();
    this._status.set('loading');
    this._errorMessage.set('');
    this._notice.set('');

    this.listRequest = this.api.getQuotes(this._page(), this._pageSize()).subscribe({
      next: ({ items, totalCount }) => {
        this._totalCount.set(totalCount);

        // Not the page to show: it no longer exists (quotes were deleted), or the new quote is
        // on the last one. Only a response gives the current total, so this costs a second request.
        const lastPage = this.totalPages();
        if (
          this._page() > lastPage ||
          (this.unseenChange?.showLastPage && this._page() < lastPage)
        ) {
          this._page.set(lastPage);
          this.load();
          return;
        }

        this._quotes.set(items);
        this._status.set('loaded');
        this._notice.set(this.unseenChange?.notice ?? '');
        this.unseenChange = null;
      },
      error: (error: unknown) => {
        this._quotes.set([]);
        this._errorMessage.set(describeError(error));
        this._status.set('error');
      },
    });
  }

  /** For when the user leaves the list: also stops the retries of a failing request. */
  cancelLoad(): void {
    this.listRequest?.unsubscribe();
    if (this._status() === 'loading') this._status.set('idle');
  }

  goToPage(page: number): void {
    if (page < 1 || page > this.totalPages() || page === this._page()) return;
    this._page.set(page);
    this.load();
  }

  changePageSize(size: number): void {
    this._pageSize.set(size);
    this._page.set(1); // the old page number may not exist with the new size
    this.load();
  }

  /**
   * The two changes below are not optimistic: the state changes only after the API confirmed, so
   * a failure leaves nothing to undo. The error goes to the caller, which shows it next to the
   * button. The list is not patched here; it loads again when it opens.
   */
  createQuote(request: CreateQuoteRequest): Observable<QuoteResponse> {
    return this.api.createQuote(request).pipe(
      tap(({ id }) => {
        this.unseenChange = { notice: `Quote #${id} was added.`, showLastPage: true };
      }),
    );
  }

  deleteQuote(id: number): Observable<void> {
    return this.api.deleteQuote(id).pipe(
      tap(() => {
        this.unseenChange = { notice: `Quote #${id} was deleted.`, showLastPage: false };
      }),
    );
  }
}
