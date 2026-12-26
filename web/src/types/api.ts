export type OrderSide = 'Buy' | 'Sell';
export type OrderType = 'Market' | 'Limit' | 'StopLoss' | 'TakeProfit';
export type OrderStatus =
  | 'PendingTrigger'
  | 'Open'
  | 'PartiallyFilled'
  | 'Filled'
  | 'Cancelled'
  | 'Rejected';

export type PositionSide = 'Long' | 'Short' | 'Flat';
export type CandleInterval = '1m' | '5m' | '15m' | '1h' | '4h' | '1d';

export interface AuthUserDto {
  userId: string;
  accountId: string;
  email: string;
  currency: string;
  availableBalance: number;
  reservedBalance: number;
  positionMargin: number;
  defaultLeverage: number;
}

export interface AuthResponse {
  accessToken: string;
  accessTokenExpiresAt: string;
  refreshToken: string;
  refreshTokenExpiresAt: string;
  user: AuthUserDto;
}

export interface CurrentUserProfileResponse {
  userId: string;
  accountId: string;
  email: string;
  currency: string;
  availableBalance: number;
  reservedBalance: number;
  positionMargin: number;
  totalBalance: number;
  defaultLeverage: number;
  createdAt: string;
}

export interface AccountSummaryResponse {
  accountId: string;
  currency: string;
  availableBalance: number;
  reservedBalance: number;
  positionMargin: number;
  totalBalance: number;
  defaultLeverage: number;
  createdAt: string;
  updatedAt: string;
}

export interface LedgerEntryDto {
  id: string;
  sequenceNumber: number;
  entryType: string;
  availableDelta: number;
  reservedDelta: number;
  positionMarginDelta: number;
  availableBalanceAfter: number;
  reservedBalanceAfter: number;
  positionMarginAfter: number;
  referenceType: string;
  referenceId: string;
  description: string | null;
  createdAt: string;
}

export interface LedgerPageResponse {
  items: LedgerEntryDto[];
  nextBeforeSequence: number | null;
  hasMore: boolean;
}

export interface MarketQuoteDto {
  symbol: string;
  bidPrice: number;
  askPrice: number;
  availableBidVolume: number;
  availableAskVolume: number;
  timestampUtc: string;
  markPrice: number;
  indexPrice: number | null;
  fundingRate: number | null;
  nextFundingTimeUtc: string | null;
  quoteVolume24h?: number | null;
  priceChangePercent24h?: number | null;
}

export interface InstrumentResponse {
  id: string;
  symbol: string;
  externalSymbol: string;
  name: string;
  assetType: string;
  quoteCurrency: string;
  tickSize: number;
  lotSize: number;
  minQuantity: number;
  maxQuantity: number;
  feeRate: number;
  maxLeverage: number;
  maintenanceMarginRate: number;
  isActive: boolean;
  latestQuote: MarketQuoteDto | null;
}

export interface MarketCandleDto {
  timeUnixSeconds: number;
  open: number;
  high: number;
  low: number;
  close: number;
  volume: number;
}

export interface InstrumentCandlesResponse {
  symbol: string;
  interval: string;
  source: string;
  candles: MarketCandleDto[];
}

export interface PlaceOrderRequest {
  symbol: string;
  side: OrderSide;
  type: OrderType;
  quantity: number;
  limitPrice?: number | null;
  stopPrice?: number | null;
  leverage?: number | null;
  reduceOnly?: boolean;
  takeProfitPrice?: number | null;
  stopLossPrice?: number | null;
}

export interface OrderResponse {
  id: string;
  sequenceNumber: number;
  accountId: string;
  instrumentId: string;
  symbol: string;
  side: OrderSide;
  type: OrderType;
  status: OrderStatus;
  quantity: number;
  filledQuantity: number;
  remainingQuantity: number;
  limitPrice: number | null;
  stopPrice: number | null;
  effectiveCapPrice: number | null;
  initialReservedAmount: number;
  remainingReservedAmount: number;
  leverage: number;
  reduceOnly: boolean;
  isLiquidation: boolean;
  averageFillPrice: number | null;
  rejectionReason: string | null;
  triggeredAt: string | null;
  createdAt: string;
  updatedAt: string;
  takeProfitPrice?: number | null;
  stopLossPrice?: number | null;
  parentOrderId?: string | null;
  ocoGroupId?: string | null;
}

