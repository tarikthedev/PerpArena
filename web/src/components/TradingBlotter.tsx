import {
  BookOpen,
  History,
  Layers,
  ListOrdered,
  Lock,
  Minus,
  Play,
  Plus,
  RefreshCw,
  X,
} from 'lucide-react';
import { Fragment, useState } from 'react';
import { useAuth } from '../context/AuthContext';
import { useTrading } from '../context/TradingContext';
import { ApiError } from '../lib/apiClient';
import {
  formatCurrency,
  formatDateTime,
  formatPercent,
  formatPrice,
  formatQuantity,
  quantizeToStep,
} from '../lib/format';
import type { OrderResponse, OrderStatus, PositionResponse } from '../types/api';

type BlotterTab = 'positions' | 'openOrders' | 'orderHistory' | 'trades' | 'ledger';

function StatusBadge({ status }: { status: OrderStatus }) {
  const styles: Record<OrderStatus, string> = {
    PendingTrigger: 'bg-amber-500/15 text-amber-300 border-amber-500/30',
    Open: 'bg-sky-500/15 text-sky-300 border-sky-500/30',
    PartiallyFilled: 'bg-indigo-500/15 text-indigo-300 border-indigo-500/30',
    Filled: 'bg-emerald-500/15 text-emerald-300 border-emerald-500/30',
    Cancelled: 'bg-zinc-500/15 text-zinc-400 border-zinc-500/30',
    Rejected: 'bg-rose-500/15 text-rose-300 border-rose-500/30',
  };
  return (
    <span className={`inline-flex rounded border px-1.5 py-0.5 text-[10px] font-medium ${styles[status]}`}>
      {status}
    </span>
  );
}

