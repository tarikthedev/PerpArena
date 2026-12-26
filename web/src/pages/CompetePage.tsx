import {
  AlertCircle,
  ArrowLeft,
  BarChart3,
  Check,
  Lock,
  Play,
  ShieldCheck,
  Trophy,
  UserMinus,
  UserPlus,
  X,
} from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { BrandLogo } from '../components/BrandLogo';
import { useAuth } from '../context/AuthContext';
import { useTrading } from '../context/TradingContext';
import { ApiError, api } from '../lib/apiClient';
import { formatCurrency, formatPercent } from '../lib/format';

export function CompetePage() {
  const { isAuthenticated, openAuthModal, loginDemo } = useAuth();
  const { leaderboard, friendRequests, refreshSocial, pushToast } = useTrading();
  const [demoLoading, setDemoLoading] = useState(false);

  const handleTryDemo = async () => {
    setDemoLoading(true);
    try {
      await loginDemo();
    } catch (err) {
      pushToast({ tone: 'error', title: 'Demo Failed', description: err instanceof ApiError ? err.message : 'Unable to start demo session.' });
    } finally {
      setDemoLoading(false);
    }
  };

  const [email, setEmail] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);

  const handleSendRequest = async (e: FormEvent) => {
    e.preventDefault();
    setFormError(null);
    if (!email.trim()) return;

    setSubmitting(true);
    try {
      await api.social.sendRequest(email.trim());
      setEmail('');
      pushToast({ tone: 'success', title: 'Friend Request Sent', description: `Invitation sent to ${email.trim()}.` });
      await refreshSocial();
    } catch (err) {
      setFormError(err instanceof ApiError ? err.message : 'Failed to send friend request.');
    } finally {
      setSubmitting(false);
    }
  };

  const handleAccept = async (friendshipId: string) => {
    setBusyId(friendshipId);
    try {
      await api.social.acceptRequest(friendshipId);
      pushToast({ tone: 'success', title: 'Friend Added', description: 'You can now track each other’s live PnL.' });
      await refreshSocial();
    } catch (err) {
      pushToast({ tone: 'error', title: 'Action Failed', description: err instanceof ApiError ? err.message : 'Could not accept request.' });
    } finally {
      setBusyId(null);
    }
  };

  const handleDecline = async (friendshipId: string) => {
    setBusyId(friendshipId);
    try {
      await api.social.declineRequest(friendshipId);
      await refreshSocial();
    } finally {
      setBusyId(null);
    }
  };

  const handleRemove = async (friendshipId: string, handle: string) => {
    setBusyId(friendshipId);
    try {
      await api.social.removeFriend(friendshipId);
      pushToast({ tone: 'info', title: 'Friend Removed', description: `Removed ${handle} from your leaderboard.` });
      await refreshSocial();
    } finally {
      setBusyId(null);
    }
  };

  return (
    <div className="min-h-screen bg-[#0b0e14] text-[#d1d4dc]">
      {/* Header */}
      <header className="border-b border-[#242936] bg-[#131722]">
        <div className="mx-auto flex h-14 max-w-6xl items-center justify-between px-5">
          <div className="flex items-center gap-4">
            <Link to="/" className="transition hover:opacity-90">
              <BrandLogo size="sm" showBadge={false} />
            </Link>
            <div className="h-5 w-px bg-[#242936]" />
            <div className="flex items-center gap-1.5 text-xs font-semibold text-amber-300">
              <Trophy className="h-4 w-4" />
              <span>Friends Arena</span>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <Link
              to="/analytics"
              className="inline-flex items-center gap-1.5 rounded-md border border-[#2e3446] bg-[#1e222d] px-3 py-1.5 text-xs font-medium text-sky-300 transition hover:border-sky-500/50"
            >
              <BarChart3 className="h-3.5 w-3.5" />
              Analytics
            </Link>
            <Link
              to="/terminal"
              className="inline-flex items-center gap-1.5 rounded-md border border-[#2e3446] bg-[#1e222d] px-3 py-1.5 text-xs font-medium text-white transition hover:border-[#2962ff]/60"
            >
              <ArrowLeft className="h-3.5 w-3.5" />
              Back to Terminal
            </Link>
          </div>
        </div>
      </header>

      <main className="mx-auto max-w-6xl px-5 py-8">
        {!isAuthenticated ? (
          <div className="mx-auto max-w-md rounded-xl border border-[#242936] bg-[#131722] p-8 text-center">
            <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-[#1e222d]">
              <Lock className="h-5 w-5 text-[#6694ff]" />
            </div>
            <h1 className="text-lg font-bold text-white">Join the Friends Arena</h1>
            <p className="mt-2 text-xs leading-relaxed text-[#868993]">
              Sign in or create a free paper trading account to add friends and compete on a live
              real-time PnL leaderboard. Positions always remain completely private.
            </p>
            <div className="mt-6 flex flex-col gap-2.5">
              <button
                type="button"
                disabled={demoLoading}
                onClick={() => void handleTryDemo()}
                className="flex w-full cursor-pointer items-center justify-center gap-2 rounded-md border border-emerald-500/40 bg-emerald-500/15 px-4 py-2.5 text-xs font-semibold text-emerald-300 transition hover:bg-emerald-500/25 disabled:opacity-60"
              >
                <Play className="h-3.5 w-3.5 fill-current" />
                {demoLoading ? 'Loading Demo Arena…' : 'Try Demo Account'}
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
          <div className="grid grid-cols-1 gap-6 lg:grid-cols-[minmax(0,1fr)_320px]">
            {/* Left: Live Leaderboard */}
            <section className="overflow-hidden rounded-xl border border-[#242936] bg-[#131722]">
              <div className="flex flex-wrap items-center justify-between gap-3 border-b border-[#242936] px-5 py-4">
                <div>
                  <h1 className="flex items-center gap-2 text-base font-bold text-white">
                    <Trophy className="h-4.5 w-4.5 text-amber-400" />
                    Live Friends Leaderboard
                  </h1>
                  <p className="mt-0.5 flex items-center gap-1.5 text-[11px] text-[#868993]">
                    <ShieldCheck className="h-3.5 w-3.5 text-emerald-400" />
                    Privacy-safe: positions, symbols, leverage, and orders are strictly hidden.
                  </p>
                </div>
                <span className="inline-flex items-center gap-1.5 rounded-full border border-emerald-500/30 bg-emerald-500/10 px-2.5 py-0.5 text-[10px] font-semibold text-emerald-300">
                  <span className="h-1.5 w-1.5 animate-pulse rounded-full bg-emerald-400" />
                  Live Mark-to-Market
                </span>
              </div>

              <div className="overflow-x-auto">
                <table className="w-full min-w-[640px] text-left text-xs">
                  <thead className="bg-[#161a26] text-[10px] tracking-wider text-[#868993] uppercase">
                    <tr>
                      <th className="px-5 py-2.5 font-medium">Rank</th>
                      <th className="px-3 py-2.5 font-medium">Trader</th>
                      <th className="px-3 py-2.5 font-medium">Status</th>
                      <th className="px-3 py-2.5 text-right font-medium">Unrealized PnL</th>
                      <th className="px-3 py-2.5 text-right font-medium">Realized PnL</th>
                      <th className="px-3 py-2.5 text-right font-medium">Total PnL</th>
                      <th className="px-3 py-2.5 text-right font-medium">ROI %</th>
                      <th className="px-3 py-2.5 text-right font-medium">Equity</th>
                      <th className="px-5 py-2.5 text-right font-medium">Stats</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-[#1e222d] font-mono tabular-nums">
                    {leaderboard.map((row) => {
                      const pnlColor =
                        row.totalPnl > 0 ? 'text-[#089981]' : row.totalPnl < 0 ? 'text-[#f23645]' : 'text-[#868993]';
                      const uColor =
                        row.unrealizedPnl > 0
                          ? 'text-[#089981]'
                          : row.unrealizedPnl < 0
                            ? 'text-[#f23645]'
                            : 'text-[#868993]';
                      return (
                        <tr
                          key={row.userId}
                          className={row.isCurrentUser ? 'bg-[#2962ff]/8' : 'hover:bg-[#1a1f2b]'}
                        >
                          <td className="px-5 py-3 font-bold text-white">
                            {row.rank === 1 ? '🥇' : row.rank === 2 ? '🥈' : row.rank === 3 ? '🥉' : `#${row.rank}`}
                          </td>
                          <td className="px-3 py-3 font-sans">
                            <div className="flex items-center gap-2">
                              <span className="font-semibold text-white">{row.handle}</span>
                              {row.isCurrentUser && (
                                <span className="rounded bg-[#2962ff]/20 px-1.5 py-0.25 text-[9px] font-semibold text-[#7aa2ff] uppercase">
                                  You
                                </span>
                              )}
                              {!row.isCurrentUser && row.friendshipId && (
                                <button
                                  type="button"
                                  disabled={busyId === row.friendshipId}
                                  onClick={() => void handleRemove(row.friendshipId, row.handle)}
                                  className="cursor-pointer text-[#686d78] transition hover:text-rose-400"
                                  title="Remove friend"
                                >
                                  <UserMinus className="h-3.5 w-3.5" />
                                </button>
                              )}
                            </div>
                          </td>
                          <td className="px-3 py-3 font-sans">
                            <span
                              className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[10px] font-medium ${
                                row.isInMarket
                                  ? 'bg-emerald-500/15 text-emerald-300'
                                  : 'bg-[#1e222d] text-[#868993]'
                              }`}
                            >
                              <span
                                className={`h-1.5 w-1.5 rounded-full ${
                                  row.isInMarket ? 'bg-emerald-400' : 'bg-[#686d78]'
                                }`}
                              />
                              {row.isInMarket ? 'In Market' : 'Flat'}
                            </span>
                          </td>
                          <td className={`px-3 py-3 text-right ${uColor}`}>
                            {formatCurrency(row.unrealizedPnl, { signed: true })}
                          </td>
                          <td className="px-3 py-3 text-right text-[#a5aab5]">
                            {formatCurrency(row.realizedPnl, { signed: true })}
                          </td>
                          <td className={`px-3 py-3 text-right font-semibold ${pnlColor}`}>
                            {formatCurrency(row.totalPnl, { signed: true })}
                          </td>
                          <td className={`px-3 py-3 text-right font-semibold ${pnlColor}`}>
                            {formatPercent(row.returnPercent)}
                          </td>
                          <td className="px-3 py-3 text-right font-semibold text-white">
                            {formatCurrency(row.totalEquity)}
                          </td>
                          <td className="px-5 py-3 text-right font-sans">
                            <Link
                              to={row.isCurrentUser ? '/analytics' : `/analytics?compare=${encodeURIComponent(row.userId)}`}
                              className="inline-flex items-center gap-1 rounded border border-[#2e3446] bg-[#1e222d] px-2 py-1 text-[10px] font-medium text-sky-300 transition hover:border-sky-500/50 hover:text-white"
                            >
                              <BarChart3 className="h-3 w-3" />
                              {row.isCurrentUser ? 'My Stats' : 'Compare'}
                            </Link>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            </section>

            {/* Right: Add Friend & Pending Requests */}
            <aside className="space-y-4">
              <div className="rounded-xl border border-[#242936] bg-[#131722] p-4">
                <h2 className="mb-3 flex items-center gap-2 text-xs font-semibold tracking-wider text-white uppercase">
                  <UserPlus className="h-3.5 w-3.5 text-[#6694ff]" />
                  Add a Friend
                </h2>
                <form onSubmit={handleSendRequest} className="space-y-2.5">
                  <input
                    type="email"
                    required
                    value={email}
                    onChange={(e) => setEmail(e.target.value)}
                    placeholder="friend@example.com"
                    className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-3 py-2 text-xs text-white outline-none focus:border-[#2962ff]"
                  />
                  {formError && (
                    <div className="flex items-start gap-1.5 rounded-md border border-rose-500/35 bg-rose-500/10 p-2 text-[11px] text-rose-300">
                      <AlertCircle className="mt-0.5 h-3.5 w-3.5 shrink-0" />
                      <span>{formError}</span>
                    </div>
                  )}
                  <button
                    type="submit"
                    disabled={submitting}
                    className="w-full cursor-pointer rounded-md bg-[#2962ff] py-2 text-xs font-semibold text-white transition hover:bg-[#1e53e5] disabled:opacity-50"
                  >
                    {submitting ? 'Sending…' : 'Send Friend Request'}
                  </button>
                </form>
              </div>

              <div className="rounded-xl border border-[#242936] bg-[#131722] p-4">
                <h2 className="mb-2.5 text-xs font-semibold tracking-wider text-white uppercase">
                  Incoming ({friendRequests.incoming.length})
                </h2>
                {friendRequests.incoming.length === 0 ? (
                  <p className="text-xs text-[#686d78]">No pending incoming requests.</p>
                ) : (
                  <div className="space-y-2">
                    {friendRequests.incoming.map((req) => (
                      <div
                        key={req.friendshipId}
                        className="flex items-center justify-between rounded-md border border-[#242936] bg-[#0b0e14] px-3 py-2"
                      >
                        <span className="text-xs font-medium text-white">{req.handle}</span>
                        <div className="flex items-center gap-1">
                          <button
                            type="button"
                            disabled={busyId === req.friendshipId}
                            onClick={() => void handleAccept(req.friendshipId)}
                            className="cursor-pointer rounded bg-emerald-500/20 p-1.5 text-emerald-300 hover:bg-emerald-500/30"
                            title="Accept"
                          >
                            <Check className="h-3.5 w-3.5" />
                          </button>
                          <button
                            type="button"
                            disabled={busyId === req.friendshipId}
                            onClick={() => void handleDecline(req.friendshipId)}
                            className="cursor-pointer rounded bg-rose-500/15 p-1.5 text-rose-300 hover:bg-rose-500/25"
                            title="Decline"
                          >
                            <X className="h-3.5 w-3.5" />
                          </button>
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </div>

              <div className="rounded-xl border border-[#242936] bg-[#131722] p-4">
                <h2 className="mb-2.5 text-xs font-semibold tracking-wider text-white uppercase">
                  Sent ({friendRequests.outgoing.length})
                </h2>
                {friendRequests.outgoing.length === 0 ? (
                  <p className="text-xs text-[#686d78]">No outgoing requests.</p>
                ) : (
                  <div className="space-y-2">
                    {friendRequests.outgoing.map((req) => (
                      <div
                        key={req.friendshipId}
                        className="flex items-center justify-between rounded-md border border-[#242936] bg-[#0b0e14] px-3 py-2"
                      >
                        <span className="text-xs text-[#d1d4dc]">{req.handle}</span>
                        <button
                          type="button"
                          disabled={busyId === req.friendshipId}
                          onClick={() => void handleDecline(req.friendshipId)}
                          className="cursor-pointer text-[11px] text-[#868993] hover:text-rose-300"
                        >
                          Cancel
                        </button>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </aside>
          </div>
        )}
      </main>
    </div>
  );
}