export interface OrderPageResponse {
  items: OrderResponse[];
  nextBeforeSequence: number | null;
  hasMore: boolean;
}

export interface PositionResponse {
  positionId: string;
  instrumentId: string;
  symbol: string;
  instrumentName: string;
  side: PositionSide;
  netQuantity: number;
  absoluteQuantity: number;
  leverage: number;
  initialMargin: number;
  maintenanceMargin: number;
  averageEntryPrice: number;
  markPrice: number | null;
  liquidationPrice: number | null;
  notionalValue: number | null;
  unrealizedPnl: number | null;
  roePercent: number | null;
  cumulativeRealizedPnl: number;
  isQuoteStaleOrMissing: boolean;
  updatedAt: string;
  takeProfitPrice?: number | null;
  stopLossPrice?: number | null;
}

export interface PortfolioSummaryResponse {
  accountId: string;
  currency: string;
  availableBalance: number;
  reservedBalance: number;
  positionMargin: number;
  walletBalance: number;
  totalEquity: number;
  totalPositionsNotional: number;
  totalMaintenanceMargin: number;
  marginRatioPercent: number;
  effectiveAvailableMargin: number;
  totalUnrealizedPnl: number;
  totalRealizedPnl: number;
  openPositionCount: number;
  hasCompleteMarketValuation: boolean;
  asOfUtc: string;
  openPositions: PositionResponse[];
}

export interface TradeDto {
  id: string;
  sequenceNumber: number;
  orderId: string;
  instrumentId: string;
  symbol: string;
  side: OrderSide;
  executionPrice: number;
  quantity: number;
  grossAmount: number;
  feeAmount: number;
  realizedPnl: number;
  isLiquidation: boolean;
  executedAt: string;
}

export interface TradePageResponse {
  items: TradeDto[];
  nextBeforeSequence: number | null;
  hasMore: boolean;
}

export interface ClosePositionRequest {
  cancelActiveOrders: boolean;
  quantity?: number | null;
}

export interface ClosePositionResponse {
  closeOrder: OrderResponse;
  cancelledOrdersCount: number;
}

export interface SetPositionTpSlRequest {
  takeProfitPrice: number | null;
  stopLossPrice: number | null;
}

export interface SetPositionTpSlResponse {
  symbol: string;
  takeProfitOrder: OrderResponse | null;
  stopLossOrder: OrderResponse | null;
  cancelledOrdersCount: number;
}

export interface PortfolioReconciliationReport {
  accountId: string;
  accountAvailable: number;
  ledgerAvailableSum: number;
  accountReserved: number;
  ledgerReservedSum: number;
  accountPositionMargin: number;
  ledgerPositionMarginSum: number;
  activeOrdersReservedSum: number;
  openPositionsInitialMarginSum: number;
  ledgerMatchesAccount: boolean;
  orderReservesMatchAccount: boolean;
  positionMarginMatchesAccount: boolean;
  isFullyReconciled: boolean;
}

export interface RealtimeEventEnvelope<T> {
  sequenceNumber: number;
  eventType: string;
  data: T;
}

export interface OrderUpdatedEvent {
  orderId: string;
  accountId: string;
  instrumentId: string;
  symbol: string;
  side: OrderSide;
  type: OrderType;
  status: OrderStatus;
  quantity: number;
  filledQuantity: number;
  remainingQuantity: number;
  leverage: number;
  reduceOnly: boolean;
  isLiquidation: boolean;
  averageFillPrice: number | null;
  rejectionReason: string | null;
  updatedAt: string;
}

