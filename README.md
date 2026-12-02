# Meeting Room Booking

A small meeting room booking application that **guarantees no double bookings, even under concurrent requests**.

| Layer    | Technology |
|----------|------------|
| Backend  | ASP.NET Core 10 Minimal APIs (`src/MeetingRoomBooking.Api`) |
| Database | SQL Server (LocalDB by default) with EF Core 10 migrations |
| Frontend | Angular 22 single-page app (`frontend/`) |
| Tests    | xUnit v3 + `WebApplicationFactory` against real SQL Server · Angular TestBed + Vitest |

Everything runs locally and free. There is no authentication, recurring bookings, notifications or cloud deployment (all out of scope).

---

## Prerequisites

- .NET SDK 10.0.4xx (`global.json` pins the feature band)
- SQL Server **LocalDB** (installed with Visual Studio or the SQL Server Express installer). Any other SQL Server works too; see *Using another SQL Server* below.
- Node.js 22+ and npm

## Run it

Run each command from the repository root.

```powershell
# 1. Database: make sure LocalDB is running (the API creates/migrates the database and seeds 3 rooms on startup)
sqllocaldb start MSSQLLocalDB
```

```powershell
# 2. Backend API on http://localhost:5080
dotnet run --project src/MeetingRoomBooking.Api
```

```powershell
# 3. Frontend on http://localhost:4200 (proxies /api to the backend)
cd frontend; npm ci; npm start
```

Open http://localhost:4200.

Optional: to create the database without starting the API, run `dotnet tool restore` and then `dotnet ef database update -p src/MeetingRoomBooking.Api`.

## Run the tests

```powershell
# Backend integration tests: 35 tests against a real, throw-away SQL Server database
dotnet test
```

```powershell
# Frontend interaction tests (Vitest + jsdom)
cd frontend; npm test -- --watch=false
```

Each backend test run creates a uniquely named database (`MeetingRoomBooking_Tests_<guid>`), applies the migrations to it and drops it at the end. Tests never touch the development database, and a guard in the test fixture enforces this.

### Using another SQL Server

- **App:** set `ConnectionStrings__MeetingRoomBooking`, e.g. `Server=localhost,1433;Database=MeetingRoomBooking;User Id=sa;Password=...`. Keep SQL Server certificate validation enabled; install/trust the server certificate instead of bypassing validation.
- **Tests:** set `MEETINGROOMBOOKING_TEST_SQLSERVER` to a server-level connection string without a database. The tests add the database name themselves.
- **Tests with database files elsewhere:** set `MEETINGROOMBOOKING_TEST_DB_DIR` to a folder. The test database's `.mdf`/`.ldf` files are then created there, which helps when the default data drive is full.

---

## API

All timestamps are ISO-8601 **UTC** (`...Z`). Errors use RFC 9457 `ProblemDetails`.

| Method | Route | Result |
|--------|-------|--------|
| `GET`    | `/api/rooms` | `200` the 3 seeded rooms |
| `GET`    | `/api/bookings?date=yyyy-MM-dd[&roomId=n]` | `200` active bookings that start on that UTC day · `400` missing or invalid date |
| `GET`    | `/api/bookings/{id}` | `200` · `404` |
| `POST`   | `/api/bookings` | `201` + `Location` · `400` validation errors · `404` unknown room · `409` overlap |
| `DELETE` | `/api/bookings/{id}` | `204` soft-cancel (idempotent) · `404` |

```json
POST /api/bookings
{ "roomId": 1, "userName": "Alice", "startTimeUtc": "2030-01-15T10:00:00Z", "endTimeUtc": "2030-01-15T11:00:00Z" }
```

### Business rules

- **No overlaps.** Active bookings in the same room never overlap. Intervals are half-open `[start, end)`, so `10:00–11:00` and `11:00–12:00` are both allowed.
- **Valid time range.** `endTimeUtc` must be strictly after `startTimeUtc`.
- **UTC only.** Times must be sent in UTC (`Z` or `+00:00`). Other offsets are **rejected**, not silently converted. Times use whole-minute precision.
- **One UTC calendar day.** A booking must sit on a single UTC day. Ending at exactly `00:00` the next day is allowed (e.g. `23:00–00:00`).
- **Rooms are independent.** Different rooms can be booked for the same time.
- **Cancellation frees the slot.** A cancelled booking no longer blocks anything, so the exact same slot can be booked again.

### Database schema (SQL Server naming)

Database `MeetingRoomBooking`:

