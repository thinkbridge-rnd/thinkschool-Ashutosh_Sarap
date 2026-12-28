import { Component, DestroyRef, effect, inject } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';

import { AuthService } from '../auth/auth.service';
import { QuotesStateService } from './quotes-state.service';

/** The backend rejects size > 100 (QuoteEndpoints.MaxPageSize). */
export const PAGE_SIZE_OPTIONS = [5, 10, 20, 50, 100] as const;

/** Shows the list and passes clicks on; the state is in QuotesStateService. */
@Component({
  selector: 'app-quotes',
  imports: [RouterLink],
  templateUrl: './quotes.component.html',
  styleUrl: './quotes.component.css',
})
export class QuotesComponent {
  private readonly title = inject(Title);
  private readonly auth = inject(AuthService);

  protected readonly state = inject(QuotesStateService);
  protected readonly userEmail = () => this.auth.userEmail();
  protected readonly pageSizeOptions = PAGE_SIZE_OPTIONS;

  constructor() {
    // effect(): a real side effect outside Angular's template — the browser tab title.
    // It re-runs automatically when viewState or quotes change.
    effect(() => {
      this.title.setTitle(
        this.state.viewState() === 'success'
          ? `Quotes (${this.state.quotes().length})`
          : 'Quotes Dashboard',
      );
    });

    this.state.load(); // on every visit, so changes made elsewhere are shown
    inject(DestroyRef).onDestroy(() => this.state.cancelLoad());
  }
}
