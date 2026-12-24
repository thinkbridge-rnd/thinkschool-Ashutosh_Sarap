# Quotes.Tests.Integration

23 integration tests that run the **real** Quotes API in memory and talk to it over HTTP.

## 1. What "integration test" means here

A unit test (`Quotes.Tests.Unit`) checks one class on its own, for example "does `Quote.Create` trim the author?".

An integration test here sends a real HTTP request, such as `POST /api/quotes` with a bearer token, and checks what comes back. On the way, the request goes through everything the app really runs:

```
HttpClient → routing → authentication (SmartJwt → InternalJwt / EntraJwt) → authorization policies
           → endpoint → repository → EF Core → SQL Server 2022 (with the real migrations)
```

If any of those pieces is wired wrongly, for example a missing `RequireAuthorization` or a broken migration, an integration test catches it. A unit test can't.

## 2. Why `WebApplicationFactory`

`QuotesWebApplicationFactory` (a subclass of `WebApplicationFactory<Program>`) starts the app from `Program.cs` inside the test process, with no network port. `factory.CreateClient()` returns an `HttpClient` wired straight to it.

The factory changes only three things, all inside `ConfigureWebHost` / `ConfigureTestServices`:

| Replaced | With | Why |
|---|---|---|
| The app's SQL Server connection string (LocalDB) | A new database on a SQL Server 2022 container started by Testcontainers | Real SQL Server, and no test touches your real data |
| `IClock` (`SystemClock`) | `Fakes/FakeClock` (fixed at 2026-01-15 09:30 UTC) | Predictable timestamps |
| JWT settings from appsettings and user secrets | Test-only `Jwt:Key` / `Jwt:Issuer` / `Jwt:Audience`, a made-up Entra tenant, and a test RSA key | So tests don't need your secrets or Microsoft |

Everything else is the real app: endpoints, repositories, validation, exception handlers, both JWT schemes, every authorization policy and ownership handler. Nothing is mocked, and there is no fake authentication handler. Tokens are real, signed JWTs that go through the app's own validation.

**Entra without Microsoft:** normally the `EntraJwt` scheme downloads your tenant's issuer and public keys from `login.microsoftonline.com`. The factory gives it a fixed copy with a test key instead (`OpenIdConnectConfiguration`), and `CreateEntraToken` signs tokens with the matching private key. Signature, issuer, audience, lifetime and `scp` checks are still the app's own.

## 3. Why a real SQL Server in Docker (Testcontainers)

- **It's the same engine as the app.** The API uses SQL Server (LocalDB locally), so the tests run its real migrations and real SQL against a real SQL Server 2022. They also see SQL Server's own behaviour: case-insensitive string comparison, `datetime2` precision, locking and transactions.
- **Testcontainers starts it for you.** `SqlServerContainerFixture` starts one `mcr.microsoft.com/mssql/server:2022-latest` container before the first test. Its connection string, with a random host port and a generated password, comes straight from the container. The fixture stops and removes the container after the last test. Docker must be running.
- **Migrations still run.** `Program.cs` calls `Database.MigrateAsync()` at startup, and the factory doesn't change that. The test `Startup_AppliesAllMigrations_AndCreatesApplicationTables` checks that the database reports `Microsoft SQL Server 2022`, that it's on the container's host and port, and that every migration is recorded in `__EFMigrationsHistory`. That table is never created by `EnsureCreated()`.

The full background is in `C:\Users\user\source\repos\thinschool_learned\SQLServer_Testcontainers_Implementation.md`.

## 4. Why `FakeClock`

The app stamps times through `IClock`:
- collection items get `AddedAt`;
- refresh tokens get `ExpiresAt`;
- access tokens get `iat` and `exp`.

With the fake clock those values are always the same, so tests can compare exact values:
- `CollectionLifecycle_…` checks that `AddedAt == 2026-01-15 09:30 UTC`;
- `AuthLifecycle_…` checks that the login token expires at exactly 09:45.

**One thing the fake clock can't control:** ASP.NET's JwtBearer checks a token's expiry against the *real* system time, not `IClock`. So tokens the tests send to protected endpoints are created by the factory with a 10-minute lifetime from the real "now" (`CreateInternalToken` / `CreateEntraToken`). The access token from `/login` is stamped with the fake 2026-01-15 time. The auth test only inspects it and never sends it to an endpoint.

## 5. How each test gets its own database

All four test classes are in the `[Collection("SQL Server")]` collection, so they share **one container**. xUnit passes the fixture in through the class constructor. Every test method then starts with:

```csharp
using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString); // new app + new database
using var client = factory.CreateClient();                                         // new HttpClient
```

- Each factory picks its own database name, `QuotesApiTest_<guid>`, on the shared container.
- The app creates and migrates that database at startup (`MigrateAsync`).
- The test seeds only what it needs, either through `factory.Services` (a real `AppDbContext`) or through the API.
- When the `using` statements end, the factory's `Dispose` drops the database (`EnsureDeleted`), even if an assertion failed.

So no data is shared between tests and order doesn't matter. Because the classes share one collection, xUnit runs them **one after another** rather than in parallel. For example, the pagination test expects `totalCount = 3`, and that's always true because its database holds only its own three quotes.

## 6. The tests

The table lists the first 11. The other 12 are in `ApiContractTests.cs`: they pin the raw JSON (property names, 400 and 500 bodies, login fields) that the Angular app depends on.