- **`dbo.Rooms`**: `Id`, `Name`, `Capacity`. Constraints: `PK_Rooms` and `UX_Rooms_Name`. Seeded rows: Boardroom, Focus Room, Collaboration Hub.
- **`dbo.Bookings`**: `Id`, `RoomId`, `UserName`, `StartTimeUtc`, `EndTimeUtc`, `IsCancelled`, `CreatedAtUtc`, `CancelledAtUtc`.
  - `PK_Bookings`
  - `FK_Bookings_Rooms_RoomId`
  - `CK_Bookings_EndAfterStart` and `CK_Bookings_UserNameNotBlank`
  - `IX_Bookings_RoomId_StartTimeUtc_Active`: filtered on `IsCancelled = 0`, includes `EndTimeUtc` and `UserName`

---

## How double bookings are prevented

SQL Server has no exclusion constraint like PostgreSQL's `EXCLUDE USING gist`. "Check for overlap, then insert" is therefore a classic race: two requests can both see "free" and both insert. The fix is to **serialize writers per room, inside the database**. `BookingService.CreateAsync` does this in four steps:

1. It begins a `READ COMMITTED` transaction.
2. It locks the room's row:
   ```sql
   SELECT Id FROM dbo.Rooms WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE Id = @roomId
   ```
   Update (U) locks are mutually exclusive. A second transaction for the same room **blocks here** until the first commits or rolls back.
3. It checks for an overlapping active booking (`Start < @end AND End > @start`). If one exists, it returns **409 Conflict** with a message that names the clashing booking.
4. It inserts the booking and commits, which releases the lock.

The second of two simultaneous requests therefore always sees the first one's committed row and fails gracefully.

**Properties of this design**

- **Rooms don't block each other.** Each room has its own row lock, so bookings for different rooms run in parallel.
- **No deadlocks between bookings.** Every create takes the same single lock first.
- **Transient-failure retries.** `EnableRetryOnFailure` is on, and the transaction runs inside EF's execution strategy. A transient failure retries the whole unit of work.
- **Database-level guarantee.** The lock lives in SQL Server, not in application memory. The guarantee holds across multiple API instances.

**Verified by tests.** `ConcurrencyTests` parks two (and, separately, twelve ×10 rounds) prepared requests behind a `TaskCompletionSource` gate, releases them together, and asserts the following:

- exactly one `201`
- `409` for all the others
- exactly one active row in the database

As a sanity check during development, the lock hint was temporarily removed. Both overlap tests then **failed** with double bookings persisted, which shows the tests really detect the race.

## Architectural tradeoffs

- **Pessimistic per-room lock, not SERIALIZABLE + retry or optimistic concurrency.** It is simple, deterministic and deadlock-free. The cost is that writes to one room are serialized, which is negligible at meeting-room volumes.
- **Overlap rule enforced in a transaction, not a declarative constraint.** SQL Server has no range-exclusion constraint. A trigger-based check would still need the same locking to be race-free. Check constraints still guard the invariants that *can* be declarative (`End > Start`, non-blank name).
- **Soft cancel (`IsCancelled`).** Keeps history and audit timestamps. The filtered index keeps cancelled rows out of overlap checks and day queries.
- **Minimal APIs and a single service class.** There are no repository/CQRS layers, which would be ceremony at this size. The service is the one place where booking rules live.
- **Migrations applied on startup.** This is convenient locally. In production, migrations would be a separate deployment step (`Database:MigrateOnStartup=false`).
- **Day view by start date.** Bookings are single-day by rule, so filtering on `StartTimeUtc` is exact and index-friendly.
- **Frontend test uses `HttpTestingController`, not a live browser.** It is fast and hermetic, and it drives the real component's DOM. Live end-to-end coverage of the whole stack comes from the backend integration tests.

## Future improvements

- **Idempotency keys on `POST`**, so client retries can't create duplicates.
- **Authentication and authorization.** Only the booker or an admin could cancel, and `UserName` would come from identity.
- **Pagination or date ranges, and room availability search.**
- **Optimistic UI and live updates** (SignalR) so other users see new bookings immediately.
- **Time-zone-aware display.** Store UTC, but show the user's local time alongside UTC.
- **Deployment and quality tooling:**
  - Testcontainers for SQL Server in CI
  - Playwright end-to-end tests
  - OpenAPI document and generated client
  - Rate limiting and observability (OpenTelemetry)
- **Business rules:** booking limits and business hours, maximum duration, and recurring bookings.

---

## AI usage and libraries

**AI disclosure.** This project was built with the help of an AI coding assistant (Claude Code). It scaffolded the projects and wrote the code, tests and this README from the prompts below. The results were verified in three ways:

