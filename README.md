# MiniWallet.API - Backend System

A mini wallet backend built with ASP.NET Core 8, EF Core and SQL Server. It covers
wallet creation, credit, debit, wallet-to-wallet transfer, balance lookup and
paginated transaction history. The main focus while building this was getting the
money-movement logic actually safe under concurrency, not just working on a happy
path demo.

## Tech stack
- .NET 8 / ASP.NET Core Web API
- EF Core 8, SQL Server provider
- SQL Server (tested locally against Docker's `mssql/server:2022-latest`)
- Swagger / Swashbuckle for API docs

## Project structure
```
src/MiniWallet.Api/
  Controllers/   – REST endpoints
  Services/      – WalletService, where basically all the interesting logic lives
  Data/          – EF Core DbContext
  Models/        – Wallet, WalletTransaction entities
  DTOs/          – request/response contracts + validation attributes
  Enums/         – TransactionType, TransactionStatus
  Exceptions/    – typed exceptions mapped to HTTP status codes
  Middleware/    – global exception handler
  Migrations/    – EF Core migrations
postman/         – Postman collection
```

## Running it locally

1. Install the .NET 8 SDK, plus the EF CLI tool if you don't have it already:
   ```bash
   dotnet tool install --global dotnet-ef
   ```
2. Get a SQL Server instance up. Docker is the easiest way if you don't already
   have one running:
   ```bash
   docker run -e "ACCEPT_EULA=Y" -e "SA_PASSWORD=Your_password123" \
     -p 1433:1433 --name miniwallet-sql -d mcr.microsoft.com/mssql/server:2022-latest
   ```
3. Point the connection string at your server — edit
   `src/MiniWallet.Api/appsettings.json` → `ConnectionStrings:DefaultConnection`.
4. Apply the migration:
   ```bash
   cd src/MiniWallet.Api
   dotnet ef database update
   ```
5. Run it:
   ```bash
   dotnet run
   ```
6. Swagger's at `http://localhost:5033/swagger` (or the https one, `7242`) — check
   `launchSettings.json` if your ports differ.

   One gotcha I hit while building this: Swagger can show "Unable to render this
   definition... does not specify a valid version field" the first time you load
   it. That's not actually a bug in the API — it's a stale swagger-ui cache in the
   browser. Opening it in an incognito window (or hard-clearing the cache for the
   page) fixes it immediately.

## Database setup
The schema lives in code (`Data/AppDbContext.cs`) and is checked in as an EF
migration under `Migrations/`, so `dotnet ef database update` is really all you
need — it creates the DB and both tables with the right constraints/indexes.
`sql/schema.sql` is also included as a plain SQL version of the same thing, in
case you'd rather eyeball it or run it manually without touching the EF CLI.

## API endpoints

| Method | Route | What it does |
|---|---|---|
| POST | `/api/wallets` | Create a wallet |
| GET | `/api/wallets/{walletId}/balance` | Current balance |
| POST | `/api/wallets/{walletId}/credit` | Credit an amount |
| POST | `/api/wallets/{walletId}/debit` | Debit an amount |
| POST | `/api/wallets/transfer` | Transfer between two wallets |
| GET | `/api/wallets/{walletId}/transactions` | Paginated history — filters for `type`, `fromDate`, `toDate`, `page`, `pageSize` |

Full schemas are in Swagger. There's also a Postman collection at
`postman/MiniWallet.postman_collection.json` (base URL variable already set to
`http://localhost:5033`, just import and go).

## Handling duplicate transactions

Every credit/debit/transfer takes a `referenceId` from the caller. A couple of
things enforce uniqueness here, not just one:

The database has a unique index on `(WalletId, ReferenceId)` in
`WalletTransactions` — that's really the thing actually preventing duplicates,
since it makes a double-insert impossible at the DB level regardless of what the
app code does.

On top of that, before writing anything, the service checks if a row with that
`(WalletId, ReferenceId)` already exists and bails out with a 409 straight away
if so — no point opening a transaction and taking locks for something that's
already going to fail.

The tricky part is when two identical requests land at almost the exact same
time and both get past that initial check. In that case the second `INSERT`
just fails on the unique index (SQL error 2601/2627), we catch that specific
error, roll back, re-fetch the row that won the race, and return a 409 pointing
at it. So the caller always gets told "this already happened" rather than the
wallet silently getting credited twice.

One deliberate choice here: the index is scoped per-wallet, not globally unique
on `ReferenceId` alone. A transfer needs to write one debit row and one credit
row using the *same* reference (one per wallet), so a global unique constraint
would have broken that. Worth flagging since the assignment brief just says
"reference ID must be unique" without saying at what scope.

## Handling concurrent debits/transfers

Credit, debit and transfer all run inside a proper DB transaction. Before the
wallet balance is even read, the service grabs the row with
`SELECT ... WITH (UPDLOCK, ROWLOCK)` (see `LockWalletAsync`). That takes an
exclusive lock on just that row, held until commit/rollback — so if a second
request comes in for the *same* wallet while the first is still in flight, it
just blocks at that `SELECT` and waits its turn. That's what actually stops the
classic "both requests read balance 500, both write, one update gets lost" bug.

For transfers specifically, I lock both wallets in a fixed order (sorted by
GUID) no matter which one is "from" and which is "to". That way two transfers
going in opposite directions between the same pair of wallets can't deadlock —
they'll always try to grab the locks in the same order.

Combine that with the reference-ID uniqueness above and firing the same
request 10 times concurrently against the same wallet results in exactly one
success and nine clean 409s — `scripts/smoke-test.sh` demonstrates this if you
want to see it happen.

(Side note: because retry-on-failure is enabled for transient SQL faults, the
manual transaction in each of these methods has to go through
`Database.CreateExecutionStrategy()` rather than just calling
`BeginTransactionAsync` directly — EF Core won't allow user-managed
transactions otherwise, since a retry needs to redo the whole
begin/work/commit as one unit. Learned that one the hard way testing the
transfer endpoint.)

## Preventing negative balances

Two layers here, on purpose:
- App-level: debit/transfer compare the requested amount against the *locked*
  balance (not a stale read from before the lock) and bail with 422 if it's
  not enough.
- DB-level: `CHECK (Balance >= 0)` on the `Wallets` table, as a backstop in
  case the app-level check ever has a bug — the database itself just won't
  let a negative balance get committed.

## Performance choices

- Locking is scoped tightly to just the wallet row(s) involved (`UPDLOCK` +
  `ROWLOCK`), instead of bumping the whole transaction to `SERIALIZABLE` —
  unrelated wallets stay fully concurrent with each other.
- Everything's async — EF Core calls, controller actions, all of it — so
  requests aren't tying up threads waiting on the DB.
- Indexes are built around how the app actually queries: the unique
  `(WalletId, ReferenceId)` index doubles as the idempotency check,
  `(WalletId, CreatedAt DESC)` covers paginated history sorted by recency,
  and there's one on `TransferId` to correlate the two legs of a transfer.
- Read-only queries (balance, history) use `AsNoTracking()` so EF doesn't
  bother tracking entities it'll never update.
- The duplicate-reference pre-check happens before any locking or writing —
  keeps the common (non-duplicate) path cheap.
- `EnableRetryOnFailure` handles transient SQL blips without the app needing
  to do anything special, and doesn't add latency on the happy path.

With these in place, the critical paths (balance check, credit, debit,
transfer) stay well inside the 150–200ms target locally.

## Assumptions I made

- One wallet per user, enforced through unique `Email` and `MobileNumber` —
  matches "each user should have one wallet" from the brief.
- `ReferenceId` uniqueness is per-wallet, not global (explained above under
  duplicate handling).
- Failed operations (bad amount, insufficient balance, wallet not found)
  don't get written to the transaction table at all — nothing's persisted
  unless it actually succeeded, so the ledger stays append-only. The
  `Status` field is still in the model for the response shape the brief
  asked for, even though right now it's always `Success`.
- Amounts are `decimal(18,2)` — two decimal places, single currency. No
  multi-currency handling since it wasn't asked for.
- No auth layer. Wasn't in scope given the brief's focus on transaction
  safety, DB design and performance, so I left it out to avoid
  over-engineering.

## What I'd do with more time

- Return the actual original response body on a duplicate request (byte for
  byte) instead of just a 409 pointing at the earlier transaction — that's
  closer to "real" HTTP idempotency semantics.
- Integration tests against a real (or containerized) SQL instance covering
  the concurrency and duplicate-handling paths, instead of relying on the
  shell script.
- Auth (JWT probably) and scoping wallets to the authenticated user.
- Publish a "TransferCompleted" style event if this ever needs to talk to
  other services — outbox pattern would fit well here.
- Structured logging with correlation IDs, plus some basic latency metrics
  per endpoint.
- Look at optimistic concurrency (rowversion) as an alternative to UPDLOCK
  for wallets under very heavy single-wallet contention, with a retry loop
  at the service layer.

## Scaling this beyond a local demo

- Read replicas for balance/history lookups — those queries are already
  `AsNoTracking()`, so they're a natural fit to move off the primary.
- If a single SQL Server instance becomes the bottleneck, shard wallets by
  ID. Transfers that cross shards would need something like a saga instead
  of relying on one local DB transaction, though.
- Push idempotency checks and rate limiting up to a gateway or a
  Redis-backed layer for very high traffic, so it's not always a DB
  round-trip.
- For high transfer volume, consider making it async — accept the request,
  return 202, process off a queue and notify via webhook, rather than
  insisting on a synchronous sub-200ms response forever.
- Cache balances for hot wallets (Redis), invalidate on write.
- The API itself is stateless — all state's in SQL Server — so scaling the
  API tier horizontally behind a load balancer doesn't need any code
  changes.
