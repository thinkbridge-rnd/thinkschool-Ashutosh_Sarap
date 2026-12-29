# Verification log: Quotes Dashboard

Run on 2026-12-21 against the current code (author filter removed).
Backend: `QuotesApi` on `http://localhost:5013` (LocalDB, 124 quotes). Frontend: `ng serve` on `:4200` with `proxy.conf.json`.
Every output below is copied from a real run; long lines are trimmed with `…`.

## Backend contract (source of the TypeScript models)

| C# (backend) | JSON | TypeScript (`quote.models.ts`) |
|---|---|---|
| `PagedQuotesResponse.Items` | `items` | `items: QuoteReadModel[]` |
| `PagedQuotesResponse.Page` / `Size` / `TotalCount` | `page` / `size` / `totalCount` | `number` each |
| `QuoteReadModel.Id` | `id` | `id: number` |
| `QuoteReadModel.Author` | `author` | `author: string` |
| `QuoteReadModel.Text` (`string?`) | `text` | `text: string \| null` |

There is no `totalPages` and no `content` field in the response. The UI computes `totalPages`.

## 1. Backend directly

```
GET http://localhost:5013/api/quotes?page=1&size=3
{"items":[{"id":1,"author":"User A","text":"This is a quote"},{"id":2,"author":"User A","text":"This is a quote 2"},{"id":3,"author":"Rahul Sharma","text":"Success comes from consistency"}],"page":1,"size":3,"totalCount":124}
[HTTP 200, application/json; charset=utf-8]
```

## 2. Through the Angular proxy (what the app actually calls)

```
GET http://localhost:4200/api/quotes?page=2&size=5
{"items":[{"id":6,"author":"Sneha Kulkarni","text":"Small steps lead to big results"}, … {"id":10,…}],"page":2,"size":5,"totalCount":124}
[HTTP 200]
```

## 3. Real empty page (input for the empty state)

```
GET http://localhost:5013/api/quotes?page=100&size=10
{"items":[],"page":100,"size":10,"totalCount":124}
[HTTP 200]
```

`items` is empty while `totalCount` is still 124. The UI decides "empty" from `items.length`, not from `totalCount`.

## 4. Backend validation (why the page-size options stop at 100)

```
GET http://localhost:5013/api/quotes?page=1&size=101
{"type":"…rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"errors":{"size":["Size must be between 1 and 100."]},…}
[HTTP 400, application/problem+json]
```

## 5. CORS (why the proxy exists)

```
OPTIONS http://localhost:5013/api/quotes  (Origin: http://localhost:4200)
HTTP/1.1 405 Method Not Allowed
GET with Origin header: (no Access-Control-Allow-Origin header)
```

## 6. Real browser render (headless Chrome → ng serve → proxy → backend)

```
<title>Quotes (10)</title>                       ← set by effect()
Showing 10 loaded quotes (124 in total)
Page 1 of 13                                     ← totalPages = ceil(124 / 10), computed()
rows rendered: 10                                ← @for (quote of quotes(); track quote.id)
1  |  User A        |  This is a quote
2  |  User A        |  This is a quote 2
3  |  Rahul Sharma  |  Success comes from consistency
```

## 7. Backend unreachable (error state)

A second `ng serve` on `:4300`, proxying to `:5999` where nothing listens. This left the running backend untouched.

```
proxy answered: HTTP 500, text/plain
page shows: Could not reach the Quotes API. Is the backend running on http://localhost:5013?
```

The dev proxy returns a 500 with no ProblemDetails body, not status 0. `describeError()` handles this because every real backend error carries a ProblemDetails `title`.

## 8. Unit tests: `npx ng test --watch=false`

```
✓ QuoteService > sends GET /api/quotes with page and size query parameters
✓ QuotesComponent > requests page 1 with size 10 on start and shows loading meanwhile
✓ QuotesComponent > renders id, author and text for each loaded quote, plus the count
✓ QuotesComponent > shows "(no text)" when text is null, which the backend allows
✓ QuotesComponent > shows the empty state when the API returns no items
✓ QuotesComponent > shows the error state when the request fails
✓ QuotesComponent > reports "cannot reach" when the dev proxy answers 500 with no ProblemDetails (backend down)
✓ QuotesComponent > shows a "cannot reach" message on a network failure (status 0)
✓ QuotesComponent > refresh sends another request
✓ QuotesComponent > changing page size requests page 1 with the new size
✓ QuotesComponent > Next requests the following page
✓ QuotesComponent > signals and computed > changing the quotes signal re-renders the list without a new request
✓ QuotesComponent > signals and computed > viewState (computed) switches to empty when the quotes signal is emptied
✓ QuotesComponent > signals and computed > the effect updates the document title when quotes change
✓ App > renders the quotes dashboard
Test Files  3 passed (3)
     Tests  15 passed (15)
```

## 9. Build: `npx ng build`

```
main-PD4A6VF6.js | main | 146.75 kB | 42.92 kB
Application bundle generation complete.
```

## 10. Static checks

```
quotes.component.html:52:  @for (quote of quotes(); track quote.id) {
@switch/@case/@if/@for in template: 8 lines
*ngIf|*ngFor|ngSwitch|NgModule|constructor(<param>)|any: 0 hits
inject() calls: 5
zone.js in package.json: 0; node_modules/zone.js exists: no
```

## Not verified in a real browser

- **Clicking Refresh / Next / Per page:** covered only by unit tests (`HttpTestingController`). The headless Chrome run loads the page but does not click anything.
- **Empty state on screen:** the UI cannot reach page 100. The real empty response is shown in section 3, and the empty-state rendering is covered by a unit test.