- All tests were run and pass.
- The concurrency test was checked to fail when the lock is removed.
- The UI was exercised by hand in a browser against the real API.

**Libraries:**

- **Backend:** ASP.NET Core, Entity Framework Core (SQL Server provider and design-time tools)
- **Backend tests:** xUnit v3, `Microsoft.AspNetCore.Mvc.Testing`
- **Frontend:** Angular (with its default Vitest + jsdom test runner)

No other third-party UI or utility libraries are used.

### Prompts used

The prompts below are a cleaned-up version of the ones used to drive the AI assistant. They use this project's naming conventions.

**Prompt 1: Backend architecture and concurrency control**

> Build a REST API with ASP.NET Core (latest, .NET 10) and Entity Framework Core on **SQL Server**, using SQL Server naming conventions. The database is `MeetingRoomBooking`, the tables are `dbo.Rooms` and `dbo.Bookings`, columns are PascalCase, and constraints are named like `PK_Bookings`, `FK_Bookings_Rooms_RoomId` and `CK_Bookings_EndAfterStart`.
>
> 1. **Model and seed data.** `Room` (`Id`, `Name`, `Capacity`) and `Booking` (`Id`, `RoomId`, `UserName`, `StartTimeUtc`, `EndTimeUtc`, `IsCancelled`, `CreatedAtUtc`, `CancelledAtUtc`). Seed 3 meeting rooms through an EF Core migration.
> 2. **Validation.** Start and end times are required and must be UTC. Reject other offsets rather than converting them. The end must be strictly after the start, and the booking must sit on one UTC calendar day. Adjacent bookings (10:00–11:00 and 11:00–12:00) are allowed, and cancelled bookings never block new ones.
> 3. **Concurrency.** Enforce "no overlapping active bookings per room" at the database/transaction level. If two overlapping requests for the same room arrive at the same instant, exactly one succeeds and the other returns **409 Conflict** with a clear message. Different rooms must not block each other. Explain the locking strategy you choose.
> 4. **Endpoints.** `GET /api/rooms`, `GET /api/bookings?date=yyyy-MM-dd`, `GET /api/bookings/{id}`, `POST /api/bookings`, `DELETE /api/bookings/{id}` (soft cancel). Return `ProblemDetails` for 400, 404 and 409.

**Prompt 2: Backend integration and concurrency tests**

> Write an xUnit integration test suite using `WebApplicationFactory` against a **real SQL Server database** (LocalDB, one throw-away database per run), not the in-memory provider, so that locks, transactions and constraints are genuinely exercised. Assert both HTTP responses and persisted database state. Cover:
>
> 1. Listing the seeded rooms, and filtering bookings by UTC date (with cancelled bookings excluded).
> 2. Rejecting invalid ranges: end equal to or before start, spanning multiple UTC days, non-UTC offsets, and missing fields.
> 3. Allowing adjacent bookings, and the same time slot in different rooms. Rejecting every kind of overlap (identical, partial, contained, surrounding).
> 4. Cancelling a booking, then booking the exact same slot again.
> 5. **Concurrency.** Prepare two overlapping `POST /api/bookings` requests, release them at the same instant through a `TaskCompletionSource` gate, and assert one `201`, one `409` and exactly one active row. Repeat with many requests over several rounds. Also show that simultaneous requests for different rooms or adjacent slots all succeed.

**Prompt 3: Frontend UI and API integration**

> Build a clean single-page **Angular** app that uses the API (`GET /api/rooms`, `GET /api/bookings`, `POST /api/bookings`, `DELETE /api/bookings/{id}`) through the dev-server proxy.
>
> - Add a date picker that defaults to today in UTC. Label all dates, times and headers explicitly as UTC.
> - Show the 3 rooms with their active bookings for the selected day, with a Cancel button on each booking.
> - Add a booking form with room, name, start time and end time.
> - Show clear banners for validation errors (400) and double-booking conflicts (409), using the API's `ProblemDetails` messages.
> - Keep the styling minimal.

**Prompt 4: Frontend interaction test and README**

> 1. Write an Angular interaction test (TestBed + Vitest, with `HttpTestingController` standing in for the API). It should select a date, fill out and submit the booking form, verify the request body and that the new booking appears in the UI, then submit an overlapping booking and verify that the 409 conflict message is shown.
> 2. Write a concise, senior-level `README.md` with the following:
>    - exact commands to run the database, backend, frontend and tests
>    - how race conditions are prevented at the database and transaction level
>    - architectural tradeoffs
>    - production improvements (idempotency keys, auth, pagination)
>    - AI and library disclosure, including these prompts
