import {
  AlertTriangle,
  ArrowDown,
  ArrowLeft,
  ArrowUp,
  BarChart3,
  Flame,
  Lock,
  Play,
  RefreshCw,
  ShieldCheck,
  TrendingDown,
  TrendingUp,
  Trophy,
  Users,
} from 'lucide-react';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { BrandLogo } from '../components/BrandLogo';
import { EquityCurveChart, EquitySparkline } from '../components/EquityCurveChart';
import { useAuth } from '../context/AuthContext';
import { api, ApiError } from '../lib/apiClient';
import {
  formatCurrency,
  formatDateTime,
  formatPercent,
  formatPrice,
  formatQuantity,
} from '../lib/format';
import type { MyAnalyticsResponse, PerformanceAnalyticsDto } from '../types/api';

type AnalyticsTab = 'me' | 'friends';
type SortKey =
  | 'rank'
  | 'returnPercent'
  | 'consistencyScore'
  | 'closedTradesCount'
  | 'winRatePercent'
  | 'profitFactor'
  | 'topTradeSharePercent'
  | 'maxDrawdownPercent'
  | 'totalFeesPaid';

function styleBadgeClasses(style: string): string {
  switch (style) {
    case 'Consistent Trader':
      return 'border-emerald-500/40 bg-emerald-500/15 text-emerald-300';
    case 'Disciplined Grinder':
      return 'border-sky-500/40 bg-sky-500/15 text-sky-300';
    case 'Single-Trade Spike':
      return 'border-amber-500/40 bg-amber-500/15 text-amber-300';
    case 'High-Risk Gambler':
    case 'Liquidation-Prone':
      return 'border-rose-500/40 bg-rose-500/15 text-rose-300';
    case 'Early Sample':
      return 'border-indigo-500/35 bg-indigo-500/15 text-indigo-300';
    case 'Developing':
      return 'border-zinc-500/35 bg-zinc-500/15 text-zinc-300';
    default:
      return 'border-[#2e3446] bg-[#1e222d] text-[#868993]';
  }
}

function TraderStylePill({ style }: { style: string }) {
  return (
    <span
      className={`inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-[10px] font-semibold whitespace-nowrap ${styleBadgeClasses(style)}`}
    >
      {style === 'Single-Trade Spike' && <AlertTriangle className="h-3 w-3" />}
      {(style === 'High-Risk Gambler' || style === 'Liquidation-Prone') && (
        <Flame className="h-3 w-3" />
      )}
      {style === 'Consistent Trader' && <ShieldCheck className="h-3 w-3" />}
      {style}
    </span>
  );
}

function ScoreBar({ score }: { score: number }) {
  const color = score >= 70 ? 'bg-[#089981]' : score >= 45 ? 'bg-amber-400' : 'bg-[#f23645]';
  return (
    <div className="flex items-center gap-2">
      <div className="h-1.5 w-16 overflow-hidden rounded-full bg-[#1e222d]">
        <div className={`h-full rounded-full ${color}`} style={{ width: `${Math.min(100, Math.max(0, score))}%` }} />
      </div>
      <span className="font-mono text-xs font-semibold text-white tabular-nums">{score}</span>
    </div>
  );
}

