import {
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  inject,
  linkedSignal,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, Subject, catchError, map, of, startWith, switchMap } from 'rxjs';

import { ApiError, describeError } from '../api-error';
import { QuoteResponse } from './quote.models';
import { QuoteService } from './quote.service';
import { QuotesStateService } from './quotes-state.service';

/** Everything the page can show; drives the @switch. */
type DetailState =
  | { readonly kind: 'invalid' }
  | { readonly kind: 'loading'; readonly id: number }
  | { readonly kind: 'loaded'; readonly quote: QuoteResponse }
  | { readonly kind: 'notFound'; readonly id: number }
  | { readonly kind: 'signedOut'; readonly id: number; readonly message: string }
  | { readonly kind: 'error'; readonly message: string };

/** The page at /quotes/:id. Loaded on demand, so only app.routes.ts may refer to it, with import(). */
@Component({
  selector: 'app-quote-detail',
  imports: [RouterLink],
  templateUrl: './quote-detail.component.html',
  styleUrl: './quotes.component.css', // same look as the list page
})
export class QuoteDetailComponent {
  private readonly quoteService = inject(QuoteService);
  private readonly quotesState = inject(QuotesStateService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');
  private readonly retries = new Subject<void>();

  /**
   * One request per id, plus one per "Try again". The router keeps this component when only :id
   * changes, so the id is observed; switchMap cancels the request for the previous one.
   * toSignal unsubscribes when the page is left.
   */
  protected readonly state = toSignal(
    inject(ActivatedRoute).paramMap.pipe(
      map((params) => parseQuoteId(params.get('id'))),
      switchMap((id) =>
        id === null
          ? of<DetailState>({ kind: 'invalid' })
          : this.retries.pipe(
              startWith(undefined),
              switchMap(() => this.load(id)),
            ),
      ),
    ),
    { requireSync: true }, // paramMap replays the current parameters, so there is always a state
  );

  protected readonly deleting = signal(false);
  /** Belongs to the quote on screen, so it is reset when `state` changes. */
  protected readonly deleteError = linkedSignal({ source: this.state, computation: () => '' });

  constructor() {
    // A client-side route change does not move focus, so screen readers would stay silent.
    afterNextRender(() => this.heading().nativeElement.focus());
  }

  protected retry(): void {
    this.retries.next();
  }

  protected deleteQuote(id: number): void {
    if (this.deleting() || !confirm(`Delete quote #${id}?`)) return;
    this.deleting.set(true);
    this.deleteError.set('');
    this.quotesState
      .deleteQuote(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => void this.router.navigateByUrl('/quotes'), // the list confirms it
        error: (error: unknown) => {
          this.deleteError.set(describeDeleteError(error));
          this.deleting.set(false);
        },
      });
  }

  private load(id: number): Observable<DetailState> {
    return this.quoteService.getQuote(id).pipe(
      map((quote): DetailState => ({ kind: 'loaded', quote })),
      catchError((error: unknown) => of(toErrorState(error, id))),
      startWith<DetailState>({ kind: 'loading', id }),
    );
  }
}

/** The :id of the URL as a positive whole number, or null. Number() alone accepts '', '1e3' and '1.5'. */
function parseQuoteId(value: string | null): number | null {
  if (value === null || !/^\d+$/.test(value)) return null;
  const id = Number(value);
  return id > 0 && Number.isSafeInteger(id) ? id : null;
}

function describeDeleteError(error: unknown): string {
  // The API does not say who owns a quote, so the page only learns it from this answer.
  if (error instanceof ApiError && error.status === 403) {
    return 'You can only delete quotes that you added yourself.';
  }
  if (error instanceof ApiError && error.status === 404) return 'This quote was already deleted.';
  return `The quote was not deleted. ${describeError(error)}`;
}

function toErrorState(error: unknown, id: number): DetailState {
  if (error instanceof ApiError && error.status === 404) return { kind: 'notFound', id };
  if (error instanceof ApiError && error.status === 401) {
    return { kind: 'signedOut', id, message: error.message };
  }
  return { kind: 'error', message: describeError(error) };
}
