import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';

import { AuthService } from './auth.service';

/**
 * Lets logged-in users through and sends everyone else to /login, which returns them to the page
 * they wanted (returnUrl). This only controls navigation: the API protects the data, and its 401
 * also covers a token that has expired in the meantime.
 */
export const authGuard: CanActivateFn = (_route, state) =>
  inject(AuthService).accessToken() !== null ||
  inject(Router).createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
