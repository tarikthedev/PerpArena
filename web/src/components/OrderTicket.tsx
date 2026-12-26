import { AlertCircle, ArrowDownCircle, ArrowUpCircle, Info, Lock, Minus, Plus } from 'lucide-react';
import { useEffect, useMemo, useState, type FormEvent } from 'react';
import { useAuth } from '../context/AuthContext';
import { useTrading } from '../context/TradingContext';
import { ApiError } from '../lib/apiClient';
import {
  formatCurrency,
  formatPrice,
  formatQuantity,
  quantizeToStep,
} from '../lib/format';
import type { OrderSide, OrderType } from '../types/api';

const MARKET_SLIPPAGE_BUFFER = 0.02;
const LEVERAGE_PRESETS = [1, 2, 3, 5, 10, 15, 20];

function lastQtyKey(symbol: string): string {
  return `perparena.lastQty.v1:${symbol.toUpperCase()}`;
}

function stepPresetsForLot(lotSize: number): { presets: number[]; defaultStep: number } {
  if (lotSize <= 0.001) {
    return { presets: [0.001, 0.01, 0.1, 1], defaultStep: 0.01 };
  }
  if (lotSize <= 0.01) {
    return { presets: [0.01, 0.1, 1, 10], defaultStep: 0.01 };
  }
  if (lotSize <= 0.1) {
    return { presets: [0.1, 1, 10], defaultStep: 0.1 };
  }
  return { presets: [1, 10, 100], defaultStep: 10 };
}

function loadLastQty(symbol: string): string {
  if (!symbol) return '';
  try {
    return localStorage.getItem(lastQtyKey(symbol)) ?? '';
  } catch {
    return '';
  }
}

function saveLastQty(symbol: string, value: string): void {
  if (!symbol) return;
  try {
    if (value) localStorage.setItem(lastQtyKey(symbol), value);
  } catch {
    // ignore storage errors
  }
}