export function AnalyticsPage() {
  const { isAuthenticated, openAuthModal, loginDemo } = useAuth();
  const [searchParams, setSearchParams] = useSearchParams();
  const compareParam = searchParams.get('compare');
  const [demoLoading, setDemoLoading] = useState(false);

  const handleTryDemo = async () => {
    setDemoLoading(true);
    try {
      await loginDemo();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Unable to start demo session.');
    } finally {
      setDemoLoading(false);
    }
  };

  const [tab, setTab] = useState<AnalyticsTab>(compareParam ? 'friends' : 'me');
  const [myData, setMyData] = useState<MyAnalyticsResponse | null>(null);
  const [friendsData, setFriendsData] = useState<PerformanceAnalyticsDto[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [selectedFriendId, setSelectedFriendId] = useState<string | null>(compareParam);
  const [myOverlayFriendId, setMyOverlayFriendId] = useState<string>('');
  const [sortKey, setSortKey] = useState<SortKey>('rank');
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>('asc');

  const loadAnalytics = useCallback(async () => {
    if (!isAuthenticated) return;
    setLoading(true);
    setError(null);
    try {
      const [mine, friends] = await Promise.all([
        api.portfolio.getAnalytics(),
        api.social.getAnalytics(),
      ]);
      setMyData(mine);
      setFriendsData(friends);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load performance analytics.');
    } finally {
      setLoading(false);
    }
  }, [isAuthenticated]);

  useEffect(() => {
    void loadAnalytics();
  }, [loadAnalytics]);

  useEffect(() => {
    if (compareParam) {
      setTab('friends');
      setSelectedFriendId(compareParam);
    }
  }, [compareParam]);

  const otherFriends = useMemo(
    () => friendsData.filter((f) => !f.isCurrentUser),
    [friendsData],
  );

  const meInFriends = useMemo(
    () => friendsData.find((f) => f.isCurrentUser) ?? myData?.overview ?? null,
    [friendsData, myData],
  );

  const selectedFriend = useMemo(() => {
    if (!selectedFriendId) return otherFriends[0] ?? null;
    return otherFriends.find((f) => f.userId === selectedFriendId) ?? otherFriends[0] ?? null;
  }, [selectedFriendId, otherFriends]);

  const myOverlayFriend = useMemo(
    () => (myOverlayFriendId ? otherFriends.find((f) => f.userId === myOverlayFriendId) ?? null : null),
    [myOverlayFriendId, otherFriends],
  );

  const sortedFriends = useMemo(() => {
    const dir = sortDir === 'asc' ? 1 : -1;
    return [...friendsData].sort((a, b) => {
      const av =
        sortKey === 'profitFactor'
          ? (a.profitFactor ?? (a.winningTrades > 0 ? 9999 : -1))
          : a[sortKey];
      const bv =
        sortKey === 'profitFactor'
          ? (b.profitFactor ?? (b.winningTrades > 0 ? 9999 : -1))
          : b[sortKey];
      if (av === bv) return a.rank - b.rank;
      return av > bv ? dir : -dir;
    });
  }, [friendsData, sortKey, sortDir]);

  const toggleSort = (key: SortKey) => {
    if (sortKey === key) {
      setSortDir((prev) => (prev === 'asc' ? 'desc' : 'asc'));
    } else {
      setSortKey(key);
      setSortDir(key === 'rank' || key === 'maxDrawdownPercent' || key === 'topTradeSharePercent' ? 'asc' : 'desc');
    }
  };

  const handleSelectCompareFriend = (userId: string) => {
    setSelectedFriendId(userId);
    setSearchParams({ compare: userId }, { replace: true });
  };

  const formatPf = (v: number | null, wins: number) => {
    if (v !== null) return v.toFixed(2);
    return wins > 0 ? '∞' : '—';
  };

  return (
    <div className="min-h-screen bg-[#0b0e14] text-[#d1d4dc]">
      {/* Header */}
      <header className="border-b border-[#242936] bg-[#131722]">
        <div className="mx-auto flex h-14 max-w-7xl items-center justify-between gap-3 px-5">
          <div className="flex items-center gap-4">
            <Link to="/" className="transition hover:opacity-90">
              <BrandLogo size="sm" showBadge={false} />
            </Link>
            <div className="hidden h-5 w-px bg-[#242936] sm:block" />
            <div className="hidden items-center gap-1.5 text-xs font-semibold text-sky-300 sm:flex">
              <BarChart3 className="h-4 w-4" />
              <span>Performance Analytics</span>
            </div>
          </div>

          <div className="flex items-center gap-2">
            {isAuthenticated && (
              <button
                type="button"
                disabled={loading}
                onClick={() => void loadAnalytics()}
                className="inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-[#2e3446] bg-[#1e222d] px-2.5 py-1.5 text-xs font-medium text-[#d1d4dc] transition hover:text-white disabled:opacity-50"
              >
                <RefreshCw className={`h-3.5 w-3.5 ${loading ? 'animate-spin' : ''}`} />
                <span className="hidden sm:inline">Refresh</span>
              </button>
            )}
            <Link
              to="/compete"
              className="inline-flex items-center gap-1.5 rounded-md border border-[#2e3446] bg-[#1e222d] px-3 py-1.5 text-xs font-medium text-amber-300 transition hover:border-amber-500/50"
            >
              <Trophy className="h-3.5 w-3.5" />
              <span className="hidden sm:inline">Arena</span>
            </Link>
            <Link
              to="/terminal"
              className="inline-flex items-center gap-1.5 rounded-md border border-[#2e3446] bg-[#1e222d] px-3 py-1.5 text-xs font-medium text-white transition hover:border-[#2962ff]/60"
            >
              <ArrowLeft className="h-3.5 w-3.5" />
              Terminal
            </Link>
          </div>
        </div>
      </header>

      <main className="mx-auto max-w-7xl px-5 py-7">
        {!isAuthenticated ? (
          <div className="mx-auto max-w-md rounded-xl border border-[#242936] bg-[#131722] p-8 text-center">
            <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-[#1e222d]">
              <Lock className="h-5 w-5 text-[#6694ff]" />
            </div>
            <h1 className="text-lg font-bold text-white">Performance Analytics</h1>
            <p className="mt-2 text-xs leading-relaxed text-[#868993]">
              Sign in to inspect your equity curve, win rate, profit factor, drawdown, and trade
              execution history — and compare your consistency with accepted friends without
              exposing open positions.
            </p>
            <div className="mt-6 flex flex-col gap-2.5">
              <button
                type="button"
                disabled={demoLoading}
                onClick={() => void handleTryDemo()}
                className="flex w-full cursor-pointer items-center justify-center gap-2 rounded-md border border-emerald-500/40 bg-emerald-500/15 px-4 py-2.5 text-xs font-semibold text-emerald-300 transition hover:bg-emerald-500/25 disabled:opacity-60"
              >
                <Play className="h-3.5 w-3.5 fill-current" />
                {demoLoading ? 'Loading Demo Analytics…' : 'Try Demo Account'}
              </button>
              <div className="flex justify-center gap-2.5">
                <button
                  type="button"
                  onClick={() => openAuthModal('login')}
                  className="flex-1 cursor-pointer rounded-md border border-[#2e3446] bg-[#1e222d] px-4 py-2 text-xs font-medium text-white"
                >
                  Sign In
                </button>
                <button
                  type="button"
                  onClick={() => openAuthModal('register')}
                  className="flex-1 cursor-pointer rounded-md bg-[#2962ff] px-4 py-2 text-xs font-semibold text-white hover:bg-[#1e53e5]"
                >
                  Create Account
                </button>
              </div>
            </div>
          </div>
        ) : (
          <div className="space-y-6">
            {/* Top Tabs */}
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="inline-flex rounded-lg border border-[#242936] bg-[#131722] p-1">
                <button
                  type="button"
                  onClick={() => setTab('me')}
                  className={`inline-flex cursor-pointer items-center gap-1.5 rounded-md px-4 py-1.5 text-xs font-semibold transition ${
                    tab === 'me'
                      ? 'bg-[#2962ff] text-white'
                      : 'text-[#868993] hover:text-white'
                  }`}
                >
                  <BarChart3 className="h-3.5 w-3.5" />
                  My Performance
                </button>
                <button
                  type="button"
                  onClick={() => setTab('friends')}
                  className={`inline-flex cursor-pointer items-center gap-1.5 rounded-md px-4 py-1.5 text-xs font-semibold transition ${
                    tab === 'friends'
                      ? 'bg-[#2962ff] text-white'
                      : 'text-[#868993] hover:text-white'
                  }`}
                >
                  <Users className="h-3.5 w-3.5" />
                  Friends Analytics ({otherFriends.length})
                </button>
              </div>

              {tab === 'me' && otherFriends.length > 0 && (
                <div className="flex items-center gap-2 text-xs">
                  <label className="text-[#868993]">Overlay friend:</label>
                  <select
                    value={myOverlayFriendId}
                    onChange={(e) => setMyOverlayFriendId(e.target.value)}
                    className="rounded-md border border-[#2e3446] bg-[#131722] px-2.5 py-1.5 text-xs text-white outline-none focus:border-[#2962ff]"
                  >
                    <option value="">None (My Curve Only)</option>
                    {otherFriends.map((f) => (
                      <option key={f.userId} value={f.userId}>
                        {f.handle} ({formatPercent(f.returnPercent)})
                      </option>
                    ))}
                  </select>
                </div>
              )}
            </div>

            {error && (
              <div className="rounded-lg border border-rose-500/35 bg-rose-500/10 p-3 text-xs text-rose-300">
                {error}
              </div>
            )}

            {loading && !myData ? (
              <div className="rounded-xl border border-[#242936] bg-[#131722] p-12 text-center text-xs text-[#868993]">
                Computing performance analytics…
              </div>
            ) : tab === 'me' && myData ? (
              <>
                {/* Verdict Strip */}
                <section className="flex flex-wrap items-center justify-between gap-4 rounded-xl border border-[#242936] bg-[#131722] px-5 py-4">
                  <div className="flex flex-wrap items-center gap-4">
                    <div>
                      <span className="block text-[10px] font-medium tracking-wider text-[#868993] uppercase">
                        Trading Profile
                      </span>
                      <div className="mt-1">
                        <TraderStylePill style={myData.overview.traderStyle} />
                      </div>
                    </div>
                    <div className="h-8 w-px bg-[#242936]" />
                    <div>
                      <span className="block text-[10px] font-medium tracking-wider text-[#868993] uppercase">
                        Consistency Score
                      </span>
                      <div className="mt-1.5">
                        <ScoreBar score={myData.overview.consistencyScore} />
                      </div>
                    </div>
                    <div className="h-8 w-px bg-[#242936]" />
                    <MiniStat
                      label="Top Trade Reliance"
                      value={`${myData.overview.topTradeSharePercent.toFixed(1)}%`}
                      valueClass={
                        myData.overview.topTradeSharePercent >= 70
                          ? 'text-amber-300'
                          : 'text-white'
                      }
                    />
                    <MiniStat
                      label="Win / Loss Streak"
                      value={`${myData.overview.maxWinStreak}W / ${myData.overview.maxLossStreak}L`}
                    />
                    <MiniStat
                      label="Liquidations"
                      value={String(myData.overview.liquidationCount)}
                      valueClass={
                        myData.overview.liquidationCount > 0 ? 'text-[#f23645]' : 'text-[#089981]'
                      }
                    />
                    <MiniStat
                      label="Closed Trades"
                      value={String(myData.overview.closedTradesCount)}
                    />
                  </div>
                </section>

                {/* 6 KPI Cards */}
                <section className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-6">
                  <KpiCard
                    label="Total Equity"
                    value={formatCurrency(myData.overview.totalEquity)}
                    sub={`${formatPercent(myData.overview.returnPercent)} ROI`}
                    subClass={myData.overview.returnPercent >= 0 ? 'text-[#089981]' : 'text-[#f23645]'}
                  />
                  <KpiCard
                    label="Realized / Unrealized"
                    value={formatCurrency(myData.overview.realizedPnl, { signed: true })}
                    valueClass={myData.overview.realizedPnl >= 0 ? 'text-[#089981]' : 'text-[#f23645]'}
                    sub={`uPnL ${formatCurrency(myData.overview.unrealizedPnl, { signed: true })}`}
                    subClass={myData.overview.unrealizedPnl >= 0 ? 'text-[#089981]' : 'text-[#f23645]'}
                  />
                  <KpiCard
                    label="Win Rate"
                    value={`${myData.overview.winRatePercent.toFixed(1)}%`}
                    sub={`${myData.overview.winningTrades}W · ${myData.overview.losingTrades}L · ${myData.overview.breakevenTrades}BE`}
                  />
                  <KpiCard
                    label="Profit Factor"
                    value={formatPf(myData.overview.profitFactor, myData.overview.winningTrades)}
                    sub={`Payoff ${formatPf(myData.overview.payoffRatio, myData.overview.winningTrades)} · Exp ${formatCurrency(myData.overview.expectancy, { signed: true })}`}
                  />
                  <KpiCard
                    label="Max Drawdown"
                    value={`-${myData.overview.maxDrawdownPercent.toFixed(2)}%`}
                    valueClass={
                      myData.overview.maxDrawdownPercent >= 20
                        ? 'text-[#f23645]'
                        : myData.overview.maxDrawdownPercent >= 10
                          ? 'text-amber-300'
                          : 'text-white'
                    }
                    sub={`Best ${formatCurrency(myData.overview.bestTradePnl, { signed: true })}`}
                  />
                  <KpiCard
                    label="Volume & Fees"
                    value={formatCurrency(myData.overview.totalVolume)}
                    sub={`Fees ${formatCurrency(myData.overview.totalFeesPaid)} (0.04%)`}
                  />
                </section>

                {/* Equity Curve */}
                <EquityCurveChart
                  primaryLabel="You"
                  points={myData.overview.equityCurve}
                  initialBalance={myData.overview.initialBalance}
                  compareSeries={
                    myOverlayFriend
                      ? { label: myOverlayFriend.handle, points: myOverlayFriend.equityCurve }
                      : null
                  }
                />

                {/* Long vs Short */}
                <section className="grid grid-cols-1 gap-4 md:grid-cols-2">
                  <DirectionalCard stats={myData.longStats} icon={<TrendingUp className="h-4 w-4 text-[#089981]" />} />
                  <DirectionalCard stats={myData.shortStats} icon={<TrendingDown className="h-4 w-4 text-[#f23645]" />} />
                </section>

                {/* Symbol Breakdown */}
                <section className="overflow-hidden rounded-xl border border-[#242936] bg-[#131722]">
                  <div className="border-b border-[#242936] px-5 py-3">
                    <h2 className="text-sm font-semibold text-white">Symbol Breakdown (Private)</h2>
                    <p className="text-[11px] text-[#868993]">
                      Visible only to you. Friends never see which markets you trade.
                    </p>
                  </div>
                  <div className="overflow-x-auto">
                    <table className="w-full min-w-[620px] text-left text-xs">
                      <thead className="bg-[#161a26] text-[10px] tracking-wider text-[#868993] uppercase">
                        <tr>
                          <th className="px-5 py-2.5 font-medium">Symbol</th>
                          <th className="px-3 py-2.5 text-right font-medium">Executions</th>
                          <th className="px-3 py-2.5 text-right font-medium">Closed</th>
                          <th className="px-3 py-2.5 text-right font-medium">Win Rate</th>
                          <th className="px-3 py-2.5 text-right font-medium">Volume</th>
                          <th className="px-3 py-2.5 text-right font-medium">Fees Paid</th>
                          <th className="px-5 py-2.5 text-right font-medium">Net Realized PnL</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-[#1e222d] font-mono tabular-nums">
                        {myData.symbolBreakdown.length === 0 ? (
                          <tr>
                            <td colSpan={7} className="px-5 py-6 text-center font-sans text-xs text-[#686d78]">
                              No trades executed yet.
                            </td>
                          </tr>
                        ) : (
                          myData.symbolBreakdown.map((sym) => (
                            <tr key={sym.symbol} className="hover:bg-[#1a1f2b]">
                              <td className="px-5 py-2.5 font-bold text-white">{sym.symbol}</td>
                              <td className="px-3 py-2.5 text-right text-[#d1d4dc]">{sym.totalExecutions}</td>
                              <td className="px-3 py-2.5 text-right text-[#d1d4dc]">{sym.closedTrades}</td>
                              <td className="px-3 py-2.5 text-right text-[#d1d4dc]">
                                {sym.closedTrades > 0 ? `${sym.winRatePercent.toFixed(1)}%` : '—'}
                              </td>
                              <td className="px-3 py-2.5 text-right text-[#d1d4dc]">{formatCurrency(sym.volume)}</td>
                              <td className="px-3 py-2.5 text-right text-amber-300/90">{formatCurrency(sym.feesPaid)}</td>
                              <td
                                className={`px-5 py-2.5 text-right font-semibold ${
                                  sym.netRealizedPnl > 0
                                    ? 'text-[#089981]'
                                    : sym.netRealizedPnl < 0
                                      ? 'text-[#f23645]'
                                      : 'text-[#868993]'
                                }`}
                              >
                                {formatCurrency(sym.netRealizedPnl, { signed: true })}
                              </td>
                            </tr>
                          ))
                        )}
                      </tbody>
                    </table>
                  </div>
                </section>

                {/* Recent Trades */}
                <section className="overflow-hidden rounded-xl border border-[#242936] bg-[#131722]">
                  <div className="border-b border-[#242936] px-5 py-3">
                    <h2 className="text-sm font-semibold text-white">Recent Executions (Last 50)</h2>
                  </div>
                  <div className="overflow-x-auto">
                    <table className="w-full min-w-[760px] text-left text-xs">
                      <thead className="bg-[#161a26] text-[10px] tracking-wider text-[#868993] uppercase">
                        <tr>
                          <th className="px-5 py-2.5 font-medium">Time</th>
                          <th className="px-3 py-2.5 font-medium">Symbol</th>
                          <th className="px-3 py-2.5 font-medium">Side</th>
                          <th className="px-3 py-2.5 text-right font-medium">Price</th>
                          <th className="px-3 py-2.5 text-right font-medium">Qty</th>
                          <th className="px-3 py-2.5 text-right font-medium">Gross</th>
                          <th className="px-3 py-2.5 text-right font-medium">Fee</th>
                          <th className="px-5 py-2.5 text-right font-medium">Realized PnL</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-[#1e222d] font-mono tabular-nums">
                        {myData.recentTrades.length === 0 ? (
                          <tr>
                            <td colSpan={8} className="px-5 py-6 text-center font-sans text-xs text-[#686d78]">
                              No executions yet.
                            </td>
                          </tr>
                        ) : (
                          myData.recentTrades.map((t) => (
                            <tr key={t.id} className="hover:bg-[#1a1f2b]">
                              <td className="px-5 py-2 text-[#868993]">{formatDateTime(t.executedAt)}</td>
                              <td className="px-3 py-2 font-bold text-white">
                                <span className="inline-flex items-center gap-1.5">
                                  {t.symbol}
                                  {t.isLiquidation && (
                                    <span className="rounded bg-rose-500/20 px-1 py-0.5 font-sans text-[9px] font-semibold text-rose-300 uppercase">
                                      Liq
                                    </span>
                                  )}
                                </span>
                              </td>
                              <td
                                className={`px-3 py-2 font-sans font-semibold ${
                                  t.side === 'Buy' ? 'text-[#089981]' : 'text-[#f23645]'
                                }`}
                              >
                                {t.side}
                              </td>
                              <td className="px-3 py-2 text-right text-white">
                                {formatPrice(t.executionPrice, 0.01)}
                              </td>
                              <td className="px-3 py-2 text-right text-[#d1d4dc]">
                                {formatQuantity(t.quantity, 0.001)}
                              </td>
                              <td className="px-3 py-2 text-right text-[#a5aab5]">
                                {formatCurrency(t.grossAmount)}
                              </td>
                              <td className="px-3 py-2 text-right text-amber-300/90">
                                {formatCurrency(t.feeAmount)}
                              </td>
                              <td
                                className={`px-5 py-2 text-right font-semibold ${
                                  t.realizedPnl > 0
                                    ? 'text-[#089981]'
                                    : t.realizedPnl < 0
                                      ? 'text-[#f23645]'
                                      : 'text-[#868993]'
                                }`}
                              >
                                {formatCurrency(t.realizedPnl, { signed: true })}
                              </td>
                            </tr>
                          ))
                        )}
                      </tbody>
                    </table>
                  </div>
                </section>
              </>
            ) : tab === 'friends' ? (
              <>
                <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-emerald-500/25 bg-emerald-500/5 px-4 py-2.5 text-xs text-[#c7cbd4]">
                  <div className="flex items-center gap-2">
                    <ShieldCheck className="h-4 w-4 shrink-0 text-emerald-400" />
                    <span>
                      <strong>Privacy-Safe Analytics:</strong> Spot one-trade luck vs consistent
                      edge using win rate, profit factor, top-trade reliance, drawdown, and
                      consistency score. Open positions, symbols, leverage, and orders are never exposed.
                    </span>
                  </div>
                  <Link to="/compete" className="font-semibold text-amber-300 hover:underline">
                    Manage Friends
                  </Link>
                </div>

                {/* Sortable Friends Table */}
                <section className="overflow-hidden rounded-xl border border-[#242936] bg-[#131722]">
                  <div className="overflow-x-auto">
                    <table className="w-full min-w-[980px] text-left text-xs">
                      <thead className="bg-[#161a26] text-[10px] tracking-wider text-[#868993] uppercase">
                        <tr>
                          <SortHeader label="Rank" sortKey="rank" activeKey={sortKey} dir={sortDir} onClick={toggleSort} className="pl-5" />
                          <th className="px-3 py-2.5 font-medium">Trader</th>
                          <th className="px-3 py-2.5 font-medium">Style</th>
                          <SortHeader label="Score" sortKey="consistencyScore" activeKey={sortKey} dir={sortDir} onClick={toggleSort} />
                          <SortHeader label="ROI %" sortKey="returnPercent" activeKey={sortKey} dir={sortDir} onClick={toggleSort} align="right" />
                          <SortHeader label="Closed" sortKey="closedTradesCount" activeKey={sortKey} dir={sortDir} onClick={toggleSort} align="right" />
                          <SortHeader label="Win Rate" sortKey="winRatePercent" activeKey={sortKey} dir={sortDir} onClick={toggleSort} align="right" />
                          <SortHeader label="PF" sortKey="profitFactor" activeKey={sortKey} dir={sortDir} onClick={toggleSort} align="right" />
                          <SortHeader label="Top Trade %" sortKey="topTradeSharePercent" activeKey={sortKey} dir={sortDir} onClick={toggleSort} align="right" />
                          <SortHeader label="Max DD" sortKey="maxDrawdownPercent" activeKey={sortKey} dir={sortDir} onClick={toggleSort} align="right" />
                          <SortHeader label="Fees" sortKey="totalFeesPaid" activeKey={sortKey} dir={sortDir} onClick={toggleSort} align="right" />
                          <th className="px-5 py-2.5 text-right font-medium">Curve</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-[#1e222d] font-mono tabular-nums">
                        {sortedFriends.map((row) => {
                          const isSelected = selectedFriend?.userId === row.userId;
                          const roiColor =
                            row.returnPercent > 0
                              ? 'text-[#089981]'
                              : row.returnPercent < 0
                                ? 'text-[#f23645]'
                                : 'text-[#868993]';
                          const topColor =
                            row.topTradeSharePercent >= 75
                              ? 'text-[#f23645] font-bold'
                              : row.topTradeSharePercent >= 65
                                ? 'text-amber-300 font-semibold'
                                : 'text-[#d1d4dc]';
                          return (
                            <tr
                              key={row.userId}
                              onClick={() => {
                                if (!row.isCurrentUser) handleSelectCompareFriend(row.userId);
                              }}
                              className={`transition ${
                                row.isCurrentUser
                                  ? 'bg-[#2962ff]/8'
                                  : isSelected
                                    ? 'cursor-pointer bg-amber-500/8'
                                    : 'cursor-pointer hover:bg-[#1a1f2b]'
                              }`}
                            >
                              <td className="px-5 py-3 font-bold text-white">#{row.rank}</td>
                              <td className="px-3 py-3 font-sans">
                                <div className="flex items-center gap-1.5">
                                  <span className="font-semibold text-white">{row.handle}</span>
                                  {row.isCurrentUser && (
                                    <span className="rounded bg-[#2962ff]/20 px-1.5 py-0.25 text-[9px] font-semibold text-[#7aa2ff] uppercase">
                                      You
                                    </span>
                                  )}
                                  {row.isInMarket && (
                                    <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" title="In Market" />
                                  )}
                                </div>
                              </td>
                              <td className="px-3 py-3 font-sans">
                                <TraderStylePill style={row.traderStyle} />
                              </td>
                              <td className="px-3 py-3">
                                <ScoreBar score={row.consistencyScore} />
                              </td>
                              <td className={`px-3 py-3 text-right font-semibold ${roiColor}`}>
                                {formatPercent(row.returnPercent)}
                              </td>
                              <td className="px-3 py-3 text-right text-[#d1d4dc]">
                                {row.closedTradesCount}
                              </td>
                              <td className="px-3 py-3 text-right text-[#d1d4dc]">
                                {row.closedTradesCount > 0 ? `${row.winRatePercent.toFixed(1)}%` : '—'}
                              </td>
                              <td className="px-3 py-3 text-right text-[#d1d4dc]">
                                {formatPf(row.profitFactor, row.winningTrades)}
                              </td>
                              <td className={`px-3 py-3 text-right ${topColor}`}>
                                {row.closedTradesCount > 0 ? `${row.topTradeSharePercent.toFixed(1)}%` : '—'}
                              </td>
                              <td className="px-3 py-3 text-right text-rose-300/90">
                                -{row.maxDrawdownPercent.toFixed(2)}%
                              </td>
                              <td className="px-3 py-3 text-right text-amber-300/90">
                                {formatCurrency(row.totalFeesPaid)}
                              </td>
                              <td className="px-5 py-2.5 text-right">
                                <div className="inline-block">
                                  <EquitySparkline points={row.equityCurve} />
                                </div>
                              </td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>
                </section>

                {/* Side-by-side comparison */}
                {otherFriends.length === 0 ? (
                  <div className="rounded-xl border border-dashed border-[#2e3446] bg-[#131722] p-8 text-center">
                    <Users className="mx-auto mb-2 h-6 w-6 text-[#686d78]" />
                    <p className="text-sm font-semibold text-white">No accepted friends yet</p>
                    <p className="mt-1 text-xs text-[#868993]">
                      Invite friends in the Arena to compare equity curves and spot single-trade
                      luck versus consistent execution.
                    </p>
                    <Link
                      to="/compete"
                      className="mt-4 inline-flex items-center gap-1.5 rounded-md bg-[#2962ff] px-4 py-2 text-xs font-semibold text-white hover:bg-[#1e53e5]"
                    >
                      <Trophy className="h-3.5 w-3.5" />
                      Go to Friends Arena
                    </Link>
                  </div>
                ) : (
                  meInFriends &&
                  selectedFriend && (
                    <section className="space-y-4">
                      <div className="flex flex-wrap items-center justify-between gap-2">
                        <h2 className="text-sm font-semibold text-white">
                          Head-to-Head Comparison: <span className="text-emerald-300">You</span> vs{' '}
                          <span className="text-amber-300">{selectedFriend.handle}</span>
                        </h2>
                        <TraderStylePill style={selectedFriend.traderStyle} />
                      </div>

                      <EquityCurveChart
                        primaryLabel="You"
                        points={meInFriends.equityCurve}
                        initialBalance={meInFriends.initialBalance}
                        compareSeries={{
                          label: selectedFriend.handle,
                          points: selectedFriend.equityCurve,
                        }}
                      />

                      <div className="overflow-hidden rounded-xl border border-[#242936] bg-[#131722]">
                        <table className="w-full text-left text-xs">
                          <thead className="bg-[#161a26] text-[10px] tracking-wider text-[#868993] uppercase">
                            <tr>
                              <th className="px-5 py-2.5 font-medium">Metric</th>
                              <th className="px-3 py-2.5 text-right font-medium text-emerald-300">You</th>
                              <th className="px-5 py-2.5 text-right font-medium text-amber-300">
                                {selectedFriend.handle}
                              </th>
                            </tr>
                          </thead>
                          <tbody className="divide-y divide-[#1e222d] font-mono tabular-nums">
                            <CompareRow label="ROI %" me={formatPercent(meInFriends.returnPercent)} friend={formatPercent(selectedFriend.returnPercent)} />
                            <CompareRow label="Total Equity" me={formatCurrency(meInFriends.totalEquity)} friend={formatCurrency(selectedFriend.totalEquity)} />
                            <CompareRow label="Consistency Score" me={`${meInFriends.consistencyScore} / 100`} friend={`${selectedFriend.consistencyScore} / 100`} />
                            <CompareRow label="Trader Style" me={meInFriends.traderStyle} friend={selectedFriend.traderStyle} sans />
                            <CompareRow label="Closed Trades" me={String(meInFriends.closedTradesCount)} friend={String(selectedFriend.closedTradesCount)} />
                            <CompareRow label="Win Rate" me={`${meInFriends.winRatePercent.toFixed(1)}%`} friend={`${selectedFriend.winRatePercent.toFixed(1)}%`} />
                            <CompareRow label="Profit Factor" me={formatPf(meInFriends.profitFactor, meInFriends.winningTrades)} friend={formatPf(selectedFriend.profitFactor, selectedFriend.winningTrades)} />
                            <CompareRow label="Expectancy / Trade" me={formatCurrency(meInFriends.expectancy, { signed: true })} friend={formatCurrency(selectedFriend.expectancy, { signed: true })} />
                            <CompareRow label="Top Trade Reliance" me={`${meInFriends.topTradeSharePercent.toFixed(1)}%`} friend={`${selectedFriend.topTradeSharePercent.toFixed(1)}%`} />
                            <CompareRow label="Max Drawdown" me={`-${meInFriends.maxDrawdownPercent.toFixed(2)}%`} friend={`-${selectedFriend.maxDrawdownPercent.toFixed(2)}%`} />
                            <CompareRow label="Best / Worst Trade" me={`${formatCurrency(meInFriends.bestTradePnl, { signed: true })} / ${formatCurrency(meInFriends.worstTradePnl, { signed: true })}`} friend={`${formatCurrency(selectedFriend.bestTradePnl, { signed: true })} / ${formatCurrency(selectedFriend.worstTradePnl, { signed: true })}`} />
                            <CompareRow label="Max Streaks (W / L)" me={`${meInFriends.maxWinStreak}W / ${meInFriends.maxLossStreak}L`} friend={`${selectedFriend.maxWinStreak}W / ${selectedFriend.maxLossStreak}L`} />
                            <CompareRow label="Liquidations" me={String(meInFriends.liquidationCount)} friend={String(selectedFriend.liquidationCount)} />
                            <CompareRow label="Total Volume" me={formatCurrency(meInFriends.totalVolume)} friend={formatCurrency(selectedFriend.totalVolume)} />
                            <CompareRow label="Total Fees Paid" me={formatCurrency(meInFriends.totalFeesPaid)} friend={formatCurrency(selectedFriend.totalFeesPaid)} />
                          </tbody>
                        </table>
                      </div>
                    </section>
                  )
                )}
              </>
            ) : null}
          </div>
        )}
      </main>
    </div>
  );
}

function KpiCard({
  label,
  value,
  valueClass = 'text-white',
  sub,
  subClass = 'text-[#868993]',
}: {
  label: string;
  value: string;
  valueClass?: string;
  sub: string;
  subClass?: string;
}) {
  return (
    <div className="rounded-xl border border-[#242936] bg-[#131722] p-4">
      <div className="text-[10px] font-medium tracking-wider text-[#868993] uppercase">{label}</div>
      <div className={`mt-1.5 font-mono text-base font-bold tabular-nums ${valueClass}`}>{value}</div>
      <div className={`mt-1 font-mono text-[11px] tabular-nums ${subClass}`}>{sub}</div>
    </div>
  );
}

function MiniStat({
  label,
  value,
  valueClass = 'text-white',
}: {
  label: string;
  value: string;
  valueClass?: string;
}) {
  return (
    <div>
      <span className="block text-[10px] font-medium tracking-wider text-[#868993] uppercase">
        {label}
      </span>
      <span className={`mt-0.5 block font-mono text-xs font-semibold tabular-nums ${valueClass}`}>
        {value}
      </span>
    </div>
  );
}

function DirectionalCard({
  stats,
  icon,
}: {
  stats: { side: string; closedTrades: number; winningTrades: number; winRatePercent: number; netRealizedPnl: number; volume: number };
  icon: React.ReactNode;
}) {
  const pnlColor =
    stats.netRealizedPnl > 0 ? 'text-[#089981]' : stats.netRealizedPnl < 0 ? 'text-[#f23645]' : 'text-[#868993]';
  return (
    <div className="rounded-xl border border-[#242936] bg-[#131722] p-4">
      <div className="mb-3 flex items-center justify-between">
        <div className="flex items-center gap-2">
          {icon}
          <h3 className="text-sm font-semibold text-white">{stats.side} Performance</h3>
        </div>
        <span className={`font-mono text-sm font-bold tabular-nums ${pnlColor}`}>
          {formatCurrency(stats.netRealizedPnl, { signed: true })}
        </span>
      </div>
      <div className="grid grid-cols-3 gap-3 text-xs">
        <MiniStat label="Closed" value={String(stats.closedTrades)} />
        <MiniStat
          label="Win Rate"
          value={stats.closedTrades > 0 ? `${stats.winRatePercent.toFixed(1)}%` : '—'}
        />
        <MiniStat label="Volume" value={formatCurrency(stats.volume)} />
      </div>
    </div>
  );
}

function SortHeader({
  label,
  sortKey,
  activeKey,
  dir,
  onClick,
  align = 'left',
  className = '',
}: {
  label: string;
  sortKey: SortKey;
  activeKey: SortKey;
  dir: 'asc' | 'desc';
  onClick: (k: SortKey) => void;
  align?: 'left' | 'right';
  className?: string;
}) {
  const active = sortKey === activeKey;
  return (
    <th className={`px-3 py-2.5 font-medium ${align === 'right' ? 'text-right' : 'text-left'} ${className}`}>
      <button
        type="button"
        onClick={() => onClick(sortKey)}
        className={`inline-flex cursor-pointer items-center gap-1 uppercase transition hover:text-white ${
          active ? 'text-white' : ''
        }`}
      >
        {label}
        {active && (dir === 'asc' ? <ArrowUp className="h-3 w-3" /> : <ArrowDown className="h-3 w-3" />)}
      </button>
    </th>
  );
}

function CompareRow({
  label,
  me,
  friend,
  sans = false,
}: {
  label: string;
  me: string;
  friend: string;
  sans?: boolean;
}) {
  return (
    <tr className="hover:bg-[#1a1f2b]">
      <td className="px-5 py-2.5 font-sans text-[#a5aab5]">{label}</td>
      <td className={`px-3 py-2.5 text-right font-semibold text-white ${sans ? 'font-sans' : ''}`}>{me}</td>
      <td className={`px-5 py-2.5 text-right text-[#d1d4dc] ${sans ? 'font-sans' : ''}`}>{friend}</td>
    </tr>
  );
}
