import type {
  AccountSummaryResponse,
  AuthResponse,
  CandleInterval,
  ClosePositionRequest,
  ClosePositionResponse,
  CurrentUserProfileResponse,
  FriendRequestItemDto,
  FriendRequestsResponse,
  InstrumentCandlesResponse,
  InstrumentResponse,
  LeaderboardEntryDto,
  LedgerPageResponse,
  MyAnalyticsResponse,
  OrderPageResponse,
  OrderResponse,
  PerformanceAnalyticsDto,
  PlaceOrderRequest,
  PortfolioReconciliationReport,
  PortfolioSummaryResponse,
  PositionResponse,
  ProblemDetails,
  SetPositionTpSlRequest,
  SetPositionTpSlResponse,
  TradePageResponse,
} from '../types/api';

const rawApiBase = import.meta.env.VITE_API_BASE_URL;
export const API_BASE_URL = (
  rawApiBase !== undefined
    ? rawApiBase
    : import.meta.env.DEV
      ? 'http://localhost:5080'
      : ''
).replace(/\/+$/, '');

export class ApiError extends Error {
  public readonly status: number;
  public readonly code?: string;
  public readonly details?: ProblemDetails;

  constructor(status: number, message: string, code?: string, details?: ProblemDetails) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.details = details;
  }
}

interface AuthBridge {
  getAccessToken: () => string | null;
  getRefreshToken: () => string | null;
  onRefreshed: (auth: AuthResponse) => void;
  onAuthLost: () => void;
}

let authBridge: AuthBridge | null = null;
let inFlightRefresh: Promise<string | null> | null = null;

export function configureApiAuthBridge(bridge: AuthBridge | null): void {
  authBridge = bridge;
}

function createIdempotencyKey(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return `${Date.now()}-${Math.random().toString(16).slice(2)}`;
}

async function parseError(response: Response): Promise<ApiError> {
  const fallbackMessage = `Request failed with status ${response.status}.`;
  try {
    const contentType = response.headers.get('content-type') ?? '';
    if (contentType.includes('json')) {
      const problem = (await response.json()) as ProblemDetails;
      const validationMessages = problem.errors
        ? Object.values(problem.errors).flat().join(' ')
        : '';
      const message = validationMessages || problem.detail || problem.title || fallbackMessage;
      return new ApiError(response.status, message, problem.code, problem);
    }

    const text = await response.text();
    return new ApiError(response.status, text || fallbackMessage);
  } catch {
    return new ApiError(response.status, fallbackMessage);
  }
}

export async function refreshAccessTokenSingleFlight(): Promise<string | null> {
  if (!authBridge) {
    return null;
  }

  const refreshToken = authBridge.getRefreshToken();
  if (!refreshToken) {
    return null;
  }

  if (inFlightRefresh) {
    return inFlightRefresh;
  }

  inFlightRefresh = (async () => {
    try {
      const response = await fetch(`${API_BASE_URL}/api/v1/auth/refresh`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ refreshToken }),
      });

      if (!response.ok) {
        authBridge?.onAuthLost();
        return null;
      }

      const data = (await response.json()) as AuthResponse;
      authBridge?.onRefreshed(data);
      return data.accessToken;
    } catch {
      return null;
    } finally {
      inFlightRefresh = null;
    }
  })();

  return inFlightRefresh;
}

interface FetchOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE';
  body?: unknown;
  auth?: boolean;
  idempotent?: boolean;
  retryOn401?: boolean;
}

