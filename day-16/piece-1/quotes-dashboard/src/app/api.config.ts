import { InjectionToken } from '@angular/core';

/**
 * The one place the API base URL is defined.
 *
 * It is a relative path ('/api'), not 'http://localhost:5013/api', because the
 * backend has no CORS policy: a browser on localhost:4200 calling localhost:5013
 * directly would be blocked. During `ng serve`, proxy.conf.json forwards /api to
 * the backend, so the browser only ever talks to its own origin.
 *
 * Being an InjectionToken (with a default) lets a test or another environment
 * provide a different value without editing the service.
 */
export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', {
  providedIn: 'root',
  factory: () => '/api',
});