| # | Test | File | Proves |
|---|---|---|---|
| 1 | `GetQuotes_ValidPagination_ReturnsRequestedPage` | `QuoteEndpointsTests.cs` | 200; `page`/`size`/`totalCount`/`items` shape; correct page contents |
| 2 | `GetQuotes_InvalidPagination_Returns400ValidationProblem` | `QuoteEndpointsTests.cs` | 400, `application/problem+json`, `errors.page` and `errors.size` with the endpoint's real messages |
| 3 | **`CreateQuote_WithValidInternalJwt_Returns201AndPersistsQuote`** | `QuoteEndpointsTests.cs` | 201 + `Location` header, and the quote is really in SQL Server with the owner taken from the token |
| 4 | **`CreateQuote_WithoutToken_Returns401AndSavesNothing`** | `QuoteEndpointsTests.cs` | 401 + `WWW-Authenticate: Bearer`, and nothing was saved |
| 5 | `GetQuoteById_WithEntraAccessToken_Returns200` | `QuoteEndpointsTests.cs` | the Entra token is accepted by the `EntraUser` policy; correct body |
| 6 | `GetQuoteById_UnknownId_Returns404` | `QuoteEndpointsTests.cs` | authenticated, but the quote doesn't exist → 404 |
| 7 | `DeleteQuote_ByOwner_Returns204AndSoftDeletesQuote` | `QuoteEndpointsTests.cs` | the owner can delete; the row is soft-deleted (`IsDeleted = true`), not removed |
| 8 | `CollectionLifecycle_CreateGetAddRemove_ReturnsExpectedStatusesAndData` | `CollectionEndpointsTests.cs` | create 201 (owner from token) → get 200 → add item 200 (`AddedAt` = fake clock) → remove 204 → get shows it's empty |
| 9 | `AddItem_ToAnotherUsersCollection_Returns403AndLeavesCollectionUnchanged` | `CollectionEndpointsTests.cs` | another signed-in user with write permission still gets 403, and nothing changes |
| 10 | `AuthLifecycle_LoginRefreshLogout_RotatesThenRevokesRefreshToken` | `AuthEndpointsTests.cs` | a user seeded with a real BCrypt hash: login 200 → refresh 200 (new token) → logout 204 → refresh again 401 |
| 11 | `Startup_AppliesAllMigrations_AndCreatesApplicationTables` | `MigrationTests.cs` | it really is SQL Server 2022 on the container; every migration applied, none pending, `__EFMigrationsHistory` rows = migration count, all 6 tables exist |

## 7. The two demonstration tests

Both are in `QuoteEndpointsTests.cs` and are marked `//DEMONSTRATION TEST` in the code.

- **Happy path:** `CreateQuote_WithValidInternalJwt_Returns201AndPersistsQuote`
  1. Send `POST /api/quotes` with a valid internal JWT that has the `quotes.write` scope.
  2. Expect **201 Created** and a `Location` header.
  3. Read the quote back from SQL Server with a fresh `AppDbContext` to prove it was saved.
- **Error path:** `CreateQuote_WithoutToken_Returns401AndSavesNothing`
  1. Send the same request with no `Authorization` header.
  2. Expect **401 Unauthorized** with a `WWW-Authenticate: Bearer` challenge.
  3. Check that the `Quotes` table is still empty.

## 8. How to run

Docker Desktop must be running (`docker info` should print server details). From `day-2/piece4`:

```powershell
dotnet test Quotes.Tests.Integration/Quotes.Tests.Integration.csproj
dotnet test Quotes.Tests.Integration/Quotes.Tests.Integration.csproj --logger "console;verbosity=normal"   # list each test
dotnet test Quotes.Tests.Integration/Quotes.Tests.Integration.csproj --filter "FullyQualifiedName~CreateQuote"   # just the two demo tests
dotnet test QuotesApi.slnx   # every test project in the solution
```

- The first run downloads the SQL Server image (about 2 GB) and takes a couple of minutes.
- After that, starting the container takes roughly 10–20 seconds per run.
- If the build fails with "file is locked by QuotesApi", the API is still running from Visual Studio or `dotnet run`. Stop it first.

### Optional: a SQL Server you start by hand (`docker-compose.yml`)

`day-2/piece4/docker-compose.yml` starts a SQL Server 2022 on `localhost:1433`. Use it to run the **API** against Docker instead of LocalDB, or to look at data with a SQL client. **The tests don't use it**: they always start their own container through Testcontainers, so you never need it to run tests, locally or in CI.

```powershell
cd C:\Users\user\source\repos\thinkschool\day-2\piece4
$env:MSSQL_SA_PASSWORD = "<a strong password>"   # 8+ chars with upper, lower, digit, symbol; not stored in the repo
docker compose up -d                              # start (about 20 s until it accepts connections)

# run the API against it instead of LocalDB
cd QuotesApi
dotnet run --launch-profile http -- "--ConnectionStrings:DefaultConnection=Server=localhost,1433;Database=QuotesApi;User Id=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"

cd ..
docker compose down          # stop; data stays in the "sqlserver-data" volume
docker compose down -v       # stop and delete the data too
```

If `MSSQL_SA_PASSWORD` isn't set, `docker compose` refuses to start and tells you so.

## 9. Reading the results

```
  Passed Quotes.Tests.Integration.QuoteEndpointsTests.CreateQuote_WithValidInternalJwt_Returns201AndPersistsQuote [103 ms]
Test Run Successful.
Total tests: 11
     Passed: 11
 Total time: 4.4656 Seconds
```

- **`Passed` / `Failed` per line** (only shown with `verbosity=normal`): each test and how long it took. The first tests in a run take ~1–2 s, because the first app start-up and BCrypt hashing warm up the process. Later ones take ~100–300 ms.
- **`Test Run Successful`** and an exit code of 0 mean every test passed. `Failed:` and `Skipped:` lines only appear when they're not zero.
- **A failure** prints `[FAIL]`, the assertion (for example `Expected: Created / Actual: Unauthorized`) and the file and line. A 401 where you expected success usually means the token is wrong. A 403 means the policy or ownership check said no.