export function OrderTicket() {
  const { isAuthenticated, openAuthModal } = useAuth();
  const { selectedInstrument, quotesBySymbol, portfolio, placeOrder } = useTrading();

  const [side, setSide] = useState<OrderSide>('Buy');
  const [orderType, setOrderType] = useState<OrderType>('Market');
  const [leverage, setLeverage] = useState<number>(5);
  const [reduceOnly, setReduceOnly] = useState<boolean>(false);
  const [quantity, setQuantity] = useState('');
  const [activeStep, setActiveStep] = useState<number>(0.01);
  const [limitPrice, setLimitPrice] = useState('');
  const [stopPrice, setStopPrice] = useState('');
  const [tpSlEnabled, setTpSlEnabled] = useState(false);
  const [takeProfitPrice, setTakeProfitPrice] = useState('');
  const [stopLossPrice, setStopLossPrice] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);

  const symbol = selectedInstrument?.symbol ?? '';
  const tickSize = selectedInstrument?.tickSize ?? 0.01;
  const lotSize = selectedInstrument?.lotSize ?? 0.001;
  const minQty = selectedInstrument?.minQuantity ?? 0;
  const maxLeverage = selectedInstrument?.maxLeverage ?? 20;
  const mmr = selectedInstrument?.maintenanceMarginRate ?? 0.005;
  const feeRate = selectedInstrument?.feeRate ?? 0;

  const { presets: stepPresets, defaultStep } = useMemo(
    () => stepPresetsForLot(lotSize),
    [lotSize],
  );

  const quote = symbol ? quotesBySymbol[symbol]?.quote : undefined;
  const openPosition = useMemo(
    () => portfolio?.openPositions.find((p) => p.symbol === symbol && p.netQuantity !== 0) ?? null,
    [portfolio?.openPositions, symbol],
  );

  // Restore last used quantity and default step when switching symbols
  useEffect(() => {
    setFormError(null);
    setQuantity(loadLastQty(symbol));
    setActiveStep(defaultStep);
    setLimitPrice('');
    setStopPrice('');
    setTpSlEnabled(false);
    setTakeProfitPrice('');
    setStopLossPrice('');
    setReduceOnly(false);
  }, [symbol, defaultStep]);

  const updateQuantity = (next: string) => {
    setQuantity(next);
    if (symbol && Number(next) > 0) {
      saveLastQty(symbol, next);
    }
  };

  const handleStep = (direction: 1 | -1) => {
    setFormError(null);
    const current = Number(quantity);
    const safeCurrent = Number.isFinite(current) && current > 0 ? current : 0;
    const rawNext = safeCurrent + direction * activeStep;
    if (rawNext <= 0) {
      setQuantity('');
      return;
    }
    const quantized = quantizeToStep(rawNext, lotSize, 'round');
    updateQuantity(String(quantized));
  };

  const parsedQty = Number(quantity);
  const parsedLimit = Number(limitPrice);
  const parsedStop = Number(stopPrice);
  const parsedTp = Number(takeProfitPrice);
  const parsedSl = Number(stopLossPrice);
  const canAttachTpSl = (orderType === 'Market' || orderType === 'Limit') && !reduceOnly;

  const referencePrice = useMemo(() => {
    if (orderType === 'Limit' && Number.isFinite(parsedLimit) && parsedLimit > 0) return parsedLimit;
    if (orderType === 'StopLoss' && Number.isFinite(parsedStop) && parsedStop > 0) return parsedStop;
    if (!quote) return 0;
    return side === 'Buy' ? quote.askPrice : quote.bidPrice;
  }, [orderType, parsedLimit, parsedStop, quote, side]);

  const capPrice =
    orderType === 'Limit' ? referencePrice : referencePrice * (1 + MARKET_SLIPPAGE_BUFFER);

  const estimatedNotional =
    Number.isFinite(parsedQty) && parsedQty > 0 && referencePrice > 0
      ? parsedQty * referencePrice
      : 0;

  const estimatedFee = estimatedNotional * feeRate;
  const reservedFee =
    Number.isFinite(parsedQty) && parsedQty > 0 && capPrice > 0 ? parsedQty * capPrice * feeRate : 0;
  const requiredOrderMargin =
    reduceOnly || estimatedNotional <= 0
      ? 0
      : (parsedQty * capPrice) / leverage + reservedFee;

  const effectiveAvailable = portfolio?.effectiveAvailableMargin ?? 0;
  const walletBalance = portfolio?.walletBalance ?? 0;

  const previewLiqPrice = useMemo(() => {
    if (reduceOnly || !Number.isFinite(parsedQty) || parsedQty <= 0 || referencePrice <= 0) return null;
    if (walletBalance <= 0) return null;
    const raw =
      side === 'Buy'
        ? (referencePrice - walletBalance / parsedQty) / (1 - mmr)
        : (referencePrice + walletBalance / parsedQty) / (1 + mmr);
    return raw > 0 ? raw : null;
  }, [reduceOnly, parsedQty, referencePrice, walletBalance, side, mmr]);

  const handleQuickSize = (percent: number) => {
    setFormError(null);
    if (!selectedInstrument) return;

    if (reduceOnly) {
      if (!openPosition) return;
      const qty = quantizeToStep(openPosition.absoluteQuantity * (percent / 100), lotSize, 'floor');
      updateQuantity(qty > 0 ? String(qty) : '');
      return;
    }

    if (capPrice <= 0 || effectiveAvailable <= 0) return;
    const maxBudget = effectiveAvailable * (percent / 100);
    const maxQty = (maxBudget * leverage) / (capPrice * (1 + feeRate * leverage));
    const quantized = quantizeToStep(maxQty, lotSize, 'floor');
    updateQuantity(quantized > 0 ? String(quantized) : '');
  };

  const handleQuoteFill = (price: number) => {
    const quantized = quantizeToStep(price, tickSize, 'round');
    if (orderType === 'Limit') setLimitPrice(String(quantized));
    else if (orderType === 'StopLoss') setStopPrice(String(quantized));
  };

  const estimatedTpPnl = useMemo(() => {
    if (!canAttachTpSl || !tpSlEnabled || !takeProfitPrice || !Number.isFinite(parsedTp) || parsedTp <= 0) return null;
    if (!Number.isFinite(parsedQty) || parsedQty <= 0 || referencePrice <= 0) return null;
    return side === 'Buy' ? (parsedTp - referencePrice) * parsedQty : (referencePrice - parsedTp) * parsedQty;
  }, [canAttachTpSl, tpSlEnabled, takeProfitPrice, parsedTp, parsedQty, referencePrice, side]);

  const estimatedSlPnl = useMemo(() => {
    if (!canAttachTpSl || !tpSlEnabled || !stopLossPrice || !Number.isFinite(parsedSl) || parsedSl <= 0) return null;
    if (!Number.isFinite(parsedQty) || parsedQty <= 0 || referencePrice <= 0) return null;
    return side === 'Buy' ? (parsedSl - referencePrice) * parsedQty : (referencePrice - parsedSl) * parsedQty;
  }, [canAttachTpSl, tpSlEnabled, stopLossPrice, parsedSl, parsedQty, referencePrice, side]);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setFormError(null);

    if (!isAuthenticated) {
      openAuthModal('login');
      return;
    }
    if (!selectedInstrument) {
      setFormError('Select a contract first.');
      return;
    }
    if (!Number.isFinite(parsedQty) || parsedQty <= 0) {
      setFormError('Enter a valid quantity greater than zero.');
      return;
    }
    if (parsedQty < minQty) {
      setFormError(`Minimum order size for ${symbol} is ${formatQuantity(minQty, lotSize)}.`);
      return;
    }
    if (orderType === 'Limit' && (!Number.isFinite(parsedLimit) || parsedLimit <= 0)) {
      setFormError('Limit orders require a valid positive limit price.');
      return;
    }
    if (orderType === 'StopLoss' && (!Number.isFinite(parsedStop) || parsedStop <= 0)) {
      setFormError('Stop-loss orders require a valid positive stop price.');
      return;
    }

    const tpValue =
      canAttachTpSl && tpSlEnabled && takeProfitPrice.trim() !== '' ? parsedTp : null;
    const slValue =
      canAttachTpSl && tpSlEnabled && stopLossPrice.trim() !== '' ? parsedSl : null;

    if (tpValue !== null && (!Number.isFinite(tpValue) || tpValue <= 0)) {
      setFormError('Take-profit price must be greater than zero.');
      return;
    }
    if (slValue !== null && (!Number.isFinite(slValue) || slValue <= 0)) {
      setFormError('Stop-loss price must be greater than zero.');
      return;
    }
    if (referencePrice > 0) {
      if (side === 'Buy') {
        if (tpValue !== null && tpValue <= referencePrice) {
          setFormError(`For a Long order, Take-Profit must be above ${formatPrice(referencePrice, tickSize)}.`);
          return;
        }
        if (slValue !== null && slValue >= referencePrice) {
          setFormError(`For a Long order, Stop-Loss must be below ${formatPrice(referencePrice, tickSize)}.`);
          return;
        }
      } else {
        if (tpValue !== null && tpValue >= referencePrice) {
          setFormError(`For a Short order, Take-Profit must be below ${formatPrice(referencePrice, tickSize)}.`);
          return;
        }
        if (slValue !== null && slValue <= referencePrice) {
          setFormError(`For a Short order, Stop-Loss must be above ${formatPrice(referencePrice, tickSize)}.`);
          return;
        }
      }
    }

    if (!reduceOnly && requiredOrderMargin > effectiveAvailable) {
      setFormError(
        `Insufficient cross margin. Required: ${formatCurrency(requiredOrderMargin)}, Effective Available: ${formatCurrency(effectiveAvailable)}.`,
      );
      return;
    }

    setSubmitting(true);
    try {
      await placeOrder({
        symbol: selectedInstrument.symbol,
        side,
        type: orderType,
        quantity: parsedQty,
        limitPrice: orderType === 'Limit' ? parsedLimit : null,
        stopPrice: orderType === 'StopLoss' ? parsedStop : null,
        leverage,
        reduceOnly,
        takeProfitPrice: tpValue,
        stopLossPrice: slValue,
      });
      // Keep last used quantity sticky for rapid consecutive entries
      saveLastQty(selectedInstrument.symbol, quantity);
    } catch (err) {
      setFormError(err instanceof ApiError ? err.message : 'Order submission failed.');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <aside className="flex h-full flex-col border-l border-[#242936] bg-[#131722]">
      <div className="border-b border-[#242936] px-4 py-3">
        <div className="flex items-center justify-between">
          <h2 className="text-xs font-semibold tracking-wider text-[#d1d4dc] uppercase">
            Order Ticket
          </h2>
          <span className="rounded bg-[#1e222d] px-1.5 py-0.5 font-mono text-[10px] text-amber-300">
            Cross · {leverage}x
          </span>
        </div>
      </div>

      <form onSubmit={handleSubmit} className="flex flex-1 flex-col gap-3 overflow-y-auto p-4">
        {/* Leverage Picker */}
        <div>
          <div className="mb-1 flex items-center justify-between">
            <label className="text-[11px] font-medium text-[#a5aab5]">Leverage</label>
            <span className="font-mono text-[10px] text-[#686d78]">Max {maxLeverage}x</span>
          </div>
          <div className="grid grid-cols-7 gap-1">
            {LEVERAGE_PRESETS.filter((lv) => lv <= maxLeverage).map((lv) => (
              <button
                key={lv}
                type="button"
                onClick={() => setLeverage(lv)}
                className={`cursor-pointer rounded py-1 font-mono text-[10px] font-semibold transition ${
                  leverage === lv
                    ? 'bg-[#2962ff] text-white'
                    : 'bg-[#1e222d] text-[#868993] hover:text-white'
                }`}
              >
                {lv}x
              </button>
            ))}
          </div>
        </div>

        {/* Buy/Long & Sell/Short */}
        <div className="grid grid-cols-2 gap-1.5 rounded-lg bg-[#0b0e14] p-1">
          <button
            type="button"
            onClick={() => {
              setSide('Buy');
              setFormError(null);
            }}
            className={`flex cursor-pointer items-center justify-center gap-1.5 rounded-md py-2 text-xs font-semibold transition ${
              side === 'Buy' ? 'bg-[#089981] text-white shadow-sm' : 'text-[#868993] hover:text-[#d1d4dc]'
            }`}
          >
            <ArrowUpCircle className="h-3.5 w-3.5" />
            Buy / Long
          </button>
          <button
            type="button"
            onClick={() => {
              setSide('Sell');
              setFormError(null);
            }}
            className={`flex cursor-pointer items-center justify-center gap-1.5 rounded-md py-2 text-xs font-semibold transition ${
              side === 'Sell' ? 'bg-[#f23645] text-white shadow-sm' : 'text-[#868993] hover:text-[#d1d4dc]'
            }`}
          >
            <ArrowDownCircle className="h-3.5 w-3.5" />
            Sell / Short
          </button>
        </div>

        {/* Order Type Pills */}
        <div className="grid grid-cols-3 gap-1 border-b border-[#242936] pb-3">
          {(
            [
              { id: 'Market', label: 'Market' },
              { id: 'Limit', label: 'Limit' },
              { id: 'StopLoss', label: 'Stop' },
            ] as const
          ).map((item) => (
            <button
              key={item.id}
              type="button"
              onClick={() => {
                setOrderType(item.id);
                setFormError(null);
                if (item.id === 'Limit' && !limitPrice && quote) {
                  setLimitPrice(
                    String(quantizeToStep(side === 'Buy' ? quote.bidPrice : quote.askPrice, tickSize, 'round')),
                  );
                }
                if (item.id === 'StopLoss' && !stopPrice && quote) {
                  const defaultStop = side === 'Sell' ? quote.bidPrice * 0.98 : quote.askPrice * 1.02;
                  setStopPrice(String(quantizeToStep(defaultStop, tickSize, 'round')));
                }
              }}
              className={`cursor-pointer rounded py-1.5 text-[11px] font-medium transition ${
                orderType === item.id
                  ? 'border border-[#2962ff]/50 bg-[#2962ff]/15 text-[#7aa2ff]'
                  : 'border border-transparent bg-[#1e222d] text-[#868993] hover:text-white'
              }`}
            >
              {item.label}
            </button>
          ))}
        </div>

        {/* Best Bid / Ask */}
        <div className="grid grid-cols-2 gap-2">
          <button
            type="button"
            disabled={!quote || orderType === 'Market'}
            onClick={() => quote && handleQuoteFill(quote.bidPrice)}
            className="flex cursor-pointer flex-col items-start rounded-md border border-[#242936] bg-[#0b0e14] px-2.5 py-1.5 transition hover:border-[#f23645]/50 disabled:cursor-default"
          >
            <span className="text-[10px] text-[#868993] uppercase">Bid (Short)</span>
            <span className="font-mono text-xs font-semibold text-[#f23645] tabular-nums">
              {formatPrice(quote?.bidPrice, tickSize)}
            </span>
          </button>
          <button
            type="button"
            disabled={!quote || orderType === 'Market'}
            onClick={() => quote && handleQuoteFill(quote.askPrice)}
            className="flex cursor-pointer flex-col items-start rounded-md border border-[#242936] bg-[#0b0e14] px-2.5 py-1.5 transition hover:border-[#089981]/50 disabled:cursor-default"
          >
            <span className="text-[10px] text-[#868993] uppercase">Ask (Long)</span>
            <span className="font-mono text-xs font-semibold text-[#089981] tabular-nums">
              {formatPrice(quote?.askPrice, tickSize)}
            </span>
          </button>
        </div>

        {/* Conditional Price */}
        {orderType === 'Limit' && (
          <div>
            <div className="mb-1 flex items-center justify-between">
              <label className="text-[11px] font-medium text-[#a5aab5]">Limit Price</label>
              <span className="font-mono text-[10px] text-[#686d78]">Tick {tickSize}</span>
            </div>
            <input
              type="number"
              step={tickSize}
              min="0"
              value={limitPrice}
              onChange={(e) => setLimitPrice(e.target.value)}
              placeholder="0.00"
              className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-3 py-2 font-mono text-sm text-white tabular-nums outline-none focus:border-[#2962ff]"
            />
          </div>
        )}

        {orderType === 'StopLoss' && (
          <div>
            <div className="mb-1 flex items-center justify-between">
              <label className="text-[11px] font-medium text-[#a5aab5]">Stop Trigger Price</label>
              <span className="font-mono text-[10px] text-[#686d78]">Tick {tickSize}</span>
            </div>
            <input
              type="number"
              step={tickSize}
              min="0"
              value={stopPrice}
              onChange={(e) => setStopPrice(e.target.value)}
              placeholder="0.00"
              className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-3 py-2 font-mono text-sm text-white tabular-nums outline-none focus:border-amber-400"
            />
            <p className="mt-1 flex items-start gap-1 text-[10px] leading-snug text-[#868993]">
              <Info className="mt-0.5 h-3 w-3 shrink-0 text-amber-400" />
              {side === 'Sell'
                ? 'Triggers when live Bid falls to or below stop price.'
                : 'Triggers when live Ask rises to or above stop price.'}
            </p>
          </div>
        )}

        {/* Quantity with Quick - / + Lot Stepper & Sticky Value */}
        <div>
          <div className="mb-1 flex items-center justify-between">
            <label className="text-[11px] font-medium text-[#a5aab5]">Size ({symbol || '—'})</label>
            <span className="font-mono text-[10px] text-[#686d78]">
              Min {formatQuantity(minQty, lotSize)}
            </span>
          </div>

          <div className="flex items-stretch gap-1">
            <button
              type="button"
              onClick={() => handleStep(-1)}
              title={`Decrease by ${activeStep}`}
              className="flex w-9 shrink-0 cursor-pointer items-center justify-center rounded-md border border-[#2e3446] bg-[#1e222d] text-[#d1d4dc] transition hover:border-rose-500/50 hover:bg-rose-500/10 hover:text-white"
            >
              <Minus className="h-3.5 w-3.5" />
            </button>
            <input
              type="number"
              step={lotSize}
              min="0"
              value={quantity}
              onChange={(e) => updateQuantity(e.target.value)}
              placeholder="0.00"
              className="min-w-0 flex-1 rounded-md border border-[#2e3446] bg-[#0b0e14] px-2.5 py-2 text-center font-mono text-sm text-white tabular-nums outline-none focus:border-[#2962ff]"
            />
            <button
              type="button"
              onClick={() => handleStep(1)}
              title={`Increase by ${activeStep}`}
              className="flex w-9 shrink-0 cursor-pointer items-center justify-center rounded-md border border-[#2e3446] bg-[#1e222d] text-[#d1d4dc] transition hover:border-emerald-500/50 hover:bg-emerald-500/10 hover:text-white"
            >
              <Plus className="h-3.5 w-3.5" />
            </button>
          </div>

          {/* Quick Lot Presets (updates order size AND +/- step) */}
          <div className="mt-1.5 flex items-center gap-1">
            <span
              className="mr-0.5 text-[10px] text-[#686d78]"
              title="Click to set order size and +/- increment step"
            >
              Lot
            </span>
            {stepPresets.map((step) => (
              <button
                key={step}
                type="button"
                onClick={() => {
                  setActiveStep(step);
                  updateQuantity(String(step));
                  setFormError(null);
                }}
                title={`Set size to ${step} (and step to ${step})`}
                className={`flex-1 cursor-pointer rounded py-0.5 font-mono text-[10px] transition ${
                  activeStep === step
                    ? 'bg-[#2962ff]/20 text-[#7aa2ff] ring-1 ring-[#2962ff]/40'
                    : 'bg-[#1a1f2b] text-[#868993] hover:text-white'
                }`}
              >
                {step}
              </button>
            ))}
          </div>

          {/* % Quick Sizing */}
          <div className="mt-1.5 grid grid-cols-4 gap-1.5">
            {[25, 50, 75, 100].map((pct) => (
              <button
                key={pct}
                type="button"
                disabled={!isAuthenticated}
                onClick={() => handleQuickSize(pct)}
                className="cursor-pointer rounded border border-[#242936] bg-[#1e222d] py-1 font-mono text-[10px] font-medium text-[#a5aab5] transition hover:border-[#2962ff]/50 hover:text-white disabled:opacity-40"
              >
                {pct}%
              </button>
            ))}
          </div>
        </div>

        {/* Reduce-Only Toggle */}
        <label className="flex cursor-pointer items-center justify-between rounded-md border border-[#242936] bg-[#0b0e14] px-2.5 py-2 text-[11px] text-[#d1d4dc]">
          <span>Reduce-Only</span>
          <input
            type="checkbox"
            checked={reduceOnly}
            onChange={(e) => {
              setReduceOnly(e.target.checked);
              if (e.target.checked) setTpSlEnabled(false);
            }}
            className="accent-[#2962ff]"
          />
        </label>

        {/* Optional Bracket TP / SL */}
        {canAttachTpSl && (
          <div className="rounded-md border border-[#242936] bg-[#0b0e14] px-2.5 py-2">
            <label className="flex cursor-pointer items-center justify-between text-[11px] text-[#d1d4dc]">
              <span className="font-medium">TP / SL (Bracket OCO)</span>
              <input
                type="checkbox"
                checked={tpSlEnabled}
                onChange={(e) => setTpSlEnabled(e.target.checked)}
                className="accent-[#089981]"
              />
            </label>
            {tpSlEnabled && (
              <div className="mt-2.5 grid grid-cols-2 gap-2">
                <div>
                  <label className="mb-1 block text-[10px] font-medium text-[#089981]">
                    Take Profit
                  </label>
                  <input
                    type="number"
                    step={tickSize}
                    min="0"
                    value={takeProfitPrice}
                    onChange={(e) => setTakeProfitPrice(e.target.value)}
                    placeholder={
                      referencePrice > 0
                        ? String(
                            quantizeToStep(
                              referencePrice * (side === 'Buy' ? 1.04 : 0.96),
                              tickSize,
                              'round',
                            ),
                          )
                        : 'Optional'
                    }
                    className="w-full rounded border border-[#2e3446] bg-[#131722] px-2 py-1.5 font-mono text-xs text-white tabular-nums outline-none focus:border-[#089981]"
                  />
                  {estimatedTpPnl !== null && (
                    <span
                      className={`mt-0.5 block font-mono text-[10px] tabular-nums ${
                        estimatedTpPnl >= 0 ? 'text-[#089981]' : 'text-[#f23645]'
                      }`}
                    >
                      Est. {formatCurrency(estimatedTpPnl, { signed: true })}
                    </span>
                  )}
                </div>
                <div>
                  <label className="mb-1 block text-[10px] font-medium text-[#f23645]">
                    Stop Loss
                  </label>
                  <input
                    type="number"
                    step={tickSize}
                    min="0"
                    value={stopLossPrice}
                    onChange={(e) => setStopLossPrice(e.target.value)}
                    placeholder={
                      referencePrice > 0
                        ? String(
                            quantizeToStep(
                              referencePrice * (side === 'Buy' ? 0.98 : 1.02),
                              tickSize,
                              'round',
                            ),
                          )
                        : 'Optional'
                    }
                    className="w-full rounded border border-[#2e3446] bg-[#131722] px-2 py-1.5 font-mono text-xs text-white tabular-nums outline-none focus:border-[#f23645]"
                  />
                  {estimatedSlPnl !== null && (
                    <span
                      className={`mt-0.5 block font-mono text-[10px] tabular-nums ${
                        estimatedSlPnl >= 0 ? 'text-[#089981]' : 'text-[#f23645]'
                      }`}
                    >
                      Est. {formatCurrency(estimatedSlPnl, { signed: true })}
                    </span>
                  )}
                </div>
              </div>
            )}
          </div>
        )}

        {/* Margin Preview */}
        <div className="space-y-1.5 rounded-md border border-[#242936] bg-[#0b0e14] p-3 text-[11px]">
          <SummaryRow
            label="Effective Avail."
            value={isAuthenticated ? formatCurrency(effectiveAvailable) : '—'}
          />
          <SummaryRow
            label="Notional Value"
            value={estimatedNotional > 0 ? formatCurrency(estimatedNotional) : '—'}
          />
          <SummaryRow
            label={reduceOnly ? 'Order Margin (Reduce)' : `Req. Margin (${leverage}x)`}
            value={reduceOnly ? '$0.00' : requiredOrderMargin > 0 ? formatCurrency(requiredOrderMargin) : '—'}
            strong
          />
          <SummaryRow
            label="Est. Liq. Price"
            value={previewLiqPrice ? formatPrice(previewLiqPrice, tickSize) : '—'}
            valueClass="text-amber-300"
          />
          <SummaryRow
            label={`Commission (${(feeRate * 100).toFixed(2)}%)`}
            value={formatCurrency(estimatedFee)}
          />
        </div>

        {formError && (
          <div className="flex items-start gap-2 rounded-md border border-rose-500/35 bg-rose-500/10 p-2.5 text-[11px] leading-snug text-rose-300">
            <AlertCircle className="mt-0.5 h-3.5 w-3.5 shrink-0" />
            <span>{formError}</span>
          </div>
        )}

        <div className="mt-auto pt-1">
          {isAuthenticated ? (
            <button
              type="submit"
              disabled={submitting || !selectedInstrument}
              className={`w-full cursor-pointer rounded-md py-2.5 text-xs font-semibold text-white transition disabled:opacity-50 ${
                side === 'Buy'
                  ? 'bg-[#089981] hover:bg-[#07856f]'
                  : 'bg-[#f23645] hover:bg-[#da2e3c]'
              }`}
            >
              {submitting
                ? 'Submitting…'
                : `${side === 'Buy' ? 'Long / Buy' : 'Short / Sell'} ${symbol}`}
            </button>
          ) : (
            <button
              type="button"
              onClick={() => openAuthModal('register')}
              className="flex w-full cursor-pointer items-center justify-center gap-2 rounded-md bg-[#2962ff] py-2.5 text-xs font-semibold text-white transition hover:bg-[#1e53e5]"
            >
              <Lock className="h-3.5 w-3.5" />
              Sign In to Trade ($100k Virtual)
            </button>
          )}
        </div>
      </form>
    </aside>
  );
}

function SummaryRow({
  label,
  value,
  strong,
  valueClass,
}: {
  label: string;
  value: string;
  strong?: boolean;
  valueClass?: string;
}) {
  return (
    <div className="flex items-center justify-between gap-2">
      <span className={strong ? 'font-medium text-[#d1d4dc]' : 'text-[#868993]'}>{label}</span>
      <span
        className={`font-mono tabular-nums ${
          valueClass ?? (strong ? 'font-semibold text-white' : 'text-[#d1d4dc]')
        }`}
      >
        {value}
      </span>
    </div>
  );
}
