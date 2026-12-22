import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';

import { UnexpectedResponseError, describeError, describeValidationErrors } from '../api-error';
import { AuthService } from '../auth/auth.service';
import { AUTHOR_MAX_LENGTH, CreatedQuoteInfo, TEXT_MAX_LENGTH } from './quote.models';
import { QuoteService } from './quote.service';

/** Validators.required accepts "   ", but the backend rejects it; this pattern does too. */
const NOT_BLANK = /\S/;

@Component({
  selector: 'app-create-quote',
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './create-quote.component.html',
  styleUrl: '../form-page.css',
})
export class CreateQuoteComponent {
  private readonly quoteService = inject(QuoteService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);

  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');
  private readonly authorInput = viewChild.required<ElementRef<HTMLElement>>('authorInput');
  private readonly textInput = viewChild.required<ElementRef<HTMLElement>>('textInput');

  protected readonly authorMaxLength = AUTHOR_MAX_LENGTH;
  protected readonly textMaxLength = TEXT_MAX_LENGTH;
  protected readonly loggedIn = () => this.auth.accessToken() !== null;

  // Lengths are checked on the untrimmed value, exactly like the backend's [StringLength].
  readonly form = inject(NonNullableFormBuilder).group({
    author: [
      '',
      [Validators.required, Validators.pattern(NOT_BLANK), Validators.maxLength(AUTHOR_MAX_LENGTH)],
    ],
    text: [
      '',
      [Validators.required, Validators.pattern(NOT_BLANK), Validators.maxLength(TEXT_MAX_LENGTH)],
    ],
  });

  readonly submitting = signal(false);
  readonly errorMessage = signal('');

  constructor() {
    // A client-side route change does not move focus, so screen readers would stay silent.
    afterNextRender(() => this.heading().nativeElement.focus());
  }

  submit(): void {
    if (this.submitting()) return;
    this.errorMessage.set('');

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      const target = this.form.controls.author.invalid ? this.authorInput() : this.textInput();
      // After the render, so aria-invalid and the error text exist when the field is announced.
      afterNextRender(() => target.nativeElement.focus(), { injector: this.injector });
      return;
    }

    this.submitting.set(true);
    this.quoteService
      .createQuote(this.form.getRawValue())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (quote) => {
          // `info`, not `state`: state is kept in the browser history, so reloading the list
          // would announce the same quote as newly added again.
          const info: CreatedQuoteInfo = { createdQuoteId: quote.id };
          void this.router.navigateByUrl('/', { info });
        },
        error: (error: HttpErrorResponse | UnexpectedResponseError) => {
          this.errorMessage.set(describeCreateError(error));
          this.submitting.set(false);
        },
      });
  }
}

function describeCreateError(error: HttpErrorResponse | UnexpectedResponseError): string {
  if (error instanceof UnexpectedResponseError) return error.message;
  // 401 and 403 come with an empty body, so describeError() would say "could not reach".
  if (error.status === 401) {
    return 'The quote was not saved: you are not logged in, or your session has expired.';
  }
  if (error.status === 403) return 'Your account is not allowed to add quotes.';
  return describeValidationErrors(error) ?? describeError(error);
}