async function apiFetch<T>(path: string, options: FetchOptions = {}): Promise<T> {
  const {
    method = 'GET',
    body,
    auth = true,
    idempotent = false,
    retryOn401 = true,
  } = options;

  const headers: Record<string, string> = {};
  if (body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }
  if (idempotent) {
    headers['Idempotency-Key'] = createIdempotencyKey();
  }
  if (auth && authBridge) {
    const token = authBridge.getAccessToken();
    if (token) {
      headers['Authorization'] = `Bearer ${token}`;
    }
  }

  const response = await fetch(`${API_BASE_URL}${path}`, {
    method,
    headers,
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });

  if (response.status === 401 && auth && retryOn401 && authBridge?.getRefreshToken()) {
    const nextToken = await refreshAccessTokenSingleFlight();
    if (nextToken) {
      return apiFetch<T>(path, { ...options, retryOn401: false });
    }
  }

  if (!response.ok) {
    throw await parseError(response);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return (await response.json()) as T;
}

export const api = {
  auth: {
    register: (email: string, password: string) =>
      apiFetch<AuthResponse>('/api/v1/auth/register', {
        method: 'POST',
        body: { email, password },
        auth: false,
      }),
    login: (email: string, password: string) =>
      apiFetch<AuthResponse>('/api/v1/auth/login', {
        method: 'POST',
        body: { email, password },
        auth: false,
      }),
    demo: () =>
      apiFetch<AuthResponse>('/api/v1/auth/demo', {
        method: 'POST',
        auth: false,
      }),
    logout: (refreshToken: string) =>
      apiFetch<void>('/api/v1/auth/logout', {
        method: 'POST',
        body: { refreshToken },
        auth: true,
        retryOn401: false,
      }),
    me: () => apiFetch<CurrentUserProfileResponse>('/api/v1/auth/me'),
  },

  instruments: {
    getAll: () => apiFetch<InstrumentResponse[]>('/api/v1/instruments', { auth: false }),
    getBySymbol: (symbol: string) =>
      apiFetch<InstrumentResponse>(`/api/v1/instruments/${encodeURIComponent(symbol)}`, {
        auth: false,
      }),
    getCandles: (symbol: string, interval: CandleInterval, limit = 200) =>
      apiFetch<InstrumentCandlesResponse>(
        `/api/v1/instruments/${encodeURIComponent(symbol)}/candles?interval=${encodeURIComponent(interval)}&limit=${limit}`,
        { auth: false },
      ),
  },

  accounts: {
    getMe: () => apiFetch<AccountSummaryResponse>('/api/v1/accounts/me'),
    getLedger: (beforeSequence?: number | null, pageSize = 25) => {
      const params = new URLSearchParams({ pageSize: String(pageSize) });
      if (beforeSequence !== undefined && beforeSequence !== null) {
        params.set('beforeSequence', String(beforeSequence));
      }
      return apiFetch<LedgerPageResponse>(`/api/v1/accounts/me/ledger?${params.toString()}`);
    },
  },

  orders: {
    place: (request: PlaceOrderRequest) =>
      apiFetch<OrderResponse>('/api/v1/orders', {
        method: 'POST',
        body: request,
        idempotent: true,
      }),
    cancel: (orderId: string) =>
      apiFetch<OrderResponse>(`/api/v1/orders/${encodeURIComponent(orderId)}`, {
        method: 'DELETE',
        idempotent: true,
      }),
    list: (options?: {
      activeOnly?: boolean;
      symbol?: string;
      beforeSequence?: number | null;
      pageSize?: number;
    }) => {
      const params = new URLSearchParams();
      if (options?.activeOnly) params.set('activeOnly', 'true');
      if (options?.symbol) params.set('symbol', options.symbol);
      if (options?.beforeSequence !== undefined && options?.beforeSequence !== null) {
        params.set('beforeSequence', String(options.beforeSequence));
      }
      params.set('pageSize', String(options?.pageSize ?? 25));
      return apiFetch<OrderPageResponse>(`/api/v1/orders?${params.toString()}`);
    },
  },

  portfolio: {
    getSummary: () => apiFetch<PortfolioSummaryResponse>('/api/v1/portfolio'),
    getPositions: (includeClosed = false) =>
      apiFetch<PositionResponse[]>(`/api/v1/portfolio/positions?includeClosed=${includeClosed}`),
    closePosition: (symbol: string, request: ClosePositionRequest) =>
      apiFetch<ClosePositionResponse>(
        `/api/v1/portfolio/positions/${encodeURIComponent(symbol)}/close`,
        {
          method: 'POST',
          body: request,
          idempotent: true,
        },
      ),
    setPositionTpSl: (symbol: string, request: SetPositionTpSlRequest) =>
      apiFetch<SetPositionTpSlResponse>(
        `/api/v1/portfolio/positions/${encodeURIComponent(symbol)}/tp-sl`,
        {
          method: 'POST',
          body: request,
        },
      ),
    getTrades: (options?: {
      symbol?: string;
      orderId?: string;
      beforeSequence?: number | null;
      pageSize?: number;
    }) => {
      const params = new URLSearchParams();
      if (options?.symbol) params.set('symbol', options.symbol);
      if (options?.orderId) params.set('orderId', options.orderId);
      if (options?.beforeSequence !== undefined && options?.beforeSequence !== null) {
        params.set('beforeSequence', String(options.beforeSequence));
      }
      params.set('pageSize', String(options?.pageSize ?? 25));
      return apiFetch<TradePageResponse>(`/api/v1/portfolio/trades?${params.toString()}`);
    },
    getReconciliation: () =>
      apiFetch<PortfolioReconciliationReport>('/api/v1/portfolio/reconciliation'),
    getAnalytics: () => apiFetch<MyAnalyticsResponse>('/api/v1/portfolio/analytics'),
  },

  social: {
    sendRequest: (email: string) =>
      apiFetch<FriendRequestItemDto>('/api/v1/social/friends/requests', {
        method: 'POST',
        body: { email },
      }),
    getRequests: () => apiFetch<FriendRequestsResponse>('/api/v1/social/friends/requests'),
    acceptRequest: (friendshipId: string) =>
      apiFetch<void>(`/api/v1/social/friends/requests/${encodeURIComponent(friendshipId)}/accept`, {
        method: 'POST',
      }),
    declineRequest: (friendshipId: string) =>
      apiFetch<void>(`/api/v1/social/friends/requests/${encodeURIComponent(friendshipId)}/decline`, {
        method: 'POST',
      }),
    removeFriend: (friendshipId: string) =>
      apiFetch<void>(`/api/v1/social/friends/${encodeURIComponent(friendshipId)}`, {
        method: 'DELETE',
      }),
    getLeaderboard: () => apiFetch<LeaderboardEntryDto[]>('/api/v1/social/leaderboard'),
    getAnalytics: () => apiFetch<PerformanceAnalyticsDto[]>('/api/v1/social/analytics'),
    getFriendAnalytics: (userId: string) =>
      apiFetch<PerformanceAnalyticsDto>(`/api/v1/social/analytics/${encodeURIComponent(userId)}`),
  },
};
