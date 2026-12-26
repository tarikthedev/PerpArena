import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { api, configureApiAuthBridge, refreshAccessTokenSingleFlight } from '../lib/apiClient';
import type { AuthResponse, AuthUserDto } from '../types/api';

const STORAGE_KEY = 'perparena.session.v1';
const DEMO_EMAIL_SUFFIX = '@sandbox.perparena.app';
const LEGACY_DEMO_EMAIL = 'demo@perparena.app';

interface StoredSession {
  accessToken: string;
  accessTokenExpiresAt: string;
  refreshToken: string;
  refreshTokenExpiresAt: string;
  user: AuthUserDto;
}

type AuthModalMode = 'login' | 'register';

interface AuthContextValue {
  user: AuthUserDto | null;
  accessToken: string | null;
  isAuthenticated: boolean;
  isDemoUser: boolean;
  isInitializing: boolean;
  authModalOpen: boolean;
  authModalMode: AuthModalMode;
  openAuthModal: (mode?: AuthModalMode) => void;
  closeAuthModal: () => void;
  login: (email: string, password: string) => Promise<void>;
  loginDemo: () => Promise<void>;
  register: (email: string, password: string) => Promise<void>;
  logout: () => Promise<void>;
  getValidAccessToken: () => Promise<string>;
}

const AuthContext = createContext<AuthContextValue | null>(null);

function loadStoredSession(): StoredSession | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as StoredSession;
    if (!parsed.accessToken || !parsed.refreshToken || !parsed.user?.accountId) {
      return null;
    }
    return parsed;
  } catch {
    return null;
  }
}

function saveStoredSession(session: StoredSession | null): void {
  try {
    if (!session) {
      localStorage.removeItem(STORAGE_KEY);
    } else {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(session));
    }
  } catch {
    // Ignore storage quota errors cleanly
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<StoredSession | null>(() => loadStoredSession());
  const [isInitializing, setIsInitializing] = useState<boolean>(() => loadStoredSession() !== null);
  const [authModalOpen, setAuthModalOpen] = useState(false);
  const [authModalMode, setAuthModalMode] = useState<AuthModalMode>('login');

  const sessionRef = useRef<StoredSession | null>(session);
  sessionRef.current = session;

  const applyAuthResponse = useCallback((auth: AuthResponse) => {
    const next: StoredSession = {
      accessToken: auth.accessToken,
      accessTokenExpiresAt: auth.accessTokenExpiresAt,
      refreshToken: auth.refreshToken,
      refreshTokenExpiresAt: auth.refreshTokenExpiresAt,
      user: auth.user,
    };
    sessionRef.current = next;
    saveStoredSession(next);
    setSession(next);
  }, []);

  const clearSession = useCallback(() => {
    sessionRef.current = null;
    saveStoredSession(null);
    setSession(null);
  }, []);

  const bridgeConfiguredRef = useRef(false);
  if (!bridgeConfiguredRef.current) {
    bridgeConfiguredRef.current = true;
    configureApiAuthBridge({
      getAccessToken: () => sessionRef.current?.accessToken ?? null,
      getRefreshToken: () => sessionRef.current?.refreshToken ?? null,
      onRefreshed: applyAuthResponse,
      onAuthLost: clearSession,
    });
  }

  useLayoutEffect(() => {
    configureApiAuthBridge({
      getAccessToken: () => sessionRef.current?.accessToken ?? null,
      getRefreshToken: () => sessionRef.current?.refreshToken ?? null,
      onRefreshed: applyAuthResponse,
      onAuthLost: clearSession,
    });
  }, [applyAuthResponse, clearSession]);

  useEffect(() => {
    return () => configureApiAuthBridge(null);
  }, []);

  useEffect(() => {
    const existing = sessionRef.current;
    if (!existing) {
      setIsInitializing(false);
      return;
    }

    let cancelled = false;
    (async () => {
      try {
        const profile = await api.auth.me();
        if (cancelled) return;
        const current = sessionRef.current;
        if (current) {
          const updated: StoredSession = {
            ...current,
            user: {
              userId: profile.userId,
              accountId: profile.accountId,
              email: profile.email,
              currency: profile.currency,
              availableBalance: profile.availableBalance,
              reservedBalance: profile.reservedBalance,
              positionMargin: profile.positionMargin,
              defaultLeverage: profile.defaultLeverage,
            },
          };
          sessionRef.current = updated;
          saveStoredSession(updated);
          setSession(updated);
        }
      } catch {
        if (!cancelled) {
          clearSession();
        }
      } finally {
        if (!cancelled) {
          setIsInitializing(false);
        }
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [clearSession]);

  const login = useCallback(
    async (email: string, password: string) => {
      const auth = await api.auth.login(email.trim(), password);
      applyAuthResponse(auth);
      setAuthModalOpen(false);
    },
    [applyAuthResponse],
  );

  const loginDemo = useCallback(async () => {
    const auth = await api.auth.demo();
    applyAuthResponse(auth);
    setAuthModalOpen(false);
  }, [applyAuthResponse]);

  const register = useCallback(
    async (email: string, password: string) => {
      const auth = await api.auth.register(email.trim(), password);
      applyAuthResponse(auth);
      setAuthModalOpen(false);
    },
    [applyAuthResponse],
  );

  const logout = useCallback(async () => {
    const refreshToken = sessionRef.current?.refreshToken;
    try {
      if (refreshToken) {
        await api.auth.logout(refreshToken);
      }
    } catch {
      // Clear local session even if server already revoked token
    } finally {
      clearSession();
    }
  }, [clearSession]);

  const getValidAccessToken = useCallback(async (): Promise<string> => {
    const current = sessionRef.current;
    if (!current) {
      return '';
    }

    const expiresAtMs = Date.parse(current.accessTokenExpiresAt);
    const shouldRefresh = Number.isFinite(expiresAtMs) && expiresAtMs - Date.now() < 60_000;

    if (shouldRefresh) {
      const refreshed = await refreshAccessTokenSingleFlight();
      return refreshed ?? '';
    }

    return current.accessToken;
  }, []);

  const openAuthModal = useCallback((mode: AuthModalMode = 'login') => {
    setAuthModalMode(mode);
    setAuthModalOpen(true);
  }, []);

  const closeAuthModal = useCallback(() => {
    setAuthModalOpen(false);
  }, []);

  const value = useMemo<AuthContextValue>(
    () => ({
      user: session?.user ?? null,
      accessToken: session?.accessToken ?? null,
      isAuthenticated: Boolean(session?.accessToken && session?.user),
      isDemoUser:
        Boolean(session?.user?.email) &&
        (session!.user.email.toLowerCase().endsWith(DEMO_EMAIL_SUFFIX) ||
          session!.user.email.toLowerCase() === LEGACY_DEMO_EMAIL),
      isInitializing,
      authModalOpen,
      authModalMode,
      openAuthModal,
      closeAuthModal,
      login,
      loginDemo,
      register,
      logout,
      getValidAccessToken,
    }),
    [
      session,
      isInitializing,
      authModalOpen,
      authModalMode,
      openAuthModal,
      closeAuthModal,
      login,
      loginDemo,
      register,
      logout,
      getValidAccessToken,
    ],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) {
    throw new Error('useAuth must be used inside AuthProvider.');
  }
  return ctx;
}