export interface TradeExecutedEvent {
  tradeId: string;
  orderId: string;
  accountId: string;
  instrumentId: string;
  symbol: string;
  side: OrderSide;
  executionPrice: number;
  quantity: number;
  grossAmount: number;
  feeAmount: number;
  realizedPnl: number;
  isLiquidation: boolean;
  executedAt: string;
}

export interface BalanceUpdatedEvent {
  accountId: string;
  currency: string;
  availableBalance: number;
  reservedBalance: number;
  positionMargin: number;
  totalBalance: number;
  updatedAt: string;
}

export interface PositionUpdatedEvent {
  accountId: string;
  instrumentId: string;
  symbol: string;
  side: PositionSide;
  netQuantity: number;
  absoluteQuantity: number;
  leverage: number;
  initialMargin: number;
  averageEntryPrice: number;
  cumulativeRealizedPnl: number;
  updatedAt: string;
}

export interface AccountLiquidatedEvent {
  accountId: string;
  positionsClosedCount: number;
  ordersCancelledCount: number;
  totalRealizedPnl: number;
  insuranceFundAbsorption: number;
  remainingWalletBalance: number;
  liquidatedAt: string;
}

export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  code?: string;
  errors?: Record<string, string[]>;
  traceId?: string;
  correlationId?: string;
}

export interface ToastMessage {
  id: string;
  tone: 'success' | 'error' | 'info' | 'warning';
  title: string;
  description?: string;
}

export interface FriendRequestItemDto {
  friendshipId: string;
  userId: string;
  handle: string;
  direction: 'Incoming' | 'Outgoing';
  status: string;
  createdAt: string;
}

export interface FriendRequestsResponse {
  incoming: FriendRequestItemDto[];
  outgoing: FriendRequestItemDto[];
}

export interface LeaderboardEntryDto {
  friendshipId: string;
  userId: string;
  handle: string;
  isCurrentUser: boolean;
  rank: number;
  totalEquity: number;
  totalPnl: number;
  returnPercent: number;
  unrealizedPnl: number;
  realizedPnl: number;
  isInMarket: boolean;
  updatedAt: string;
}

export interface EquityCurvePointDto {
  timestamp: string;
  equity: number;
  returnPercent: number;
  drawdownPercent: number;
}

export interface PerformanceAnalyticsDto {
  userId: string;
  handle: string;
  isCurrentUser: boolean;
  rank: number;
  isInMarket: boolean;
  initialBalance: number;
  walletBalance: number;
  totalEquity: number;
  unrealizedPnl: number;
  realizedPnl: number;
  totalPnl: number;
  returnPercent: number;
  totalExecutions: number;
  closedTradesCount: number;
  winningTrades: number;
  losingTrades: number;
  breakevenTrades: number;
  winRatePercent: number;
  profitFactor: number | null;
  payoffRatio: number | null;
  expectancy: number;
  averageWin: number;
  averageLoss: number;
  bestTradePnl: number;
  worstTradePnl: number;
  topTradeSharePercent: number;
  maxDrawdownPercent: number;
  maxWinStreak: number;
  maxLossStreak: number;
  liquidationCount: number;
  totalVolume: number;
  totalFeesPaid: number;
  traderStyle: string;
  consistencyScore: number;
  equityCurve: EquityCurvePointDto[];
  computedAt: string;
}

export interface DirectionalStatsDto {
  side: string;
  closedTrades: number;
  winningTrades: number;
  winRatePercent: number;
  netRealizedPnl: number;
  volume: number;
}

export interface SymbolPerformanceDto {
  symbol: string;
  totalExecutions: number;
  closedTrades: number;
  winningTrades: number;
  winRatePercent: number;
  volume: number;
  feesPaid: number;
  netRealizedPnl: number;
}

export interface MyAnalyticsResponse {
  overview: PerformanceAnalyticsDto;
  longStats: DirectionalStatsDto;
  shortStats: DirectionalStatsDto;
  symbolBreakdown: SymbolPerformanceDto[];
  recentTrades: TradeDto[];
}

export type HubConnectionStatus = 'disconnected' | 'connecting' | 'connected' | 'reconnecting';
