import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { API_BASE_URL, ApiError, api } from '../lib/apiClient';
import { formatCurrency, formatPrice, formatQuantity, quoteMidPrice } from '../lib/format';
import type {
  AccountLiquidatedEvent,
  BalanceUpdatedEvent,
  CandleInterval,
  FriendRequestsResponse,
  HubConnectionStatus,
  InstrumentResponse,
  LeaderboardEntryDto,
  LedgerEntryDto,
  MarketQuoteDto,
  OrderResponse,
  OrderUpdatedEvent,
  PlaceOrderRequest,
  PortfolioReconciliationReport,
  PortfolioSummaryResponse,
  PositionResponse,
  PositionUpdatedEvent,
  RealtimeEventEnvelope,
  ToastMessage,
  TradeDto,
  TradeExecutedEvent,
} from '../types/api';
import { useAuth } from './AuthContext';

export type QuoteDirection = 'up' | 'down' | 'flat';

export interface QuoteWithMeta {
  quote: MarketQuoteDto;
  direction: QuoteDirection;
  tickSeq: number;
}

interface TradingContextValue {
  instruments: InstrumentResponse[];
  instrumentsLoading: boolean;
  instrumentsError: string | null;
  selectedSymbol: string;
  setSelectedSymbol: (symbol: string) => void;
  selectedInstrument: InstrumentResponse | null;
  selectedInterval: CandleInterval;
  setSelectedInterval: (interval: CandleInterval) => void;
  quotesBySymbol: Record<string, QuoteWithMeta>;
  marketStatus: HubConnectionStatus;
  tradingStatus: HubConnectionStatus;
  portfolio: PortfolioSummaryResponse | null;
  activeOrders: OrderResponse[];
  orderHistory: OrderResponse[];
  orderHistoryHasMore: boolean;
  trades: TradeDto[];
  tradesHasMore: boolean;
  ledger: LedgerEntryDto[];
  ledgerHasMore: boolean;
  reconciliation: PortfolioReconciliationReport | null;
  reconciliationModalOpen: boolean;
  setReconciliationModalOpen: (open: boolean) => void;
  leaderboard: LeaderboardEntryDto[];
  friendRequests: FriendRequestsResponse;
  friendsDrawerOpen: boolean;
  setFriendsDrawerOpen: (open: boolean) => void;
  refreshSocial: () => Promise<void>;
  toasts: ToastMessage[];
  dismissToast: (id: string) => void;
  pushToast: (toast: Omit<ToastMessage, 'id'>) => void;
  placeOrder: (request: PlaceOrderRequest) => Promise<OrderResponse>;
  cancelOrder: (orderId: string) => Promise<OrderResponse>;
  closePosition: (symbol: string, cancelActiveOrders: boolean, quantity?: number | null) => Promise<void>;
  setPositionTpSl: (symbol: string, takeProfitPrice: number | null, stopLossPrice: number | null) => Promise<void>;
  refreshBlotter: () => Promise<void>;
  loadMoreOrderHistory: () => Promise<void>;
  loadMoreTrades: () => Promise<void>;
  loadMoreLedger: () => Promise<void>;
  fetchReconciliation: () => Promise<PortfolioReconciliationReport | null>;
}

const TradingContext = createContext<TradingContextValue | null>(null);
const ACTIVE_STATUSES = new Set(['PendingTrigger', 'Open', 'PartiallyFilled']);

function createToastId(): string {
  return `${Date.now()}-${Math.random().toString(16).slice(2)}`;
}

function mergeOrdersByRecency(existing: OrderResponse[], incoming: OrderResponse[]): OrderResponse[] {
  const byId = new Map<string, OrderResponse>();
  for (const item of existing) byId.set(item.id, item);
  for (const item of incoming) byId.set(item.id, item);
  return Array.from(byId.values()).sort((a, b) => b.sequenceNumber - a.sequenceNumber);
}

function calcLiqPrice(
  netQty: number,
  entryPrice: number,
  mmr: number,
  otherCrossEquity: number,
): number | null {
  if (netQty === 0 || entryPrice <= 0 || mmr <= 0 || mmr >= 1) return null;
  if (netQty > 0) {
    const raw = (entryPrice - otherCrossEquity / netQty) / (1 - mmr);
    return raw <= 0 ? null : raw;
  }
  const absQty = -netQty;
  const raw = (entryPrice + otherCrossEquity / absQty) / (1 + mmr);
  return raw <= 0 ? null : raw;
}

