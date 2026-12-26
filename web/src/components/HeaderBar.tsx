import { BarChart3, LogOut, ShieldCheck, Trophy, User, Users, Wifi, WifiOff } from 'lucide-react';
import { Link } from 'react-router-dom';
import { useAuth } from '../context/AuthContext';
import { useTrading } from '../context/TradingContext';
import { formatCurrency } from '../lib/format';
import type { HubConnectionStatus } from '../types/api';
import { BrandLogo } from './BrandLogo';

function StatusPill({ label, status }: { label: string; status: HubConnectionStatus }) {
  const styles =
    status === 'connected'
      ? 'border-emerald-500/30 bg-emerald-500/10 text-emerald-400'
      : status === 'connecting' || status === 'reconnecting'
        ? 'border-amber-500/30 bg-amber-500/10 text-amber-300'
        : 'border-rose-500/30 bg-rose-500/10 text-rose-400';

  const dot =
    status === 'connected'
      ? 'bg-emerald-400 animate-pulse'
      : status === 'connecting' || status === 'reconnecting'
        ? 'bg-amber-400 animate-pulse'
        : 'bg-rose-400';

  return (
    <span
      className={`inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 text-[11px] font-medium ${styles}`}
      title={`${label} SignalR status: ${status}`}
    >
      <span className={`h-1.5 w-1.5 rounded-full ${dot}`} />
      {status === 'connected' ? <Wifi className="h-3 w-3" /> : <WifiOff className="h-3 w-3" />}
      <span>{label}</span>
    </span>
  );
}

