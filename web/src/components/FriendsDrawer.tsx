import { Check, ExternalLink, ShieldCheck, Trophy, X } from 'lucide-react';
import { Link } from 'react-router-dom';
import { useTrading } from '../context/TradingContext';
import { api } from '../lib/apiClient';
import { formatCurrency, formatPercent } from '../lib/format';

export function FriendsDrawer() {
  const {
    friendsDrawerOpen,
    setFriendsDrawerOpen,
    leaderboard,
    friendRequests,
    refreshSocial,
  } = useTrading();

  if (!friendsDrawerOpen) return null;

  const handleAccept = async (id: string) => {
    await api.social.acceptRequest(id);
    await refreshSocial();
  };

  const handleDecline = async (id: string) => {
    await api.social.declineRequest(id);
    await refreshSocial();
  };

  return (
    <div className="fixed inset-y-0 right-0 z-40 flex w-80 max-w-full flex-col border-l border-[#2e3446] bg-[#131722] shadow-2xl">
      <div className="flex items-center justify-between border-b border-[#242936] px-4 py-3">
        <div className="flex items-center gap-2">
          <Trophy className="h-4 w-4 text-amber-400" />
          <h2 className="text-sm font-semibold text-white">Live Friends PnL</h2>
        </div>
        <button
          type="button"
          onClick={() => setFriendsDrawerOpen(false)}
          className="cursor-pointer rounded p-1 text-[#868993] hover:bg-[#1e222d] hover:text-white"
        >
          <X className="h-4 w-4" />
        </button>
      </div>

      <div className="flex items-center gap-1.5 border-b border-[#1c202c] bg-[#0f131d] px-4 py-2 text-[10px] text-[#868993]">
        <ShieldCheck className="h-3.5 w-3.5 shrink-0 text-emerald-400" />
        Positions &amp; orders are hidden — live PnL only.
      </div>

      <div className="flex-1 space-y-4 overflow-y-auto p-4">
        {friendRequests.incoming.length > 0 && (
          <div className="space-y-1.5">
            <p className="text-[10px] font-semibold tracking-wider text-amber-300 uppercase">
              Pending Requests ({friendRequests.incoming.length})
            </p>
            {friendRequests.incoming.map((req) => (
              <div
                key={req.friendshipId}
                className="flex items-center justify-between rounded-md border border-[#242936] bg-[#0b0e14] px-2.5 py-1.5"
              >
                <span className="truncate text-xs text-white">{req.handle}</span>
                <div className="flex items-center gap-1">
                  <button
                    type="button"
                    onClick={() => void handleAccept(req.friendshipId)}
                    className="cursor-pointer rounded bg-emerald-500/20 p-1 text-emerald-300 hover:bg-emerald-500/30"
                  >
                    <Check className="h-3 w-3" />
                  </button>
                  <button
                    type="button"
                    onClick={() => void handleDecline(req.friendshipId)}
                    className="cursor-pointer rounded bg-rose-500/15 p-1 text-rose-300 hover:bg-rose-500/25"
                  >
                    <X className="h-3 w-3" />
                  </button>
                </div>
              </div>
            ))}
          </div>
        )}

        <div className="space-y-2">
          <p className="text-[10px] font-semibold tracking-wider text-[#868993] uppercase">
            Leaderboard ({leaderboard.length})
          </p>
          {leaderboard.map((row) => {
            const color =
              row.totalPnl > 0 ? 'text-[#089981]' : row.totalPnl < 0 ? 'text-[#f23645]' : 'text-[#868993]';
            return (
              <div
                key={row.userId}
                className={`rounded-lg border px-3 py-2.5 ${
                  row.isCurrentUser
                    ? 'border-[#2962ff]/40 bg-[#2962ff]/10'
                    : 'border-[#242936] bg-[#0b0e14]'
                }`}
              >
                <div className="flex items-center justify-between gap-2">
                  <div className="flex min-w-0 items-center gap-2">
                    <span className="font-mono text-xs font-bold text-[#868993]">#{row.rank}</span>
                    <span className="truncate text-xs font-semibold text-white">{row.handle}</span>
                    {row.isInMarket && (
                      <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" title="In Market" />
                    )}
                  </div>
                  <span className={`font-mono text-xs font-semibold tabular-nums ${color}`}>
                    {formatPercent(row.returnPercent)}
                  </span>
                </div>
                <div className="mt-1 flex items-center justify-between font-mono text-[10px] text-[#868993] tabular-nums">
                  <span>Eq {formatCurrency(row.totalEquity)}</span>
                  <span className={color}>
                    PnL {formatCurrency(row.totalPnl, { signed: true })}
                  </span>
                </div>
              </div>
            );
          })}
        </div>
      </div>

      <div className="border-t border-[#242936] p-3">
        <Link
          to="/compete"
          onClick={() => setFriendsDrawerOpen(false)}
          className="flex w-full items-center justify-center gap-1.5 rounded-md bg-[#2962ff] py-2 text-xs font-semibold text-white transition hover:bg-[#1e53e5]"
        >
          Manage Friends &amp; Arena
          <ExternalLink className="h-3.5 w-3.5" />
        </Link>
      </div>
    </div>
  );
}
