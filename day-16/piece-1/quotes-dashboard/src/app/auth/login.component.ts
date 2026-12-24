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
import { ActivatedRoute, Router, RouterLink } from '@angular/router';

import { ApiError, describeError } from '../api-error';
import { AuthService } from './auth.service';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './login.component.html',
  styleUrl: '../form-page.css',
})
export class LoginComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);

  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');
  private readonly emailInput = viewChild.required<ElementRef<HTMLElement>>('emailInput');
  private readonly passwordInput = viewChild.required<ElementRef<HTMLElement>>('passwordInput');

  readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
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
      const target = this.form.controls.email.invalid ? this.emailInput() : this.passwordInput();
      // After the render, so aria-invalid and the error text exist when the field is announced.
      afterNextRender(() => target.nativeElement.focus(), { injector: this.injector });
      return;
    }

    this.submitting.set(true);
    this.auth
      .login(this.form.getRawValue())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          // Set by authGuard. The router only opens pages of this app, so a link with a foreign
          // returnUrl cannot send the user to another site.
          const returnUrl = this.route.snapshot.queryParamMap.get('returnUrl');
          void this.router.navigateByUrl(returnUrl ?? '/');
        },
        error: (error: unknown) => {
          this.errorMessage.set(describeLoginError(error));
          this.submitting.set(false);
        },
      });
  }
}

function describeLoginError(error: unknown): string {
  // The API gives the same empty 401 for an unknown email and a wrong password, on purpose.
  if (error instanceof ApiError && error.status === 401) return 'Incorrect email or password.';
  return describeError(error);
}