export function TradingBlotter() {
  const { isAuthenticated, openAuthModal, loginDemo } = useAuth();
  const {
    instruments,
    portfolio,
    activeOrders,
    orderHistory,
    orderHistoryHasMore,
    trades,
    tradesHasMore,
    ledger,
    ledgerHasMore,
    setSelectedSymbol,
    cancelOrder,
    closePosition,
    setPositionTpSl,
    refreshBlotter,
    loadMoreOrderHistory,
    loadMoreTrades,
    loadMoreLedger,
    pushToast,
  } = useTrading();

  const [tab, setTab] = useState<BlotterTab>('positions');
  const [busyId, setBusyId] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);
  const [demoLoading, setDemoLoading] = useState(false);

  // Partial close panel state
  const [partialSymbol, setPartialSymbol] = useState<string | null>(null);
  const [partialQty, setPartialQty] = useState<string>('');
  const [partialCancelOrders, setPartialCancelOrders] = useState<boolean>(false);

  // Inline TP/SL editor state
  const [tpSlSymbol, setTpSlSymbol] = useState<string | null>(null);
  const [tpInput, setTpInput] = useState<string>('');
  const [slInput, setSlInput] = useState<string>('');

  const handleTryDemo = async () => {
    setDemoLoading(true);
    try {
      await loginDemo();
    } catch (err) {
      pushToast({
        tone: 'error',
        title: 'Demo Failed',
        description: err instanceof ApiError ? err.message : 'Unable to start demo session.',
      });
    } finally {
      setDemoLoading(false);
    }
  };

  const openTpSlPanel = (pos: PositionResponse) => {
    if (tpSlSymbol === pos.symbol) {
      setTpSlSymbol(null);
      return;
    }
    setPartialSymbol(null);
    setTpSlSymbol(pos.symbol);
    setTpInput(pos.takeProfitPrice ? String(pos.takeProfitPrice) : '');
    setSlInput(pos.stopLossPrice ? String(pos.stopLossPrice) : '');
  };

  const handleSaveTpSl = async (pos: PositionResponse, clear = false) => {
    const tp = clear || tpInput.trim() === '' ? null : Number(tpInput);
    const sl = clear || slInput.trim() === '' ? null : Number(slInput);
    if (tp !== null && (!Number.isFinite(tp) || tp <= 0)) {
      pushToast({ tone: 'error', title: 'Invalid Take-Profit', description: 'Enter a valid positive price.' });
      return;
    }
    if (sl !== null && (!Number.isFinite(sl) || sl <= 0)) {
      pushToast({ tone: 'error', title: 'Invalid Stop-Loss', description: 'Enter a valid positive price.' });
      return;
    }

    setBusyId(`tpsl:${pos.symbol}`);
    try {
      await setPositionTpSl(pos.symbol, tp, sl);
      setTpSlSymbol(null);
    } catch (err) {
      pushToast({
        tone: 'error',
        title: `TP/SL ${pos.symbol} Failed`,
        description: err instanceof ApiError ? err.message : 'Unable to update TP/SL levels.',
      });
    } finally {
      setBusyId(null);
    }
  };

  const getInst = (symbol: string) => instruments.find((i) => i.symbol === symbol);

  const handleRefresh = async () => {
    setRefreshing(true);
    try {
      await refreshBlotter();
    } finally {
      setRefreshing(false);
    }
  };

  const handleCancel = async (order: OrderResponse) => {
    setBusyId(order.id);
    try {
      await cancelOrder(order.id);
    } catch (err) {
      pushToast({
        tone: 'error',
        title: 'Cancel Failed',
        description: err instanceof ApiError ? err.message : 'Unable to cancel order.',
      });
    } finally {
      setBusyId(null);
    }
  };

  const openPartialPanel = (pos: PositionResponse) => {
    if (partialSymbol === pos.symbol) {
      setPartialSymbol(null);
      return;
    }
    const inst = getInst(pos.symbol);
    const lot = inst?.lotSize ?? 0.001;
    const min = inst?.minQuantity ?? lot;
    const half = Math.max(min, quantizeToStep(pos.absoluteQuantity * 0.5, lot, 'floor'));
    const initial = Math.min(pos.absoluteQuantity, half);
    setTpSlSymbol(null);
    setPartialSymbol(pos.symbol);
    setPartialQty(String(initial));
    setPartialCancelOrders(false);
  };

  const handlePartialPercent = (pos: PositionResponse, pct: number) => {
    const inst = getInst(pos.symbol);
    const lot = inst?.lotSize ?? 0.001;
    const min = inst?.minQuantity ?? lot;
    if (pct >= 100) {
      setPartialQty(String(pos.absoluteQuantity));
      setPartialCancelOrders(true);
      return;
    }
    const target = quantizeToStep(pos.absoluteQuantity * (pct / 100), lot, 'floor');
    const clamped = Math.min(pos.absoluteQuantity, Math.max(min, target));
    setPartialQty(String(clamped));
    setPartialCancelOrders(false);
  };

  const handlePartialStep = (pos: PositionResponse, dir: 1 | -1) => {
    const inst = getInst(pos.symbol);
    const lot = inst?.lotSize ?? 0.001;
    const step = lot <= 0.01 ? 0.01 : lot;
    const cur = Number(partialQty) || 0;
    const next = Math.min(pos.absoluteQuantity, Math.max(0, quantizeToStep(cur + dir * step, lot, 'round')));
    setPartialQty(next > 0 ? String(next) : '');
  };

  const handleClosePosition = async (
    symbol: string,
    cancelActive: boolean,
    qty?: number | null,
  ) => {
    setBusyId(`close:${symbol}`);
    try {
      await closePosition(symbol, cancelActive, qty ?? null);
      if (partialSymbol === symbol) {
        setPartialSymbol(null);
      }
    } catch (err) {
      pushToast({
        tone: 'error',
        title: `Close ${symbol} Failed`,
        description: err instanceof ApiError ? err.message : 'Unable to close position.',
      });
    } finally {
      setBusyId(null);
    }
  };

  const openPositions = portfolio?.openPositions ?? [];

  return (
    <section className="flex h-full min-h-[220px] flex-col border-t border-[#242936] bg-[#131722]">
      <div className="flex shrink-0 items-center justify-between border-b border-[#242936] px-3">
        <div className="flex items-center gap-1 overflow-x-auto">
          <TabButton
            active={tab === 'positions'}
            onClick={() => setTab('positions')}
            icon={<Layers className="h-3.5 w-3.5" />}
            label="Positions"
            count={openPositions.length}
          />
          <TabButton
            active={tab === 'openOrders'}
            onClick={() => setTab('openOrders')}
            icon={<ListOrdered className="h-3.5 w-3.5" />}
            label="Open Orders"
            count={activeOrders.length}
          />
          <TabButton
            active={tab === 'orderHistory'}
            onClick={() => setTab('orderHistory')}
            icon={<History className="h-3.5 w-3.5" />}
            label="Order History"
          />
          <TabButton
            active={tab === 'trades'}
            onClick={() => setTab('trades')}
            icon={<History className="h-3.5 w-3.5" />}
            label="Trades"
          />
          <TabButton
            active={tab === 'ledger'}
            onClick={() => setTab('ledger')}
            icon={<BookOpen className="h-3.5 w-3.5" />}
            label="Ledger"
          />
        </div>

        {isAuthenticated && (
          <button
            type="button"
            onClick={() => void handleRefresh()}
            className="ml-2 inline-flex cursor-pointer items-center gap-1 rounded px-2 py-1 text-[11px] text-[#868993] transition hover:bg-[#1e222d] hover:text-white"
          >
            <RefreshCw className={`h-3 w-3 ${refreshing ? 'animate-spin' : ''}`} />
            <span className="hidden sm:inline">Refresh</span>
          </button>
        )}
      </div>

      <div className="flex-1 overflow-auto">
        {!isAuthenticated ? (
          <div className="flex h-full flex-col items-center justify-center gap-3 p-6 text-center">
            <div className="flex h-10 w-10 items-center justify-center rounded-full border border-[#2e3446] bg-[#1e222d]">
              <Lock className="h-4.5 w-4.5 text-[#868993]" />
            </div>
            <div>
              <p className="text-sm font-medium text-white">
                Trade Live Binance USD-M Perpetuals with $100,000 Virtual USD
              </p>
              <p className="mt-1 text-xs text-[#868993]">
                Long or Short up to 20x leverage with Cross Margin &amp; real-time liquidation protection.
              </p>
            </div>
            <div className="flex flex-wrap items-center justify-center gap-2">
              <button
                type="button"
                disabled={demoLoading}
                onClick={() => void handleTryDemo()}
                className="inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-emerald-500/40 bg-emerald-500/15 px-3 py-1.5 text-xs font-semibold text-emerald-300 transition hover:bg-emerald-500/25 disabled:opacity-60"
              >
                <Play className="h-3 w-3 fill-current" />
                {demoLoading ? 'Loading Demo…' : 'Try Demo Account'}
              </button>
              <button
                type="button"
                onClick={() => openAuthModal('login')}
                className="cursor-pointer rounded-md border border-[#2e3446] bg-[#1e222d] px-3 py-1.5 text-xs font-medium text-[#d1d4dc] hover:text-white"
              >
                Sign In
              </button>
              <button
                type="button"
                onClick={() => openAuthModal('register')}
                className="cursor-pointer rounded-md bg-[#2962ff] px-3 py-1.5 text-xs font-semibold text-white hover:bg-[#1e53e5]"
              >
                Create Free Account
              </button>
            </div>
          </div>
        ) : (
          <>
            {tab === 'positions' && (
              <table className="w-full min-w-[960px] text-left text-xs">
                <thead className="sticky top-0 bg-[#161a26] text-[10px] tracking-wider text-[#868993] uppercase">
                  <tr>
                    <th className="px-4 py-2 font-medium">Contract</th>
                    <th className="px-3 py-2 font-medium">Side / Lev</th>
                    <th className="px-3 py-2 text-right font-medium">Size</th>
                    <th className="px-3 py-2 text-right font-medium">Entry</th>
                    <th className="px-3 py-2 text-right font-medium">Mark</th>
                    <th className="px-3 py-2 text-right font-medium">Liq. Price</th>
                    <th className="px-3 py-2 text-right font-medium">TP / SL</th>
                    <th className="px-3 py-2 text-right font-medium">Margin</th>
                    <th className="px-3 py-2 text-right font-medium">Unrealized PnL (ROE)</th>
                    <th className="px-4 py-2 text-right font-medium">Action</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-[#1e222d] font-mono tabular-nums">
                  {openPositions.length === 0 ? (
                    <EmptyRow colSpan={10} text="No open perpetual positions yet. Go Long or Short to start." />
                  ) : (
                    openPositions.map((pos) => {
                      const inst = getInst(pos.symbol);
                      const uPnl = pos.unrealizedPnl ?? 0;
                      const isPartialOpen = partialSymbol === pos.symbol;
                      const isTpSlOpen = tpSlSymbol === pos.symbol;
                      const parsedPartial = Number(partialQty);
                      const validPartial =
                        Number.isFinite(parsedPartial) &&
                        parsedPartial > 0 &&
                        parsedPartial <= pos.absoluteQuantity;
                      const isClosingFull =
                        validPartial && Math.abs(parsedPartial - pos.absoluteQuantity) < 1e-12;

                      const tpPreviewNum = Number(tpInput);
                      const slPreviewNum = Number(slInput);
                      const estTp =
                        tpInput.trim() !== '' && Number.isFinite(tpPreviewNum) && tpPreviewNum > 0
                          ? (tpPreviewNum - pos.averageEntryPrice) * pos.netQuantity
                          : null;
                      const estSl =
                        slInput.trim() !== '' && Number.isFinite(slPreviewNum) && slPreviewNum > 0
                          ? (slPreviewNum - pos.averageEntryPrice) * pos.netQuantity
                          : null;

                      return (
                        <Fragment key={pos.positionId}>
                          <tr className="hover:bg-[#1a1f2b]">
                            <td className="px-4 py-2">
                              <button
                                type="button"
                                onClick={() => setSelectedSymbol(pos.symbol)}
                                className="cursor-pointer font-semibold text-white hover:text-[#6694ff]"
                              >
                                {pos.symbol}
                              </button>
                            </td>
                            <td className="px-3 py-2 font-sans">
                              <span
                                className={`inline-flex rounded px-1.5 py-0.5 text-[10px] font-semibold ${
                                  pos.side === 'Long'
                                    ? 'bg-emerald-500/15 text-emerald-300'
                                    : 'bg-rose-500/15 text-rose-300'
                                }`}
                              >
                                {pos.side.toUpperCase()} {pos.leverage}x
                              </span>
                            </td>
                            <td className="px-3 py-2 text-right text-[#d1d4dc]">
                              {formatQuantity(pos.absoluteQuantity, inst?.lotSize)}
                            </td>
                            <td className="px-3 py-2 text-right text-[#d1d4dc]">
                              {formatPrice(pos.averageEntryPrice, inst?.tickSize)}
                            </td>
                            <td className="px-3 py-2 text-right text-white">
                              {formatPrice(pos.markPrice, inst?.tickSize)}
                            </td>
                            <td className="px-3 py-2 text-right font-semibold text-amber-300">
                              {pos.liquidationPrice
                                ? formatPrice(pos.liquidationPrice, inst?.tickSize)
                                : '—'}
                            </td>
                            <td className="px-3 py-2 text-right text-[10px] leading-tight">
                              {pos.takeProfitPrice || pos.stopLossPrice ? (
                                <div className="flex flex-col items-end">
                                  {pos.takeProfitPrice && (
                                    <span className="text-[#089981]">
                                      TP {formatPrice(pos.takeProfitPrice, inst?.tickSize)}
                                    </span>
                                  )}
                                  {pos.stopLossPrice && (
                                    <span className="text-[#f23645]">
                                      SL {formatPrice(pos.stopLossPrice, inst?.tickSize)}
                                    </span>
                                  )}
                                </div>
                              ) : (
                                <span className="text-[#686d78]">—</span>
                              )}
                            </td>
                            <td className="px-3 py-2 text-right text-[#a5aab5]">
                              {formatCurrency(pos.initialMargin)}
                            </td>
                            <td
                              className={`px-3 py-2 text-right font-semibold ${
                                uPnl > 0
                                  ? 'text-[#089981]'
                                  : uPnl < 0
                                    ? 'text-[#f23645]'
                                    : 'text-[#868993]'
                              }`}
                            >
                              {formatCurrency(pos.unrealizedPnl, { signed: true })}{' '}
                              <span className="text-[10px] font-normal">
                                ({formatPercent(pos.roePercent)})
                              </span>
                            </td>
                            <td className="px-4 py-2 text-right font-sans">
                              <div className="inline-flex items-center gap-1.5">
                                <button
                                  type="button"
                                  onClick={() => openTpSlPanel(pos)}
                                  className={`cursor-pointer rounded border px-2 py-1 text-[11px] font-medium transition ${
                                    isTpSlOpen
                                      ? 'border-[#089981] bg-[#089981]/20 text-emerald-200'
                                      : 'border-[#2e3446] bg-[#1e222d] text-[#d1d4dc] hover:border-[#089981]/60 hover:text-white'
                                  }`}
                                >
                                  TP/SL
                                </button>
                                <button
                                  type="button"
                                  onClick={() => openPartialPanel(pos)}
                                  className={`cursor-pointer rounded border px-2 py-1 text-[11px] font-medium transition ${
                                    isPartialOpen
                                      ? 'border-[#2962ff] bg-[#2962ff]/20 text-white'
                                      : 'border-[#2e3446] bg-[#1e222d] text-[#d1d4dc] hover:border-[#2962ff]/60 hover:text-white'
                                  }`}
                                >
                                  Partial
                                </button>
                                <button
                                  type="button"
                                  disabled={busyId === `close:${pos.symbol}`}
                                  onClick={() => void handleClosePosition(pos.symbol, true, null)}
                                  className="cursor-pointer rounded border border-rose-500/40 bg-rose-500/10 px-2.5 py-1 text-[11px] font-medium text-rose-300 transition hover:bg-rose-500/20 disabled:opacity-50"
                                >
                                  {busyId === `close:${pos.symbol}` ? 'Closing…' : '100%'}
                                </button>
                              </div>
                            </td>
                          </tr>

                          {isTpSlOpen && (
                            <tr className="bg-[#0f131d]">
                              <td colSpan={10} className="px-4 py-2.5 font-sans">
                                <div className="flex flex-wrap items-center justify-between gap-3">
                                  <div className="flex flex-wrap items-center gap-3">
                                    <span className="text-[11px] font-medium text-[#a5aab5]">
                                      {pos.symbol} ({pos.side}) OCO TP/SL:
                                    </span>

                                    <div className="flex items-center gap-1.5">
                                      <label className="text-[10px] font-semibold text-[#089981] uppercase">
                                        TP
                                      </label>
                                      <input
                                        type="number"
                                        step={inst?.tickSize ?? 0.01}
                                        min="0"
                                        value={tpInput}
                                        onChange={(e) => setTpInput(e.target.value)}
                                        placeholder="Optional"
                                        className="h-7 w-28 rounded border border-[#2e3446] bg-[#0b0e14] px-2 font-mono text-xs text-white tabular-nums outline-none focus:border-[#089981]"
                                      />
                                      {estTp !== null && (
                                        <span className="font-mono text-[10px] text-[#089981]">
                                          {formatCurrency(estTp, { signed: true })}
                                        </span>
                                      )}
                                    </div>

                                    <div className="flex items-center gap-1.5">
                                      <label className="text-[10px] font-semibold text-[#f23645] uppercase">
                                        SL
                                      </label>
                                      <input
                                        type="number"
                                        step={inst?.tickSize ?? 0.01}
                                        min="0"
                                        value={slInput}
                                        onChange={(e) => setSlInput(e.target.value)}
                                        placeholder="Optional"
                                        className="h-7 w-28 rounded border border-[#2e3446] bg-[#0b0e14] px-2 font-mono text-xs text-white tabular-nums outline-none focus:border-[#f23645]"
                                      />
                                      {estSl !== null && (
                                        <span className="font-mono text-[10px] text-[#f23645]">
                                          {formatCurrency(estSl, { signed: true })}
                                        </span>
                                      )}
                                    </div>
                                  </div>

                                  <div className="flex items-center gap-2">
                                    {(pos.takeProfitPrice || pos.stopLossPrice) && (
                                      <button
                                        type="button"
                                        disabled={busyId === `tpsl:${pos.symbol}`}
                                        onClick={() => void handleSaveTpSl(pos, true)}
                                        className="cursor-pointer rounded border border-rose-500/35 px-2.5 py-1 text-[11px] text-rose-300 hover:bg-rose-500/10 disabled:opacity-50"
                                      >
                                        Clear
                                      </button>
                                    )}
                                    <button
                                      type="button"
                                      onClick={() => setTpSlSymbol(null)}
                                      className="cursor-pointer rounded border border-[#2e3446] px-2.5 py-1 text-[11px] text-[#868993] hover:text-white"
                                    >
                                      Cancel
                                    </button>
                                    <button
                                      type="button"
                                      disabled={busyId === `tpsl:${pos.symbol}`}
                                      onClick={() => void handleSaveTpSl(pos, false)}
                                      className="cursor-pointer rounded bg-[#089981] px-3 py-1 text-[11px] font-semibold text-white transition hover:bg-[#07856f] disabled:opacity-40"
                                    >
                                      {busyId === `tpsl:${pos.symbol}` ? 'Saving…' : 'Save TP/SL'}
                                    </button>
                                  </div>
                                </div>
                              </td>
                            </tr>
                          )}

                          {isPartialOpen && (
                            <tr className="bg-[#0f131d]">
                              <td colSpan={10} className="px-4 py-2.5 font-sans">
                                <div className="flex flex-wrap items-center justify-between gap-3">
                                  <div className="flex flex-wrap items-center gap-2">
                                    <span className="text-[11px] font-medium text-[#a5aab5]">
                                      Close {pos.symbol} size:
                                    </span>

                                    <div className="flex items-center gap-1">
                                      <button
                                        type="button"
                                        onClick={() => handlePartialStep(pos, -1)}
                                        className="flex h-7 w-7 cursor-pointer items-center justify-center rounded border border-[#2e3446] bg-[#1e222d] text-[#d1d4dc] hover:text-white"
                                      >
                                        <Minus className="h-3 w-3" />
                                      </button>
                                      <input
                                        type="number"
                                        step={inst?.lotSize ?? 0.001}
                                        min="0"
                                        max={pos.absoluteQuantity}
                                        value={partialQty}
                                        onChange={(e) => setPartialQty(e.target.value)}
                                        className="h-7 w-24 rounded border border-[#2e3446] bg-[#0b0e14] px-2 text-center font-mono text-xs text-white tabular-nums outline-none focus:border-[#2962ff]"
                                      />
                                      <button
                                        type="button"
                                        onClick={() => handlePartialStep(pos, 1)}
                                        className="flex h-7 w-7 cursor-pointer items-center justify-center rounded border border-[#2e3446] bg-[#1e222d] text-[#d1d4dc] hover:text-white"
                                      >
                                        <Plus className="h-3 w-3" />
                                      </button>
                                    </div>

                                    <div className="flex items-center gap-1">
                                      {[25, 50, 75, 100].map((pct) => (
                                        <button
                                          key={pct}
                                          type="button"
                                          onClick={() => handlePartialPercent(pos, pct)}
                                          className="cursor-pointer rounded border border-[#242936] bg-[#1e222d] px-2 py-1 font-mono text-[10px] text-[#a5aab5] hover:border-[#2962ff]/50 hover:text-white"
                                        >
                                          {pct}%
                                        </button>
                                      ))}
                                    </div>

                                    <label className="ml-1 inline-flex cursor-pointer items-center gap-1.5 text-[11px] text-[#868993]">
                                      <input
                                        type="checkbox"
                                        checked={partialCancelOrders}
                                        onChange={(e) => setPartialCancelOrders(e.target.checked)}
                                        className="accent-[#2962ff]"
                                      />
                                      Cancel active orders
                                    </label>
                                  </div>

                                  <div className="flex items-center gap-2">
                                    <button
                                      type="button"
                                      onClick={() => setPartialSymbol(null)}
                                      className="cursor-pointer rounded border border-[#2e3446] px-2.5 py-1 text-[11px] text-[#868993] hover:text-white"
                                    >
                                      Cancel
                                    </button>
                                    <button
                                      type="button"
                                      disabled={!validPartial || busyId === `close:${pos.symbol}`}
                                      onClick={() =>
                                        void handleClosePosition(
                                          pos.symbol,
                                          partialCancelOrders,
                                          isClosingFull ? null : parsedPartial,
                                        )
                                      }
                                      className="cursor-pointer rounded bg-[#f23645] px-3 py-1 text-[11px] font-semibold text-white transition hover:bg-[#da2e3c] disabled:opacity-40"
                                    >
                                      {busyId === `close:${pos.symbol}`
                                        ? 'Closing…'
                                        : validPartial
                                          ? `Confirm Close (${formatQuantity(parsedPartial, inst?.lotSize)})`
                                          : 'Enter Size'}
                                    </button>
                                  </div>
                                </div>
                              </td>
                            </tr>
                          )}
                        </Fragment>
                      );
                    })
                  )}
                </tbody>
              </table>
            )}

            {tab === 'openOrders' && (
              <OrdersTable
                orders={activeOrders}
                emptyText="No open or pending orders."
                getTickSize={(s) => getInst(s)?.tickSize}
                getLotSize={(s) => getInst(s)?.lotSize}
                onSelectSymbol={setSelectedSymbol}
                onCancel={(o) => void handleCancel(o)}
                busyId={busyId}
                showCancel
              />
            )}

            {tab === 'orderHistory' && (
              <>
                <OrdersTable
                  orders={orderHistory}
                  emptyText="No order history yet."
                  getTickSize={(s) => getInst(s)?.tickSize}
                  getLotSize={(s) => getInst(s)?.lotSize}
                  onSelectSymbol={setSelectedSymbol}
                  onCancel={(o) => void handleCancel(o)}
                  busyId={busyId}
                  showCancel={false}
                />
                {orderHistoryHasMore && <LoadMoreBar onClick={() => void loadMoreOrderHistory()} />}
              </>
            )}

            {tab === 'trades' && (
              <>
                <table className="w-full min-w-[760px] text-left text-xs">
                  <thead className="sticky top-0 bg-[#161a26] text-[10px] tracking-wider text-[#868993] uppercase">
                    <tr>
                      <th className="px-4 py-2 font-medium">Executed At</th>
                      <th className="px-3 py-2 font-medium">Contract</th>
                      <th className="px-3 py-2 font-medium">Side</th>
                      <th className="px-3 py-2 text-right font-medium">Price</th>
                      <th className="px-3 py-2 text-right font-medium">Size</th>
                      <th className="px-3 py-2 text-right font-medium">Notional</th>
                      <th className="px-3 py-2 text-right font-medium">Fee</th>
                      <th className="px-4 py-2 text-right font-medium">Realized PnL</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-[#1e222d] font-mono tabular-nums">
                    {trades.length === 0 ? (
                      <EmptyRow colSpan={8} text="No executed trades yet." />
                    ) : (
                      trades.map((trade) => {
                        const inst = getInst(trade.symbol);
                        return (
                          <tr key={trade.id} className="hover:bg-[#1a1f2b]">
                            <td className="px-4 py-2 text-[#868993]">{formatDateTime(trade.executedAt)}</td>
                            <td className="px-3 py-2 font-semibold text-white">
                              <button
                                type="button"
                                onClick={() => setSelectedSymbol(trade.symbol)}
                                className="cursor-pointer hover:text-[#6694ff]"
                              >
                                {trade.symbol}
                              </button>
                              {trade.isLiquidation && (
                                <span className="ml-1.5 rounded bg-rose-500/20 px-1 py-0.25 text-[9px] font-semibold text-rose-300">
                                  LIQ
                                </span>
                              )}
                            </td>
                            <td
                              className={`px-3 py-2 font-sans font-semibold ${
                                trade.side === 'Buy' ? 'text-[#089981]' : 'text-[#f23645]'
                              }`}
                            >
                              {trade.side === 'Buy' ? 'Long / Buy' : 'Short / Sell'}
                            </td>
                            <td className="px-3 py-2 text-right text-[#d1d4dc]">
                              {formatPrice(trade.executionPrice, inst?.tickSize)}
                            </td>
                            <td className="px-3 py-2 text-right text-[#d1d4dc]">
                              {formatQuantity(trade.quantity, inst?.lotSize)}
                            </td>
                            <td className="px-3 py-2 text-right text-white">
                              {formatCurrency(trade.grossAmount)}
                            </td>
                            <td className="px-3 py-2 text-right text-[#868993]">
                              {formatCurrency(trade.feeAmount)}
                            </td>
                            <td
                              className={`px-4 py-2 text-right font-semibold ${
                                trade.realizedPnl > 0
                                  ? 'text-[#089981]'
                                  : trade.realizedPnl < 0
                                    ? 'text-[#f23645]'
                                    : 'text-[#868993]'
                              }`}
                            >
                              {trade.realizedPnl !== 0
                                ? formatCurrency(trade.realizedPnl, { signed: true })
                                : '—'}
                            </td>
                          </tr>
                        );
                      })
                    )}
                  </tbody>
                </table>
                {tradesHasMore && <LoadMoreBar onClick={() => void loadMoreTrades()} />}
              </>
            )}

            {tab === 'ledger' && (
              <>
                <table className="w-full min-w-[960px] text-left text-xs">
                  <thead className="sticky top-0 bg-[#161a26] text-[10px] tracking-wider text-[#868993] uppercase">
                    <tr>
                      <th className="px-4 py-2 font-medium">Seq #</th>
                      <th className="px-3 py-2 font-medium">Time</th>
                      <th className="px-3 py-2 font-medium">Type</th>
                      <th className="px-3 py-2 text-right font-medium">Avail. Δ</th>
                      <th className="px-3 py-2 text-right font-medium">Order Δ</th>
                      <th className="px-3 py-2 text-right font-medium">Pos. Mgn Δ</th>
                      <th className="px-3 py-2 text-right font-medium">Avail. After</th>
                      <th className="px-3 py-2 text-right font-medium">Pos. Mgn After</th>
                      <th className="px-4 py-2 font-medium">Description</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-[#1e222d] font-mono tabular-nums">
                    {ledger.length === 0 ? (
                      <EmptyRow colSpan={9} text="No ledger entries yet." />
                    ) : (
                      ledger.map((entry) => (
                        <tr key={entry.id} className="hover:bg-[#1a1f2b]">
                          <td className="px-4 py-2 text-[#686d78]">#{entry.sequenceNumber}</td>
                          <td className="px-3 py-2 text-[#868993]">{formatDateTime(entry.createdAt)}</td>
                          <td className="px-3 py-2 font-sans text-[#d1d4dc]">{entry.entryType}</td>
                          <td
                            className={`px-3 py-2 text-right ${
                              entry.availableDelta > 0
                                ? 'text-[#089981]'
                                : entry.availableDelta < 0
                                  ? 'text-[#f23645]'
                                  : 'text-[#686d78]'
                            }`}
                          >
                            {formatCurrency(entry.availableDelta, { signed: true })}
                          </td>
                          <td className="px-3 py-2 text-right text-amber-300/90">
                            {formatCurrency(entry.reservedDelta, { signed: true })}
                          </td>
                          <td className="px-3 py-2 text-right text-sky-300/90">
                            {formatCurrency(entry.positionMarginDelta, { signed: true })}
                          </td>
                          <td className="px-3 py-2 text-right text-white">
                            {formatCurrency(entry.availableBalanceAfter)}
                          </td>
                          <td className="px-3 py-2 text-right text-[#a5aab5]">
                            {formatCurrency(entry.positionMarginAfter)}
                          </td>
                          <td className="max-w-[240px] truncate px-4 py-2 font-sans text-[#868993]">
                            {entry.description ?? '—'}
                          </td>
                        </tr>
                      ))
                    )}
                  </tbody>
                </table>
                {ledgerHasMore && <LoadMoreBar onClick={() => void loadMoreLedger()} />}
              </>
            )}
          </>
        )}
      </div>
    </section>
  );
}

function OrdersTable({
  orders,
  emptyText,
  getTickSize,
  getLotSize,
  onSelectSymbol,
  onCancel,
  busyId,
  showCancel,
}: {
  orders: OrderResponse[];
  emptyText: string;
  getTickSize: (symbol: string) => number | undefined;
  getLotSize: (symbol: string) => number | undefined;
  onSelectSymbol: (symbol: string) => void;
  onCancel: (order: OrderResponse) => void;
  busyId: string | null;
  showCancel: boolean;
}) {
  return (
    <table className="w-full min-w-[860px] text-left text-xs">
      <thead className="sticky top-0 bg-[#161a26] text-[10px] tracking-wider text-[#868993] uppercase">
        <tr>
          <th className="px-4 py-2 font-medium">Time</th>
          <th className="px-3 py-2 font-medium">Contract</th>
          <th className="px-3 py-2 font-medium">Side / Type</th>
          <th className="px-3 py-2 font-medium">Status</th>
          <th className="px-3 py-2 text-right font-medium">Filled / Size</th>
          <th className="px-3 py-2 text-right font-medium">Price</th>
          <th className="px-3 py-2 text-right font-medium">Reserved</th>
          <th className="px-4 py-2 text-right font-medium">{showCancel ? 'Action' : 'Note'}</th>
        </tr>
      </thead>
      <tbody className="divide-y divide-[#1e222d] font-mono tabular-nums">
        {orders.length === 0 ? (
          <EmptyRow colSpan={8} text={emptyText} />
        ) : (
          orders.map((order) => {
            const tickSize = getTickSize(order.symbol);
            const lotSize = getLotSize(order.symbol);
            const targetPrice =
              order.type === 'StopLoss' || order.type === 'TakeProfit'
                ? order.stopPrice
                : order.type === 'Limit'
                  ? order.limitPrice
                  : null;
            const typeLabel =
              order.type === 'StopLoss'
                ? 'Stop Loss'
                : order.type === 'TakeProfit'
                  ? 'Take Profit'
                  : order.type;

            return (
              <tr key={order.id} className="hover:bg-[#1a1f2b]">
                <td className="px-4 py-2 text-[#868993]">{formatDateTime(order.createdAt)}</td>
                <td className="px-3 py-2 font-semibold text-white">
                  <button
                    type="button"
                    onClick={() => onSelectSymbol(order.symbol)}
                    className="cursor-pointer hover:text-[#6694ff]"
                  >
                    {order.symbol}
                  </button>
                  <span className="ml-1.5 rounded bg-[#242936] px-1 py-0.25 text-[9px] text-[#a5aab5]">
                    {order.leverage}x
                  </span>
                  {order.reduceOnly && (
                    <span className="ml-1 rounded bg-sky-500/15 px-1 py-0.25 text-[9px] text-sky-300">
                      RO
                    </span>
                  )}
                  {order.ocoGroupId && (
                    <span className="ml-1 rounded bg-amber-500/15 px-1 py-0.25 text-[9px] text-amber-300">
                      OCO
                    </span>
                  )}
                  {order.isLiquidation && (
                    <span className="ml-1 rounded bg-rose-500/20 px-1 py-0.25 text-[9px] text-rose-300">
                      LIQ
                    </span>
                  )}
                </td>
                <td className="px-3 py-2 font-sans">
                  <span className={`font-semibold ${order.side === 'Buy' ? 'text-[#089981]' : 'text-[#f23645]'}`}>
                    {order.side === 'Buy' ? 'Long' : 'Short'}
                  </span>
                  <span
                    className={`ml-1.5 text-[11px] ${
                      order.type === 'TakeProfit'
                        ? 'text-[#089981]'
                        : order.type === 'StopLoss'
                          ? 'text-amber-300'
                          : 'text-[#868993]'
                    }`}
                  >
                    {typeLabel}
                  </span>
                </td>
                <td className="px-3 py-2 font-sans">
                  <StatusBadge status={order.status} />
                </td>
                <td className="px-3 py-2 text-right text-[#d1d4dc]">
                  {formatQuantity(order.filledQuantity, lotSize)} / {formatQuantity(order.quantity, lotSize)}
                </td>
                <td className="px-3 py-2 text-right text-[#d1d4dc]">
                  <div>{targetPrice ? formatPrice(targetPrice, tickSize) : 'Market'}</div>
                  {(order.takeProfitPrice || order.stopLossPrice) && (
                    <div className="mt-0.5 flex items-center justify-end gap-1.5 text-[9px]">
                      {order.takeProfitPrice && (
                        <span className="text-[#089981]">
                          TP {formatPrice(order.takeProfitPrice, tickSize)}
                        </span>
                      )}
                      {order.stopLossPrice && (
                        <span className="text-[#f23645]">
                          SL {formatPrice(order.stopLossPrice, tickSize)}
                        </span>
                      )}
                    </div>
                  )}
                </td>
                <td className="px-3 py-2 text-right text-[#a5aab5]">
                  {order.remainingReservedAmount > 0 ? formatCurrency(order.remainingReservedAmount) : '—'}
                </td>
                <td className="max-w-[200px] px-4 py-2 text-right font-sans">
                  {showCancel ? (
                    <button
                      type="button"
                      disabled={busyId === order.id}
                      onClick={() => onCancel(order)}
                      className="inline-flex cursor-pointer items-center gap-1 rounded border border-[#2e3446] bg-[#1e222d] px-2 py-1 text-[11px] text-[#d1d4dc] hover:border-rose-500/40 hover:bg-rose-500/10 hover:text-rose-300 disabled:opacity-50"
                    >
                      <X className="h-3 w-3" />
                      {busyId === order.id ? 'Cancelling…' : 'Cancel'}
                    </button>
                  ) : (
                    <span className="block truncate text-[11px] text-rose-300/90" title={order.rejectionReason ?? undefined}>
                      {order.rejectionReason ?? '—'}
                    </span>
                  )}
                </td>
              </tr>
            );
          })
        )}
      </tbody>
    </table>
  );
}

function TabButton({
  active,
  onClick,
  icon,
  label,
  count,
}: {
  active: boolean;
  onClick: () => void;
  icon: React.ReactNode;
  label: string;
  count?: number;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      className={`inline-flex cursor-pointer items-center gap-1.5 border-b-2 px-3 py-2.5 text-xs font-medium whitespace-nowrap transition ${
        active ? 'border-[#2962ff] text-white' : 'border-transparent text-[#868993] hover:text-[#d1d4dc]'
      }`}
    >
      {icon}
      <span>{label}</span>
      {count !== undefined && count > 0 && (
        <span className="rounded-full bg-[#242936] px-1.5 py-0.25 font-mono text-[10px] text-[#d1d4dc]">
          {count}
        </span>
      )}
    </button>
  );
}

function EmptyRow({ colSpan, text }: { colSpan: number; text: string }) {
  return (
    <tr>
      <td colSpan={colSpan} className="px-4 py-8 text-center font-sans text-xs text-[#686d78]">
        {text}
      </td>
    </tr>
  );
}

function LoadMoreBar({ onClick }: { onClick: () => void }) {
  return (
    <div className="flex justify-center border-t border-[#1e222d] py-2">
      <button
        type="button"
        onClick={onClick}
        className="cursor-pointer rounded-md border border-[#2e3446] bg-[#1e222d] px-4 py-1 text-[11px] font-medium text-[#d1d4dc] hover:text-white"
      >
        Load More
      </button>
    </div>
  );
}
