# Deploying PerpArena (Free Tier — No Render Quota Used)

PerpArena ships as a **single multi-stage Docker container** that serves:
- The **ASP.NET Core 10 Web API** (`/api/v1/*`)
- **SignalR real-time hubs** (`/hubs/market`, `/hubs/trading`)
- The **React + Vite SPA** (`/`, `/terminal`, `/compete`, `/analytics`) from `/app/wwwroot` on the **same origin** (zero cross-origin issues in production).

## Recommended Free Stack: **Koyeb (EU Frankfurt)** + **Neon Postgres (EU Frankfurt)**

> **Why EU Frankfurt?** Binance USD-M Futures blocks US datacenter IPs with HTTP `451`. Hosting both your container and database in **EU Frankfurt (`fra`)** avoids geo-blocks and keeps latency low for live `bookTicker` / `markPrice@1s` streams.

---

### 1. Create a Free PostgreSQL Database on Neon
1. Sign up at [neon.tech](https://neon.tech) (no credit card required).
2. Create a new project in region **AWS Europe (Frankfurt) `eu-central-1`**.
3. Copy the pooled or direct **Connection String** (`postgresql://user:password@ep-...eu-central-1.aws.neon.tech/neondb?sslmode=require`).
   - `ConnectionStringNormalizer` automatically converts `postgres://` / `postgresql://` URIs into Npgsql format and preserves `sslmode=require`.

---

### 2. Push This Repository to GitHub
Make sure `Dockerfile`, `.dockerignore`, and all latest edits are committed and pushed to your GitHub repository.

---

### 3. Deploy the Web Service on Koyeb
1. Sign up at [koyeb.com](https://www.koyeb.com) with GitHub (Free Tier includes 1 Nano instance with 512 MB RAM, 0.1 vCPU, no credit card required).
2. Click **Create Service** → **Web Service** → **GitHub** → select your repository.
3. Configure:
   - **Builder:** `Dockerfile` (root `Dockerfile`)
   - **Instance:** `Free`
   - **Region:** **Frankfurt (`fra`)**
   - **Port:** `8000` (HTTP)
   - **Health Check:** HTTP GET `/health/live` on port `8000`
4. Add **Environment Variables**:

| Variable | Value |
| --- | --- |
| `DATABASE_URL` | Your Neon connection string (`postgresql://...sslmode=require`) |
| `Jwt__SigningKey` | A strong random secret of **at least 32 characters** |
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `Database__AutoMigrateAndSeedOnStartup` | `true` |

5. Click **Deploy**.
   - On first boot, EF Core automatically applies all migrations and seeds all 20 perpetual contracts with the `0.04%` trading commission.
   - Open your generated `https://<app-name>.koyeb.app/` URL.

---

### Optional: Generate a Strong JWT Signing Key
```powershell
[Convert]::ToBase64String((1..48 | ForEach-Object { Get-Random -Maximum 256 }))
```

### Optional: Separate Frontend Domain / CORS
If you ever host `web/` separately (e.g., Cloudflare Pages / Vercel), set:
- Frontend build env: `VITE_API_BASE_URL=https://<your-api-domain>`
- Backend env: `Cors__AllowedOrigins__0=https://<your-frontend-domain>`

### Notes on Free Tier Sleep
Koyeb's free instance scales to zero after ~1 hour of inactivity and wakes automatically on the next HTTP request (cold start takes a few seconds). Both SignalR hubs (`MarketHub` and `TradingHub`) automatically reconnect with backoff.
