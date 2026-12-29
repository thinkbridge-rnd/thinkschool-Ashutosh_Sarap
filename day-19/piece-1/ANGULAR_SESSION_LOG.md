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

---

## 8. Day 14: Login and create quote (2026-12-22)

Paths in this section are relative to `day-14/piece-1/quotes-dashboard/src/app/`. Sections 1 to 7 describe the day-13 commit, so their line numbers no longer match. `describeError()` and `UnexpectedResponseError` moved, unchanged, to `api-error.ts` because all three pages now use them. No backend code was changed.

### Backend contract (read from source, then confirmed with real calls)

| Endpoint | Actual behaviour |
|---|---|
| `POST /api/auth/login` | Takes `{email, password}`. Returns 200 with `access_token`, `refresh_token`, `expires_in` (900) and `refresh_token_expires_in`, all **snake_case**. Wrong credentials give 401 with an **empty body**. Blank fields give a 400 ValidationProblem. |
| `POST /api/quotes` | Takes `{author, text}` and a Bearer token. Returns 201 with `{id, author, text}`, 401 with an **empty body**, or 400 with an `errors` object. |
| Limits | Author 1 to 100 and text 1 to 1000 characters. Blank-only values are rejected. The maximum applies to the **untrimmed** value: 100 characters plus a trailing space gives a 400. |

### Features
- **Routes** (`app.routes.ts`): `/` is the list, `/login` and `/quotes/new` are the forms, and anything else redirects to `/`. `App` now renders `<main><router-outlet /></main>`.
- **Landing page:** Login and Add Quote at the top right, next to Refresh. They are links styled as buttons, because they navigate. After login the page also shows "Logged in as …".
- **After creating a quote**, the list opens on its **last page** and shows "Quote #n was added." The API sorts by id, so page 1 would not contain the new quote. This costs one extra list request, to learn the total.

### Files
| File | Change |
|---|---|
| `auth/auth.models.ts`, `auth/auth.service.ts`, `auth/auth.interceptor.ts` | New: DTOs, login and session, Bearer header |
| `auth/login.component.ts` / `.html` | New: login form |
| `quotes/create-quote.component.ts` / `.html` | New: create form |
| `app.routes.ts`, `form-page.css`, `api-error.ts` | New: routes, styles shared by both forms, shared error text |
| `quotes/quote.service.ts`, `quotes/quote.models.ts` | Added `createQuote()`, `CreateQuoteRequest`, `CreatedQuoteInfo` and the length limits |
| `quotes/quotes.component.ts` / `.html` / `.css` | Toolbar links, confirmation message, jump to the last page |
| `app.ts`, `app.config.ts` | Router outlet, router and interceptor providers |
| `auth/login.component.spec.ts`, `quotes/create-quote.component.spec.ts` | New tests |
| `app.spec.ts` and the two existing quotes specs | Updated for routing and the moved error class |

### Token handling
- The access token is kept in memory in a private signal in `AuthService`, not in web storage. **Reloading the page logs the user out.**
- Requests opt in with the `REQUIRES_AUTH` context token. Only `createQuote()` sets it, so the list, detail and login requests never carry the token.
- A 401 on an authenticated request clears the session.

### Validation and accessibility
- Typed Reactive Forms. `Validators.required` accepts `"   "`, so the create form also uses the pattern `/\S/`.
- Each input has a `label for`/`id` pair, `aria-required`, `aria-invalid`, and an `aria-describedby` that only names an error element while it exists.
- An invalid submit marks all fields as touched and focuses the first invalid one after the render, so its error is already in the page.
- Focus moves to the page heading when a form opens. API errors use `role="alert"` and the "added" message uses `role="status"`.
- While submitting, the button uses `aria-disabled` and `submit()` ignores repeats. A real `disabled` would drop keyboard focus.

### Verification
- `npx ng build` succeeds. `npx ng test --watch=false`: 77 tests pass in 5 files (51 before).
- Headless Chrome with real key presses and clicks, against the real backend on a separate LocalDB database (`QuotesApi_Day14Verify`):
  - real login, and a real 401 for a wrong password
  - creating while logged out gives a real 401 and saves nothing
  - the create request carries `Authorization: Bearer …`, and no other request does
  - pressing Enter three times creates one quote, which is visible in the list
  - the 500 response was **simulated** in the browser; the slow request was a real one, delayed
