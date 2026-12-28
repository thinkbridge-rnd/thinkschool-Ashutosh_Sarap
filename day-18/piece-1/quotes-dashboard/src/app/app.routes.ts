import { Routes } from '@angular/router';

import { authGuard } from './auth/auth.guard';
import { LoginComponent } from './auth/login.component';
import { CreateQuoteComponent } from './quotes/create-quote.component';
import { CreateQuoteSignalComponent } from './quotes/create-quote-signal.component';
import { QuotesComponent } from './quotes/quotes.component';

export const routes: Routes = [
  { path: '', redirectTo: 'quotes', pathMatch: 'full' },
  { path: 'quotes', component: QuotesComponent }, // sets its own title (see its effect)
  { path: 'login', component: LoginComponent, title: 'Login - Quotes Dashboard' },
  {
    path: 'quotes/new',
    canActivate: [authGuard],
    component: CreateQuoteComponent,
    title: 'Create Quote – Reactive Forms - Quotes Dashboard',
  },
  {
    path: 'quotes/new-signal',
    canActivate: [authGuard],
    component: CreateQuoteSignalComponent,
    title: 'Create Quote – Signal Forms - Quotes Dashboard',
  },
  {
    // After the two routes above: the first match wins, and :id would also match "new".
    path: 'quotes/:id',
    canActivate: [authGuard],
    // import() puts the page in its own chunk, downloaded only after the guard lets the user in.
    loadComponent: () =>
      import('./quotes/quote-detail.component').then((m) => m.QuoteDetailComponent),
    title: 'Quote Details - Quotes Dashboard',
  },
  { path: '**', redirectTo: 'quotes' },
];
