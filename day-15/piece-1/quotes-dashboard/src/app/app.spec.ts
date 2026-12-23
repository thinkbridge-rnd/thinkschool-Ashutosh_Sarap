import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { App } from './app';
import { routes } from './app.routes';
import { httpInterceptors } from './http-interceptors';

describe('App', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideHttpClient(withInterceptors(httpInterceptors)),
        provideHttpClientTesting(),
        provideRouter(routes),
      ],
    });
  });

  it('renders the routed page inside <main>', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('main router-outlet'),
    ).not.toBeNull();
  });

  it.each([
    ['/', 'Quotes Dashboard'],
    ['/login', 'Login'],
    ['/quotes/new', 'Add Quote'],
    ['/quotes/new-signal', 'Create Quote – Signal Forms'],
    ['/unknown', 'Quotes Dashboard'],
  ])('%s shows the "%s" page', async (url, heading) => {
    const harness = await RouterTestingHarness.create(url);
    expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toContain(heading);
  });
});