export function HeaderBar() {
  const { isAuthenticated, isDemoUser, user, logout, openAuthModal } = useAuth();
  const {
    marketStatus,
    tradingStatus,
    portfolio,
    friendRequests,
    setFriendsDrawerOpen,
    setReconciliationModalOpen,
    fetchReconciliation,
  } = useTrading();

  const pendingCount = friendRequests.incoming.length;

  const handleOpenAudit = () => {
    setReconciliationModalOpen(true);
    void fetchReconciliation();
  };

  const unrealized = portfolio?.totalUnrealizedPnl ?? 0;
  const marginRatio = portfolio?.marginRatioPercent ?? 0;

  return (
    <header className="flex h-14 shrink-0 items-center justify-between border-b border-[#242936] bg-[#131722] px-4">
      <div className="flex items-center gap-5">
        <Link to="/" className="transition hover:opacity-90">
          <BrandLogo />
        </Link>

        {isAuthenticated && portfolio && (
          <div className="hidden items-center gap-4 border-l border-[#242936] pl-5 xl:flex">
            <KpiItem
              label="Equity"
              value={formatCurrency(portfolio.totalEquity)}
              valueClass="text-white"
            />
            <KpiItem
              label="Available"
              value={formatCurrency(portfolio.availableBalance)}
              valueClass="text-[#d1d4dc]"
            />
            <KpiItem
              label="Pos. Margin"
              value={formatCurrency(portfolio.positionMargin)}
              valueClass={portfolio.positionMargin > 0 ? 'text-sky-300' : 'text-[#868993]'}
            />
            <KpiItem
              label="Unrealized PnL"
              value={formatCurrency(unrealized, { signed: true })}
              valueClass={
                unrealized > 0 ? 'text-[#089981]' : unrealized < 0 ? 'text-[#f23645]' : 'text-[#868993]'
              }
            />
            <KpiItem
              label="Margin Ratio"
              value={`${marginRatio.toFixed(2)}%`}
              valueClass={
                marginRatio >= 80
                  ? 'text-[#f23645]'
                  : marginRatio >= 50
                    ? 'text-amber-300'
                    : 'text-[#089981]'
              }
            />
          </div>
        )}
      </div>

      <div className="flex items-center gap-2.5">
        <div className="hidden items-center gap-1.5 sm:flex">
          <StatusPill label="Futures" status={marketStatus} />
          {isAuthenticated && <StatusPill label="Account" status={tradingStatus} />}
        </div>

        {isAuthenticated && (
          <>
            <button
              type="button"
              onClick={() => setFriendsDrawerOpen(true)}
              className="relative inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-[#2e3446] bg-[#1e222d] px-2.5 py-1.5 text-xs font-medium text-[#d1d4dc] transition hover:border-amber-500/50 hover:text-white"
              title="Live Friends PnL Leaderboard"
            >
              <Users className="h-3.5 w-3.5 text-amber-400" />
              <span className="hidden md:inline">Friends</span>
              {pendingCount > 0 && (
                <span className="absolute -top-1 -right-1 flex h-4 min-w-4 items-center justify-center rounded-full bg-amber-500 px-1 font-mono text-[9px] font-bold text-[#0b0e14]">
                  {pendingCount}
                </span>
              )}
            </button>
            <button
              type="button"
              onClick={handleOpenAudit}
              className="inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-[#2e3446] bg-[#1e222d] px-2.5 py-1.5 text-xs font-medium text-[#d1d4dc] transition hover:border-[#2962ff]/60 hover:text-white"
              title="Verify all 5 cross-margin ledger & position invariants"
            >
              <ShieldCheck className="h-3.5 w-3.5 text-emerald-400" />
              <span className="hidden md:inline">Audit</span>
            </button>
          </>
        )}

        <Link
          to="/analytics"
          className="inline-flex items-center gap-1 rounded-md border border-[#2e3446] bg-[#1e222d] px-2.5 py-1.5 text-xs font-medium text-sky-300 transition hover:border-sky-500/50"
          title="Performance Analytics"
        >
          <BarChart3 className="h-3.5 w-3.5" />
          <span className="hidden md:inline">Analytics</span>
        </Link>

        <Link
          to="/compete"
          className="inline-flex items-center gap-1 rounded-md border border-[#2e3446] bg-[#1e222d] px-2.5 py-1.5 text-xs font-medium text-amber-300 transition hover:border-amber-500/50"
          title="Open Friends Arena"
        >
          <Trophy className="h-3.5 w-3.5" />
          <span className="hidden md:inline">Arena</span>
        </Link>

        {isAuthenticated && user ? (
          <div className="flex items-center gap-2 border-l border-[#242936] pl-2.5">
            <div className="hidden items-center gap-1.5 rounded-md bg-[#1e222d] px-2.5 py-1.5 text-xs text-[#d1d4dc] md:flex">
              {isDemoUser && (
                <span className="rounded border border-amber-500/40 bg-amber-500/15 px-1.5 py-0.25 text-[9px] font-bold tracking-wider text-amber-300 uppercase">
                  Demo
                </span>
              )}
              <User className="h-3.5 w-3.5 text-[#868993]" />
              <span className="max-w-[160px] truncate font-medium">
                {isDemoUser ? 'Demo Sandbox' : user.email}
              </span>
            </div>
            <button
              type="button"
              onClick={() => void logout()}
              className="inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-[#2e3446] px-2.5 py-1.5 text-xs font-medium text-[#868993] transition hover:border-rose-500/40 hover:bg-rose-500/10 hover:text-rose-300"
              title="Sign Out"
            >
              <LogOut className="h-3.5 w-3.5" />
              <span className="hidden sm:inline">Sign Out</span>
            </button>
          </div>
        ) : (
          <div className="flex items-center gap-2 border-l border-[#242936] pl-2.5">
            <button
              type="button"
              onClick={() => openAuthModal('login')}
              className="cursor-pointer rounded-md border border-[#2e3446] bg-[#1e222d] px-3 py-1.5 text-xs font-medium text-[#d1d4dc] transition hover:border-[#3d4354] hover:text-white"
            >
              Sign In
            </button>
            <button
              type="button"
              onClick={() => openAuthModal('register')}
              className="cursor-pointer rounded-md bg-[#2962ff] px-3 py-1.5 text-xs font-semibold text-white transition hover:bg-[#1e53e5]"
            >
              Open Paper Account
            </button>
          </div>
        )}
      </div>
    </header>
  );
}

function KpiItem({ label, value, valueClass }: { label: string; value: string; valueClass: string }) {
  return (
    <div className="flex flex-col leading-tight">
      <span className="text-[10px] font-medium tracking-wide text-[#868993] uppercase">{label}</span>
      <span className={`font-mono text-[13px] font-semibold tabular-nums ${valueClass}`}>
        {value}
      </span>
    </div>
  );
}
