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
import {
  FormField,
  FormRoot,
  SchemaPath,
  form,
  maxLengthError,
  pattern,
  required,
  validate,
} from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { UnexpectedResponseError, describeError, describeValidationErrors } from '../api-error';
import { AuthService } from '../auth/auth.service';
import {
  AUTHOR_MAX_LENGTH,
  CreateQuoteRequest,
  CreatedQuoteInfo,
  TEXT_MAX_LENGTH,
} from './quote.models';
import { QuoteService } from './quote.service';

/** Signal Forms (experimental in Angular 21) version of CreateQuoteComponent, for comparison. */
@Component({
  selector: 'app-create-quote-signal',
  imports: [FormField, FormRoot, RouterLink],
  templateUrl: './create-quote-signal.component.html',
  styleUrl: '../form-page.css',
})
export class CreateQuoteSignalComponent {
  private readonly quoteService = inject(QuoteService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);

  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');

  protected readonly authorMaxLength = AUTHOR_MAX_LENGTH;
  protected readonly textMaxLength = TEXT_MAX_LENGTH;
  protected readonly loggedIn = () => this.auth.accessToken() !== null;

  /** The form's data. The form reads and writes this signal; it is also the request body. */
  readonly model = signal<CreateQuoteRequest>({ author: '', text: '' });

  /**
   * API error. Not returned from the submit action: Signal Forms would then treat the form as
   * invalid until a value changes, so retrying the same quote after a 500 would do nothing.
   */
  readonly errorMessage = signal('');

  readonly quoteForm = form(
    this.model,
    (quote) => {
      quoteTextRules(quote.author, 'Author', AUTHOR_MAX_LENGTH);
      quoteTextRules(quote.text, 'Text', TEXT_MAX_LENGTH);
    },
    {
      // Run by [formRoot] on submit, which first marks all fields as touched and ignores
      // the event while an earlier action is still running.
      submission: {
        action: () => this.save(),
        onInvalid: (quote) => {
          this.errorMessage.set('');
          // After the render, so aria-invalid and the error text exist when the field is announced.
          afterNextRender(() => quote().errorSummary()[0]?.fieldTree().focusBoundControl(), {
            injector: this.injector,
          });
        },
      },
    },
  );

  constructor() {
    // A client-side route change does not move focus, so screen readers would stay silent.
    afterNextRender(() => this.heading().nativeElement.focus());
  }

  private async save(): Promise<void> {
    this.errorMessage.set('');
    try {
      const quote = await firstValueFrom(
        this.quoteService.createQuote(this.model()).pipe(takeUntilDestroyed(this.destroyRef)),
        { defaultValue: null },
      );
      if (quote === null) return; // the user left the page, which cancelled the request
      const info: CreatedQuoteInfo = { createdQuoteId: quote.id };
      await this.router.navigateByUrl('/', { info });
    } catch (error) {
      this.errorMessage.set(describeCreateError(error));
    }
  }
}

/** The backend's rules for both fields: not blank, and at most `max` characters, untrimmed. */
function quoteTextRules(path: SchemaPath<string>, name: string, max: number): void {
  // Not the built-in maxLength(): it also sets the native maxlength attribute, so the browser
  // would silently cut off pasted text and the user would never see this error.
  validate(path, ({ value }) =>
    value().length > max
      ? maxLengthError(max, {
          message: `${name} must be ${max} characters or fewer. You entered ${value().length}.`,
        })
      : undefined,
  );
  required(path, { message: `${name} is required.` });
  // required() accepts "   ", but the backend rejects it.
  pattern(path, /\S/, { message: `${name} is required.` });
}

/** Same texts as in CreateQuoteComponent, which keeps its copy private and is left unchanged. */
function describeCreateError(error: unknown): string {
  if (error instanceof UnexpectedResponseError) return error.message;
  if (!(error instanceof HttpErrorResponse)) return 'Unexpected error while saving the quote.';
  // 401 and 403 come with an empty body, so describeError() would say "could not reach".
  if (error.status === 401) {
    return 'The quote was not saved: you are not logged in, or your session has expired.';
  }
  if (error.status === 403) return 'Your account is not allowed to add quotes.';
  return describeValidationErrors(error) ?? describeError(error);
}
