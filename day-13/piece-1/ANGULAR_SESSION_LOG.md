# Angular Quotes Dashboard: Session Log

What was built in the Angular frontend (`quotes-dashboard/`), why, and exactly where.
The backend (`QuotesApi/`) was only read. No backend code was changed.

All paths below are relative to `day-13/piece-1/`. Line numbers match the code as committed in `9c1e91c`.

---

## 1. Backend contract (inspected first, never guessed)

**Why:** the task said not to invent response fields. Everything the frontend expects was taken from the C# source and then confirmed with real HTTP calls.

| What | Where it comes from | Actual value |
|---|---|---|
| List endpoint | `QuotesApi/Endpoints/QuoteEndpoints.cs` (`MapGroup("/api/quotes")`, `GetQuotesAsync`) | `GET /api/quotes?page=1&size=10`. `page >= 1` and `size` between 1 and 100 (`MaxPageSize`), otherwise a `400` ValidationProblem |
| Detail endpoint | same file, `MapGet("/{id:int}", GetByIdAsync)` | `GET /api/quotes/{id}` returns `Ok<QuoteResponse>` or `NotFound` |
| List response | `QuotesApi/Models/QuoteDtos.cs`, `PagedQuotesResponse` | `{ "items": [...], "page": 1, "size": 10, "totalCount": 124 }`. There is **no** `totalPages` |
| Quote fields | `QuoteReadModel` / `QuoteResponse(int Id, string Author, string? Text)` | `{ "id": 1, "author": "User A", "text": "This is a quote" }`. The field is **`text`, not `content`**, and it can be `null` |
| Detail response | real call | A **plain object** `{id, author, text}`, not wrapped like the list |
| 404 | `TypedResults.NotFound()` | Status 404 with an **empty body** (also returned for soft-deleted quotes) |
| Errors | `Program.cs` (`AddProblemDetails`, `GlobalExceptionHandler`) | `application/problem+json` with a `title` |
| Port | `Properties/launchSettings.json` | `http://localhost:5013` |
| CORS | `Program.cs` | **None configured.** A preflight request returns 405, so the browser can't call `:5013` from `:4200` directly |

---

## 2. Task 1: Paginated quotes list (commit `3bfc08a`)

### Project setup
- **What:** generated with the Angular 21 CLI. It uses standalone components, Vitest and strict TypeScript.
- **Where:** `quotes-dashboard/`

### Zoneless change detection
- **What:** `provideZonelessChangeDetection()`
- **Where:** `quotes-dashboard/src/app/app.config.ts:13`. `zone.js` is not in `package.json` and there are no polyfills in `angular.json`.
- **Why:** Angular 21 is zoneless by default; the line makes that visible. Without Zone.js, Angular re-renders when a signal the template reads changes, or when a template event fires.

### HttpClient
- **What:** `provideHttpClient(withFetch())`
- **Where:** `app.config.ts:15`
- **Why:** registers `HttpClient` so it can be injected. `withFetch()` makes it use the browser's `fetch` API.

### API base URL token
- **What:** an `API_BASE_URL` InjectionToken with the default `'/api'`
- **Where:** `src/app/api.config.ts:16`
- **Why:** the base URL is defined in one place. It is relative, so requests go through the dev proxy.

### Dev proxy
- **What:** `/api` is forwarded to `http://localhost:5013`
- **Where:** `quotes-dashboard/proxy.conf.json`, wired into `ng serve` at `angular.json:68`
- **Why:** the backend has no CORS. The browser sees `/api` as the same origin, so no CORS check happens.

### Bootstrap without NgModule
- **What:** `bootstrapApplication(App, appConfig)`
- **Where:** `src/main.ts:5`
- **Why:** this is the standalone way to start the app. There is no `AppModule`.

### Root component
- **What:** `App` with `imports: [QuotesComponent]` and template `<app-quotes />`
- **Where:** `src/app/app.ts`
- **Why:** the CLI's welcome page (`app.html`, `app.css`) was deleted and replaced with the dashboard.

