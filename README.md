# TradeCoreEngine

A production-quality educational **USD-M Perpetual Futures Paper Trading & Order Matching Engine** built with **ASP.NET Core (.NET 10 LTS)**, **PostgreSQL 18**, **Entity Framework Core 10**, and **SignalR**, structured as a **Clean Architecture Modular Monolith**.

Users trade **20 live Binance USD-M Perpetual Futures contracts** (`BTCUSDT`, `ETHUSDT`, `SOLUSDT`, `BNBUSDT`, `XRPUSDT`, etc.) with virtual funds (`100,000.00 USD` initial balance), **Long & Short positions**, **1x–20x leverage**, **Cross Margin**, **Reduce-Only**, **atomic Position Flips**, **Stop-Loss triggers**, and **automatic Cross-Margin Liquidation** powered by real-time Binance Futures WebSocket (`bookTicker` + `markPrice@1s`) and REST klines (`fapi.binance.com`). No simulated assets are used in live mode.

---

## Architecture

```text
src/
├── TradeCore.Domain          # Zero external dependencies — entities, state machines, MoneyMath, ReservationCalculator, PnL/WAC
├── TradeCore.Application     # Use cases, FluentValidation, DTOs, abstractions, OrderMatchingEngine
├── TradeCore.Infrastructure  # EF Core 10, Npgsql, PostgresRowLocker, PostgresIdempotencyStore, OutboxDispatcherWorker, MarketData feeds, Argon2id, JWT
└── TradeCore.Api             # Thin controllers, SignalR hubs, Rate Limiting, CORS, SecurityHeadersMiddleware, Swagger/OpenAPI

tests/
├── TradeCore.Domain.UnitTests
├── TradeCore.Application.UnitTests
└── TradeCore.IntegrationTests # Real PostgreSQL 18 via Testcontainers + real SignalR HubConnection WebSockets

web/                          # TradingView-style React 19 + TypeScript + Vite terminal (lightweight-charts v5 + SignalR)
```

### Technology Stack
- **.NET 10.0 LTS** (`net10.0`) with Central Package Management (`Directory.Packages.props`)
- **PostgreSQL 18** (`postgres:18-alpine`) + **EF Core `10.0.16`** / **Npgsql `10.0.4`**
- **ASP.NET Core SignalR** + **Transactional Outbox Pattern**
- **JWT Bearer** (15m TTL) + **Rotating Refresh Tokens** (family revocation on reuse) + **Argon2id**
- **FluentValidation `12.2.0`**, **Serilog**, **Swashbuckle/OpenAPI `10.3.1`**
- **xUnit `2.9.3`**, **Shouldly `4.3.0`**, **Testcontainers.PostgreSql `4.17.0`**

---

## Financial Consistency & Concurrency Guarantees

- **Zero Floating-Point Money:** Every monetary amount, price, and quantity uses `decimal` in C# and `numeric(20,8)` in PostgreSQL (`numeric(10,6)` for `fee_rate`).
- **Database-Level Defense in Depth:** `CHECK` constraints enforce non-negative balances, `reserved_quantity <= quantity`, positive quantities/prices, and order-type price invariants.
- **Pessimistic + Optimistic Concurrency:** Critical mutations use `READ COMMITTED`, `SET LOCAL lock_timeout = '5000ms'`, `SELECT *, xmin FROM ... FOR UPDATE`, and a strict global lock order (`TradingAccount -> Position -> Order ASC`) to eliminate double-spending, double-selling, and deadlocks.
- **Immutable Financial Ledger:** Every balance mutation appends an immutable `ledger_entries` row inside the same ACID transaction.
- **Rounding-Dust Prevention:** Partial-fill reserves recompute from the remaining unfilled quantity and force exact `0` on full fill.
- **Atomic Tick Liquidity:** Monotonic quote sequences (`QuoteSnapshot` + `TryConsumeLiquidity`) prevent the same market tick from double-filling across concurrent matching cycles.
- **Idempotency:** Mutating endpoints require `Idempotency-Key`, backed by `INSERT ... ON CONFLICT DO NOTHING`, SHA-256 payload hashing, replay caching (`Idempotency-Replayed: true`), and failed-claim recovery.
- **Transactional Outbox:** Account/order/trade/position events are committed atomically with business writes and dispatched **only after commit** via `FOR UPDATE SKIP LOCKED` with a hybrid post-commit wake-up signal and bounded retries.

---

## Getting Started

### 1. Start PostgreSQL 18
```bash
docker compose up -d
```

### 2. Run the API
```bash
dotnet run --project src/TradeCore.Api
```
In `Development`, the API automatically applies EF Core migrations, seeds 6 default instruments (`BTC-USD`, `ETH-USD`, `SOL-USD`, `AAPL`, `MSFT`, `NVDA`), and exposes Swagger UI at:
- `http://localhost:5080/swagger`
- `GET /health/live` & `GET /health/ready`

### 3. Run the Web Frontend (`web/`)
```bash
cd web
npm install
npm run dev
```
Open `http://localhost:5173` in your browser (already whitelisted in `Cors:AllowedOrigins` for `Development`). To point at a different API URL, copy `web/.env.example` to `web/.env` and set `VITE_API_BASE_URL`.