export function TradingProvider({ children }: { children: ReactNode }) {
  const { isAuthenticated, isInitializing, user, getValidAccessToken } = useAuth();

  const [instruments, setInstruments] = useState<InstrumentResponse[]>([]);
  const [instrumentsLoading, setInstrumentsLoading] = useState(true);
  const [instrumentsError, setInstrumentsError] = useState<string | null>(null);
  const [selectedSymbol, setSelectedSymbol] = useState('BTCUSDT');
  const [selectedInterval, setSelectedInterval] = useState<CandleInterval>('1m');
  const [quotesBySymbol, setQuotesBySymbol] = useState<Record<string, QuoteWithMeta>>({});
  const [marketStatus, setMarketStatus] = useState<HubConnectionStatus>('disconnected');
  const [tradingStatus, setTradingStatus] = useState<HubConnectionStatus>('disconnected');

  const [rawPortfolio, setRawPortfolio] = useState<PortfolioSummaryResponse | null>(null);
  const [activeOrders, setActiveOrders] = useState<OrderResponse[]>([]);
  const [orderHistory, setOrderHistory] = useState<OrderResponse[]>([]);
  const [orderHistoryCursor, setOrderHistoryCursor] = useState<number | null>(null);
  const [orderHistoryHasMore, setOrderHistoryHasMore] = useState(false);

  const [trades, setTrades] = useState<TradeDto[]>([]);
  const [tradesCursor, setTradesCursor] = useState<number | null>(null);
  const [tradesHasMore, setTradesHasMore] = useState(false);

  const [ledger, setLedger] = useState<LedgerEntryDto[]>([]);
  const [ledgerCursor, setLedgerCursor] = useState<number | null>(null);
  const [ledgerHasMore, setLedgerHasMore] = useState(false);

  const [reconciliation, setReconciliation] = useState<PortfolioReconciliationReport | null>(null);
  const [reconciliationModalOpen, setReconciliationModalOpen] = useState(false);
  const [leaderboard, setLeaderboard] = useState<LeaderboardEntryDto[]>([]);
  const [friendRequests, setFriendRequests] = useState<FriendRequestsResponse>({
    incoming: [],
    outgoing: [],
  });
  const [friendsDrawerOpen, setFriendsDrawerOpen] = useState(false);
  const [toasts, setToasts] = useState<ToastMessage[]>([]);

  const instrumentsRef = useRef<InstrumentResponse[]>([]);
  instrumentsRef.current = instruments;

  const dismissToast = useCallback((id: string) => {
    setToasts((prev) => prev.filter((t) => t.id !== id));
  }, []);

  const pushToast = useCallback(
    (toast: Omit<ToastMessage, 'id'>) => {
      const id = createToastId();
      setToasts((prev) => [{ ...toast, id }, ...prev].slice(0, 5));
      window.setTimeout(() => dismissToast(id), 5500);
    },
    [dismissToast],
  );

  // Load 20 Binance USD-M Perpetual Futures contracts
  useEffect(() => {
    let cancelled = false;
    (async () => {
      setInstrumentsLoading(true);
      setInstrumentsError(null);
      try {
        const list = await api.instruments.getAll();
        if (cancelled) return;
        setInstruments(list);
        if (list.length > 0 && !list.some((i) => i.symbol === selectedSymbol)) {
          setSelectedSymbol(list[0].symbol);
        }
        const initialQuotes: Record<string, QuoteWithMeta> = {};
        for (const inst of list) {
          if (inst.latestQuote) {
            initialQuotes[inst.symbol] = {
              quote: inst.latestQuote,
              direction: 'flat',
              tickSeq: 1,
            };
          }
        }
        if (Object.keys(initialQuotes).length > 0) {
          setQuotesBySymbol((prev) => ({ ...initialQuotes, ...prev }));
        }
      } catch (err) {
        if (!cancelled) {
          setInstrumentsError(
            err instanceof ApiError
              ? err.message
              : import.meta.env.DEV
                ? 'Unable to reach PerpArena API. Make sure the backend is running on localhost:5080.'
                : 'Unable to reach PerpArena API. Please refresh or try again shortly.',
          );
        }
      } finally {
        if (!cancelled) setInstrumentsLoading(false);
      }
    })();

    return () => {
      cancelled = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const instrumentSymbolsKey = useMemo(
    () => instruments.map((i) => i.symbol).sort().join(','),
    [instruments],
  );

  // Public MarketHub SignalR connection
  useEffect(() => {
    if (!instrumentSymbolsKey) return;

    const symbols = instrumentSymbolsKey.split(',');
    let disposed = false;
    let retryTimer: number | null = null;
    let retryDelayMs = 1000;

    const connection: HubConnection = new HubConnectionBuilder()
      .withUrl(`${API_BASE_URL}/hubs/market`)
      .withAutomaticReconnect([0, 1000, 2500, 5000, 10000])
      .configureLogging(LogLevel.Warning)
      .build();

    const subscribeAll = async () => {
      if (connection.state !== HubConnectionState.Connected) return;
      await Promise.allSettled(symbols.map((sym) => connection.invoke('SubscribeSymbol', sym)));
    };

    const scheduleRetry = () => {
      if (disposed || retryTimer !== null) return;
      const delay = retryDelayMs;
      retryDelayMs = Math.min(retryDelayMs * 2, 10000);
      retryTimer = window.setTimeout(() => {
        retryTimer = null;
        startConnection();
      }, delay);
    };

    const startConnection = () => {
      if (disposed || connection.state !== HubConnectionState.Disconnected) return;
      setMarketStatus('connecting');
      connection
        .start()
        .then(async () => {
          if (disposed) return;
          retryDelayMs = 1000;
          setMarketStatus('connected');
          await subscribeAll();
        })
        .catch(() => {
          if (disposed) return;
          setMarketStatus('disconnected');
          scheduleRetry();
        });
    };

    connection.on('MarketQuoteUpdated', (quote: MarketQuoteDto) => {
      if (disposed) return;
      setQuotesBySymbol((prev) => {
        const existing = prev[quote.symbol];
        const prevMid = existing
          ? existing.quote.markPrice || quoteMidPrice(existing.quote.bidPrice, existing.quote.askPrice)
          : 0;
        const nextMid = quote.markPrice || quoteMidPrice(quote.bidPrice, quote.askPrice);
        let direction: QuoteDirection = existing?.direction ?? 'flat';
        if (existing) {
          if (nextMid > prevMid) direction = 'up';
          else if (nextMid < prevMid) direction = 'down';
        }
        return {
          ...prev,
          [quote.symbol]: {
            quote,
            direction,
            tickSeq: (existing?.tickSeq ?? 0) + 1,
          },
        };
      });
    });

    connection.onreconnecting(() => !disposed && setMarketStatus('reconnecting'));
    connection.onreconnected(async () => {
      if (!disposed) {
        retryDelayMs = 1000;
        setMarketStatus('connected');
        await subscribeAll();
      }
    });
    connection.onclose(() => {
      if (!disposed) {
        setMarketStatus('disconnected');
        scheduleRetry();
      }
    });

    startConnection();

    return () => {
      disposed = true;
      if (retryTimer !== null) window.clearTimeout(retryTimer);
      void connection.stop();
    };
  }, [instrumentSymbolsKey]);

  const refreshBlotter = useCallback(async () => {
    if (!isAuthenticated) return;

    const [portfolioRes, activeRes, historyRes, tradesRes, ledgerRes] = await Promise.allSettled([
      api.portfolio.getSummary(),
      api.orders.list({ activeOnly: true, pageSize: 50 }),
      api.orders.list({ activeOnly: false, pageSize: 30 }),
      api.portfolio.getTrades({ pageSize: 30 }),
      api.accounts.getLedger(null, 30),
    ]);

    if (portfolioRes.status === 'fulfilled') setRawPortfolio(portfolioRes.value);
    if (activeRes.status === 'fulfilled') setActiveOrders(activeRes.value.items);
    if (historyRes.status === 'fulfilled') {
      setOrderHistory(historyRes.value.items);
      setOrderHistoryCursor(historyRes.value.nextBeforeSequence);
      setOrderHistoryHasMore(historyRes.value.hasMore);
    }
    if (tradesRes.status === 'fulfilled') {
      setTrades(tradesRes.value.items);
      setTradesCursor(tradesRes.value.nextBeforeSequence);
      setTradesHasMore(tradesRes.value.hasMore);
    }
    if (ledgerRes.status === 'fulfilled') {
      setLedger(ledgerRes.value.items);
      setLedgerCursor(ledgerRes.value.nextBeforeSequence);
      setLedgerHasMore(ledgerRes.value.hasMore);
    }
  }, [isAuthenticated]);

  const refreshSocial = useCallback(async () => {
    if (!isAuthenticated) return;
    const [lbRes, reqRes] = await Promise.allSettled([
      api.social.getLeaderboard(),
      api.social.getRequests(),
    ]);
    if (lbRes.status === 'fulfilled') setLeaderboard(lbRes.value);
    if (reqRes.status === 'fulfilled') setFriendRequests(reqRes.value);
  }, [isAuthenticated]);

  const fetchReconciliation = useCallback(async () => {
    if (!isAuthenticated) return null;
    try {
      const report = await api.portfolio.getReconciliation();
      setReconciliation(report);
      return report;
    } catch (err) {
      pushToast({
        tone: 'error',
        title: 'Reconciliation Failed',
        description: err instanceof ApiError ? err.message : 'Could not run audit check.',
      });
      return null;
    }
  }, [isAuthenticated, pushToast]);

  // Authenticated TradingHub SignalR connection
  useEffect(() => {
    if (isInitializing) {
      if (isAuthenticated) {
        setTradingStatus('connecting');
      }
      return;
    }

    if (!isAuthenticated || !user?.accountId) {
      setRawPortfolio(null);
      setActiveOrders([]);
      setOrderHistory([]);
      setTrades([]);
      setLedger([]);
      setReconciliation(null);
      setLeaderboard([]);
      setFriendRequests({ incoming: [], outgoing: [] });
      setTradingStatus('disconnected');
      return;
    }

    let disposed = false;
    let softRefreshTimer: number | null = null;
    let retryTimer: number | null = null;
    let retryDelayMs = 1000;

    const scheduleSoftRefresh = () => {
      if (softRefreshTimer !== null) window.clearTimeout(softRefreshTimer);
      softRefreshTimer = window.setTimeout(() => {
        softRefreshTimer = null;
        if (!disposed) {
          void refreshBlotter();
          void refreshSocial();
        }
      }, 250);
    };

    void refreshBlotter();
    void refreshSocial();

    const connection: HubConnection = new HubConnectionBuilder()
      .withUrl(`${API_BASE_URL}/hubs/trading`, {
        accessTokenFactory: () => getValidAccessToken(),
      })
      .withAutomaticReconnect([0, 1000, 2500, 5000, 10000])
      .configureLogging(LogLevel.Warning)
      .build();

    const scheduleRetry = () => {
      if (disposed || retryTimer !== null) return;
      const delay = retryDelayMs;
      retryDelayMs = Math.min(retryDelayMs * 2, 10000);
      retryTimer = window.setTimeout(() => {
        retryTimer = null;
        startConnection();
      }, delay);
    };

    const startConnection = () => {
      if (disposed || connection.state !== HubConnectionState.Disconnected) return;
      setTradingStatus('connecting');
      connection
        .start()
        .then(() => {
          if (disposed) return;
          retryDelayMs = 1000;
          setTradingStatus('connected');
        })
        .catch(() => {
          if (disposed) return;
          setTradingStatus('disconnected');
          scheduleRetry();
        });
    };

    connection.on('BalanceUpdated', (envelope: RealtimeEventEnvelope<BalanceUpdatedEvent>) => {
      if (disposed) return;
      const evt = envelope.data;
      setRawPortfolio((prev) => {
        if (!prev) return prev;
        return {
          ...prev,
          availableBalance: evt.availableBalance,
          reservedBalance: evt.reservedBalance,
          positionMargin: evt.positionMargin,
          walletBalance: evt.totalBalance,
          totalEquity: evt.totalBalance + prev.totalUnrealizedPnl,
          asOfUtc: evt.updatedAt,
        };
      });
    });

    connection.on('PositionUpdated', (envelope: RealtimeEventEnvelope<PositionUpdatedEvent>) => {
      if (disposed) return;
      const evt = envelope.data;
      setRawPortfolio((prev) => {
        if (!prev) return prev;
        const others = prev.openPositions.filter((p) => p.symbol !== evt.symbol);
        if (evt.netQuantity === 0) {
          return {
            ...prev,
            openPositions: others,
            openPositionCount: others.length,
            asOfUtc: evt.updatedAt,
          };
        }
        const existing = prev.openPositions.find((p) => p.symbol === evt.symbol);
        const inst = instrumentsRef.current.find((i) => i.symbol === evt.symbol);
        const updatedPos: PositionResponse = {
          positionId: existing?.positionId ?? evt.instrumentId,
          instrumentId: evt.instrumentId,
          symbol: evt.symbol,
          instrumentName: existing?.instrumentName ?? inst?.name ?? evt.symbol,
          side: evt.side,
          netQuantity: evt.netQuantity,
          absoluteQuantity: evt.absoluteQuantity,
          leverage: evt.leverage,
          initialMargin: evt.initialMargin,
          maintenanceMargin: existing?.maintenanceMargin ?? 0,
          averageEntryPrice: evt.averageEntryPrice,
          markPrice: existing?.markPrice ?? null,
          liquidationPrice: existing?.liquidationPrice ?? null,
          notionalValue: existing?.notionalValue ?? null,
          unrealizedPnl: existing?.unrealizedPnl ?? null,
          roePercent: existing?.roePercent ?? null,
          cumulativeRealizedPnl: evt.cumulativeRealizedPnl,
          isQuoteStaleOrMissing: false,
          updatedAt: evt.updatedAt,
        };
        const nextPositions = [...others, updatedPos].sort((a, b) => a.symbol.localeCompare(b.symbol));
        return {
          ...prev,
          openPositions: nextPositions,
          openPositionCount: nextPositions.length,
          asOfUtc: evt.updatedAt,
        };
      });
      scheduleSoftRefresh();
    });

    connection.on('OrderUpdated', (envelope: RealtimeEventEnvelope<OrderUpdatedEvent>) => {
      if (disposed) return;
      const evt = envelope.data;
      const isActive = ACTIVE_STATUSES.has(evt.status);
      setActiveOrders((prev) => {
        const idx = prev.findIndex((o) => o.id === evt.orderId);
        if (!isActive) return idx === -1 ? prev : prev.filter((o) => o.id !== evt.orderId);
        if (idx === -1) return prev;
        const next = [...prev];
        next[idx] = {
          ...next[idx],
          status: evt.status,
          filledQuantity: evt.filledQuantity,
          remainingQuantity: evt.remainingQuantity,
          averageFillPrice: evt.averageFillPrice,
          rejectionReason: evt.rejectionReason,
          updatedAt: evt.updatedAt,
        };
        return next;
      });
      if (evt.status === 'Rejected') {
        pushToast({
          tone: 'error',
          title: `Order Rejected · ${evt.symbol}`,
          description: evt.rejectionReason ?? 'Order could not be executed.',
        });
      }
      scheduleSoftRefresh();
    });

    connection.on('TradeExecuted', (envelope: RealtimeEventEnvelope<TradeExecutedEvent>) => {
      if (disposed) return;
      const evt = envelope.data;
      const inst = instrumentsRef.current.find((i) => i.symbol === evt.symbol);
      pushToast({
        tone: evt.isLiquidation ? 'warning' : 'success',
        title: evt.isLiquidation
          ? `LIQUIDATED · ${evt.symbol}`
          : `${evt.side === 'Buy' ? 'Bought / Long' : 'Sold / Short'} ${formatQuantity(evt.quantity, inst?.lotSize)} ${evt.symbol}`,
        description: `Fill @ ${formatPrice(evt.executionPrice, inst?.tickSize)} (${formatCurrency(evt.grossAmount)})`,
      });
      scheduleSoftRefresh();
    });

    connection.on('AccountLiquidated', (envelope: RealtimeEventEnvelope<AccountLiquidatedEvent>) => {
      if (disposed) return;
      const evt = envelope.data;
      pushToast({
        tone: 'error',
        title: 'Cross-Margin Liquidation Executed',
        description: `Closed ${evt.positionsClosedCount} position(s), cancelled ${evt.ordersCancelledCount} order(s). Remaining wallet: ${formatCurrency(evt.remainingWalletBalance)}.`,
      });
      scheduleSoftRefresh();
    });

    connection.on('LeaderboardUpdated', (entries: LeaderboardEntryDto[]) => {
      if (!disposed && Array.isArray(entries)) {
        setLeaderboard(entries);
      }
    });

    connection.onreconnecting(() => !disposed && setTradingStatus('reconnecting'));
    connection.onreconnected(async () => {
      if (!disposed) {
        retryDelayMs = 1000;
        setTradingStatus('connected');
        try {
          const snapshot = await connection.invoke<PortfolioSummaryResponse>('GetPortfolioSnapshot');
          if (!disposed && snapshot) setRawPortfolio(snapshot);
        } catch {
          // fallback below
        }
        await refreshBlotter();
      }
    });
    connection.onclose(() => {
      if (!disposed) {
        setTradingStatus('disconnected');
        scheduleRetry();
      }
    });

    startConnection();

    return () => {
      disposed = true;
      if (softRefreshTimer !== null) window.clearTimeout(softRefreshTimer);
      if (retryTimer !== null) window.clearTimeout(retryTimer);
      void connection.stop();
    };
  }, [isAuthenticated, isInitializing, user?.accountId, getValidAccessToken, refreshBlotter, refreshSocial, pushToast]);

  // Live Cross-Margin Mark-to-Market overlay driven by MarketHub ticks
  const portfolio = useMemo<PortfolioSummaryResponse | null>(() => {
    if (!rawPortfolio) return null;

    let totalUnrealizedPnl = 0;
    let totalMaintenanceMargin = 0;
    let totalNotional = 0;
    let hasComplete = true;

    const intermediate = rawPortfolio.openPositions.map((pos) => {
      const liveQuote = quotesBySymbol[pos.symbol]?.quote;
      const inst = instruments.find((i) => i.symbol === pos.symbol);
      const mmr = inst?.maintenanceMarginRate ?? 0.005;
      const mark = liveQuote
        ? liveQuote.markPrice || quoteMidPrice(liveQuote.bidPrice, liveQuote.askPrice)
        : pos.markPrice;

      if (mark !== null && mark !== undefined && mark > 0) {
        const uPnl = (mark - pos.averageEntryPrice) * pos.netQuantity;
        const mm = pos.absoluteQuantity * mark * mmr;
        const notional = pos.absoluteQuantity * mark;
        totalUnrealizedPnl += uPnl;
        totalMaintenanceMargin += mm;
        totalNotional += notional;
        return { pos, mark, uPnl, mm, notional, mmr, stale: false };
      }

      hasComplete = false;
      return { pos, mark: null, uPnl: 0, mm: 0, notional: 0, mmr, stale: true };
    });

    const walletBalance = rawPortfolio.walletBalance;
    const totalEquity = walletBalance + totalUnrealizedPnl;
    const marginRatioPercent =
      totalEquity > 0 ? (totalMaintenanceMargin / totalEquity) * 100 : totalMaintenanceMargin > 0 ? 100 : 0;
    const effectiveAvailableMargin = Math.max(
      0,
      rawPortfolio.availableBalance + Math.min(0, totalUnrealizedPnl),
    );

    const livePositions: PositionResponse[] = intermediate.map((item) => {
      const tpOrder = activeOrders.find(
        (o) => o.symbol === item.pos.symbol && o.reduceOnly && o.type === 'TakeProfit' && o.stopPrice !== null,
      );
      const slOrder = activeOrders.find(
        (o) => o.symbol === item.pos.symbol && o.reduceOnly && o.type === 'StopLoss' && o.stopPrice !== null,
      );
      const takeProfitPrice = tpOrder?.stopPrice ?? item.pos.takeProfitPrice ?? null;
      const stopLossPrice = slOrder?.stopPrice ?? item.pos.stopLossPrice ?? null;

      if (item.stale || item.mark === null) {
        return { ...item.pos, takeProfitPrice, stopLossPrice, isQuoteStaleOrMissing: true };
      }
      const otherCrossEquity =
        walletBalance + (totalUnrealizedPnl - item.uPnl) - (totalMaintenanceMargin - item.mm);
      const liqPrice = calcLiqPrice(
        item.pos.netQuantity,
        item.pos.averageEntryPrice,
        item.mmr,
        otherCrossEquity,
      );
      const roePercent =
        item.pos.initialMargin > 0 ? (item.uPnl / item.pos.initialMargin) * 100 : 0;

      return {
        ...item.pos,
        markPrice: item.mark,
        maintenanceMargin: item.mm,
        notionalValue: item.notional,
        unrealizedPnl: item.uPnl,
        roePercent,
        liquidationPrice: liqPrice,
        takeProfitPrice,
        stopLossPrice,
        isQuoteStaleOrMissing: false,
      };
    });

    return {
      ...rawPortfolio,
      openPositions: livePositions,
      openPositionCount: livePositions.length,
      totalPositionsNotional: totalNotional,
      totalMaintenanceMargin,
      marginRatioPercent,
      effectiveAvailableMargin,
      totalUnrealizedPnl,
      totalEquity,
      hasCompleteMarketValuation: hasComplete,
    };
  }, [rawPortfolio, quotesBySymbol, instruments, activeOrders]);

  const placeOrder = useCallback(
    async (request: PlaceOrderRequest): Promise<OrderResponse> => {
      const order = await api.orders.place(request);
      if (ACTIVE_STATUSES.has(order.status)) {
        setActiveOrders((prev) => mergeOrdersByRecency(prev, [order]));
      }
      setOrderHistory((prev) => mergeOrdersByRecency(prev, [order]));
      pushToast({
        tone: order.status === 'Rejected' ? 'error' : 'info',
        title: `${order.leverage}x ${order.side === 'Buy' ? 'Long' : 'Short'} ${order.type} · ${order.symbol}`,
        description: `Qty ${formatQuantity(order.quantity)}${order.reduceOnly ? ' (Reduce-Only)' : ''} · ${order.status}`,
      });
      void refreshBlotter();
      return order;
    },
    [pushToast, refreshBlotter],
  );

  const cancelOrder = useCallback(
    async (orderId: string): Promise<OrderResponse> => {
      const cancelled = await api.orders.cancel(orderId);
      setActiveOrders((prev) => prev.filter((o) => o.id !== orderId));
      setOrderHistory((prev) => mergeOrdersByRecency(prev, [cancelled]));
      pushToast({
        tone: 'info',
        title: `Order Cancelled · ${cancelled.symbol}`,
        description: 'Reserved order margin has been released.',
      });
      void refreshBlotter();
      return cancelled;
    },
    [pushToast, refreshBlotter],
  );

  const closePosition = useCallback(
    async (symbol: string, cancelActiveOrders: boolean, quantity?: number | null) => {
      const result = await api.portfolio.closePosition(symbol, {
        cancelActiveOrders,
        quantity: quantity ?? null,
      });
      const note =
        result.cancelledOrdersCount > 0
          ? ` Cancelled ${result.cancelledOrdersCount} active order(s).`
          : '';
      const qtyLabel = quantity ? `${formatQuantity(quantity)} ${symbol} (Partial)` : `${symbol} (100%)`;
      pushToast({
        tone: 'info',
        title: `Closing ${qtyLabel}`,
        description: `Reduce-only market close submitted.${note}`,
      });
      void refreshBlotter();
    },
    [pushToast, refreshBlotter],
  );

  const setPositionTpSl = useCallback(
    async (symbol: string, takeProfitPrice: number | null, stopLossPrice: number | null) => {
      const res = await api.portfolio.setPositionTpSl(symbol, {
        takeProfitPrice,
        stopLossPrice,
      });
      const parts: string[] = [];
      if (res.takeProfitOrder?.stopPrice) parts.push(`TP ${res.takeProfitOrder.stopPrice}`);
      if (res.stopLossOrder?.stopPrice) parts.push(`SL ${res.stopLossOrder.stopPrice}`);
      pushToast({
        tone: 'success',
        title: parts.length > 0 ? `TP/SL Updated · ${symbol}` : `TP/SL Cleared · ${symbol}`,
        description:
          parts.length > 0
            ? `${parts.join(' · ')}${res.cancelledOrdersCount > 0 ? ` (replaced ${res.cancelledOrdersCount} order(s))` : ''}`
            : `Cancelled ${res.cancelledOrdersCount} active trigger order(s).`,
      });
      await refreshBlotter();
    },
    [pushToast, refreshBlotter],
  );

  const loadMoreOrderHistory = useCallback(async () => {
    if (!orderHistoryHasMore || orderHistoryCursor === null) return;
    const page = await api.orders.list({ activeOnly: false, beforeSequence: orderHistoryCursor, pageSize: 30 });
    setOrderHistory((prev) => mergeOrdersByRecency(prev, page.items));
    setOrderHistoryCursor(page.nextBeforeSequence);
    setOrderHistoryHasMore(page.hasMore);
  }, [orderHistoryHasMore, orderHistoryCursor]);

  const loadMoreTrades = useCallback(async () => {
    if (!tradesHasMore || tradesCursor === null) return;
    const page = await api.portfolio.getTrades({ beforeSequence: tradesCursor, pageSize: 30 });
    setTrades((prev) => {
      const seen = new Set(prev.map((t) => t.id));
      return [...prev, ...page.items.filter((t) => !seen.has(t.id))];
    });
    setTradesCursor(page.nextBeforeSequence);
    setTradesHasMore(page.hasMore);
  }, [tradesHasMore, tradesCursor]);

  const loadMoreLedger = useCallback(async () => {
    if (!ledgerHasMore || ledgerCursor === null) return;
    const page = await api.accounts.getLedger(ledgerCursor, 30);
    setLedger((prev) => {
      const seen = new Set(prev.map((l) => l.id));
      return [...prev, ...page.items.filter((l) => !seen.has(l.id))];
    });
    setLedgerCursor(page.nextBeforeSequence);
    setLedgerHasMore(page.hasMore);
  }, [ledgerHasMore, ledgerCursor]);

  const selectedInstrument = useMemo(
    () => instruments.find((i) => i.symbol === selectedSymbol) ?? instruments[0] ?? null,
    [instruments, selectedSymbol],
  );

  const value = useMemo<TradingContextValue>(
    () => ({
      instruments,
      instrumentsLoading,
      instrumentsError,
      selectedSymbol,
      setSelectedSymbol,
      selectedInstrument,
      selectedInterval,
      setSelectedInterval,
      quotesBySymbol,
      marketStatus,
      tradingStatus,
      portfolio,
      activeOrders,
      orderHistory,
      orderHistoryHasMore,
      trades,
      tradesHasMore,
      ledger,
      ledgerHasMore,
      reconciliation,
      reconciliationModalOpen,
      setReconciliationModalOpen,
      leaderboard,
      friendRequests,
      friendsDrawerOpen,
      setFriendsDrawerOpen,
      refreshSocial,
      toasts,
      dismissToast,
      pushToast,
      placeOrder,
      cancelOrder,
      closePosition,
      setPositionTpSl,
      refreshBlotter,
      loadMoreOrderHistory,
      loadMoreTrades,
      loadMoreLedger,
      fetchReconciliation,
    }),
    [
      instruments,
      instrumentsLoading,
      instrumentsError,
      selectedSymbol,
      selectedInstrument,
      selectedInterval,
      quotesBySymbol,
      marketStatus,
      tradingStatus,
      portfolio,
      activeOrders,
      orderHistory,
      orderHistoryHasMore,
      trades,
      tradesHasMore,
      ledger,
      ledgerHasMore,
      reconciliation,
      reconciliationModalOpen,
      leaderboard,
      friendRequests,
      friendsDrawerOpen,
      refreshSocial,
      toasts,
      dismissToast,
      pushToast,
      placeOrder,
      cancelOrder,
      closePosition,
      setPositionTpSl,
      refreshBlotter,
      loadMoreOrderHistory,
      loadMoreTrades,
      loadMoreLedger,
      fetchReconciliation,
    ],
  );

  return <TradingContext.Provider value={value}>{children}</TradingContext.Provider>;
}

export function useTrading(): TradingContextValue {
  const ctx = useContext(TradingContext);
  if (!ctx) throw new Error('useTrading must be used inside TradingProvider.');
  return ctx;
}