### Models
- **What:** `QuoteReadModel` (`id: number`, `author: string`, `text: string | null`) and `PagedQuotesResponse` (`items`, `page`, `size`, `totalCount`)
- **Where:** `src/app/quotes/quote.models.ts:11` and `:25`
- **Why:** they mirror the C# records field for field.

### Service
- **What:** `QuoteService.getQuotes(page, size)`
- **Where:** `src/app/quotes/quote.service.ts:27`
- **Why:** HTTP calls stay in the service. The component never touches `HttpClient`.

### Dependency injection with `inject()`
- **What:** `inject(HttpClient)` and `inject(API_BASE_URL)`
- **Where:** `quote.service.ts:23-24`. Also `inject(QuoteService)`, `inject(DestroyRef)` and `inject(Title)` at `quotes.component.ts:33-35`.
- **Why:** the task required `inject()`. There are no constructor parameters anywhere.

### List state signals
- **What:** `quotes`, `page`, `pageSize`, `totalCount`, `status`, `errorMessage`
- **Where:** `quotes.component.ts:41-47`
- **Why:** these are the writable source state for the page.

### `computed()`
- **What:** `totalPages`, worked out from `totalCount` and `pageSize`; `viewState`, worked out from `status` and `quotes`
- **Where:** `quotes.component.ts:51` and `:53`
- **Why:** `totalPages` is not in the API response, so it is calculated. `viewState` decides between loading, error, empty and success.

### `effect()`
- **What:** sets the browser tab title to `Quotes (n)`
- **Where:** `quotes.component.ts:107`
- **Why:** a real side effect outside the template. It is not used for derived state.

### Loading the list
- **What:** `load()`, `refresh()`, `goToPage()` and `changePageSize()`, with `takeUntilDestroyed`
- **Where:** `quotes.component.ts:117` onwards
- **Why:** refresh and pagination work, and the subscription is cleaned up when the component is destroyed.

### Control flow in the template
- **What:**
  - `@switch (viewState())` for the loading, error, empty and success states
  - `@for (quote of quotes(); track quote.id)`
  - `@if (quote.text)`, with an `@else` that shows "(no text)"
- **Where:** `quotes.component.html:25`, `:53` and `:58`
- **Why:** the task required the new control-flow syntax, with no `*ngIf` or `*ngFor`. `track quote.id` lets Angular reuse rows when the data changes.

### Page-size selector
- **What:** the options `[5, 10, 20, 50, 100]`
- **Where:** `PAGE_SIZE_OPTIONS` in `quotes.component.ts`, rendered by `@for` at `quotes.component.html:18`
- **Why:** the backend rejects page sizes over 100.

### Errors from the backend
- **What:** `describeError()`
- **Where:** `quotes.component.ts:210`
- **Why:** if the error body is a ProblemDetails with a `title`, the page shows that title. Otherwise it says "Could not reach the Quotes API…".

### Changes made later in Task 1

**Author filter removed** (on request)
- **What:** the `selectedAuthor` signal, the `filteredQuotes`/`authors` computed values, the dropdown and its tests were deleted.
- **Why:** you didn't want it.

**Runtime response shape check** (on request, "fix 1")
- **What:** `http.get<unknown>`, then `assertPagedQuotesResponse`. A mismatch throws `UnexpectedResponseError`.
- **Where:** `quote.service.ts:13` and `:54`
- **Why:** `get<T>` only informs the compiler; nothing checks the JSON when it arrives. A probe showed that a renamed `items` crashed the page, a renamed `text` showed silently blank cells, and a missing `totalCount` showed "Page 1 of NaN". Now any mismatch becomes a clear error state.

**Verification log**
- **What:** `quotes-dashboard/VERIFICATION.md`
- **Why:** evidence from real requests and rendered pages for Task 1. It predates the shape check and the detail panel, so it is **out of date**.