- axe-core found no violations on either form in the states checked (empty, invalid and server error on both; submitting on the create form only) or on the landing page, with one exception listed under limitations.
- Not tested: a real screen reader, and a token that really expired after 15 minutes. The 401 path was tested without a token.

### Issues found and fixed
1. **The "added" message came back after a page reload.** The new id was passed as router `state`, which the browser history keeps. It now uses navigation `info`, which is not kept.
2. **The toolbar buttons moved to the left** when "Logged in as …" made the row wrap. They now stay on the right.

### Remaining limitations
- axe reports low contrast on the ID cell of a **selected** row. This was there before (`#6b7280` on `#eff6ff`) and was left alone.
- A long author name without spaces makes the list table wider than the page.
- There is no logout button and no token refresh (not requested). After 15 minutes the user logs in again, and leaving the create form to do that loses the typed text.
- The Login button stays visible after login, so another user can log in.

---

## Signal Forms Preview – Create Quote Form

Added 2026-12-22. Paths are relative to `day-14/piece-1/quotes-dashboard/src/app/`. Installed version: `@angular/forms` 21.2.28. Signal Forms come from `@angular/forms/signals`, and its type definitions mark the API `@experimental`. No dependency was added and no backend code was changed.

### What was implemented
A second Create Quote form, built only with Signal Forms, next to the Reactive one. Both use the same service, models, styles, texts and success flow.

| File | Change |
|---|---|
| `quotes/create-quote-signal.component.ts` / `.html` | New: the Signal Forms component |
| `quotes/create-quote-signal.component.spec.ts` | New: 16 tests |
| `app.routes.ts` | New route `/quotes/new-signal`; the tab titles name each version |
| `quotes/quotes.component.html` | "Add Quote" became two links: "Create Quote – Reactive Forms" and "Create Quote – Signal Forms" |
| `app.spec.ts` | One more route case |

`create-quote.component.ts`, `.html` and `.spec.ts` were **not touched**, so the Reactive page's own heading is still "Add Quote". `describeCreateError()` is private there, so the new component has its own copy.

### How it works
- **Model:** `signal<CreateQuoteRequest>({ author: '', text: '' })`. The form reads and writes this signal, and it is also the request body.
- **Form:** `form(model, schema, { submission })`. The schema sets the rules for each field: `required`, `pattern(/\S/)` and a custom `validate()` for the length, each with its message.
- **Template:** `[formRoot]` handles submit and adds `novalidate`. `[formField]` binds an input and sets the native `required`.
- **State:** `quoteForm.author()` gives `touched()`, `dirty()`, `invalid()` and `errors()` as signals. There is no `pristine()`; pristine is `!dirty()`. As in the Reactive Form, only `touched` decides when an error shows.
- **Submit:** `[formRoot]` marks all fields as touched, then runs `action` or `onInvalid`. It provides `submitting()` and ignores a submit while one is running.

