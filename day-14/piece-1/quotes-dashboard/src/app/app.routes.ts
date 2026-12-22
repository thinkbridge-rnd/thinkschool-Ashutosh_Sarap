import { Routes } from '@angular/router';

import { LoginComponent } from './auth/login.component';
import { CreateQuoteComponent } from './quotes/create-quote.component';
import { QuotesComponent } from './quotes/quotes.component';

export const routes: Routes = [
  { path: '', component: QuotesComponent }, // sets its own title (see its effect)
  { path: 'login', component: LoginComponent, title: 'Login - Quotes Dashboard' },
  {
    path: 'quotes/new',
    component: CreateQuoteComponent,
    title: 'Add Quote - Quotes Dashboard',
  },
  { path: '**', redirectTo: '' },
];
