import {
  ApplicationConfig,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import { provideRouter, withViewTransitions } from '@angular/router';

import { routes } from './app.routes';
import { httpInterceptors } from './http-interceptors';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // Zoneless is already the default in Angular 21 (zone.js is not installed);
    // listing it here makes that choice explicit and visible in code review.
    provideZonelessChangeDetection(),
    // Animates route changes (see styles.css); browsers without the API just switch pages.
    provideRouter(routes, withViewTransitions({ skipInitialTransition: true })),
    // HttpClient for the services; withFetch() uses the browser fetch API.
    // See http-interceptors.ts for what each interceptor does and why they are in this order.
    provideHttpClient(withFetch(), withInterceptors(httpInterceptors)),
  ],
};
