import {
  ApplicationConfig,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import { provideHttpClient, withFetch } from '@angular/common/http';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // Zoneless is already the default in Angular 21 (zone.js is not installed);
    // listing it here makes that choice explicit and visible in code review.
    provideZonelessChangeDetection(),
    // HttpClient for QuoteService; withFetch() uses the browser fetch API.
    provideHttpClient(withFetch()),
  ],
};
