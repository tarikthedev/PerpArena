# Deploying PerpArena 24/7 for Free (Oracle Cloud Always Free + Neon Postgres)

PerpArena runs as a **single container** (ASP.NET Core 10 Web API + SignalR + React SPA) behind **Caddy** for automatic free Let's Encrypt HTTPS. No Render quota used, no sleep / cold starts.

> **Why EU Frankfurt?** Binance USD-M Futures blocks US datacenter IPs with HTTP `451`. Choose **Germany Central (Frankfurt) `eu-frankfurt-1`** on Oracle Cloud and **AWS Europe (Frankfurt) `eu-central-1`** on Neon.

---

## 1. Create an Oracle Cloud Always Free Account & VM
1. Sign up at [cloud.oracle.com](https://www.oracle.com/cloud/free/).
   - Choose **Home Region:** `Germany Central (Frankfurt)`.
   - Card is required strictly for identity verification; Always Free accounts are **not billed** unless you manually upgrade to Pay As You Go.
2. Go to **Compute → Instances → Create Instance**:
   - **Image:** `Ubuntu 24.04` (or `22.04`)
   - **Shape:** `VM.Standard.A1.Flex` (Ampere ARM — Always Free up to 4 OCPU / 24 GB RAM; 2 OCPU / 12 GB is plenty). *If out of capacity, try `VM.Standard.E2.1.Micro` (AMD Always Free) or retry another Availability Domain.*
   - **SSH Keys:** Download the **private key** (`.key`).
   - Click **Create** and note the instance **Public IP** (e.g., `123.45.67.89`).

---

## 2. Open Ports 80 & 443
### A. Oracle Cloud Console (VCN Security List)
1. Open the instance → click the **Subnet** link → click the **Default Security List**.
2. **Add Ingress Rules**:
   - **Source CIDR:** `0.0.0.0/0` · **IP Protocol:** `TCP` · **Destination Port Range:** `80,443`

### B. Inside Ubuntu (default OCI iptables blocks 80/443)
After connecting via SSH:
```bash
sudo iptables -I INPUT 6 -m state --state NEW -p tcp --dport 80 -j ACCEPT
sudo iptables -I INPUT 6 -m state --state NEW -p tcp --dport 443 -j ACCEPT
sudo netfilter-persistent save
```
*(If `netfilter-persistent` is not installed: `sudo apt-get update && sudo apt-get install -y iptables-persistent && sudo netfilter-persistent save`.)*

---

## 3. Install Docker on the VM
```bash
sudo apt-get update
sudo apt-get install -y git ca-certificates curl
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker $USER
```
Log out and reconnect via SSH so the `docker` group takes effect.

---

## 4. Clone & Configure `.env`
```bash
git clone https://github.com/tarikthedev/PerpArena.git
cd PerpArena
```

Create `.env` (never commit this file):
```bash
cat <<'EOF' > .env
DATABASE_URL=postgresql://USER:PASSWORD@ep-xxx.eu-central-1.aws.neon.tech/neondb?sslmode=require
JWT_SIGNING_KEY=REPLACE_WITH_A_RANDOM_SECRET_AT_LEAST_32_CHARS
DOMAIN=123-45-67-89.sslip.io
EOF
```
- Replace `DATABASE_URL` with your Neon Frankfurt connection string.
- Replace `JWT_SIGNING_KEY` with output of `openssl rand -base64 48`.
- Replace `123-45-67-89` with your VM's **Public IP** using dashes (`sslip.io` gives you free automatic HTTPS without buying a domain!). If you own a domain, point an `A` record to the VM IP and set `DOMAIN=perparena.yourdomain.com`.

---

## 5. Launch 24/7
```bash
docker compose -f docker-compose.prod.yml up -d --build
```
Check logs:
```bash
docker compose -f docker-compose.prod.yml logs -f perparena
```
First startup automatically runs EF Core migrations, seeds all 20 perpetual contracts with the `0.04%` trading commission, connects to Binance Futures live streams, and obtains a free HTTPS certificate via Caddy.

Open `https://<your-domain>/`!

---

## Updating Later
```bash
cd ~/PerpArena
git pull
docker compose -f docker-compose.prod.yml up -d --build
```