### Bugs found in self-review (Task 1)
1. **The author filter stayed set after changing page.** It was reproduced with a failing test and fixed. It no longer matters because the filter was removed.
2. **Wrong message when the backend was down.** The dev proxy answers `500 text/plain`, and the page showed a misleading HTTP 500 error. Fixed so that only a ProblemDetails `title` counts as "the API answered"; anything else says the API can't be reached.
3. **A hidden `any`.** `$any($event.target).value` in the template was replaced by a typed template reference (`#sizeSelect.value`).

---

## 3. Task 2: Quote detail panel (commit `9c1e91c`)

### Detail model
- **What:** `export type QuoteResponse = QuoteReadModel`
- **Where:** `quote.models.ts:41`
- **Why:** the C# `QuoteResponse` has the same fields today. It has its own name so the two can diverge later.

### Detail request
- **What:** `getQuote(id)`, which reuses the same field check through `assertQuoteResponse`
- **Where:** `quote.service.ts:36` and `:44`
- **Why:** no HTTP logic is duplicated. A malformed detail response becomes an error instead of bad data.

### Detail state
- **What:** the signals `selectedQuoteId`, `selectedQuote`, `detailStatus` (`'idle' | 'loading' | 'loaded' | 'error'`) and `detailErrorMessage`
- **Where:** `quotes.component.ts:62-66`
- **Why:** the detail panel has its own state, so a detail error never touches the list's `status` or `errorMessage`.

### Close button visibility
- **What:** a computed `hasSelection`
- **Where:** `quotes.component.ts:69`
- **Why:** it is derived from `selectedQuoteId` and controls whether the Close button shows.

### Detail request pipeline
- **What:** a `Subject<number | null>` feeds `switchMap`. A `null` value maps to `EMPTY`, and `catchError` sits *inside* the `switchMap`.
- **Where:** `quotes.component.ts:79-103` (`switchMap` at `:81`)
- **Why:** this is the protection against out-of-order responses. Each new selection unsubscribes from the previous request, which makes `HttpClient` abort it, so an older response or error has nowhere to go. Because the error is caught inside, one failed request doesn't stop later clicks from working.

### Select and close
- **What:** `selectQuote(id)` and `closeDetail()`
- **Where:** `quotes.component.ts:162` and `:171`
- **Why:** selecting sets the loading state immediately and clears the old quote. Closing pushes `null`, which cancels any pending request, and resets all four detail signals.

### Detail error messages
- **What:** `describeDetailError()`. It gives:
  - 404: "Quote #id was not found."
  - 401/403: "Not authorized…"
  - 500 and network errors: the same messages as the list
  - a malformed body: the "unexpected response" message
- **Where:** `quotes.component.ts:185`
- **Why:** the real 404 has an empty body. Without this function, `describeError` would wrongly say the API can't be reached.

### Detail panel template
- **What:**
  - a **View** button on each row, with `[class.selected]` highlighting the chosen row
  - an `<aside>` panel driven by `@switch (detailStatus())`, which uses `@if (selectedQuote(); as quote)`
