import {
  ArrowRight,
  LineChart,
  Lock,
  Play,
  Radio,
  ShieldCheck,
  Trophy,
  Users,
  Zap,
} from 'lucide-react';
import { useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { BrandLogo } from '../components/BrandLogo';
import { useAuth } from '../context/AuthContext';
import { useTrading } from '../context/TradingContext';
import { formatPrice, quoteMidPrice } from '../lib/format';

export function LandingPage() {
  const navigate = useNavigate();
  const { isAuthenticated, openAuthModal, loginDemo } = useAuth();
  const { instruments, quotesBySymbol, setSelectedSymbol } = useTrading();
  const [demoLoading, setDemoLoading] = useState(false);

  const handleTryDemo = async () => {
    setDemoLoading(true);
    try {
      await loginDemo();
      navigate('/terminal');
    } catch {
      openAuthModal('login');
    } finally {
      setDemoLoading(false);
    }
  };

  const topMarkets = useMemo(() => {
    return [...instruments]
      .sort((a, b) => {
        const va = quotesBySymbol[a.symbol]?.quote.quoteVolume24h ?? a.latestQuote?.quoteVolume24h ?? -1;
        const vb = quotesBySymbol[b.symbol]?.quote.quoteVolume24h ?? b.latestQuote?.quoteVolume24h ?? -1;
        return vb - va;
      })
      .slice(0, 5);
  }, [instruments, quotesBySymbol]);

  const handleOpenMarket = (symbol: string) => {
    setSelectedSymbol(symbol);
    navigate('/terminal');
  };

  return (
    <div className="min-h-screen bg-[#0b0e14] text-[#d1d4dc]">
      {/* Top ambient glow */}
      <div className="pointer-events-none fixed inset-x-0 top-0 -z-10 h-[520px] bg-[radial-gradient(ellipse_at_top,_rgba(41,98,255,0.18),_rgba(8,153,129,0.06)_45%,_transparent_75%)]" />

      {/* Navbar */}
      <nav className="sticky top-0 z-30 border-b border-[#1c2130] bg-[#0b0e14]/85 backdrop-blur-md">
        <div className="mx-auto flex h-16 max-w-6xl items-center justify-between px-6">
          <Link to="/" className="transition hover:opacity-90">
            <BrandLogo />
          </Link>

          <div className="hidden items-center gap-6 text-xs font-medium text-[#868993] md:flex">
            <a href="#features" className="transition hover:text-white">
              Features
            </a>
            <a href="#markets" className="transition hover:text-white">
              Live Markets
            </a>
            <a href="#how-it-works" className="transition hover:text-white">
              How It Works
            </a>
            <Link to="/compete" className="transition hover:text-white">
              Friends Arena
            </Link>
            <Link to="/analytics" className="transition hover:text-white">
              Analytics
            </Link>
          </div>

          <div className="flex items-center gap-2.5">
            {!isAuthenticated && (
              <>
                <button
                  type="button"
                  disabled={demoLoading}
                  onClick={() => void handleTryDemo()}
                  className="hidden cursor-pointer items-center gap-1.5 rounded-md border border-emerald-500/40 bg-emerald-500/10 px-3 py-1.5 text-xs font-semibold text-emerald-300 transition hover:bg-emerald-500/20 disabled:opacity-50 sm:inline-flex"
                >
                  <Play className="h-3 w-3 fill-current" />
                  {demoLoading ? 'Loading Demo…' : 'Try Demo'}
                </button>
                <button
                  type="button"
                  onClick={() => openAuthModal('login')}
                  className="cursor-pointer rounded-md border border-[#2e3446] bg-[#131722] px-3.5 py-1.5 text-xs font-medium text-[#d1d4dc] transition hover:text-white"
                >
                  Sign In
                </button>
              </>
            )}
            <Link
              to="/terminal"
              className="inline-flex items-center gap-1.5 rounded-md bg-[#2962ff] px-3.5 py-1.5 text-xs font-semibold text-white transition hover:bg-[#1e53e5]"
            >
              Launch Terminal
              <ArrowRight className="h-3.5 w-3.5" />
            </Link>
          </div>
        </div>
      </nav>

      {/* Hero Section */}
      <section className="mx-auto max-w-6xl px-6 pt-20 pb-16 text-center">
        <div className="mb-6 inline-flex items-center gap-2 rounded-full border border-[#242936] bg-[#131722] px-3.5 py-1 text-[11px] font-medium text-[#a5aab5]">
          <span className="h-1.5 w-1.5 animate-pulse rounded-full bg-emerald-400" />
          Live Binance Futures Feeds · PerpArena Matching Engine · $100,000 Virtual Balance
        </div>

        <h1 className="mx-auto max-w-3xl text-4xl font-bold tracking-tight text-white sm:text-5xl lg:text-6xl">
          Trade Perpetual Futures Risk-Free.{' '}
          <span className="bg-gradient-to-r from-[#6694ff] via-sky-300 to-emerald-400 bg-clip-text text-transparent">
            Compete Live with Friends.
          </span>
        </h1>

        <p className="mx-auto mt-6 max-w-2xl text-sm leading-relaxed text-[#868993] sm:text-base">
          Prices, mark prices, and order-book depth stream live from Binance USD-M Futures, while
          PerpArena&apos;s own matching engine handles order execution, slippage, partial fills,
          0.04% trading fees, and cross-margin liquidations — alongside a privacy-safe leaderboard
          and deep performance analytics.
        </p>

        <div className="mt-9 flex flex-wrap items-center justify-center gap-3">
          {!isAuthenticated && (
            <button
              type="button"
              disabled={demoLoading}
              onClick={() => void handleTryDemo()}
              className="inline-flex cursor-pointer items-center gap-2 rounded-lg border border-emerald-500/40 bg-emerald-500/15 px-6 py-3 text-sm font-semibold text-emerald-300 shadow-lg shadow-emerald-500/10 transition hover:bg-emerald-500/25 disabled:opacity-60"
            >
              <Play className="h-4 w-4 fill-current" />
              {demoLoading ? 'Loading Demo Account…' : 'Try Demo Account'}
            </button>
          )}
          <Link
            to="/terminal"
            className="inline-flex items-center gap-2 rounded-lg bg-[#2962ff] px-6 py-3 text-sm font-semibold text-white shadow-lg shadow-[#2962ff]/25 transition hover:bg-[#1e53e5]"
          >
            Launch Trading Terminal
            <ArrowRight className="h-4 w-4" />
          </Link>
          <Link
            to="/compete"
            className="inline-flex items-center gap-2 rounded-lg border border-[#2e3446] bg-[#131722] px-6 py-3 text-sm font-semibold text-[#d1d4dc] transition hover:border-[#3d4354] hover:text-white"
          >
            <Trophy className="h-4 w-4 text-amber-400" />
            Friends Arena
          </Link>
        </div>
      </section>

      {/* Live Top Markets Strip */}
      <section id="markets" className="mx-auto max-w-6xl px-6 pb-20">
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-5">
          {topMarkets.map((inst) => {
            const q = quotesBySymbol[inst.symbol]?.quote ?? inst.latestQuote;
            const price = q ? q.markPrice || quoteMidPrice(q.bidPrice, q.askPrice) : null;
            const chg = q?.priceChangePercent24h ?? null;
            return (
              <button
                key={inst.id}
                type="button"
                onClick={() => handleOpenMarket(inst.symbol)}
                className="group flex cursor-pointer flex-col gap-1.5 rounded-xl border border-[#202636] bg-[#131722] p-4 text-left transition hover:border-[#2962ff]/60 hover:bg-[#171c2b]"
              >
                <div className="flex items-center justify-between">
                  <span className="font-mono text-xs font-bold text-white group-hover:text-[#7aa2ff]">
                    {inst.symbol}
                  </span>
                  <Radio className="h-3 w-3 text-emerald-400/80" />
                </div>
                <div className="font-mono text-lg font-semibold text-white tabular-nums">
                  {formatPrice(price, inst.tickSize)}
                </div>
                <div className="flex items-center justify-between font-mono text-[11px] tabular-nums">
                  <span className="text-[#686d78]">24h</span>
                  <span
                    className={
                      chg === null
                        ? 'text-[#686d78]'
                        : chg >= 0
                          ? 'text-[#089981]'
                          : 'text-[#f23645]'
                    }
                  >
                    {chg === null ? '—' : `${chg >= 0 ? '+' : ''}${chg.toFixed(2)}%`}
                  </span>
                </div>
              </button>
            );
          })}
        </div>
      </section>

      {/* Features Grid */}
      <section id="features" className="border-t border-[#1a1f2e] bg-[#0e121b] py-20">
        <div className="mx-auto max-w-6xl px-6">
          <div className="mb-12 text-center">
            <h2 className="text-2xl font-bold text-white sm:text-3xl">
              Built Like a Real Derivatives Exchange
            </h2>
            <p className="mt-2 text-sm text-[#868993]">
              Serious infrastructure for sharpening execution without risking real capital.
            </p>
          </div>

          <div className="grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-3">
            <FeatureCard
              icon={<Zap className="h-5 w-5 text-amber-400" />}
              title="1x–20x Cross-Margin Engine"
              description="Open Long and Short perpetual positions with PerpArena order matching, partial fills, atomic flips, 0.04% commission, and auto-liquidation."
            />
            <FeatureCard
              icon={<Radio className="h-5 w-5 text-rose-400" />}
              title="Live Feeds, Simulated Execution"
              description="Candles, mark prices, and 24h volumes stream live from Binance USD-M Futures; matching, slippage, partial fills, and liquidations run on our own engine."
            />
            <FeatureCard
              icon={<Users className="h-5 w-5 text-emerald-400" />}
              title="Live Friends Arena"
              description="Add friends by email and watch everyone's live equity, ROI%, and PnL move tick-by-tick over SignalR on a real-time leaderboard."
            />
            <FeatureCard
              icon={<Lock className="h-5 w-5 text-sky-400" />}
              title="100% Private Positions"
              description="Friends can never see which coins you trade, your leverage, entry prices, or orders — only aggregate performance metrics."
            />
            <FeatureCard
              icon={<LineChart className="h-5 w-5 text-[#6694ff]" />}
              title="Performance Analytics"
              description="Inspect your equity curve, win rate, profit factor, drawdown, and symbol breakdown — and tell disciplined friend skill from one-trade luck."
            />
            <FeatureCard
              icon={<ShieldCheck className="h-5 w-5 text-emerald-400" />}
              title="Pro Charting & ACID Ledger"
              description="New York (ET) default chart timezone, configurable indicators, persistent drawings, 3-bucket double-entry ledger, and a 5-invariant audit."
            />
          </div>
        </div>
      </section>

      {/* How It Works */}
      <section id="how-it-works" className="py-20">
        <div className="mx-auto max-w-5xl px-6">
          <div className="mb-12 text-center">
            <h2 className="text-2xl font-bold text-white sm:text-3xl">Start in Under 60 Seconds</h2>
          </div>

          <div className="grid grid-cols-1 gap-6 md:grid-cols-3">
            <StepCard
              step="01"
              title="Open Your Paper Account"
              description="Register with your email and receive $100,000.00 virtual USD immediately. Zero deposits, zero KYC."
            />
            <StepCard
              step="02"
              title="Trade 20 Live Contracts"
              description="Go Long or Short across BTC, ETH, SOL, BNB, XRP, and more with live order-book liquidity and partial closes."
            />
            <StepCard
              step="03"
              title="Challenge Your Friends"
              description="Send friend requests in the Arena and track live ROI% changes as the market moves without exposing your strategy."
            />
          </div>
        </div>
      </section>

      {/* Bottom CTA */}
      <section className="border-t border-[#1a1f2e] bg-[#0e121b] py-16">
        <div className="mx-auto max-w-3xl px-6 text-center">
          <h2 className="text-2xl font-bold text-white sm:text-3xl">
            Ready to test your edge risk-free?
          </h2>
          <p className="mt-3 text-sm text-[#868993]">
            Jump straight into the live terminal or invite a friend to start competing right now.
          </p>
          <div className="mt-7 flex flex-wrap justify-center gap-3">
            <Link
              to="/terminal"
              className="inline-flex items-center gap-2 rounded-lg bg-[#2962ff] px-6 py-3 text-sm font-semibold text-white transition hover:bg-[#1e53e5]"
            >
              Open Trading Terminal
              <ArrowRight className="h-4 w-4" />
            </Link>
            {!isAuthenticated && (
              <button
                type="button"
                onClick={() => openAuthModal('register')}
                className="cursor-pointer rounded-lg border border-[#2e3446] bg-[#131722] px-6 py-3 text-sm font-semibold text-[#d1d4dc] transition hover:text-white"
              >
                Create Free Account
              </button>
            )}
          </div>
        </div>
      </section>

      {/* Footer */}
      <footer className="border-t border-[#1a1f2e] bg-[#0b0e14] py-10">
        <div className="mx-auto max-w-6xl px-6">
          <div className="grid grid-cols-1 gap-8 md:grid-cols-3">
            <div className="space-y-3">
              <BrandLogo size="sm" />
              <p className="max-w-xs text-xs leading-relaxed text-[#686d78]">
                Educational paper trading simulator. No real capital is at risk.
              </p>
            </div>

            <div>
              <h4 className="mb-3 text-[11px] font-semibold tracking-wider text-[#a5aab5] uppercase">
                Platform
              </h4>
              <ul className="space-y-2 text-xs text-[#868993]">
                <li>
                  <Link to="/terminal" className="transition hover:text-white">
                    Trading Terminal
                  </Link>
                </li>
                <li>
                  <Link to="/compete" className="transition hover:text-white">
                    Friends Arena
                  </Link>
                </li>
                <li>
                  <Link to="/analytics" className="transition hover:text-white">
                    Performance Analytics
                  </Link>
                </li>
              </ul>
            </div>

            <div>
              <h4 className="mb-3 text-[11px] font-semibold tracking-wider text-[#a5aab5] uppercase">
                Architecture
              </h4>
              <ul className="space-y-2 text-xs text-[#868993]">
                <li>
                  <span className="text-[#a5aab5]">Market Feeds:</span> Binance USD-M Futures
                </li>
                <li>
                  <span className="text-[#a5aab5]">Matching &amp; Risk:</span> PerpArena Engine (0.04% fee)
                </li>
              </ul>
            </div>
          </div>

          <div className="mt-8 flex flex-col items-center justify-between gap-2 border-t border-[#1a1f2e] pt-5 text-xs text-[#686d78] sm:flex-row">
            <span>
              © 2026 PerpArena · Built by{' '}
              <a
                href="https://github.com/tarikthedev"
                target="_blank"
                rel="noopener noreferrer"
                className="font-medium text-[#a5aab5] underline decoration-[#3d4354] underline-offset-2 transition hover:text-white hover:decoration-white"
              >
                Tarık Kocaçiftçi
              </a>
            </span>
            <span className="text-[#868993]">Your Market. Your Competition.</span>
          </div>
        </div>
      </footer>
    </div>
  );
}

function FeatureCard({
  icon,
  title,
  description,
}: {
  icon: React.ReactNode;
  title: string;
  description: string;
}) {
  return (
    <div className="rounded-xl border border-[#202636] bg-[#131722] p-5 transition hover:border-[#2e3446]">
      <div className="mb-3 flex h-9 w-9 items-center justify-center rounded-lg bg-[#1e222d]">
        {icon}
      </div>
      <h3 className="text-sm font-semibold text-white">{title}</h3>
      <p className="mt-1.5 text-xs leading-relaxed text-[#868993]">{description}</p>
    </div>
  );
}

function StepCard({
  step,
  title,
  description,
}: {
  step: string;
  title: string;
  description: string;
}) {
  return (
    <div className="rounded-xl border border-[#202636] bg-[#131722] p-6">
      <span className="font-mono text-xs font-bold text-[#6694ff]">{step}</span>
      <h3 className="mt-2 text-base font-semibold text-white">{title}</h3>
      <p className="mt-2 text-xs leading-relaxed text-[#868993]">{description}</p>
    </div>
  );
}
