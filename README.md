# PerpArena

**Your Market. Your Competition.**

An educational **USD-M Perpetual Futures Paper Trading & Order Matching Engine** built with **ASP.NET Core (.NET 10 LTS)**, **PostgreSQL 18**, **Entity Framework Core 10**, **SignalR**, and **React 19 + TypeScript**, architected as a **Clean Architecture Modular Monolith**.

- **Live Demo:** [https://perparena.duckdns.org](https://perparena.duckdns.org) *(24/7 on Oracle Cloud Always Free `eu-frankfurt-1` + Neon Postgres `eu-central-1`)*
- **Instant Access (No Signup):** Click **"Try Demo Account"** on the landing page, login modal, `/compete`, or `/analytics` to launch a **private, isolated demo sandbox** pre-loaded with **18 closed trades, 2 live open positions with OCO TP/SL, and 4 realistic friends**. Every visitor gets their own isolated session; changes are automatically discarded on sign-out or after expiry.
- **Built by:** [Tarık Kocaçiftçi](https://github.com/tarikthedev)

> **Live Feeds vs. Execution:** Market prices, mark prices, index prices, funding rates, 24h volumes, and historical candles stream live from **Binance USD-M Futures** (`bookTicker`, `markPrice@1s`, REST klines, and 24h tickers). Order matching, slippage simulation, partial fills, **0.04% trading commission**, OCO TP/SL triggers, and cross-margin liquidations are executed by **PerpArena's own engine**.

---

## Visual Tour

### 1. Live Perpetual Trading Terminal (`/terminal`)
![PerpArena Trading Terminal](docs/screenshots/terminal.png)
*Live Binance USD-M Futures candlestick chart (`America/New_York` default timezone, configurable indicators & persistent drawings), 20 contracts sorted by 24h volume (including `HYPEUSDT`), Order Ticket with optional Bracket TP/SL (OCO), and Positions blotter with inline TP/SL editor & partial close.*

### 2. Privacy-Safe Friends Arena (`/compete`)
![PerpArena Friends Arena](docs/screenshots/compete.png)
*Real-time SignalR mark-to-market leaderboard comparing equity, PnL, and ROI% with friends — while strictly hiding open positions, symbols, leverage, entry prices, and orders.*

### 3. Performance Analytics & Anti-Luck Scoring (`/analytics`)
![PerpArena Performance Analytics](docs/screenshots/analytics.png)
*Equity / ROI% curve with head-to-head friend overlay, `TraderStyle` classification (`Consistent Trader`, `Single-Trade Spike`, `High-Risk Gambler`, etc.), `Consistency Score (0–100)`, and `Top Trade Reliance %` to separate repeatable skill from one-trade luck.*

---

## Key Features

- **One-Click Isolated Demo Sandbox (`POST /api/v1/auth/demo`):** Lets anyone immediately explore a populated portfolio, live OCO TP/SL orders, Friends Arena, and Performance Analytics without creating an account. Every click provisions a **fresh ephemeral account** (`demo-*@sandbox.perparena.app`) isolated from all other visitors, destroyed on sign-out (and opportunistically purged after 2 hours) — guarded by an in-memory activity tracker so idle serverless Postgres stays at **0 queries/sec**.
- **20 Live Perpetual Contracts** sorted by real-time 24h quote volume (`BTCUSDT`, `ETHUSDT`, `SOLUSDT`, `BNBUSDT`, `XRPUSDT`, `DOGEUSDT`, `HYPEUSDT`, and more — automatically deactivating delisted/settling contracts like `TONUSDT`).
- **1x–20x Cross-Margin Futures + Bracket TP/SL (OCO):** Long & Short positions, Market / Limit / Stop-Loss / Take-Profit orders, attached TP/SL bracket orders on entry (spawning Reduce-Only OCO siblings on fill), inline position TP/SL editing (`POST /api/v1/portfolio/positions/{symbol}/tp-sl`), partial closes, atomic single-transaction position flips, **0.04% commission**, and automatic cross-margin liquidation with insurance fund deficit absorption.
- **Professional Charting Terminal (`/terminal`):** TradingView `lightweight-charts` v5, New York (`America/New_York`) default timezone selector, configurable multi-instance indicators (`Volume`, `EMA`, `SMA`, `Bollinger Bands`, `VWAP`, `RSI`, `MACD`) with sane caps (`max 6`, `max 2` oscillator panes), persistent per-user/per-symbol drawing toolbar, sticky lot presets (`0.001 | 0.01 | 0.1 | 1`) + `−/+` steppers, and a real-time 5-invariant reconciliation audit modal.
- **Privacy-Safe Friends Arena (`/compete`):** Add friends by email, manage requests, and track everyone's live mark-to-market equity, PnL, and ROI% over SignalR (`LeaderboardUpdated`). Friends **never** see your open positions, symbols, sizes, leverage, entry prices, orders, or trades.
- **Performance Analytics (`/analytics`):**
  - *My Performance:* Interactive Equity/`% ROI` curve with friend comparison overlay, win rate, profit factor, payoff ratio, expectancy, max drawdown, win/loss streaks, Long vs. Short cards, private symbol breakdown, and recent 50 executions.
  - *Friends Analytics:* Sortable comparison table with inline sparklines, `Top Trade Reliance %`, `Consistency Score (0–100)`, and `TraderStyle` classification (`Consistent Trader`, `Disciplined Grinder`, `Single-Trade Spike`, `High-Risk Gambler`, `Liquidation-Prone`, `Early Sample`) to distinguish repeatable skill from one-trade luck — without leaking positions.

---

## Architecture

```text
src/
├── PerpArena.Domain          # Zero external dependencies — entities, state machines, MoneyMath, FuturesMarginCalculator
├── PerpArena.Application     # Use cases, FluentValidation, DTOs, OrderMatchingEngine, PerformanceAnalyticsCalculator
├── PerpArena.Infrastructure  # EF Core 10, Npgsql, PostgresRowLocker, PostgresIdempotencyStore, OutboxDispatcherWorker, ConnectionStringNormalizer, Binance live feeds, Argon2id, JWT
└── PerpArena.Api             # Thin controllers, SignalR hubs, Rate Limiting, CORS, ForwardedHeaders, SecurityHeadersMiddleware, Swagger/OpenAPI

tests/
├── PerpArena.Domain.UnitTests
├── PerpArena.Application.UnitTests
└── PerpArena.IntegrationTests # Real PostgreSQL 18 via Testcontainers + SignalR HubConnection tests

web/                          # React 19 + TypeScript + Vite + Tailwind CSS v4 + lightweight-charts v5 + SignalR
```

### Frontend Routes
| Route | Description |
| :--- | :--- |
| `/` | Product landing page with live top-5 ticker strip, architecture overview, and CTAs |
| `/terminal` | Full cross-margin trading terminal, charting workspace, blotter, and live Friends PnL drawer |
| `/compete` | Friends Arena: friend requests and real-time privacy-safe SignalR leaderboard |
| `/analytics` | Personal equity curve/stats and head-to-head privacy-safe friend performance comparison |

### Technology Stack
- **.NET 10.0 LTS** (`net10.0`) with Central Package Management (`Directory.Packages.props`) and `TreatWarningsAsErrors=true`
- **PostgreSQL 18** (`postgres:18-alpine` locally, **Neon Serverless Postgres** in production) + **EF Core 10** / **Npgsql 10**
- **ASP.NET Core SignalR** + **Transactional Outbox Pattern** (`FOR UPDATE SKIP LOCKED`)
- **JWT Bearer** (15m TTL) + **Rotating Refresh Tokens** (family revocation on reuse) + **Argon2id**
- **xUnit**, **Shouldly**, **Testcontainers.PostgreSql**, **FluentValidation**, **Serilog**, **Swashbuckle/OpenAPI**
- **Caddy 2** reverse proxy for automatic Let's Encrypt HTTPS

---

## Financial Consistency & Concurrency Guarantees

- **Zero Floating-Point Money:** Every monetary value, price, and quantity uses `decimal` in C# and `numeric(20,8)` in PostgreSQL (`numeric(10,6)` for `fee_rate`).
- **3-Bucket Double-Entry Accounting:** `AvailableBalance`, `ReservedBalance`, and `PositionMargin` are backed by immutable append-only `ledger_entries` and audited live via 5 reconciliation invariants.
- **Database-Level Defense in Depth:** PostgreSQL `CHECK` constraints enforce non-negative balances, canonical friendship UUID ordering (`user_low_id < user_high_id`), positive quantities/prices, and order-type price invariants.
- **Pessimistic + Optimistic Concurrency:** Critical mutations run inside `READ COMMITTED` transactions with `SET LOCAL lock_timeout = '5000ms'`, `SELECT *, xmin FROM ... FOR UPDATE`, and a strict global lock order (`TradingAccount -> Position -> Order ASC`) to eliminate double-spending, race conditions, and deadlocks.
- **Idempotency:** Mutating endpoints require `Idempotency-Key` backed by `INSERT ... ON CONFLICT DO NOTHING`, SHA-256 payload hashing, replay caching (`Idempotency-Replayed: true`), and failed-claim recovery.
- **Transactional Outbox:** Real-time trading events are committed atomically with database writes and dispatched **only after commit**.
- **Zero-Idle-Query Matching:** `SymbolPartitionedMatchingHost` tracks instruments with active orders or open positions using generation counters so idle symbols generate **zero** database queries on live market ticks, allowing serverless Postgres databases like Neon to auto-suspend cleanly.

---

## Local Development

### 1. Start PostgreSQL 18
```bash
docker compose up -d
```

### 2. Run the API
```bash
dotnet run --project src/PerpArena.Api
```
In `Development`, the API automatically applies EF Core migrations, seeds all 20 perpetual contracts (`0.04%` commission), connects to Binance USD-M Futures streams, and serves Swagger UI at:
- `http://localhost:5080/swagger`
- `GET /health/live` & `GET /health/ready`

### 3. Run the Web Frontend
```bash
cd web
npm install
npm run dev
```
Open `http://localhost:5173`. (In development, API defaults to `http://localhost:5080`; in production, same-origin `''` is used automatically.)

### 4. Run All Unit & Integration Tests
*(Requires Docker running for Testcontainers PostgreSQL 18)*
```bash
dotnet build PerpArena.sln -c Release
dotnet test PerpArena.sln --no-build -c Release
```

---

## Production Deployment

PerpArena ships as a single multi-stage Docker container (`node:22-alpine` → `dotnet/sdk:10.0` → `dotnet/aspnet:10.0`) behind Caddy for free automatic HTTPS. See **[DEPLOY.md](DEPLOY.md)** for full step-by-step instructions on **Oracle Cloud Always Free (`eu-frankfurt-1`) + Neon Postgres (`eu-central-1`)**.

---

## API & SignalR Reference

### REST Endpoints
| Area | Method & Route | Auth | Notes |
| :--- | :--- | :--- | :--- |
| **System** | `GET /api/v1/system/info` | Public | Service metadata (`PerpArena`) & UTC clock |
| **Auth** | `POST /api/v1/auth/register` | Public | Rate-limited; provisions `User + Account ($100,000 USD) + InitialDeposit LedgerEntry` |
| **Auth** | `POST /api/v1/auth/login` | Public | Rate-limited; lockout after 5 failed attempts |
| **Auth** | `POST /api/v1/auth/demo` | Public | Provisions an isolated ephemeral demo sandbox (18 closed trades, 2 open positions with TP/SL, 4 friends; deleted on logout or expiry) |
| **Auth** | `POST /api/v1/auth/refresh` | Public | Rotates refresh token & revokes family on reuse |
| **Auth** | `POST /api/v1/auth/logout` | JWT | Revokes caller's token family |
| **Auth** | `GET /api/v1/auth/me` | JWT | Current user & account summary |
| **Accounts** | `GET /api/v1/accounts/me` | JWT | Available / Order Reserve / Position Margin / Wallet balance |
| **Accounts** | `GET /api/v1/accounts/me/ledger` | JWT | Keyset-paginated immutable ledger history |
| **Instruments** | `GET /api/v1/instruments` | Public | 20 live-feed perpetual contracts + latest quotes |
| **Instruments** | `GET /api/v1/instruments/{symbol}` | Public | Contract specs + latest quote/mark/funding |
| **Instruments** | `GET /api/v1/instruments/{symbol}/candles` | Public | Historical OHLCV candles (`1m|5m|15m|1h|4h|1d`, `limit=10..500`) |
| **Orders** | `POST /api/v1/orders` | JWT | `Idempotency-Key` required; Market / Limit / StopLoss / TakeProfit, leverage `1..20`, `reduceOnly`, optional bracket `takeProfitPrice` / `stopLossPrice` |
| **Orders** | `DELETE /api/v1/orders/{orderId}` | JWT | `Idempotency-Key` required; atomic margin release |
| **Orders** | `GET /api/v1/orders` | JWT | Keyset-paginated orders (`activeOnly`, `symbol`) |
| **Orders** | `GET /api/v1/orders/{orderId}` | JWT | Order detail (IDOR protected) |
| **Portfolio** | `GET /api/v1/portfolio` | JWT | Live cross-margin equity, margin ratio, liquidation prices, active TP/SL & uPnL |
| **Portfolio** | `GET /api/v1/portfolio/positions` | JWT | Open positions (`includeClosed=true` for closed) |
| **Portfolio** | `POST /api/v1/portfolio/positions/{symbol}/close` | JWT | `Idempotency-Key` required; optional `quantity` (partial close) & `cancelActiveOrders` |
| **Portfolio** | `POST /api/v1/portfolio/positions/{symbol}/tp-sl` | JWT | Set, replace, or clear Reduce-Only OCO Take-Profit & Stop-Loss on an open position |
| **Portfolio** | `GET /api/v1/portfolio/trades` | JWT | Keyset-paginated trade executions |
| **Portfolio** | `GET /api/v1/portfolio/reconciliation` | JWT | Full 5-invariant ledger & margin audit |
| **Portfolio** | `GET /api/v1/portfolio/analytics` | JWT | Owner analytics: equity curve, Long/Short stats, symbol breakdown, last 50 trades |
| **Social** | `POST /api/v1/social/friends/requests` | JWT | Send friend request by email |
| **Social** | `GET /api/v1/social/friends/requests` | JWT | Incoming & outgoing pending requests |
| **Social** | `POST /api/v1/social/friends/requests/{id}/accept` | JWT | Accept pending request |
| **Social** | `POST /api/v1/social/friends/requests/{id}/decline` | JWT | Decline/cancel request |
| **Social** | `DELETE /api/v1/social/friends/{id}` | JWT | Remove friend |
| **Social** | `GET /api/v1/social/leaderboard` | JWT | Privacy-safe live ranked leaderboard |
| **Social** | `GET /api/v1/social/analytics` | JWT | Privacy-safe analytics comparison for you + accepted friends |
| **Social** | `GET /api/v1/social/analytics/{userId}` | JWT | Privacy-safe analytics for one accepted friend (`403` if not friends) |

### SignalR Hubs
- **`/hubs/market`** (Public): Call `SubscribeSymbol("BTCUSDT")` / `UnsubscribeSymbol("BTCUSDT")` to receive `"MarketQuoteUpdated"` ticks.
- **`/hubs/trading`** (JWT via `access_token` query parameter): Delivers post-commit `"OrderUpdated"`, `"TradeExecuted"`, `"BalanceUpdated"`, `"PositionUpdated"`, `"AccountLiquidated"`, and live `"LeaderboardUpdated"` pushes. Call `GetPortfolioSnapshot()` on reconnect to resync.

---

## Configuration

| Variable / Key | Default | Description |
| :--- | :--- | :--- |
| `DATABASE_URL` | *(optional)* | Managed Postgres URI (`postgres://` / `postgresql://`), automatically normalized via `ConnectionStringNormalizer` |
| `Jwt__SigningKey` | *(required, ≥32 bytes)* | Strong random secret (set via environment variable or user-secrets in production) |
| `Database__AutoMigrateAndSeedOnStartup` | `false` (`true` in Dev/Docker) | Applies migrations & seeds 20 contracts (`0.04%` fee) on boot |
| `Trading__InitialVirtualBalance` | `100000` | Initial virtual USD balance on signup |
| `Trading__DefaultFeeRate` | `0.0004` | Default flat trading commission (`0.04%`) |
| `Trading__MarketBuySlippageBuffer` | `0.02` | Slippage reserve buffer for Market orders (`2%`) |
| `Trading__MarketDataMaxStalenessSeconds` | `5` | Max quote age before Market orders return `503` |
| `MarketData__Mode` | `LiveFutures` | `LiveFutures` (Binance USD-M) or `Manual` |
| `Outbox__PollIntervalMs` | `500` (`360000` in Docker prod) | Idle fallback poll interval (post-commit wake signal still delivers immediately) |
| `Cors__AllowedOrigins` | `[]` | Explicit origins whitelist (`AllowCredentials`-safe; unused for same-origin Docker SPA) |