- **Where:** `quotes.component.html:95-135` (the panel's `@switch` is at `:104`)
- **Why:** the panel sits outside the list's `@switch`, so the list and the detail panel stay independent.

### Panel styles
- **What:** styles for `.detail`, `.detail-fields` and `tr.selected`
- **Where:** `quotes.component.css`
- **Why:** these were added without restyling the existing page.

### Fixes during Task 2

**401/403 message** (found in self-review)
- **What:** a 401/403 branch in `describeDetailError`
- **Where:** `quotes.component.ts:185`
- **Why:** your running 5013 backend (an older build with `.RequireAuthorization("EntraUser")`) really answers `401` with an empty body. Without this branch, the panel claimed the backend wasn't running.

**List reload clears the detail** (your review)
- **What:** `this.closeDetail()` at the start of `load()`
- **Where:** `quotes.component.ts:122`
- **Why:** `switchMap` only handled one detail request replacing another. A pending quote 1 request could still fill the panel after the user had moved to page 2. Now any Refresh, Next/Previous or page-size change cancels the pending detail request and resets the panel. The list request is a separate subscription, so it isn't affected.

---

## 4. Tests

| File | What is covered |
|---|---|
| `src/app/app.spec.ts` | The root component renders the dashboard |
| `src/app/quotes/quote.service.spec.ts` | Correct URLs and parameters for both endpoints; rejection of 7 kinds of malformed list response (`items` renamed or missing, `totalCount` missing or a string, `text`/`author` renamed, a GUID `id`); `text: null` accepted; detail 404 passed through as an error; malformed detail bodies rejected |
| `src/app/quotes/quotes.component.spec.ts` | See the breakdown below |

**Component tests** in `quotes.component.spec.ts`:
- **List states:** loading, success, empty, error, the backend-down message, network failure, and a 2xx response that breaks the contract.
- **List actions:** refresh, page size and Next.
- **Signals:** changing a signal updates the computed values and the effect.
- **Detail panel:**
  - idle, then loading, then loaded
  - `text: null`
  - Close
  - 404, 401, 500, network failure and a malformed body
  - a detail error leaves the list intact
  - selecting a quote does not cancel a pending list request
- **Overlapping requests:**
  - with the HTTP test controller: the old request is cancelled
  - with a hand-controlled fake service: quote 2 answers before quote 1, and a stale error arrives after a success
  - closing while a request is pending
  - Next, Refresh and a page-size change clearing the detail

**Result:** `npx ng test --watch=false` passes all 51 tests in 3 files, and `npx ng build` succeeds.

**Checks that the tests catch real breaks:**
- With `switchMap` replaced by `mergeMap`, 5 race tests failed.
- With the `closeDetail()` line removed from `load()`, the 5 new reload tests failed.

---

## 5. Verified in a real browser and with real requests

- **List:** headless Chrome rendered "Showing 10 loaded quotes (124 in total)" and "Page 1 of 13". With the backend down, the proxy returned `500 text/plain` and the page showed "Could not reach the Quotes API".
- **Detail:** Chrome was driven against the current backend source, run on port 5113.
  - Clicking View on #3 showed "Loading quote #3…", then Rahul Sharma.
  - Clicking 1 then 2 quickly showed quote 2. Chrome's network log showed `/api/quotes/1 CANCELED`.
  - Clicking Close while quote 5 was loading logged `/5 CANCELED`.
- **Your running backend:** View showed the "Not authorized (HTTP 401)" message.
- **Direct requests (curl):** a missing id returns 404 with an empty body, a page past the end returns `items: []`, and `size=101` returns 400.

**Not verified in a browser:**
- the reload-clears-detail fix
- the empty state on screen
- detail 404 and 500 on screen
- keyboard and screen-reader use

---

## 6. Known gaps and risks

- **Your running backend is out of date.** The backend on 5013 is an older build that still requires login for `/api/quotes/{id}`. The source no longer requires it (your change, not mine), so restart the backend for the detail panel to work.
- **List error for 404/401 is misleading.** The list still says "Could not reach the Quotes API" when the API returns 404 or 401 with an empty body. This was left as is when you asked for only the shape-check fix.
- **Contract changes.** A renamed or retyped field shows "Unexpected response…". A moved route shows a wrong "not found" (detail panel) or "could not reach" (list) message. A lower `MaxPageSize` gives a 400 at 100 per page.
- **Production needs CORS or a reverse proxy.** The proxy only exists under `ng serve`, so a production build has no proxy.
- **`VERIFICATION.md` is out of date.** It still describes the 15-test version.

---

## 7. Run commands

```powershell
# Backend
cd day-13\piece-1\QuotesApi
dotnet run --launch-profile http        # http://localhost:5013

# Frontend (use npm.cmd / npx.cmd if PowerShell blocks .ps1 scripts)
cd day-13\piece-1\quotes-dashboard
npm start                               # http://localhost:4200, /api proxied to :5013

# Tests and build
npx ng test --watch=false
npx ng build
```
