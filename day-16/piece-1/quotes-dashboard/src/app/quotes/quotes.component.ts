import { Component, DestroyRef, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Title } from '@angular/platform-browser';
import { Router, RouterLink } from '@angular/router';

import { describeError } from '../api-error';
import { AuthService } from '../auth/auth.service';
import { CreatedQuoteInfo, QuoteReadModel } from './quote.models';
import { QuoteService } from './quote.service';

/** State of the last HTTP request. 'empty' vs 'success' is derived later from the data. */
type RequestStatus = 'loading' | 'loaded' | 'error';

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
        error: (error: unknown) => {
          this.quotes.set([]);
          this.errorMessage.set(describeError(error));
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
}
