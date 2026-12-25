import { InjectionToken } from '@angular/core';

import { environment } from '../environments/environment';

/**
 * The one place the app reads the API base URL from; its value per build is in src/environments.
 *
 * Development uses the relative '/api': `ng serve` forwards it (proxy.conf.json), so the browser
 * only talks to its own origin. Production calls quotes-bff on another origin, whose CORS policy
 * allows this site.
 *
 * Being an InjectionToken (with a default) lets a test provide a different value without editing
 * the service.
 */
export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', {
  providedIn: 'root',
  factory: () => environment.apiBaseUrl,
});