### API contract
`POST /api/quotes` with `{ "author", "text" }` and a Bearer token. Returns 201 with `{ "id", "author", "text" }` (`text` can be null in the C# record). Limits from `Quote.cs` and `CreateQuoteRequest`: not blank, author at most 100 and text at most 1000 characters, untrimmed.

### Reactive Forms and Signal Forms compared

| Area | Reactive | Signal |
|---|---|---|
| Form setup | `NonNullableFormBuilder.group()`; the form owns the data | `form(model, schema)`; a signal owns the data |
| State | Properties: `author.touched`, `getRawValue()` | Signals: `author().touched()`, `model()`; work in `computed()` and `effect()` |
| Validation | Array of `Validators` per control | Rules in a schema function |
| Error display | Error keys; the template chooses the text | `errors()` with messages, defined next to the rule |
| Submission | Hand-written guard, `markAllAsTouched()`, `submitting` signal, `subscribe` | Built in; the action must be a Promise, so the Observable needs `firstValueFrom` |
| Focus first invalid | `viewChild` per input and an if/else | `errorSummary()[0]?.fieldTree().focusBoundControl()` |
| Size (non-comment TS / HTML lines) | 85 / 81 | 107 / 64 |
| Maturity | Stable, long established | Experimental; the API can change |

- **Simpler with Signal Forms:** the template, submit handling, focus on the first error, and one typed model for both form and request.
- **Not simpler:** the TypeScript is longer here, because of the custom length rule, the Promise conversion and the copied error function. For two fields there is no overall saving.
- **Rough edges:** the two traps below, no Observable submit, and no automatic `aria-invalid` or `aria-describedby`. The production bundle grew from about 81 kB to 90 kB compressed, new page included.
- **Equivalent?** Yes for the 24 checks that were run on both. One markup difference: native `required` instead of `aria-required`.

### Verification
- `ng build` succeeds. `ng test`: 94 tests pass in 6 files (77 before).
- The same Chrome script ran on **both** forms against the real API, using a throwaway database. All 24 checks passed on each:
  - **State:** starts pristine and untouched; typing makes it dirty; leaving the field makes it touched and shows the error.
  - **Validation:** empty, blank, 101-character author and 1001-character text are rejected; correcting them removes the errors; no POST is sent while invalid.
  - **Success:** "Saving…" is shown, three Enters send one POST, the API returns 201, and the new quote is visible in the list.
  - **Failure:** real 401 when logged out; **simulated** 500 keeps the input and does not show success; retrying without changes then saves the quote.
  - **axe-core:** no violations on the landing page or in the empty, invalid and server-error states.

### Wrong assumptions caught
Review of the finished component found no further bug. Two assumptions that the obvious version would make were found by reading the Signal Forms runtime **before** writing the code, then confirmed with a temporary test (since removed):

1. **"The built-in `maxLength()` works like `Validators.maxLength`."** It also sets the native `maxlength` attribute. With that attribute in Chrome, 101 characters were silently cut to 100 and no error appeared, so the user would lose text without knowing. Used instead: `validate()` returning `maxLengthError()`. Checked: 101 and 1001 characters are kept and rejected with a message, and a test asserts that the attribute is absent.
2. **"Return the API error from the submit action."** The form then counts as invalid until a value changes, so retrying unchanged input did not run the action again (still 1 run; 2 after an edit). Used instead: a separate `errorMessage` signal. Checked: unchanged retry works after 401, 403, 400, 500 and a malformed 201.

### What breaks if the backend contract changes
The TypeScript types are handwritten copies, so **a backend change alone causes no compile error**. Once `quote.models.ts` is updated, the compiler points to the rest. This was measured by editing a scratch copy:

| Change | At runtime, before the frontend is updated (from reading the code, not run) | Compile errors after updating the interface |
|---|---|---|
| `Author` renamed to `AuthorName` | 400 "… is required" although the field is filled in | Signal: model and schema. Reactive: the `createQuote()` call |
| `Text` renamed to `Content` | Same, for text | Same places (not measured separately) |
| New required field | Every submit gets a 400, with no input to fix it | Signal: model. Reactive: the `createQuote()` call |
| Response `id` renamed | The quote is saved, but `assertQuoteResponse` shows "Unexpected response"; retrying creates a duplicate | Both: `quote.id` |
| Limits changed | Tighter: 400 in the general alert, not on the field. Looser: the form rejects valid input | **None.** Update `AUTHOR_MAX_LENGTH` / `TEXT_MAX_LENGTH` by hand |

A response rename also needs the runtime check in `quote.service.ts` updated: it uses string keys, so the compiler does not flag it.

### Not verified
- A real screen reader.
- A token that really expired, a real 403 and a real 500. The 403 and malformed 201 were only unit tested; the 500 was simulated.
- Browsers other than Chrome.

### Concepts learned
- In Reactive Forms the form owns the data. In Signal Forms your signal does, and the form is a view on it.
- A Signal Forms rule can do more than validate: it can also change the native input.
- A submission error is part of the form's validity, so it can block a retry.
- Types describe the contract; only the runtime check in the service notices when the API really changes.

---

# Day 15 — HttpClient and Functional Interceptors

Added 2026-12-23. Frontend paths are relative to `day-15/piece-1/quotes-dashboard/src/app/`. No dependency was added and no backend production code was changed.

## A. Objective
Handle HTTP concerns in one place instead of in every component: attach the token, retry safe requests, and turn every failure into one typed error with a text that can be shown to the user. The backend contract was pinned with tests before any frontend code was written.

## B. Existing architecture
- Already there and kept: standalone components, signals, `inject()`, `provideHttpClient(withFetch(), ...)`, `authInterceptor` with its `REQUIRES_AUTH` opt-in, the runtime shape checks in `QuoteService`, and the loading/error/empty/success `viewState` of the list.
- Missing: retry, a typed error, and contract tests on the raw JSON. The existing backend tests deserialize into the C# DTOs, which ignores case and follows C# renames, so they cannot notice a renamed JSON property.

## C. Backend contract (verified by `Quotes.Tests.Integration/ApiContractTests.cs`)

| What | Actual behaviour |
|---|---|
| Endpoint | `GET /api/quotes?page=N&size=N`, public. Defaults: `page=1`, `size=10` |
| 200 | `{ "items": [{ "id", "author", "text" }], "page", "size", "totalCount" }`. `items` is `[]` when there are no quotes |
| Validation | `page` at least 1; `size` 1 to 100; offset `(page-1)*size` at most Int32.MaxValue |
| 400 | `application/problem+json`: `{ "type", "title": "One or more validation errors occurred.", "status": 400, "errors": { "size": ["Size must be between 1 and 100."] }, "traceId" }`. No `detail` |
| 400 for `page=abc` | **Empty body.** A 400 is not always a ProblemDetails |
| 500 | `type`, `title` "An unexpected error occurred.", `status`, `detail`, `instance`. The Content-Type is **`application/json`**, not `application/problem+json`: `WriteAsJsonAsync` replaces the type that `GlobalExceptionHandler` sets |
| Login 200 | `access_token`, `refresh_token`, `expires_in` (900), `refresh_token_expires_in` (604800) |
| Login 401 | Empty body |

Section 1 of this log says that errors are `application/problem+json`. That is not true for the 500.

## D. Implementation

**Registration and order** (`http-interceptors.ts`, used by `app.config.ts` and by the specs)

```
request   →  apiError  →  retry  →  auth  →  backend
response  ←  apiError  ←  retry  ←  auth  ←  backend
```
- `apiError` is outermost, so it maps only the final error. The other two still see the raw `HttpErrorResponse`.
- `retry` is outside `auth`, so each attempt reads the current token.

**Authentication** (`auth/auth.interceptor.ts`, extended). Still only for requests marked `REQUIRES_AUTH`. New: it keeps an `Authorization` header set by the caller, and it sends the token only to URLs under `API_BASE_URL`, compared as resolved URLs. No token means no header.

**Retry** (`retry.interceptor.ts`). GET only, for status 0, 500, 502, 503 and 504.
- 500 is included because `GlobalExceptionHandler` reports every exception that way, also a short database outage. The cost: a permanent bug is requested three times.
- Two retries, waiting at most 500 ms and then 1000 ms, so the user waits at most 1.5 s longer.
- Jitter: the wait is random between half and all of that, so clients do not all retry at the same moment.
- Unsubscribing (leaving the page, choosing another quote) also cancels a pending wait.

**Typed error** (`api-error.ts`, `api-error.interceptor.ts`). `ApiError` has `message` (safe to show), `status` (0 = no response), `title`, `validationErrors` (field to messages) and `cause` (the original error).
- ProblemDetails is recognised by its shape, because of the 500 Content-Type above.
- 400 shows the backend's validation messages. A 5xx never shows backend text.
- A 5xx **without** a title says "The server is not available right now" instead of "Something went wrong on the server": the backend's own 500 always has a title, so something else answered, such as the `ng serve` proxy while the backend is down.

**QuoteService and UI.** `QuoteService` did not need changes. The components no longer inspect HTTP bodies; they use `describeError()` and keep their specific texts (wrong password, quote not saved, quote not found). The list stays in the loading state during retries. No template changed.

## E. Verification log

| Suite | Result |
|---|---|
| `ApiContractTests` (new, run before the frontend work and again at the end) | 12 passed |
| Existing `Quotes.Tests.Integration` tests | 11 passed |
| Angular (`ng test`), 94 before | **147 passed**, 9 files |
| of which new: auth interceptor 10, retry 21, error mapping 18, quotes page 4 | |
| `ng build` | succeeds |
| `Tests.Domain` | 6 passed |
| `Quotes.Tests.Unit` | 59 passed, **4 failed** (old, see Known gaps) |
| `QuotesApi.Tests` | 101 passed, **1 failed** (old, see Known gaps) |

**Headless Chrome against the real backend**, on a throwaway database (since dropped). 16 checks passed:
- **Empty:** a really empty database shows "No quotes found."
- **Login:** real 401 for a wrong password, then a real login.
- **Success:** a quote created through the form is listed. That POST was the only request with an `Authorization` header.
- **Validation:** a real 400 for `size=101` shows "Size must be between 1 and 100.", is not retried, and choosing a valid size recovers. The page offers only valid sizes, so the script changed an `<option>` value to get there.
- **500:** a real one from `GlobalExceptionHandler`, with the database taken offline: 3 attempts, then the friendly text.
- **Offline and backend stopped:** 3 attempts each, then their own texts. "Try again" recovers.
- **Retry:** one **simulated** 503, then success with no error shown. Leaving the page during the wait stopped the retries.

## F. Bugs caught and fixed
Both were in the first version of this work. Each test failed first and passed after the fix.

**1. No token when the API is at the root of its host**
```ts
target.pathname.startsWith(`${api.pathname}/`)      // before
const apiPath = api.pathname.endsWith('/') ? api.pathname : `${api.pathname}/`;   // after
```
- **Why wrong:** for `https://api.example.com` the pathname is `/`, so it looked for `//` and never matched. Every create request would have failed with a 401. With the default `/api` it worked, so it would only have shown up in another environment.
- **Test:** `works with the absolute API base URL https://api.example.com` in `auth/auth.interceptor.spec.ts`.

**2. A retry repeated the old token**
```ts
return next(req).pipe(retry(...))                   // before
return defer(() => next(req)).pipe(retry(...))      // after
```
- **Why wrong:** the comment said that every attempt reads the current token. But `retry` only subscribes again to the same Observable, so `authInterceptor` ran once. No GET needs a token today, so it had no visible effect yet.
- **Test:** `reads the token again for each attempt` in `retry.interceptor.spec.ts`.

## G. API contract change impact

| Change | What breaks |
|---|---|
| `items` renamed | The list shows "Unexpected response…" (`assertPagedQuotesResponse`). Not a blank page |
| `text` renamed to `content` | The same for the list and details. Creating a quote gets a 400, because the backend no longer finds `text` |
| `page`, `size` or `totalCount` renamed or not a number | The same error for the whole list. Without the check, the page count would be NaN |
| Validation `errors` changes | A 400 falls back to `detail`, then to "Please check your input and try again." The user no longer sees what is wrong |
| `title` removed from the 500 | It is reported as "not available" instead of "something went wrong" |
| Login fields renamed | Login fails with "Unexpected response…" and nothing is stored |

None of these is a TypeScript compile error. `ApiContractTests` now fails on the backend side for the list, validation, 500 and login fields.

## H. Important concepts learned
- **HttpClient** returns cold Observables: nothing is sent until someone subscribes, and unsubscribing aborts the request.
- **Interceptors** wrap each other like layers, so the order is part of the behaviour.
- **Idempotency:** repeating a GET changes nothing. A POST may have been saved although its response was lost, so repeating it can create a duplicate.
- **Exponential backoff** gives a struggling server more time after each failure. **Jitter** spreads the clients out.
- **ProblemDetails** is a standard JSON format for errors. **ValidationProblemDetails** adds `errors` per field. A client must still handle bodies that are neither.
- **Typed errors** let components decide by `status` instead of reading JSON.
- **`retry` resubscribes; it does not call the function again.** `defer` does.

## I. Files changed

| File | Purpose |
|---|---|
| `Quotes.Tests.Integration/ApiContractTests.cs` | New: contract tests |
| `Quotes.Tests.Integration/README.md` | Test count and a note on the new file |
| `http-interceptors.ts` | New: the interceptors in order |
| `retry.interceptor.ts` / `.spec.ts` | New: retry with backoff and jitter |
| `api-error.interceptor.ts`, `api-error.spec.ts` | New: maps failures to `ApiError` |
| `api-error.ts` | `ApiError` and `toApiError()`; replaces `describeValidationErrors()` |
| `auth/auth.interceptor.ts` / `.spec.ts` (new) | Origin check, keeps an existing header |
| `app.config.ts` | Registers the list |
| `auth/login.component.ts`, `quotes/quotes.component.ts`, `quotes/create-quote*.component.ts` | Use `ApiError` |
| Existing specs | Run with the real interceptors; error texts updated |

## Known gaps
- **Old .NET test failures**, not caused by this work and left alone:
  - 4 in `Quotes.Tests.Unit/Models/QuoteTests.cs` expect "between 1 and 200 characters"; the limit is now 100.
  - `Entra_IdToken_Returns401` in `QuotesApi.Tests` expects a 401 from `GET /api/quotes/1`; that endpoint no longer requires login, so it answers 404.
- **No token refresh.** `POST /api/auth/refresh` exists, but the app drops `refresh_token` and does not use `expires_in`. After 15 minutes the user logs in again.
- **`validationErrors` per field is available but not shown next to the inputs.** The forms show the messages in their general alert.
- Not tested: a token that really expired, browsers other than Chrome, and a screen reader.

---

# Day 16 — Routing, Lazy Loading, Auth Guard and View Transitions

Added 2026-12-24. Frontend paths are relative to `day-16/piece-1/quotes-dashboard/src/app/`. No dependency was added. The only backend change is `.RequireAuthorization()` on `GET /api/quotes/{id}` (your change, not mine).

## A. What was implemented
- **Routes** (`app.routes.ts`): `/quotes` is the list, `/quotes/:id` is the new detail page. `/` and unknown URLs redirect to `/quotes`. `:id` comes after `quotes/new` and `quotes/new-signal`, because the first match wins and `:id` would also match "new".
- **Lazy loading:** the detail page uses `loadComponent()` with `import()`, so it has its own chunk (5.54 kB), downloaded only after the guard lets the user in.
- **Guard** (`auth/auth.guard.ts`): a `CanActivateFn` on `/quotes/:id` and both create routes. Logged in means `AuthService.accessToken() !== null`. Otherwise it returns a `UrlTree` to `/login?returnUrl=...`, and `LoginComponent` goes back there after the login.
- **Detail page** (`quotes/quote-detail.component.ts`): reads `id` from `paramMap`, accepts only digits greater than zero, then calls `QuoteService.getQuote()`. `switchMap` cancels the previous request and `toSignal` unsubscribes on leaving. States: loading, loaded, invalid, not found, signed out, error with "Try again".
- **Token:** `getQuote()` now sets `REQUIRES_AUTH`, because the endpoint requires login.
- **View Transitions:** `withViewTransitions({ skipInitialTransition: true })` in `app.config.ts`, animations in `src/styles.css`, switched off for reduced motion. Developer preview in Angular 21.
- **Removed:** the View button with its inline detail panel (section 3 of this log), and the "You need to log in" note in both create forms. Each row now has one Open link.

## B. Mistakes caught and fixed
1. **Add Quote was not guarded** (your review). Only `/quotes/:id` had the guard, so logged-out users could still open the create forms, although `POST /api/quotes` requires login. Both create routes now use the same guard.
2. **"`/quotes/` without an id is the list."** A failing test showed that in-app navigation matches `:id` with an empty string. The validation already rejected it, so only the test was wrong. Typed in the address bar, `/quotes/` does show the list.

## C. Verification log
- `ng test`: 153 tests pass in 11 files. There were 147 before; the inline panel's tests were removed with it. `ng build` succeeds.
- Headless Chrome, production build, real backend, throwaway database (since dropped). Run 1 (27 checks) was before the guard on Add Quote and the removal of View; run 2 (19 checks) was on the final code. All passed.

| Case | Result | Evidence |
|---|---|---|
| Logged out: Open, Add Quote, typed URL | `/login?returnUrl=...`; after login the requested page opens | Unit, run 2 |
| Logged in: Open, Add Quote | The page opens | Run 2 |
| Token really expired | 401, "sign in again", then the guard redirects | Run 1; login link in run 2 |
| Lazy chunk | 0 requests on the list and after a redirect, 1 on the first quote, none for the next one | Run 1; first two also in run 2 |
| `/quotes/abc`, `0`, `-1`, `1.5` | "Not a valid quote address", no request | Unit, run 1 |
| `/quotes/999999` | Real 404, "was not found" | Unit, run 1 |
| Backend stopped | Error after 3 attempts | Run 1 |
| View Transition | List to detail in both runs, back to the list in run 1 | Run 1, run 2 |

Not tested: browsers other than Chrome, a screen reader, and the .NET test suites.

## D. API contract change impact

| Change | What breaks |
|---|---|
| `GET /api/quotes/{id}` moves | Every quote page wrongly says "not found". Fix the URL in `quote.service.ts` |
| `id` renamed to `quoteId` | "Unexpected response..." wherever it is renamed. On create, the quote is saved but an error is shown, so a retry creates a duplicate |
| `id` becomes a string | The same error, and `parseQuoteId()` rejects the URL because it accepts only digits |

None of these is a compile error until `quote.models.ts` is updated. `isQuoteReadModel()` uses string keys, so it must always be changed by hand.

## E. Known gaps
- A page reload logs the user out, so a typed `/quotes/15` always goes through the login first.
- Going back from a quote shows page 1 of the list, because the page number is not in the URL.
- If the session expires while the create form is open, saving shows an error and keeps the text; it does not redirect.

---

# Day 16, Task 2: Signals-First State Management

Added 2026-12-24. Paths are relative to `day-16/piece-1/quotes-dashboard/src/app/quotes/`. No dependency was added and no backend code was changed.

## A. What was implemented
- **`quotes-state.service.ts`** (new, root-provided): owns the list state. Private `signal()`s for quotes, page, page size, total count, status, error and notice, public as read-only signals. `totalPages` and `viewState` (loading, error, empty, success) are `computed()`.
- **`quotes.component.ts`** only renders and passes clicks on. **`quote.service.ts`** stays HTTP-only and got `deleteQuote()`.
- **Delete** (new in the UI): a button on the detail page, not in the list, because each row should have only Open. `DELETE /api/quotes/{id}` gives 204, or 401, 403 (not the owner) or 404.
- **Create forms** save through the state service. It remembers the notice, so `CreatedQuoteInfo` and the router `info` were removed.
- **Kept local:** the opened quote (its id is in the URL), and `submitting`/`deleting` with their errors. Only one page uses them.
- Changes are not optimistic: nothing changes until the API confirms, so a failure needs no rollback.
- This closes the known gap above: going back from a quote now keeps the page and page size.

## B. Bug found and fixed
**An older list response could overwrite a newer one.** `load()` in `QuotesComponent` never cancelled the previous request. A test on the old code gave page 2 with the quotes of page 1. The disabled buttons mostly hid it.
```ts
this.quoteService.getQuotes(...).subscribe(...)          // before
this.listRequest?.unsubscribe();                         // after
this.listRequest = this.api.getQuotes(...).subscribe(...)
```
Also handled, because the page is now remembered: deleting the last quote of the last page would have shown "No quotes found". The service now moves to the last page that exists.

## C. When to move beyond a signals service
Stay with it while one service owns the state and every change is one of its methods. Consider NgRx SignalStore when several features repeat the same store code. Consider NgRx Store with Effects when several features must react to the same event, or when you need a history of what changed the state.

## D. Verification log
- `ng test`: 168 tests pass in 12 files (153 before). `ng build` succeeds.
- With the cancellation or the last-page rule removed in a scratch copy, exactly the matching test fails.
- Headless Chrome, production build, real backend, throwaway database (since dropped), 15 checks passed: empty, loading, success, backend stopped, Refresh and Next in the same tick (first request cancelled), page kept after going back, delete, a real 403 and a real 404 on delete, and create through both forms.
- Not tested: other browsers, a screen reader, and the .NET test suites.

## E. Known gaps
- The page is kept in memory, not in the URL, so a page reload goes back to page 1.
- The API does not say who owns a quote, so Delete is shown on every quote and the 403 explains it.
- Leaving a page cancels its create or delete request, but the server may already have done it. The list then shows the result without a notice.

## F. API contract change impact

| Change | What breaks |
|---|---|
| `items` or `totalCount` renamed in `GET /api/quotes` | The whole list shows "Unexpected response...". Edit `quote.models.ts`, `assertPagedQuotesResponse()` and `quotes-state.service.ts` |
| `text` renamed in the responses | The same error on the list and detail page. `POST /api/quotes` saves the quote but shows an error, so a retry creates a duplicate |
| `id` becomes a string | The same error, and `parseQuoteId()` rejects the URL |
| `DELETE /api/quotes/{id}` gives 403 for another reason | The page still says "You can only delete quotes that you added yourself." |

None of these is a compile error: the TypeScript types are handwritten copies of the C# DTOs. Unit tests cover renamed `items`, `text` and `author`, a missing `totalCount` and a GUID `id`. The other effects come from reading the code.
