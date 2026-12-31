import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, map, tap } from 'rxjs';

import { API_BASE_URL } from '../api.config';
import { UnexpectedResponseError } from '../api-error';
import { LoginRequest, LoginResponse } from './auth.models';

/**
 * Logs in and holds the session. The token lives only in memory (a signal, like the rest
 * of the app's state): it is never written to web storage, so reloading the page logs out.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  private readonly session = signal<{ token: string; email: string } | null>(null);

  accessToken(): string | null {
    return this.session()?.token ?? null;
  }

  /** Email of the logged-in user, or null when logged out. */
  userEmail(): string | null {
    return this.session()?.email ?? null;
  }

  /** POST /api/auth/login: 200 with tokens, or 401 with an empty body. */
  login(request: LoginRequest): Observable<LoginResponse> {
    return this.http.post<unknown>(`${this.baseUrl}/auth/login`, request).pipe(
      map(assertLoginResponse),
      tap((response) => this.session.set({ token: response.access_token, email: request.email })),
    );
  }

  /** Forgets the token, e.g. after the API rejected it as expired. */
  clearSession(): void {
    this.session.set(null);
  }
}

function assertLoginResponse(body: unknown): LoginResponse {
  const response = body as Partial<LoginResponse> | null;
  if (
    typeof response?.access_token !== 'string' ||
    typeof response.refresh_token !== 'string' ||
    typeof response.expires_in !== 'number' ||
    typeof response.refresh_token_expires_in !== 'number'
  ) {
    throw new UnexpectedResponseError('login response does not contain the expected token fields');
  }
  return response as LoginResponse; // safe: every field was checked above
}
