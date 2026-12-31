# Verification log: Quotes Dashboard on Azure Static Web Apps

Checked 2026-12-25 against the live system. Endpoints rechecked at 08:04 UTC.

## Deliverable

| Requirement | Result |
|---|---|
| Live URL | https://zealous-plant-0351f3600.3.azurestaticapps.net |
| Lighthouse >= 95 | **100** Performance, Accessibility, Best Practices and SEO, on mobile and desktop |
| Managed Identity auth | `quotes-bff` (system-assigned identity) calls `quotes-api`; no secret is used for that call |
| Custom domain | **Pending**: no domain bought yet |

Lighthouse audited `/quotes` on the live URL at 07:12 UTC. LCP was 1.3 s on mobile and 0.5 s on
desktop; blocking time was 0 ms. Reports: `lighthouse/2026-12-25-mobile.html` and `-desktop.html`.

## My Week-1 API, through the live site

Path: browser -> `quotes-bff` -> `quotes-api.proudtree-6bd67444.centralindia.azurecontainerapps.io`

| Endpoint | Observed |
|---|---|
| `GET /api/quotes?page=1&size=10` | 200, real rows, `totalCount` 3 |
| `POST /api/auth/login` | 200 for user A; 401 for a wrong password |
| `POST /api/quotes` | 201, created quote #4; 401 without a login |
| `GET /api/quotes/{id}` | Opened quote #4 when logged in; 401 without a login |
| `DELETE /api/quotes/4` | 403 for user B (not the owner); 204 for user A (the owner) |

## Managed Identity evidence

- `quotes-bff` has identity type `SystemAssigned`. Its service principal is a `ManagedIdentity` with 0 passwords.
- It requests `api://072cb360-d07d-40c0-8369-767da8074603/.default` with `ManagedIdentityCredential`,
  which cannot fall back to a client secret.
- The API checks signature, issuer (tenant `da88525c-12e3-4668-a0d1-19b10af4c428`, v2.0), audience
  (`072cb360-d07d-40c0-8369-767da8074603`), expiry and the app role `Quotes.Proxy`.
- Live, `GET /api/quotes` called directly on the API returns 401 with no token, a garbage token, or a
  real Entra token for another audience. The same request through the proxy returns 200.
- A token with the right audience but without the role gets a 403. Tested locally only.
- `quotes-bff` has no secrets, and its only custom setting is the allowed CORS origin. After login, the
  browser's localStorage, sessionStorage and cookies were empty.

**What "no secret" covers:** the proxy-to-API call. These exist elsewhere and are not used by it:
- the API's own settings in Key Vault (JWT signing key and the SQL connection string, which very
  probably still contains a password);
- an older client secret on the Entra app, `QuotesApi-Docker-Local`;
- the Static Web App deployment token, which can only publish the site's files.

## States exercised in a real browser

| State | How | Message shown |
|---|---|---|
| Loading | Delayed response | "Loading quotes…" |
| Success | Real API | "Showing 3 loaded quotes (3 in total)" |
| Empty | Simulated empty page | "No quotes found." |
| Error | Simulated 500 | "Something went wrong on the server. Please try again later." |
| Wrong password | Real 401 | "Incorrect email or password." |
| Failed token | Token corrupted, real 401 on `DELETE /api/quotes/4` | "Your session is invalid or has expired. Please sign in again." |
| Not the owner | Real 403 | "You can only delete quotes that you added yourself." |

## One wrong assumption, caught and fixed

- **Assumption:** in `QuotesApi/Program.cs`, any Entra token with an `scp` **or** `roles` claim was
  accepted as a logged-in user.
- **Why it was wrong:** `roles` without `scp` is what a workload's token looks like. Once `quotes-bff`
  had the `Quotes.Proxy` role, its own token would have passed as a user on `GET /api/quotes/{id}`,
  which only requires a logged-in user.
- **Caught:** in the agent's review of the authentication code, before anything was deployed.
- **Fix:** the user scheme now requires `scp`. Workload tokens have their own scheme, `WorkloadJwt`.
- **Proof:** with the old line put back in a scratch copy, `WorkloadAlone_CannotActAsAUser` fails: the
  API answers 404 (it let the workload in and looked for the quote) instead of 401. With the fix it passes.

## What breaks if the API changes

| Change | Effect |
|---|---|
| `items`, `page`, `size`, `totalCount`, `id`, `author` or `text` renamed | The app rejects the response and shows "Unexpected response from the Quotes API" |
| `access_token` or another login field renamed | Nobody can log in |
| `/api/quotes` or `/api/auth/login` moved | 404 until both the Angular service and the proxy's routes are updated |
| Audience, tenant or `Quotes.Proxy` role changed | The API rejects the proxy, which returns 502. The whole site shows "The server is not available right now", and users are not logged out |
| `Jwt:Key`, `Jwt:Issuer` or `Jwt:Audience` changed | Existing logins get a 401 and must sign in again; the public list keeps working |
| `quotes.write` scope renamed on one side only | Creating and deleting return 403; reading still works |
| Site address changed or custom domain added | The browser blocks API calls until the new origin is added to the proxy's CORS setting |

## Not verified

- Waking a paused database with the new 60-second timeout and retries.
- The GitHub Actions workflow: it has not run yet. The live site was deployed with the SWA CLI.
