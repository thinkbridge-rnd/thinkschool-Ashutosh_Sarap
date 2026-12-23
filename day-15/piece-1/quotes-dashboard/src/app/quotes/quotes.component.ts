import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Title } from '@angular/platform-browser';
import { Router, RouterLink } from '@angular/router';
import { EMPTY, Subject, catchError, map, of, switchMap } from 'rxjs';

import { UnexpectedResponseError, describeError } from '../api-error';
import { AuthService } from '../auth/auth.service';
import { CreatedQuoteInfo, QuoteReadModel, QuoteResponse } from './quote.models';
import { QuoteService } from './quote.service';

/** State of the last HTTP request. 'empty' vs 'success' is derived later from the data. */
type RequestStatus = 'loading' | 'loaded' | 'error';

/** State of the detail panel; independent of the list's RequestStatus. 'idle' = nothing selected. */
export type DetailStatus = 'idle' | 'loading' | 'loaded' | 'error';

/** What one detail request ended with; errors become a value so the pipeline keeps running. */
type DetailResult =
  | { readonly kind: 'loaded'; readonly quote: QuoteResponse }
  | { readonly kind: 'error'; readonly message: string };

/** What the template shows; drives the @switch. */
export type ViewState = 'loading' | 'error' | 'empty' | 'success';

/** The backend rejects size > 100 (QuoteEndpoints.MaxPageSize). */
export const PAGE_SIZE_OPTIONS = [5, 10, 20, 50, 100] as const;

@Component({
  selector: 'app-quotes',
  imports: [RouterLink],
  templateUrl: './quotes.component.html',
  styleUrl: './quotes.component.css',
})
export class QuotesComponent {
  private readonly quoteService = inject(QuoteService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly title = inject(Title);
  private readonly auth = inject(AuthService);

  protected readonly userEmail = () => this.auth.userEmail();

  /**
   * Id of the quote the create form just added (passed as navigation info), until it is shown.
   * The API sorts by id, so the new quote is on the last page, not on page 1.
   */
  private createdQuoteId = (
    inject(Router).currentNavigation()?.extras.info as CreatedQuoteInfo | undefined
  )?.createdQuoteId;
  /** Confirmation shown after a quote was added; cleared by the next reload. */
  readonly notice = signal('');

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

  // ---- Detail state (separate from the list's status/errorMessage) ----
  /** Id of the row the user picked; set immediately, before its request finishes. */
  readonly selectedQuoteId = signal<number | null>(null);
  /** The quote returned by GET /api/quotes/{id}; null until that request succeeds. */
  readonly selectedQuote = signal<QuoteResponse | null>(null);
  readonly detailStatus = signal<DetailStatus>('idle');
  readonly detailErrorMessage = signal('');

  /** True while a quote is selected (loading, loaded or failed); drives the Close button. */
  readonly hasSelection = computed(() => this.selectedQuoteId() !== null);

  /**
   * Every selection (a quote id) or close (null) is pushed here. switchMap below
   * unsubscribes from the previous inner request on each new value, which
   * cancels that HTTP call, so an older response can never reach the panel.
   */
  private readonly detailRequests = new Subject<number | null>();

  constructor() {
    this.detailRequests
      .pipe(
        switchMap((id) =>
          id === null
            ? EMPTY // closed: the previous request is cancelled and nothing replaces it
            : this.quoteService.getQuote(id).pipe(
                map((quote): DetailResult => ({ kind: 'loaded', quote })),
                // Caught *inside* switchMap: an error ends only this request, not the
                // whole pipeline, so later selections still work.
                catchError((error: unknown) =>
                  of<DetailResult>({ kind: 'error', message: describeDetailError(error, id) }),
                ),
              ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        if (result.kind === 'loaded') {
          this.selectedQuote.set(result.quote);
          this.detailStatus.set('loaded');
        } else {
          this.detailErrorMessage.set(result.message);
          this.detailStatus.set('error');
        }
      });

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
    // A reload (refresh, page change, page-size change) replaces the rows the
    // selection came from, so drop it. closeDetail() also pushes null into the
    // detail switchMap, which cancels a detail request still in flight. The list
    // request below is a separate subscription and is not affected.
    this.closeDetail();
    this.status.set('loading');
    this.errorMessage.set('');
    this.notice.set('');

    this.quoteService
      .getQuotes(this.page(), this.pageSize())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.quotes.set(response.items);
          this.totalCount.set(response.totalCount);
          this.status.set('loaded');
          this.showCreatedQuote();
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

  /** After the first list response (which gives the total), moves to the page with the new quote. */
  private showCreatedQuote(): void {
    if (this.createdQuoteId === undefined) return;
    const id = this.createdQuoteId;
    this.createdQuoteId = undefined;
    this.goToPage(this.totalPages()); // does nothing if there is only one page
    this.notice.set(`Quote #${id} was added.`);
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

  /** Shows the detail panel for `id` and requests GET /api/quotes/{id}. Does not touch the list. */
  selectQuote(id: number): void {
    this.selectedQuoteId.set(id);
    this.selectedQuote.set(null); // never show the previous quote under the new selection
    this.detailErrorMessage.set('');
    this.detailStatus.set('loading');
    this.detailRequests.next(id);
  }

  /** Hides the detail panel and cancels any detail request still in flight. */
  closeDetail(): void {
    this.detailRequests.next(null);
    this.selectedQuoteId.set(null);
    this.selectedQuote.set(null);
    this.detailErrorMessage.set('');
    this.detailStatus.set('idle');
  }
}

/**
 * Error text for the detail panel. Status codes are checked first because the
 * real backend answers 404 with an EMPTY body (TypedResults.NotFound()), which
 * describeError() would otherwise report as "could not reach the API".
 */
function describeDetailError(error: unknown, id: number): string {
  if (error instanceof UnexpectedResponseError) {
    return error.message;
  }
  if (error instanceof HttpErrorResponse) {
    if (error.status === 404) {
      return `Quote #${id} was not found. It may have been deleted.`;
    }
    // Observed for real: a backend build with .RequireAuthorization("EntraUser") on this
    // route answers 401 with an empty body; without this branch it would read as "unreachable".
    if (error.status === 401 || error.status === 403) {
      return `Not authorized to view quote #${id} (HTTP ${error.status}). The API requires sign-in for quote details.`;
    }
    return describeError(error); // 500 ProblemDetails, network failure, proxy with backend down
  }
  return `Unexpected error while loading quote #${id}.`;
}