### 4. Run All Unit & Integration Tests
*(Requires Docker running for Testcontainers PostgreSQL 18)*
```bash
dotnet build TradeCoreEngine.sln -c Release
dotnet test TradeCoreEngine.sln --no-build -c Release
```

---

## API & SignalR Reference

### REST Endpoints
| Area | Method & Route | Auth | Notes |
| :--- | :--- | :--- | :--- |
| **System** | `GET /api/v1/system/info` | Public | Service metadata & UTC clock |
| **Auth** | `POST /api/v1/auth/register` | Public | Rate-limited; atomically provisions `User + Account (100k USD) + InitialDeposit LedgerEntry` |
| **Auth** | `POST /api/v1/auth/login` | Public | Rate-limited; locks out after 5 failed attempts |
| **Auth** | `POST /api/v1/auth/refresh` | Public | Rate-limited; rotates token & revokes family on reuse |
| **Auth** | `POST /api/v1/auth/logout` | JWT | Revokes caller's token family (IDOR protected) |
| **Auth** | `GET /api/v1/auth/me` | JWT | Current user & account summary |
| **Accounts** | `GET /api/v1/accounts/me` | JWT | Available / Reserved / Total balance |
| **Accounts** | `GET /api/v1/accounts/me/ledger` | JWT | Keyset-paginated immutable ledger history |
| **Instruments** | `GET /api/v1/instruments` | Public | Tradable symbols + latest quotes |
| **Instruments** | `GET /api/v1/instruments/{symbol}` | Public | Instrument specs + latest quote |
| **Instruments** | `GET /api/v1/instruments/{symbol}/candles` | Public | Historical OHLCV candles (`interval=1m|5m|15m|1h|4h|1d`, `limit=10..500`); live Binance klines for crypto with simulated fallback |
| **Orders** | `POST /api/v1/orders` | JWT | `Idempotency-Key` required; rate-limited; Market / Limit / StopLoss |
| **Orders** | `DELETE /api/v1/orders/{orderId}` | JWT | `Idempotency-Key` required; rate-limited; atomic reserve release |
| **Orders** | `GET /api/v1/orders` | JWT | Keyset-paginated order history (`activeOnly`, `symbol`) |
| **Orders** | `GET /api/v1/orders/{orderId}` | JWT | Order detail (IDOR protected) |
| **Portfolio** | `GET /api/v1/portfolio` | JWT | Live Unrealized/Realized PnL, Market Value, Total Equity |
| **Portfolio** | `GET /api/v1/portfolio/positions` | JWT | Open positions (`includeClosed=true` for closed history) |
| **Portfolio** | `POST /api/v1/portfolio/positions/{symbol}/close` | JWT | `Idempotency-Key` required; rate-limited; optional `cancelActiveSellOrders` |
| **Portfolio** | `GET /api/v1/portfolio/trades` | JWT | Keyset-paginated trade executions (`symbol`, `orderId`) |
| **Portfolio** | `GET /api/v1/portfolio/reconciliation` | JWT | Full 5-invariant reconciliation report |

### SignalR Hubs
- **`/hubs/market`** (Public): Call `SubscribeSymbol("BTC-USD")` / `UnsubscribeSymbol("BTC-USD")` to receive `"MarketQuoteUpdated"` events (including an immediate snapshot on subscribe).
- **`/hubs/trading`** (JWT via `access_token` query parameter): Automatically joins `account:{AccountId}` and delivers post-commit `"OrderUpdated"`, `"TradeExecuted"`, `"BalanceUpdated"`, and `"PositionUpdated"` envelopes with monotonic `SequenceNumber`. Call `GetPortfolioSnapshot()` on reconnect to resynchronize authoritative state.

---

## Configuration

| Section | Key | Default | Description |
| :--- | :--- | :--- | :--- |
| `Jwt` | `SigningKey` | *(required, ≥32 bytes)* | Set via `dotnet user-secrets` or environment variable in production |
| `Database` | `AutoMigrateAndSeedOnStartup` | `false` (`true` in Dev) | Automatically runs migrations & instrument seeding at boot |
| `Trading` | `InitialVirtualBalance` | `100000` | Initial virtual funding on user registration |
| `Trading` | `DefaultFeeRate` | `0` | Default commission rate `[0, 1)` |
| `Trading` | `MarketBuySlippageBuffer` | `0.02` | Slippage reserve buffer for Market Buy orders (2%) |
| `Trading` | `MarketDataMaxStalenessSeconds` | `5` | Max quote age before Market orders return `503` |
| `MarketData` | `Mode` | `LiveHybrid` | `LiveHybrid`, `Simulated`, or `Manual` |
| `Outbox` | `PollIntervalMs` / `BatchSize` / `MaxRetries` | `500` / `50` / `5` | Outbox dispatcher tuning |
| `Cors` | `AllowedOrigins` | `[]` | Explicit origins whitelist (`AllowCredentials`-safe; never wildcard) |
| `RateLimiting` | `AuthPermitLimit` / `TradingTokenLimit` | `30/60s` / `60 (+30/10s)` | Fixed-window (Auth IP) and token-bucket (per-account Trading) |
